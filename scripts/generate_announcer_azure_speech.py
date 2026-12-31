"""Batch-synthesize studio-grade ring-announcer WAV clips using Azure AI Speech Neural SSML.

Caches every generated clip in Assets/_Project/Environments/Announcer/Voice/ so synthesis is a one-time
pennies-level build step (zero runtime cloud cost). Respects PoBox's -1.0 dBTP loudness ceiling.

Usage:
    $env:AZURE_SPEECH_KEY="..."
    $env:AZURE_SPEECH_REGION="eastus"
    uv run python scripts/generate_announcer_azure_speech.py --only alan rachel maya
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import struct
import sys
import urllib.error
import urllib.request
from pathlib import Path
from xml.sax.saxutils import escape

REPO = Path(__file__).resolve().parent.parent
VOICE_DIR = REPO / "Assets" / "_Project" / "Environments" / "Announcer" / "Voice"
MANIFEST_PATH = VOICE_DIR / "azure_speech_manifest.json"

DEFAULT_CLIPS = {
    "A_alan": "In the ring... Alan!",
    "A_rachel": "Fighting out of the corner... Rachel!",
    "A_maya": "Making her way to center ring... Maya!",
    "A_matt": "Matt!",
    "A_nick": "Nick!",
    "A_kim": "Kim!",
    "A_grandma": "Grandma!",
    "A_grandpa": "Grandpa!",
    "A_red_corner": "Fighting out of the red corner!",
    "A_blue_corner": "Fighting out of the blue corner!",
    "A_round_1": "Round one!",
    "A_round_2": "Round two!",
    "A_round_3": "Round three!",
    "A_winner": "And your winner!",
    "A_by_ko": "By knockout!",
    "A_by_unanimous": "By unanimous decision!",
    "A_by_majority": "By majority decision!",
    "A_by_split": "By split decision!",
    "A_draw": "A draw!",
    "A_down": "Down goes the fighter!",
}


def build_ssml(text: str, voice: str, style: str, pitch: str, rate: str) -> bytes:
    ssml = (
        "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' "
        "xmlns:mstts='https://www.w3.org/2001/mstts' xml:lang='en-US'>"
        f"<voice name='{voice}'>"
        f"<mstts:express-as style='{style}' styledegree='1.6'>"
        f"<prosody pitch='{pitch}' rate='{rate}'>{escape(text)}</prosody>"
        "</mstts:express-as></voice></speak>"
    )
    return ssml.encode("utf-8")


def normalize_pcm16_wav(wav_bytes: bytes, peak_ceiling: float = 0.88) -> bytes:
    """Apply deterministic -1.0 dBTP true-peak ceiling to a RIFF PCM16 WAV buffer."""
    if len(wav_bytes) < 44 or wav_bytes[:4] != b"RIFF":
        return wav_bytes
    pos = 12
    out = bytearray(wav_bytes)
    while pos + 8 <= len(out):
        chunk_id = bytes(out[pos : pos + 4])
        chunk_size = struct.unpack_from("<I", out, pos + 4)[0]
        data_start = pos + 8
        if chunk_id == b"data":
            count = min(chunk_size, len(out) - data_start) // 2
            if count <= 0:
                break
            samples = list(struct.unpack_from(f"<{count}h", out, data_start))
            peak = max((abs(s) for s in samples), default=1) / 32768.0
            if peak > 1e-4:
                gain = min(1.8, peak_ceiling / peak)
                clamped = [max(-32767, min(32767, int(round(s * gain)))) for s in samples]
                struct.pack_into(f"<{count}h", out, data_start, *clamped)
            break
        pos = data_start + chunk_size
    return bytes(out)


def synthesize(text: str, key: str, region: str, voice: str, style: str, pitch: str, rate: str) -> bytes:
    url = f"https://{region}.tts.speech.microsoft.com/cognitiveservices/v1"
    req = urllib.request.Request(
        url,
        data=build_ssml(text, voice, style, pitch, rate),
        method="POST",
        headers={
            "Ocp-Apim-Subscription-Key": key,
            "Content-Type": "application/ssml+xml",
            "X-Microsoft-OutputFormat": "riff-24khz-16bit-mono-pcm",
            "User-Agent": "PoBoxAnnouncerBuilder",
        },
    )
    with urllib.request.urlopen(req, timeout=15) as resp:
        return normalize_pcm16_wav(resp.read())


def main() -> int:
    ap = argparse.ArgumentParser(description="Synthesize cached PoBox announcer clips via Azure AI Speech.")
    ap.add_argument("--only", nargs="*", default=[], help="Clip stems or boxer names (e.g. alan rachel maya)")
    ap.add_argument("--voice", default="en-US-DavisNeural")
    ap.add_argument("--style", default="shouting")
    ap.add_argument("--pitch", default="-6%")
    ap.add_argument("--rate", default="-4%")
    ap.add_argument("--force", action="store_true", help="Regenerate even if prompt hash matches manifest")
    ap.add_argument("--dry-run", action="store_true", help="Print SSML plan without calling Azure")
    args = ap.parse_args()

    key = os.environ.get("AZURE_SPEECH_KEY", "").strip()
    region = os.environ.get("AZURE_SPEECH_REGION", "").strip()
    if not args.dry_run and (not key or not region):
        print("Set AZURE_SPEECH_KEY and AZURE_SPEECH_REGION (or pass --dry-run).", file=sys.stderr)
        return 2

    manifest = json.loads(MANIFEST_PATH.read_text(encoding="utf-8")) if MANIFEST_PATH.exists() else {}
    targets = list(DEFAULT_CLIPS.keys())
    if args.only:
        wanted = {tok.lower() if tok.lower().startswith("a_") else f"a_{tok.lower()}" for tok in args.only}
        targets = [k for k in targets if k.lower() in wanted]

    VOICE_DIR.mkdir(parents=True, exist_ok=True)
    updated = 0
    for stem in targets:
        text = DEFAULT_CLIPS[stem]
        sig = hashlib.sha256(f"{args.voice}|{args.style}|{args.pitch}|{args.rate}|{text}".encode()).hexdigest()[:16]
        out_path = VOICE_DIR / f"{stem}.wav"
        if not args.force and manifest.get(stem) == sig and out_path.exists():
            print(f"[skip] {stem}.wav (cached)")
            continue
        if args.dry_run:
            print(f"[dry-run] {stem}.wav <- {text!r} ({args.voice}/{args.style})")
            continue
        try:
            wav = synthesize(text, key, region, args.voice, args.style, args.pitch, args.rate)
            out_path.write_bytes(wav)
            manifest[stem] = sig
            updated += 1
            print(f"[ok] {stem}.wav ({len(wav):,} bytes)")
        except urllib.error.URLError as exc:
            print(f"[err] {stem}.wav: {exc}", file=sys.stderr)
            return 1

    if not args.dry_run and updated > 0:
        MANIFEST_PATH.write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
