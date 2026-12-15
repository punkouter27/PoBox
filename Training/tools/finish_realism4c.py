"""Promote the 6 Realism4c match brains into Assets/_Project/RL_Models, sync manifest, and run C MuJoCo 4.1.0 exams."""

from __future__ import annotations

import shutil
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parents[1]
ROOT = HERE.parent
RL_MODELS = ROOT / "Assets" / "_Project" / "RL_Models"
CK = HERE / "checkpoints"
EXAMS = HERE / "logs" / "exams"

TARGETS: list[tuple[str, list[str]]] = [
    ("Matt", ["realism4c_matt_spar/latest_matt.onnx", "realism4c_matt/latest_matt.onnx"]),
    ("Nick", ["realism4c_nick_spar/latest_nick.onnx", "realism4c_nick/latest_nick.onnx"]),
    ("Sokol", ["realism4c_sokol/latest_sokol.onnx"]),
    ("Zombie", ["realism4c_zombie/latest_zombie.onnx"]),
    ("Kim", ["realism4c_kim/latest_kim.onnx"]),
    ("Trump", ["realism4c_trump/latest_trump.onnx"]),
]


def main() -> int:
    promoted: list[str] = []
    for boxer, candidates in TARGETS:
        src = next((CK / rel for rel in candidates if (CK / rel).is_file()), None)
        if src is None:
            print(f"[WARN] No ONNX found for {boxer} among {candidates}", flush=True)
            continue
        dst = RL_MODELS / boxer / "match.onnx"
        shutil.copyfile(src, dst)
        promoted.append(boxer.lower())
        print(f"[PROMOTED] {src.relative_to(HERE)} -> {dst.relative_to(ROOT)} ({dst.stat().st_size:,} B)", flush=True)

    sync = subprocess.run([sys.executable, str(HERE / "tools" / "brain_manifest.py"), "--sync"], cwd=str(ROOT))
    print(f"[MANIFEST] sync exit={sync.returncode}", flush=True)

    if promoted:
        EXAMS.mkdir(parents=True, exist_ok=True)
        exam_json = EXAMS / "realism4c_summary.json"
        cmd = [
            sys.executable,
            str(HERE / "tools" / "exam_v2.py"),
            "--models",
            "models/v3",
            "--only",
            *promoted,
            "--rounds",
            "4",
            "--trials",
            "12",
            "--hit-min-v",
            "2.5",
            "--getup-no-drain",
            "--skip-heldout",
            "--json",
            str(exam_json),
        ]
        print(f"[EXAM] running: {' '.join(cmd)}", flush=True)
        res = subprocess.run(cmd, cwd=str(HERE))
        print(f"[EXAM] exit={res.returncode} -> {exam_json}", flush=True)

    (HERE / "logs" / "queue_realism4c.stop").write_text("done\n", encoding="utf-8")
    print(f"[DONE] Promoted {len(promoted)}/6 brains and signaled queue stop.", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
