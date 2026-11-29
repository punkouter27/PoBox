"""The UNITE R1 guest: golden observations, R14 refusal, and the host scene's physics (R15).

Skipped on a checkout without ``<workspace>/PoPunkouterSoftware/docs/unite`` (CI, a fresh clone): UNITE is read in
place, never copied into this repo (R26/R27).
"""

import json
import pathlib

import pytest

pytest.importorskip("mujoco")
import r1_guest  # noqa: E402

pytestmark = [
    pytest.mark.physics,
    pytest.mark.skipif(not (r1_guest.CREATURE_DIR / "contract.json").is_file(), reason="no UNITE R1 contract here"),
]


@pytest.fixture(scope="module")
def unite():
    return r1_guest.Unite()


def test_reproduces_the_golden(unite):
    res = r1_guest.golden(unite.contract)
    if res.get("golden") is None and "golden_rows" not in res:
        pytest.skip("no golden_role_obs.npz for the R1")
    assert res["golden_max_diff"] <= 1e-5


def test_refuses_a_corrupt_sidecar(unite, tmp_path):
    c = unite.contract
    policy = tmp_path / "policy.onnx"
    policy.write_bytes(b"not a real graph")
    sidecar = {k: c["hashes"][k] for k in ("interface_sha256", "morphology_sha256", "physics_sha256")}
    sidecar.update(policy_sha256=r1_guest.sha256(policy), n_obs=131, n_action=28, creature=c["creature"])
    policy.with_suffix(".json").write_text(json.dumps(sidecar), encoding="utf-8")
    assert r1_guest.sidecar_problems(policy, c) == []
    sidecar["morphology_sha256"] = "0" * 64
    policy.with_suffix(".json").write_text(json.dumps(sidecar), encoding="utf-8")
    assert r1_guest.sidecar_problems(policy, c)
    with pytest.raises(r1_guest.ContractMismatch):
        r1_guest.Brain(policy, c)


def test_scene_carries_the_contract_physics(unite, tmp_path):
    m = r1_guest.build_model(unite, pathlib.Path(tmp_path))  # asserts R15 itself
    assert m.nkey == 1
    assert (
        abs(
            sum(m.body_mass[[i for i in range(m.nbody) if m.body(i).name in unite.contract["morphology"]["bodies"]]])
            - sum(float(b["mass"]) for b in unite.contract["morphology"]["bodies"].values())
        )
        < 1e-6
    )
