"""Swap the four rope walls of every ring model for real ropes (rig_to_mjcf): four corner posts and sixteen rope bodies.

    python tools/real_ropes.py                 every Training/models/*/*.xml with walls
    python tools/real_ropes.py --check         only report which files still have walls (exit 1 if any)
    python tools/real_ropes.py --mjcf PATH     write the ring alone (posts and ropes) as MJCF, for the game's scenes

The ring models were built when the ropes were walls ("all the trainer needs is that nobody leaves"). Rebuilding
them from the rigs would also pick up whatever else the builders have changed since, so this rewrites the ring
alone, in place: the walls become the posts, the rope bodies go last in the worldbody (so every fighter's joints
keep their qpos addresses) and every keyframe gets the ropes' zeros at its end. Safe to run twice.
"""

from __future__ import annotations

import argparse
import glob
import os
import re
import sys

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)
from rig_to_mjcf import ROPE_JOINTS, ring_xml, rope_bodies_xml  # noqa: E402

WALL = re.compile(r'^([ \t]*)<geom name="rope_[nsew]" type="box"[^\n]*/>\r?\n', re.M)
KEY_QPOS = re.compile(r'(<key\b[^>]*\bqpos=")([^"]*)(")')


def rewrite(text: str) -> str:
    walls = list(WALL.finditer(text))
    if not walls:
        return text
    if len(walls) != 4:
        raise ValueError(f"expected 4 rope walls, found {len(walls)}")
    if re.search(r"<key\b[^>]*\b(qvel|act|mpos|mquat)=", text):
        raise ValueError("a keyframe holds more than qpos: pad it by hand")
    indent, nl = walls[0].group(1), "\r\n" if walls[0].group(0).endswith("\r\n") else "\n"
    start, end = walls[0].start(), walls[-1].end()
    if WALL.sub("", text[start:end]).strip():
        raise ValueError("the rope walls are not together")
    posts = indent + ring_xml().replace("\n    ", nl + indent) + nl
    text = text[:start] + posts + text[end:]
    close = text.rindex("</worldbody>")
    line = text.rindex("\n", 0, close) + 1
    ropes = indent + rope_bodies_xml(indent).replace("\n", nl) + nl
    text = text[:line] + ropes + text[line:]
    zeros = " ".join(["0"] * ROPE_JOINTS)
    return KEY_QPOS.sub(lambda k: f"{k.group(1)}{k.group(2).rstrip()} {zeros}{k.group(3)}", text)


def ring_mjcf() -> str:
    """The ring alone (posts and ropes, no floor), as the game's scenes import it (MjRing scenes, 2026-12-16)."""
    posts = ring_xml().splitlines()[:-1]  # without the mark
    return (
        '<mujoco model="ring">\n  <worldbody>\n    '
        + "\n    ".join(p.strip() for p in posts)
        + "\n    "
        + rope_bodies_xml()
        + "\n  </worldbody>\n</mujoco>\n"
    )


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--mjcf", default="")
    args = ap.parse_args()
    if args.mjcf:
        open(args.mjcf, "w", encoding="utf-8").write(ring_mjcf())
        print("wrote", args.mjcf)
        return 0
    files = sorted(glob.glob(os.path.join(HERE, "models", "*", "*.xml")))
    walled = [f for f in files if WALL.search(open(f, encoding="utf-8", newline="").read())]
    if args.check:
        for f in walled:
            print("walls:", os.path.relpath(f, HERE))
        return 1 if walled else 0
    for f in walled:
        text = open(f, encoding="utf-8", newline="").read()
        open(f, "w", encoding="utf-8", newline="").write(rewrite(text))
        print("ropes:", os.path.relpath(f, HERE))
    print(f"{len(walled)} of {len(files)} models rewritten")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
