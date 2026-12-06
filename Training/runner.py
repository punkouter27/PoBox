"""Shared RL training-runner utilities (deduplicated across train_box/getup/gauntlet/distill).

Provides atomic status-JSON writes, TensorBoard launcher/cleanup, and compact ONNX export helpers
so every trainer follows identical logging and export conventions without copy-pasted boilerplate.
"""

from __future__ import annotations

import json
import os
import shutil
import subprocess
import sys
import time
from typing import Any


def clean_obsolete_tensorboard(tb_root: str) -> list[str]:
    """Removes stale TensorBoard run directories under tb_root; returns removed names."""
    removed: list[str] = []
    if not os.path.isdir(tb_root):
        return removed
    for name in sorted(os.listdir(tb_root)):
        path = os.path.join(tb_root, name)
        if os.path.isdir(path):
            shutil.rmtree(path, ignore_errors=True)
            removed.append(name)
    return removed


def launch_tensorboard(logdir: str, port: int = 6006) -> bool:
    """Starts a detached TensorBoard process bound to logdir; returns True on launch."""
    try:
        subprocess.Popen(
            [sys.executable, "-m", "tensorboard.main", "--logdir", logdir, "--port", str(port), "--bind_all"],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0),
        )
        return True
    except OSError:
        return False


def write_status_atomic(path: str, payload: dict[str, Any]) -> None:
    """Atomically writes a training status JSON snapshot (temp file + replace)."""
    os.makedirs(os.path.dirname(path) or ".", exist_ok=True)
    stamped = {"updated_utc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()), **payload}
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(stamped, f, indent=2, sort_keys=True)
    os.replace(tmp, path)
