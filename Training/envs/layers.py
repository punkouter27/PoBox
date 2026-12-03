"""Collision layers changed after compile, made to hold on MuJoCo 4.1.

MuJoCo 4.1 also filters contacts by each body's contype/conaffinity (the OR of its geoms', computed at compile time),
so a geom moved to a new layer at run time (a ghosted boxer on layer 2, canvas on 3) loses contacts its body's old
masks do not allow: 2026-12-02, a ghosted boxer fell through the canvas and the exam's get-up read 0 of 30.
Call this after every change to geom_contype / geom_conaffinity. Harmless on 3.x, which does not read them.
"""

from __future__ import annotations

import numpy as np


def sync_body_layers(m) -> None:
    """Sets each body's contype/conaffinity to the OR of its geoms', as the compiler does."""
    ct = np.zeros(m.nbody, dtype=np.int64)
    ca = np.zeros(m.nbody, dtype=np.int64)
    np.bitwise_or.at(ct, m.geom_bodyid, m.geom_contype)
    np.bitwise_or.at(ca, m.geom_bodyid, m.geom_conaffinity)
    m.body_contype[:] = ct
    m.body_conaffinity[:] = ca
