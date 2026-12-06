"""Runs training jobs one after another on the GPU, from a list that can be edited while it runs.

    python tools/queue_runner.py --after logs/league.done      wait for that file, then work through logs/queue.json
    python tools/queue_runner.py                               start at once

Meant to be started detached and left. logs/queue.json is a list of jobs, read again before every job:

    [{"run": "getup_matt_zombie", "cmd": ["train_getup.py", "--a", "matt", ...], "viewer": true,
      "before": ["cgetup_matt"]}]

  run      the job's name: its log is logs/<run>.log, and logs/queue.state.json records it as done
  cmd      what to run with this Python, from the training folder
  viewer   open MuJoCo's viewer on the run once it has a checkpoint (at idle priority, on two logical cores)
  before   CPU trainers to stop first (their stop file is written and they are waited for)

A job already recorded as done is skipped, so the list can simply be added to. When nothing is left the
runner waits for more; logs/queue.stop ends it. Only one GPU job at a time; it never starts while
logs/queue.hold exists (the other session's Play-mode checks, say).

House rules kept here: TensorBoard is started if it is not up; the viewer is opened on every run.
"""

from __future__ import annotations

import argparse
import glob
import json
import os
import socket
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LOGS = os.path.join(HERE, "logs")
QUEUE, STATE, LOG = (
    os.path.join(LOGS, "queue.json"),
    os.path.join(LOGS, "queue.state.json"),
    os.path.join(LOGS, "queue.log"),
)


def log(msg: str) -> None:
    line = f"{time.strftime('%Y-%m-%d %H:%M:%S')}  {msg}"
    print(line, flush=True)
    with open(LOG, "a", encoding="utf-8") as f:
        f.write(line + "\n")


def read(path: str, default):
    try:
        with open(path, "r", encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return default


def leash(pid: int) -> None:
    """Idle priority and two logical cores: a viewer left to itself takes most of the machine."""
    try:
        subprocess.run(
            [
                "powershell",
                "-NoProfile",
                "-Command",
                f"$p = Get-Process -Id {pid}; $p.PriorityClass = 'Idle'; $p.ProcessorAffinity = 0x300;"
                f"Get-CimInstance Win32_Process -Filter 'ParentProcessId={pid}' | ForEach-Object {{ $c = Get-Process -Id $_.ProcessId; "
                f"$c.PriorityClass = 'Idle'; $c.ProcessorAffinity = 0x300 }}",
            ],
            capture_output=True,
            timeout=30,
        )
    except Exception as e:
        log(f"viewer leash failed: {e}")


def gpu_busy() -> int:
    """The GPU's load, percent, over three seconds; 0 if it cannot be asked. The editor in Play mode or a game
    takes a run from 60,000 steps a second to 24,000 or 12,000 (rl_optimization_log.md), so a job waits for it."""
    try:
        reads = []
        for _ in range(3):
            out = subprocess.run(
                ["nvidia-smi", "--query-gpu=utilization.gpu", "--format=csv,noheader,nounits"],
                capture_output=True,
                text=True,
                timeout=20,
            ).stdout
            reads.append(int(out.split()[0]))
            time.sleep(1.0)
        return min(reads)
    except Exception:
        return 0


def apply_match_defaults(cmd: list[str], job: dict | None = None, clips_path: str | None = None) -> list[str]:
    """Inject PoBox match-stage defaults (--median-grad-clip 5.0 and --amp) on queued train_box.py match jobs.

    Set `"defaults": false` on a job entry (or pass explicit flags) to opt out.
    """
    out = [str(c) for c in cmd]
    if not out or (job is not None and job.get("defaults", True) is False):
        return out
    script = os.path.basename(out[0]).lower()
    if script not in ("train_box.py", "train_gauntlet.py"):
        return out

    stage = ""
    if "--stage" in out:
        idx = out.index("--stage")
        if idx + 1 < len(out):
            stage = out[idx + 1].lower()
    is_match = stage in ("v2", "match", "boxing") or (script == "train_gauntlet.py" and stage != "footwork")
    if not is_match:
        return out

    if "--median-grad-clip" not in out:
        out += ["--median-grad-clip", "5.0"]
    boxing_npz = clips_path or os.path.join(HERE, "clips", "boxing.npz")
    if "--amp" not in out and os.path.exists(boxing_npz):
        out.append("--amp")
    return out


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--after", default="", help="do nothing until this file exists")
    ap.add_argument(
        "--queue",
        default="",
        help="another list (e.g. logs/queue_night.json), with its own NAME.state.json and NAME.stop",
    )
    ap.add_argument(
        "--max-hours",
        type=float,
        default=0.0,
        help="stop starting new jobs (and close the viewer) after this many wall-clock hours; 0 = unlimited",
    )
    args = ap.parse_args()
    global QUEUE, STATE
    t_queue_start = time.time()
    stop = os.path.join(LOGS, "queue.stop")
    if args.queue:
        QUEUE = args.queue if os.path.isabs(args.queue) else os.path.join(HERE, args.queue)
        STATE, stop = QUEUE[:-5] + ".state.json", QUEUE[:-5] + ".stop"
    os.makedirs(LOGS, exist_ok=True)
    if args.after:
        path = args.after if os.path.isabs(args.after) else os.path.join(HERE, args.after)
        log(f"waiting for {os.path.relpath(path, HERE)}")
        while not os.path.exists(path):
            if os.path.exists(stop):
                log("stopped before it began")
                return
            time.sleep(15.0)
        log("it is there")
    with socket.socket() as s:
        s.settimeout(1.0)
        up = s.connect_ex(("127.0.0.1", 6006)) == 0
    if not up:
        subprocess.Popen(
            [
                sys.executable,
                "-m",
                "tensorboard.main",
                "--logdir",
                os.path.join(LOGS, "tb"),
                "--port",
                "6006",
                "--bind_all",
            ],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0),
        )
    log(f"tensorboard: {'already up' if up else 'started'} on http://localhost:6006")

    viewer = None
    idle_said = False
    while not os.path.exists(stop):
        if args.max_hours > 0.0 and (time.time() - t_queue_start) >= args.max_hours * 3600.0:
            log(f"reached --max-hours {args.max_hours:g} h; stopping queue cleanly")
            break
        state = read(STATE, {"done": []})
        todo = [j for j in read(QUEUE, []) if j.get("run") and j["run"] not in state["done"]]
        if not todo or os.path.exists(os.path.join(LOGS, "queue.hold")):
            if not idle_said:
                log("held (logs/queue.hold)" if todo else "nothing queued; waiting")
                idle_said = True
            time.sleep(15.0)
            continue
        if viewer is not None and viewer.poll() is None:
            viewer.terminate()
            try:
                viewer.wait(timeout=5.0)
            except Exception:
                viewer.kill()
            viewer = None
            time.sleep(2.0)
        busy = gpu_busy()
        if busy >= 25:  # ponytail: one threshold for everything; a job that should share the GPU needs a flag
            if not idle_said:
                log(
                    f"the GPU is {busy}% busy with something else (the editor in Play mode, a game, another run); waiting"
                )
                idle_said = True
            time.sleep(15.0)
            continue
        idle_said = False
        job = todo[0]
        run = job["run"]
        for cpu in job.get("before", []):
            if glob.glob(os.path.join(LOGS, f"{cpu}.status.json")):
                open(os.path.join(LOGS, f"{cpu}.stop"), "w").close()
                t0 = time.time()
                while os.path.exists(os.path.join(LOGS, f"{cpu}.stop")) and time.time() - t0 < 240.0:
                    time.sleep(3.0)
                log(
                    f"stopped the CPU trainer {cpu}"
                    if not os.path.exists(os.path.join(LOGS, f"{cpu}.stop"))
                    else f"{cpu} did not answer its stop file"
                )
        job_cmd = apply_match_defaults([str(c) for c in job["cmd"]], job)
        cmd = [sys.executable] + job_cmd
        log(f"start  {run}: {' '.join(job_cmd)}")
        with open(os.path.join(LOGS, f"{run}.log"), "a", encoding="utf-8") as out:
            # A job's "env" (e.g. PYTHONPATH=.mj350 for an exam on the game's MuJoCo) is added to ours.
            p = subprocess.Popen(
                cmd, cwd=HERE, stdout=out, stderr=subprocess.STDOUT, env={**os.environ, **job.get("env", {})}
            )
            with open(os.path.join(LOGS, f"{run}.pid"), "w") as f:
                f.write(str(p.pid))
            last_viewer_try = 0.0
            while p.poll() is None:
                time.sleep(10.0)
                if args.max_hours > 0.0 and (time.time() - t_queue_start) >= args.max_hours * 3600.0:
                    open(os.path.join(LOGS, f"{run}.stop"), "w").close()
                has_ck = bool(
                    glob.glob(os.path.join(HERE, "checkpoints", run, "model_*.pt"))
                    or glob.glob(os.path.join(HERE, "checkpoints", run, "latest*.pt"))
                )
                viewer_dead = viewer is None or viewer.poll() is not None
                if job.get("viewer", True) and has_ck and viewer_dead and (time.time() - last_viewer_try >= 60.0):
                    last_viewer_try = time.time()
                    try:
                        viewer = subprocess.Popen(
                            [sys.executable, os.path.join(HERE, "view_box.py"), "--run", run],
                            cwd=HERE,
                            stdout=subprocess.DEVNULL,
                            stderr=subprocess.DEVNULL,
                        )
                        time.sleep(12.0)
                        if viewer.poll() is None:
                            leash(viewer.pid)
                            log(f"viewer on {run} (pid {viewer.pid})")
                    except Exception as e:
                        log(f"viewer failed: {e}")
        # Always close the finished run's viewer before checking GPU load for the next job.
        if viewer is not None and viewer.poll() is None:
            viewer.terminate()
            try:
                viewer.wait(timeout=5.0)
            except Exception:
                viewer.kill()
            viewer = None
            log(f"viewer closed after {run}")
        tail = ""
        try:
            with open(os.path.join(LOGS, f"{run}.log"), "r", encoding="utf-8", errors="replace") as f:
                lines = [ln.strip() for ln in f.readlines() if ln.strip()]
            tail = lines[-1][:260] if lines else ""
        except Exception:
            pass
        log(f"end    {run}: exit {p.returncode} | {tail}")
        state = read(STATE, {"done": []})
        state["done"].append(run)
        state.setdefault("exit", {})[run] = p.returncode
        with open(STATE, "w", encoding="utf-8") as f:
            json.dump(state, f, indent=1)
        with open(os.path.join(LOGS, f"{run}.done"), "w") as f:
            f.write(time.strftime("%Y-%m-%d %H:%M:%S"))
    if viewer is not None and viewer.poll() is None:
        viewer.terminate()
    log(f"stopped ({os.path.relpath(stop, HERE)})")
    if os.path.exists(stop):
        os.remove(stop)


if __name__ == "__main__":
    main()
