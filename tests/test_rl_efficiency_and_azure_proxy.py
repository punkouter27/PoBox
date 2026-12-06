"""Tests for RL pipeline efficiency upgrades (geom_xmat cache, actor-only/FP16 ONNX export)
and Azure AI Foundry / Google Gemini / SemanticCache routing in server/corner_proxy.py."""

from __future__ import annotations

import json
import os
import sys
import threading
import time
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import pytest

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "server"))
import corner_proxy as P  # noqa: E402


class _FakeUpstream(BaseHTTPRequestHandler):
    seen: list = []
    answer: dict = {}

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["content-length"])))
        lower_headers = {k.lower(): v for k, v in self.headers.items()}
        type(self).seen.append((self.path, lower_headers, body))
        data = json.dumps(type(self).answer).encode("utf-8")
        self.send_response(200)
        self.send_header("content-type", "application/json")
        self.send_header("content-length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, *args):
        pass


@pytest.fixture
def azure_proxy(monkeypatch):
    _FakeUpstream.seen = []
    fake = ThreadingHTTPServer(("127.0.0.1", 0), _FakeUpstream)
    threading.Thread(target=fake.serve_forever, daemon=True).start()

    monkeypatch.setenv("AZURE_AI_ENDPOINT", f"http://127.0.0.1:{fake.server_port}")
    monkeypatch.setenv("AZURE_AI_API_KEY", "az-test-key")
    monkeypatch.setenv("AZURE_AI_DEPLOYMENT", "phi-4-mini")
    monkeypatch.delenv("GEMINI_API_KEY", raising=False)
    monkeypatch.delenv("ANTHROPIC_API_KEY", raising=False)
    monkeypatch.setattr(P, "MIN_GAP_S", 0.05)
    monkeypatch.setattr(P, "COLOUR_GAP_S", 0.05)
    monkeypatch.setattr(P, "CACHE_TTL_S", 60.0)
    monkeypatch.setattr(P.Handler, "token", "")
    monkeypatch.setattr(P.Handler, "log_message", lambda self, msg, *args: None)
    P._cache.clear()
    for k in P._last:
        P._last[k] = 0.0

    server = ThreadingHTTPServer(("127.0.0.1", 0), P.Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    base = f"http://127.0.0.1:{server.server_port}"

    def post(path: str, payload: dict):
        req = urllib.request.Request(
            base + path,
            data=json.dumps(payload).encode("utf-8"),
            method="POST",
            headers={"content-type": "application/json"},
        )
        with urllib.request.urlopen(req, timeout=5) as r:
            return r.status, json.loads(r.read())

    yield post
    server.shutdown()
    fake.shutdown()


def test_azure_primary_routing_and_semantic_cache_hit(azure_proxy):
    post = azure_proxy
    assert P.resolve_provider() == "azure"
    _FakeUpstream.answer = {
        "choices": [{"message": {"content": "Snap the jab and circle off the ropes."}}],
        "usage": {"prompt_tokens_details": {"cached_tokens": 128}},
    }

    code1, out1 = post("/corner", {"kind": "corner", "boxer": "MATT", "landed": 7, "daze": 0.21})
    assert code1 == 200
    assert out1["text"] == "Snap the jab and circle off the ropes."
    assert len(_FakeUpstream.seen) == 1
    req_path, headers, body = _FakeUpstream.seen[0]
    assert "/openai/deployments/phi-4-mini/chat/completions" in req_path
    assert headers["api-key"] == "az-test-key"
    assert body["model"] == "phi-4-mini"

    # Wait past rate-limit window; near-identical quantized state (landed 8 -> same bucket 6, daze 0.19 -> 0.2) hits cache.
    time.sleep(0.08)
    code2, out2 = post("/corner", {"kind": "corner", "boxer": "MATT", "landed": 8, "daze": 0.19})
    assert code2 == 200
    assert out2["text"] == out1["text"]
    assert len(_FakeUpstream.seen) == 1, "semantic cache should prevent duplicate Azure API call"
    assert P._cache.hits >= 1


def test_google_gemini_fallback_when_azure_unset(monkeypatch):
    _FakeUpstream.seen = []
    fake = ThreadingHTTPServer(("127.0.0.1", 0), _FakeUpstream)
    threading.Thread(target=fake.serve_forever, daemon=True).start()
    try:
        monkeypatch.delenv("AZURE_AI_ENDPOINT", raising=False)
        monkeypatch.delenv("AZURE_AI_API_KEY", raising=False)
        monkeypatch.setenv("GEMINI_API_KEY", "goog-test-key")
        monkeypatch.setenv("GEMINI_BASE_URL", f"http://127.0.0.1:{fake.server_port}")
        P._cache.clear()
        assert P.resolve_provider() == "google"

        _FakeUpstream.answer = {"candidates": [{"content": {"parts": [{"text": "Keep your chin tucked!"}]}}]}
        reply = P.ask("corner", {"kind": "corner", "boxer": "NICK", "landed": 5}, timeout_s=3.0)
        assert reply == "Keep your chin tucked!"
        req_path, headers, _ = _FakeUpstream.seen[-1]
        assert ":generateContent" in req_path
        assert headers["x-goog-api-key"] == "goog-test-key"
    finally:
        fake.shutdown()


@pytest.mark.train
def test_geom_xmat_cache_and_actor_only_fp16_onnx_export(tmp_path):
    import numpy as np
    import onnxruntime as ort
    import torch

    from envs.boxing import BoxingEnv
    from ppo import PPO, PPOConfig, export_onnx

    # 1) Verify geom_xmat caches per physics step and recomputes after invalidation.
    class _DummyEnv:
        geom_xmat = BoxingEnv.geom_xmat
        invalidate_geom_xmat = BoxingEnv.invalidate_geom_xmat

        def __init__(self):
            self.geom_xquat = torch.tensor([[[1.0, 0.0, 0.0, 0.0]]])

    dummy = _DummyEnv()
    m1 = dummy.geom_xmat
    m2 = dummy.geom_xmat
    assert m1 is m2, "repeated geom_xmat reads in one step must return cached tensor"
    assert torch.allclose(m1[0, 0], torch.eye(3))
    dummy.geom_xquat = torch.tensor([[[0.0, 1.0, 0.0, 0.0]]])
    dummy.invalidate_geom_xmat()
    m3 = dummy.geom_xmat
    assert m3 is not m1
    assert not torch.allclose(m3[0, 0], torch.eye(3))

    # 2) Verify actor_only + fp16 ONNX export shrinks file size while matching full export actions.
    cfg = PPOConfig(shared_encoder=False)
    ppo = PPO(obs_dim=103, act_dim=21, num_envs=4, device="cpu", cfg=cfg)
    full_path = str(tmp_path / "full.onnx")
    actor_path = str(tmp_path / "actor_only.onnx")
    fp16_path = str(tmp_path / "actor_fp16.onnx")

    export_onnx(ppo, full_path, obs_dim=103, fixed_batch=True, actor_only=False)
    export_onnx(ppo, actor_path, obs_dim=103, fixed_batch=True, actor_only=True, fp16=False)
    export_onnx(ppo, fp16_path, obs_dim=103, fixed_batch=True, actor_only=True, fp16=True)

    full_sz = os.path.getsize(full_path)
    actor_sz = os.path.getsize(actor_path)
    fp16_sz = os.path.getsize(fp16_path)
    assert actor_sz < full_sz * 0.65, f"actor_only ({actor_sz}) should be much smaller than full ({full_sz})"
    assert fp16_sz < actor_sz * 0.65, f"fp16 ({fp16_sz}) should be much smaller than fp32 actor ({actor_sz})"

    obs = np.random.default_rng(7).standard_normal((1, 103)).astype(np.float32)
    act_full = ort.InferenceSession(full_path, providers=["CPUExecutionProvider"]).run(None, {"obs": obs})[0]
    act_only = ort.InferenceSession(actor_path, providers=["CPUExecutionProvider"]).run(None, {"obs": obs})[0]
    act_fp16 = ort.InferenceSession(fp16_path, providers=["CPUExecutionProvider"]).run(None, {"obs": obs})[0]

    assert np.max(np.abs(act_full - act_only)) < 1e-5
    assert np.max(np.abs(act_full - act_fp16)) < 2e-3
