"""A guest creature in PoBox's MuJoCo world: the Unitree R1 driven by an UNCHANGED portable UNITE brain.

    uv run --no-sync python Training/r1_guest.py --policy <policy.onnx> [--seconds 30] [--replay trace.npz] [--json out]

What is PoBox's and what is the brain's:

* **PoBox's:** the world (``Training/models/v3/matt_bag.xml``: floor, light, heavy bag, the 8-cube pool), this
  role-interface builder (RoleObs / RoleActionMap below, written from the contract; PoBox has no other
  131-float builder) and the MuJoCo loop.
* **The brain's:** the ``.onnx`` and its sidecar, read in place (never copied or re-exported), and the R1 creature +
  contract, read from ``<workspace>/PoPunkouterSoftware/docs/unite`` (R26: read, never vendored; R27: never copied).

The world is mounted without the boxer (its body tree, actuators, keyframe, contact excludes naming its bodies),
without its ``<compiler>`` (degree units, inertia-from-geom: the mount snippet's radian compiler wins, R2/R3), without
its ``<default>`` (its geom values are MuJoCo's built-ins, so the bag and cubes do not change) and without its
``<option>``: the contract's physics option is applied instead and asserted after compile (R15).

The loader refuses a brain whose sidecar does not match the contract (R14) and never reshapes anything to fit.

Scenario: stand at command 0 for ``--seconds`` with a base velocity kick every 5 s.
Fall = pelvis below 0.55 x home height or |g_z| < 0.3 (R36).
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import pathlib
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from collections.abc import Sequence

import mujoco
import numpy as np

REPO = pathlib.Path(__file__).resolve().parents[1]
UNITE = REPO.parent / "PoPunkouterSoftware" / "docs" / "unite"
CREATURE = "unitree_r1_a5"
CREATURE_REL = f"docs/unite/creatures/{CREATURE}"
CREATURE_DIR = UNITE / "creatures" / CREATURE
VERIFY = UNITE / "tools" / "verify_policy.py"
WORLD = REPO / "Training" / "models" / "v3" / "matt_bag.xml"
PUSHES = ((0.0, 0.5), (0.5, 0.0), (0.0, -0.5), (-0.5, 0.0))
PUSH_EVERY_S = 5.0
SPAWN_XY = (-1.5, 0.0)  # clear of the bag (r 0.17 at the origin) and the cube pool (x, y >= 40)
FALL_HEIGHT_FRACTION = 0.55
FALL_GZ = 0.3
MOVING_COMMAND_THRESHOLD = 0.1
DEFAULT_GAIT_PERIOD_S = 0.8
ROLE_SLOTS = (
    "joint_pos_rel",
    "joint_vel",
    "prev_action",
    "base_ang_vel",
    "projected_gravity",
    "velocity_commands",
    "gait_phase",
    "role_mask",
    "morphology_onehot",
)
INTEGRATORS = {0: "Euler", 1: "RK4", 2: "implicit", 3: "implicitfast"}
CONES = {0: "pyramidal", 1: "elliptic"}
SOLVERS = {0: "PGS", 1: "CG", 2: "Newton"}
JACOBIANS = {0: "dense", 1: "sparse", 2: "auto"}
# The world file's <default> geom values; equal to MuJoCo's built-ins, so dropping the block changes nothing.
WORLD_GEOM_DEFAULTS = {"contype": "1", "conaffinity": "1", "condim": "3", "friction": "1.0 0.005 0.0001"}


class ContractMismatch(RuntimeError):
    """The policy does not match the contract it would drive (R14): refuse, never degrade."""


# ----------------------------------------------------------------------------------------------- UNITE (read only)


class Unite:
    """The R1 contract and creature, read in place from the UNITE working copy."""

    def __init__(self):
        path = CREATURE_DIR / "contract.json"
        if not path.is_file():
            raise SystemExit(f"no UNITE contract for {CREATURE} at {path}; stop and report (R28)")
        self.contract = json.loads(path.read_text(encoding="utf-8"))
        self.creature_xml = CREATURE_DIR / "creature.xml"
        self.source = f"PoPunkouterSoftware/{CREATURE_REL}"


# ------------------------------------------------------------------------------------------ the role interface


def quat_to_mat(q: Sequence[float]) -> np.ndarray:
    w, x, y, z = (float(v) for v in q)
    n = math.sqrt(w * w + x * x + y * y + z * z)
    w, x, y, z = w / n, x / n, y / n, z / n
    return np.array(
        [
            [1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y)],
            [2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)],
            [2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y)],
        ]
    )


def projected_gravity(quat: Sequence[float]) -> np.ndarray:
    """World gravity direction (0, 0, -1) in the pelvis frame: R^T g."""
    return quat_to_mat(quat).T @ np.array([0.0, 0.0, -1.0])


class RoleObs:
    """131 floats in contract.roles.canonical_order; zero where the creature has no joint for a role (R6, R8)."""

    def __init__(self, contract: dict, joint_names: Sequence[str], gait_period_s: float = DEFAULT_GAIT_PERIOD_S):
        self.roles = list(contract["roles"]["canonical_order"])
        self.mask = np.asarray(contract["roles"]["mask"], dtype=np.float64)
        self.n_obs = int(contract["observation"]["n_obs"])
        self.slots = {
            s["name"]: (int(s["start"]), int(s["size"]), float(s["scale"])) for s in contract["observation"]["slots"]
        }
        missing = [s for s in ROLE_SLOTS if s not in self.slots]
        if missing:
            raise ContractMismatch(f"contract has no observation slots {missing}")
        self.onehot = np.zeros(int(contract["roles"]["morphology_onehot_size"]))
        self.onehot[int(contract["roles"]["morphology_id"])] = 1.0
        self.gait_period_s = float(gait_period_s)
        index = {n: i for i, n in enumerate(joint_names)}
        self.role_joint = np.full(len(self.roles), -1)
        self.role_default = np.zeros(len(self.roles))
        for j in contract["morphology"]["joints"]:
            if j.get("role") in self.roles and j["name"] in index:
                r = self.roles.index(j["role"])
                if self.mask[r]:
                    self.role_joint[r] = index[j["name"]]
                    self.role_default[r] = float(j.get("default") or 0.0)

    def build(self, q, dq, quat, gyro, prev_action, command=(0.0, 0.0, 0.0), t: float = 0.0) -> np.ndarray:
        on = self.role_joint >= 0
        pos = np.zeros(len(self.roles))
        vel = np.zeros(len(self.roles))
        pos[on] = np.asarray(q, dtype=np.float64)[self.role_joint[on]] - self.role_default[on]
        vel[on] = np.asarray(dq, dtype=np.float64)[self.role_joint[on]]
        prev = np.where(self.mask > 0, np.asarray(prev_action, dtype=np.float64).reshape(-1), 0.0)
        cmd = np.asarray(command, dtype=np.float64).reshape(3)
        if np.linalg.norm(cmd) >= MOVING_COMMAND_THRESHOLD:
            p = (t / self.gait_period_s) % 1.0
            gait = np.array([math.sin(2 * math.pi * p), math.cos(2 * math.pi * p)])
        else:
            gait = np.zeros(2)
        blocks = {
            "joint_pos_rel": pos,
            "joint_vel": vel,
            "prev_action": prev,
            "base_ang_vel": np.asarray(gyro, dtype=np.float64).reshape(3),
            "projected_gravity": projected_gravity(quat),
            "velocity_commands": cmd,
            "gait_phase": gait,
            "role_mask": self.mask,
            "morphology_onehot": self.onehot,
        }
        obs = np.zeros(self.n_obs, dtype=np.float32)
        for name, values in blocks.items():
            start, size, scale = self.slots[name]
            if values.shape[0] != size:
                raise ContractMismatch(f"slot {name}: built {values.shape[0]} values, contract says {size}")
            obs[start : start + size] = values * scale
        return obs


class RoleActionMap:
    """28 raw role actions -> joint targets: clip(default + a*scale, soft_lo, soft_hi); masked roles held (R7)."""

    def __init__(self, contract: dict, joint_names: Sequence[str]):
        roles = list(contract["roles"]["canonical_order"])
        mask = contract["roles"]["mask"]
        factor = float(contract["action"]["soft_limit_factor"])
        index = {n: i for i, n in enumerate(joint_names)}
        n = len(joint_names)
        self.n_action = int(contract["action"]["n_action"])
        self.default = np.zeros(n)
        self.scale = np.zeros(n)
        self.lo = np.zeros(n)
        self.hi = np.zeros(n)
        self.role_of_joint = np.full(n, -1)
        for j in contract["morphology"]["joints"]:
            i = index[j["name"]]
            self.default[i] = float(j.get("default") or 0.0)
            self.scale[i] = float(j["action_scale"])
            lo, hi = (float(x) for x in j["range"])
            mid, half = 0.5 * (lo + hi), 0.5 * (hi - lo) * factor
            self.lo[i], self.hi[i] = mid - half, mid + half
            if j.get("role") in roles and mask[roles.index(j["role"])]:
                self.role_of_joint[i] = roles.index(j["role"])

    def targets(self, action) -> np.ndarray:
        a = np.asarray(action, dtype=np.float64).reshape(-1)
        if a.shape[0] != self.n_action:
            raise ContractMismatch(f"action has {a.shape[0]} values, the contract wants {self.n_action}")
        q = self.default.copy()
        on = self.role_of_joint >= 0
        q[on] = np.clip(self.default[on] + a[self.role_of_joint[on]] * self.scale[on], self.lo[on], self.hi[on])
        return q


# ----------------------------------------------------------------------------------------------- the brain


def sha256(path: pathlib.Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def sidecar_problems(policy: pathlib.Path, contract: dict, foreign: bool = False) -> list[str]:
    """R10/R14: empty list = loadable. A foreign brain (R13) needs only the interface hash to match."""
    sc_path = policy.with_suffix(".json")
    if not sc_path.is_file():
        return [f"{policy.name} has no sidecar {sc_path.name} (R10)"]
    sc = json.loads(sc_path.read_text(encoding="utf-8"))
    problems = []
    keys = ("interface_sha256",) if foreign else ("interface_sha256", "morphology_sha256", "physics_sha256")
    for k in keys:
        if sc.get(k) != contract["hashes"][k]:
            problems.append(f"sidecar {k} {str(sc.get(k))[:16]}... != contract {contract['hashes'][k][:16]}...")
    if sc.get("policy_sha256") != sha256(policy):
        problems.append("sidecar policy_sha256 does not match the onnx")
    for k, want in (("n_obs", contract["observation"]["n_obs"]), ("n_action", contract["action"]["n_action"])):
        if int(sc.get(k, -1)) != int(want):
            problems.append(f"sidecar {k} {sc.get(k)} != contract {want}")
    return problems


class Brain:
    """The onnx on CPU, behind the R14 check. Raises ContractMismatch rather than loading a mismatched brain."""

    def __init__(self, policy: pathlib.Path, contract: dict):
        import onnxruntime as ort

        self.path = policy
        sc_path = policy.with_suffix(".json")
        self.sidecar = json.loads(sc_path.read_text(encoding="utf-8")) if sc_path.is_file() else {}
        self.trained_for = self.sidecar.get("creature")
        self.foreign = bool(self.trained_for) and self.trained_for != contract["creature"]
        problems = sidecar_problems(policy, contract, self.foreign)
        if problems:
            hashes = {k: [self.sidecar.get(k), contract["hashes"][k]] for k in contract["hashes"] if k.endswith("256")}
            raise ContractMismatch(json.dumps({"policy incompatible": problems, "sidecar_vs_contract": hashes}))
        self.session = ort.InferenceSession(str(policy), providers=["CPUExecutionProvider"])
        inp, out = self.session.get_inputs()[0], self.session.get_outputs()[0]
        self.input_name = inp.name
        io = (int(inp.shape[-1]), int(out.shape[-1]))
        if io != (int(contract["observation"]["n_obs"]), int(contract["action"]["n_action"])):
            raise ContractMismatch(f"policy io {io} is not the contract's 131 -> 28")
        self.gait_period_s = float(self.sidecar.get("gait_period_s", DEFAULT_GAIT_PERIOD_S))

    def act(self, obs: np.ndarray) -> np.ndarray:
        x = np.asarray(obs, dtype=np.float32).reshape(1, -1)
        return np.asarray(self.session.run(None, {self.input_name: x})[0], dtype=np.float32).reshape(-1)


# ----------------------------------------------------------------------------------------------- the scene


def guest_world(tmp: pathlib.Path) -> pathlib.Path:
    """PoBox's world minus the boxer, its compiler, its defaults and its <option>."""
    root = ET.parse(WORLD).getroot()
    for d in root.iter("default"):
        g = d.find("geom")
        if g is not None:
            extra = {k: v for k, v in g.attrib.items() if k in WORLD_GEOM_DEFAULTS and WORLD_GEOM_DEFAULTS[k] != v}
            if extra:
                raise SystemExit(f"{WORLD.name} geom defaults {extra} are not MuJoCo's; mount them explicitly")
    for tag in ("compiler", "option", "default", "actuator", "sensor", "keyframe", "tendon", "equality"):
        for el in root.findall(tag):
            root.remove(el)
    world = root.find("worldbody")
    for body in list(world.findall("body")):
        if any(j.get("type", "hinge") == "hinge" for j in body.iter("joint")):
            world.remove(body)  # an articulated app body (the boxer); the bag (ball joint) and cubes (free) stay
    bodies = {b.get("name") for b in root.iter("body")}
    geoms = {g.get("name") for g in root.iter("geom")}
    for contact in root.findall("contact"):
        for el in list(contact):
            refs = [el.get(k) for k in ("body1", "body2") if el.get(k)]
            grefs = [el.get(k) for k in ("geom1", "geom2") if el.get(k)]
            if any(r not in bodies for r in refs) or any(r not in geoms for r in grefs):
                contact.remove(el)
        if len(contact) == 0:
            root.remove(contact)
    out = tmp / "pobox_world.xml"
    ET.ElementTree(root).write(out, encoding="unicode")
    return out


def host_xml(contract: dict, world: pathlib.Path, creature_xml: pathlib.Path, keyframe: str = "") -> str:
    o = contract["physics"]["option"]
    vec = lambda v: " ".join(f"{x:g}" for x in v)  # noqa: E731
    return f"""<mujoco model="pobox_with_{CREATURE}">
  <compiler angle="radian" autolimits="true"/>
  <include file="{world.as_posix()}"/>
  <include file="{creature_xml.as_posix()}"/>
  <option timestep="{o["timestep"]:g}" integrator="{INTEGRATORS[int(o["integrator"])]}" cone="{CONES[int(o["cone"])]}"
    solver="{SOLVERS[int(o["solver"])]}" jacobian="{JACOBIANS[int(o["jacobian"])]}" iterations="{int(o["iterations"])}"
    ls_iterations="{int(o["ls_iterations"])}" impratio="{o["impratio"]:g}" tolerance="{o["tolerance"]:g}"
    gravity="{vec(o["gravity"])}" o_solref="{vec(o["o_solref"])}" o_solimp="{vec(o["o_solimp"])}"
    o_friction="{vec(o["o_friction"])}"/>
{keyframe}</mujoco>
"""


def assert_physics(m, contract: dict) -> None:
    """R15 + R19: the contract's option survived the include; the body masses are the contract's."""
    o, p = contract["physics"]["option"], contract["physics"]
    got = {
        "timestep": m.opt.timestep,
        "integrator": m.opt.integrator,
        "cone": m.opt.cone,
        "solver": m.opt.solver,
        "jacobian": m.opt.jacobian,
        "iterations": m.opt.iterations,
        "ls_iterations": m.opt.ls_iterations,
        "impratio": m.opt.impratio,
        "tolerance": m.opt.tolerance,
        "gravity": m.opt.gravity,
        "o_solref": m.opt.o_solref,
        "o_solimp": m.opt.o_solimp,
        "o_friction": m.opt.o_friction,
    }
    for k, v in got.items():
        if not np.allclose(np.asarray(v, dtype=np.float64), np.asarray(o[k], dtype=np.float64), rtol=0, atol=1e-12):
            raise SystemExit(f"R15: model {k} = {v}, contract says {o[k]}")
    if abs(p["timestep"] * p["decimation"] - p["control_dt"]) > 1e-12:
        raise SystemExit("R19: timestep x decimation != control_dt")
    for name, b in contract["morphology"]["bodies"].items():
        bid = mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_BODY, name)
        if bid < 0 or abs(m.body_mass[bid] - float(b["mass"])) > 1e-6:
            raise SystemExit(f"R15: body {name} mass differs from the contract")


def build_model(unite: Unite, tmp: pathlib.Path):
    """Compile once to learn the qpos layout, then again with a 'home' keyframe from the contract defaults."""
    c = unite.contract
    world = guest_world(tmp)
    xml = tmp / "host.xml"
    xml.write_text(host_xml(c, world, unite.creature_xml), encoding="utf-8")
    m0 = mujoco.MjModel.from_xml_path(str(xml))
    qpos = m0.qpos0.copy()
    fj = mujoco.mj_name2id(m0, mujoco.mjtObj.mjOBJ_JOINT, "floating_base_joint")
    a = int(m0.jnt_qposadr[fj])
    root_z = float(c["morphology"]["bodies"][c["morphology"]["root_body"]]["pos"][2])
    qpos[a : a + 7] = [SPAWN_XY[0], SPAWN_XY[1], root_z, 1, 0, 0, 0]
    for j in c["morphology"]["joints"]:
        qpos[m0.jnt_qposadr[mujoco.mj_name2id(m0, mujoco.mjtObj.mjOBJ_JOINT, j["name"])]] = float(j.get("default") or 0)
    key = f'  <keyframe><key name="home" qpos="{" ".join(f"{v:.9g}" for v in qpos)}"/></keyframe>\n'
    xml.write_text(host_xml(c, world, unite.creature_xml, key), encoding="utf-8")
    m = mujoco.MjModel.from_xml_path(str(xml))
    assert_physics(m, c)
    return m


# ----------------------------------------------------------------------------------------------- runs


def joint_names(contract: dict) -> list[str]:
    return [j["name"] for j in contract["morphology"]["joints"]]


def run(policy: pathlib.Path, seconds: float, unite: Unite, tmp: pathlib.Path) -> dict:
    c = unite.contract
    brain = Brain(policy, c)  # R14: raises before anything is driven
    m = build_model(unite, tmp)
    d = mujoco.MjData(m)
    mujoco.mj_resetDataKeyframe(m, d, mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_KEY, "home"))
    mujoco.mj_forward(m, d)
    names = joint_names(c)
    obs_map, act_map = RoleObs(c, names, brain.gait_period_s), RoleActionMap(c, names)
    jid = [mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_JOINT, n) for n in names]
    qadr, vadr = m.jnt_qposadr[jid], m.jnt_dofadr[jid]
    acts = [mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_ACTUATOR, j["actuator"]) for j in c["morphology"]["joints"]]
    fj = mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_JOINT, "floating_base_joint")
    rq, rv = int(m.jnt_qposadr[fj]), int(m.jnt_dofadr[fj])
    dec, dt = int(c["physics"]["decimation"]), float(c["physics"]["control_dt"])
    home_z, xy0 = float(d.qpos[rq + 2]), d.qpos[rq : rq + 2].copy()
    prev = np.zeros(act_map.n_action, np.float32)
    cmd = (0.0, 0.0, 0.0)
    falls, fallen, worst_tilt = 0, False, 0.0
    every = int(round(PUSH_EVERY_S / dt))
    for k in range(int(round(seconds / dt))):
        if k > 0 and k % every == 0:
            dv = PUSHES[(k // every - 1) % len(PUSHES)]
            d.qvel[rv] += dv[0]
            d.qvel[rv + 1] += dv[1]
        obs = obs_map.build(
            d.qpos[qadr], d.qvel[vadr], d.qpos[rq + 3 : rq + 7], d.qvel[rv + 3 : rv + 6], prev, cmd, k * dt
        )
        a = brain.act(obs)
        d.ctrl[acts] = act_map.targets(a)
        for _ in range(dec):
            mujoco.mj_step(m, d)
        prev = a
        g = projected_gravity(d.qpos[rq + 3 : rq + 7])
        worst_tilt = max(worst_tilt, math.degrees(math.acos(float(np.clip(-g[2], -1, 1)))))
        down = d.qpos[rq + 2] < FALL_HEIGHT_FRACTION * home_z or abs(g[2]) < FALL_GZ
        falls += int(down and not fallen)
        fallen = bool(down)
    floor = mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_GEOM, "floor")
    return {
        "app": "PoBox",
        "runtime": "Training/r1_guest.py (RoleObs, RoleActionMap, Brain) + mujoco " + mujoco.__version__,
        "scene": f"{WORLD.relative_to(REPO).as_posix()} (boxer, its compiler/default/option stripped) + UNITE {CREATURE}",
        "contract_used": unite.source,
        "floor": {"friction": [float(x) for x in m.geom_friction[floor]], "condim": int(m.geom_condim[floor])},
        "policy": str(policy),
        "policy_sha256": sha256(policy),
        "trained_for": brain.trained_for,
        "foreign": brain.foreign,
        "seconds": seconds,
        "pushes_mps": [list(p) for p in PUSHES],
        "falls": falls,
        "standing_at_end": not fallen,
        "height_start_end": [round(home_z, 3), round(float(d.qpos[rq + 2]), 3)],
        "worst_tilt_deg": round(worst_tilt, 2),
        "drift_m": round(float(np.linalg.norm(d.qpos[rq : rq + 2] - xy0)), 3),
    }


def replay(policy: pathlib.Path, trace: pathlib.Path, contract: dict) -> dict:
    """The recorded sensor stream -> the same 131 floats -> the same 28 actions, in PoBox's code."""
    z = np.load(trace)
    try:
        brain = Brain(policy, contract)
    except ContractMismatch:
        brain = None  # R14: the brain is not run; the observation half is still checked
    period = brain.gait_period_s if brain else DEFAULT_GAIT_PERIOD_S
    obs_map = RoleObs(contract, [str(n) for n in z["joint_names"]], period)
    cmds = z["cmd"] if "cmd" in z.files else np.zeros((z["obs"].shape[0], 3))
    obs_err = act_err = 0.0
    for i in range(z["obs"].shape[0]):
        obs = obs_map.build(z["q"][i], z["dq"][i], z["quat"][i], z["gyro"][i], z["prev"][i], cmds[i], float(z["t"][i]))
        obs_err = max(obs_err, float(np.abs(obs - z["obs"][i]).max()))
        if brain:
            act_err = max(act_err, float(np.abs(brain.act(obs) - z["act"][i]).max()))
    return {
        "replayed_steps": int(z["obs"].shape[0]),
        "max_obs_diff": obs_err,
        "max_action_diff": act_err if brain else None,
        "actions": "recomputed" if brain else "not run: brain refused (R14)",
        "identical_to_1e-5": bool(obs_err <= 1e-5 and (brain is None or act_err <= 1e-5)),
    }


def golden(contract: dict) -> dict:
    """Reproduce the creature's golden_role_obs.npz (R12) with this module's builder."""
    path = CREATURE_DIR / "golden_role_obs.npz"
    if not path.is_file():
        return {"golden": None}
    z = np.load(path)
    names = joint_names(contract)
    obs_map = RoleObs(contract, names)
    err = 0.0
    for i in range(z["obs"].shape[0]):
        jp, jv = json.loads(str(z["joint_pos_json"][i])), json.loads(str(z["joint_vel_json"][i]))
        obs = obs_map.build(
            [jp[n] for n in names],
            [jv[n] for n in names],
            z["pelvis_quat"][i],
            z["pelvis_angvel"][i],
            z["prev_action"][i],
            z["command"][i],
            float(z["gait_phase"][i]) * DEFAULT_GAIT_PERIOD_S,
        )
        err = max(err, float(np.abs(obs - z["obs"][i]).max()))
    return {"golden_rows": int(z["obs"].shape[0]), "golden_max_diff": err, "golden_ok_1e-5": bool(err <= 1e-5)}


def verify_portable(policy: pathlib.Path) -> dict:
    cmd = [sys.executable, str(VERIFY), str(policy), "--creature", CREATURE, "--verify-sidecar", "--require-portable"]
    r = subprocess.run(cmd, capture_output=True, text=True)
    return {"exit": r.returncode, "output": (r.stdout + r.stderr).strip().splitlines()[-6:]}


def main() -> int:
    ap = argparse.ArgumentParser(description="Drive the UNITE R1 in PoBox's world with an unchanged brain")
    ap.add_argument("--policy", required=True, type=pathlib.Path)
    ap.add_argument("--seconds", type=float, default=30.0)
    ap.add_argument("--replay", type=pathlib.Path, help="trace.npz recorded by another app")
    ap.add_argument("--json", type=pathlib.Path)
    a = ap.parse_args()
    unite = Unite()
    c = unite.contract
    res: dict = {"contract_used": unite.source, "contract_hashes": c["hashes"], "policy_sha256": sha256(a.policy)}
    res.update(golden(c))
    ok = False
    try:
        with tempfile.TemporaryDirectory() as td:
            res.update(run(a.policy, a.seconds, unite, pathlib.Path(td)))
        ok = res["falls"] == 0
    except ContractMismatch as exc:
        res["refused"] = json.loads(str(exc)) if str(exc).startswith("{") else str(exc)
        print(f"REFUSED (R14): {exc}")
    if a.replay:
        res["replay"] = replay(a.policy, a.replay, c)
        ok = ok and res["replay"]["identical_to_1e-5"]
    res["verify_portable"] = verify_portable(a.policy)
    print(json.dumps(res, indent=2))
    if a.json:
        a.json.parent.mkdir(parents=True, exist_ok=True)
        a.json.write_text(json.dumps(res, indent=2) + "\n", encoding="utf-8")
    return 0 if ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
