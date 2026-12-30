"""Unit tests for the Wave 2 strict C MuJoCo auto-promotion gate."""

from __future__ import annotations

import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TOOLS = ROOT / "Training" / "tools"
if str(TOOLS) not in sys.path:
    sys.path.insert(0, str(TOOLS))

import promote_wave2 as pw  # noqa: E402


def _exam(
    boxer: str,
    *,
    footing: bool = True,
    attack: bool = False,
    pressure: bool = False,
    guard: bool = True,
    chin: bool = True,
    getup_ok: bool = True,
    carry_ok: bool = False,
    falls: float = 0.0,
    hits: float = 0.5,
    speed: float = 3.0,
    up: int = 15,
    trials: int = 20,
    carried: int = 2,
) -> dict:
    return {
        "boxers": {
            boxer: {
                "lines": {
                    "footing": {"ok": footing},
                    "attack": {"ok": attack},
                    "under pressure": {"ok": pressure},
                    "guard": {"ok": guard},
                    "chin": {"ok": chin},
                    "getting up": {"ok": getup_ok},
                    "carrying on": {"ok": carry_ok},
                },
                "vs": {
                    "matt": {"falls_own_per_min": falls, "hits_per_s": hits, "speed": speed, "head_share": 0.3},
                    "nick": {"falls_own_per_min": 0.0, "hits_per_s": hits, "speed": speed, "head_share": 0.4},
                },
                "getup": {"up": up, "trials": trials, "carried": carried},
            }
        }
    }


def test_match_promotes_on_more_passed_lines() -> None:
    base = _exam("kim", footing=True, attack=False)
    cand = _exam("kim", footing=True, attack=True, hits=0.9, speed=4.2)
    ok, reason, _ = pw.decide_match_promotion("kim", base, cand)
    assert ok, reason


def test_match_rejects_footing_regression_even_with_more_lines() -> None:
    base = _exam("kim", footing=True, attack=False)
    cand = _exam("kim", footing=False, attack=True, pressure=True, falls=2.0)
    ok, reason, _ = pw.decide_match_promotion("kim", base, cand)
    assert not ok
    assert "footing" in reason


def test_alan_promotes_on_carry_on_jump_at_equal_lines() -> None:
    base = _exam("alan", hits=0.60, speed=2.7, up=15, carried=2)
    cand = _exam("alan", hits=0.62, speed=2.9, up=15, carried=7)
    ok, reason, _ = pw.decide_match_promotion("alan", base, cand)
    assert ok, reason
    assert "carry-on" in reason


def test_alan_rejects_flat_tie() -> None:
    base = _exam("alan", hits=0.60, speed=2.7, up=15, carried=2)
    cand = _exam("alan", hits=0.58, speed=2.8, up=15, carried=2)
    ok, _, _ = pw.decide_match_promotion("alan", base, cand)
    assert not ok


def test_getup_requires_strict_gain_and_floor() -> None:
    base = _exam("grandpa", up=4, trials=20, getup_ok=False)
    weak = _exam("grandpa", up=6, trials=20, getup_ok=False)
    good = _exam("grandpa", up=14, trials=20, getup_ok=True)
    ok_weak, _, _, _ = pw.decide_getup_promotion("grandpa", base, weak)
    ok_good, gate, _, _ = pw.decide_getup_promotion("grandpa", base, good)
    assert not ok_weak
    assert ok_good
    assert gate == "passed"


def test_referee_enforces_80_percent_bar() -> None:
    ok_low, _ = pw.decide_referee_promotion(50, 64, bar=0.80)
    ok_pass, _ = pw.decide_referee_promotion(52, 64, bar=0.80)
    assert not ok_low
    assert ok_pass
