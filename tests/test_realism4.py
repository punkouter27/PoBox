"""Fast unit tests for Realism Pass 4 reward shaping (throw at range, unanswered streak decay, head-share floor)."""

from __future__ import annotations

import json
import sys
from pathlib import Path

import pytest

torch = pytest.importorskip("torch")

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "Training"))

from envs.math3d import head_aim_funnel, realism4_terms  # noqa: E402


def _zeros(n=2, k=2):
    return {
        "threw": torch.zeros(n, k, 2, dtype=torch.bool),
        "closing": torch.zeros(n, k, 2, 2),
        "landed": torch.zeros(n, k, 2, dtype=torch.bool),
        "to_the_head": torch.zeros(n, k, 2, dtype=torch.bool),
        "face": torch.ones(n, k),
        "dist": torch.full((n, k), 0.90),
        "s_range": torch.full((k,), 0.78),
        "smother_m": 0.85,
        "unanswered": torch.zeros(n, k),
        "opp_answered": torch.zeros(n, k, dtype=torch.bool),
        "since_hit": torch.full((n, k), 0.2),
        "head_avg": torch.full((n, k), 0.0),
        "landed_avg": torch.full((n, k), 1.0),
        "dt": 0.02,
    }


def test_throw_at_range_rewards_head_throws_more_than_body_and_ignores_smother() -> None:
    s = _zeros(n=2, k=2)
    # World 0, fighter 0 throws at head in range; fighter 1 throws at body in range.
    s["threw"][0, 0, 0] = True
    s["closing"][0, 0, 0] = torch.tensor([5.0, 2.0])
    s["threw"][0, 1, 1] = True
    s["closing"][0, 1, 1] = torch.tensor([1.0, 5.0])
    # World 1 is smothered (too close) -> zero throw credit.
    s["threw"][1, 0, 0] = True
    s["closing"][1, 0, 0] = torch.tensor([5.0, 1.0])
    s["dist"][1, 0] = 0.50

    throw_q, _, _, _, _ = realism4_terms(**s)
    assert throw_q[0, 0].item() == 1.5
    assert abs(throw_q[0, 1].item() - 0.6) < 1e-6
    assert throw_q[1, 0].item() == 0.0


def test_unanswered_streak_decays_and_resets_when_opponent_answers() -> None:
    s = _zeros(n=1, k=2)
    s["landed"][0, 0, 0] = True
    s["unanswered"][0, 0] = 3.0  # 4th consecutive unanswered shot

    _, mult, new_streak, _, _ = realism4_terms(**s, unanswered_decay=0.75)
    assert abs(mult[0, 0].item() - (0.75**3)) < 1e-6
    assert new_streak[0, 0].item() == 4.0

    # When opponent answers (lands or blocks), streak resets before scoring.
    s["opp_answered"][0, 0] = True
    _, mult_reset, streak_reset, _, _ = realism4_terms(**s, unanswered_decay=0.75)
    assert abs(mult_reset[0, 0].item() - 1.0) < 1e-6
    assert streak_reset[0, 0].item() == 1.0


def test_head_share_deficit_charges_body_spam_not_head_shots() -> None:
    s = _zeros(n=1, k=2)
    # Fighter 0 lands body while head_avg = 0 -> charged.
    s["landed"][0, 0, 0] = True
    s["to_the_head"][0, 0, 0] = False
    # Fighter 1 lands head while head_avg = 0 -> not charged.
    s["landed"][0, 1, 0] = True
    s["to_the_head"][0, 1, 0] = True

    _, _, _, deficit, new_head_avg = realism4_terms(**s, head_share_floor=0.50)
    assert abs(deficit[0, 0].item() - 0.50) < 1e-5
    assert deficit[0, 1].item() == 0.0
    assert new_head_avg[0, 1].item() > 0.5


def test_head_aim_funnel_is_smooth_and_monotone_toward_head() -> None:
    closing = torch.full((1, 3, 2), 4.0)
    # Fighter 0 at 0.05 m (chin), fighter 1 at 0.35 m (body punch below head), fighter 2 at 1.0 m (out of range).
    gap = torch.tensor([[[0.05, 0.40], [0.35, 0.50], [1.00, 1.00]]])
    val = head_aim_funnel(closing, gap)
    assert val[0, 0].item() > val[0, 1].item() > val[0, 2].item()
    assert val[0, 1].item() > 1.5  # strong non-zero gradient outside old 25 cm hard cutoff
    assert val[0, 2].item() < 0.1  # negligible out of range


def test_realism4_staged_queue_is_valid_json() -> None:
    q = json.loads((ROOT / "Training" / "queues" / "queue_realism4_staged.json").read_text(encoding="utf-8"))
    assert len(q) == 6
    for job in q:
        cmd = job["cmd"]
        assert "--throw-w" in cmd
        assert "--unanswered-decay" in cmd
        assert "--head-share-w" in cmd
        assert "--accuracy-w" not in cmd
