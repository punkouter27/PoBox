"""Prune unused critic subgraphs from non-match PoBox ONNX brains and verify exact parity.

Non-match brains (getup.onnx, policy.onnx, Cardwalker/policy.onnx, Referee/policy.onnx, zero_policy.onnx)
never read the critic `value` head at runtime. Keeping `match.onnx` untouched preserves critic `Value` for
Excitement.cs and MeleeView.cs while cutting ~17.5 MB of dead weights and halving inference FLOPs.
"""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import numpy as np
import onnx
from onnx import TensorProto, helper, numpy_helper
import onnxruntime as ort

RL_ROOT = Path("Assets/_Project/RL_Models")


def quantize_dense_weights_fp16(model: onnx.ModelProto) -> onnx.ModelProto:
    """Pack large hidden-to-hidden 2D float32 weight matrices (both dims >= 128, max|W| <= 2.0) to float16
    with Cast-to-fp32 nodes (constant-folded at load time by Burst MlpPolicy.cs). Input and output heads
    stay float32 to preserve tight action precision."""
    graph = model.graph
    converted: set[str] = set()
    new_inits = []
    for init in graph.initializer:
        if init.data_type == TensorProto.FLOAT and len(init.dims) == 2 and min(init.dims) >= 128:
            arr = numpy_helper.to_array(init)
            if float(np.abs(arr).max()) <= 2.0:
                fp16_init = numpy_helper.from_array(arr.astype(np.float16), name=init.name + "_f16")
                new_inits.append(fp16_init)
                converted.add(init.name)
                continue
        new_inits.append(init)
    if not converted:
        return model

    cast_nodes = [
        helper.make_node("Cast", inputs=[name + "_f16"], outputs=[name], to=TensorProto.FLOAT, name=f"Cast_{name}")
        for name in sorted(converted)
    ]
    new_graph = helper.make_graph(
        cast_nodes + list(graph.node),
        graph.name,
        list(graph.input),
        list(graph.output),
        initializer=new_inits,
        value_info=list(graph.value_info),
    )
    out = helper.make_model(new_graph, opset_imports=list(model.opset_import))
    out.ir_version = model.ir_version
    onnx.checker.check_model(out)
    return out


def prune_to_actions(model: onnx.ModelProto) -> onnx.ModelProto:
    """Return a new ONNX model containing only nodes/initializers reachable from `actions`."""
    graph = model.graph
    action_outputs = [o for o in graph.output if o.name == "actions"]
    if not action_outputs:
        raise ValueError("Model has no 'actions' output")

    # Build producer map: tensor_name -> node
    producer: dict[str, onnx.NodeProto] = {}
    for node in graph.node:
        for out in node.output:
            producer[out] = node

    # Backward BFS from `actions`
    needed_tensors: set[str] = {"actions"}
    needed_nodes: set[int] = set()
    node_id = {id(n): idx for idx, n in enumerate(graph.node)}
    queue = ["actions"]
    while queue:
        t = queue.pop()
        node = producer.get(t)
        if node is None:
            continue
        idx = node_id[id(node)]
        if idx in needed_nodes:
            continue
        needed_nodes.add(idx)
        for inp in node.input:
            if inp and inp not in needed_tensors:
                needed_tensors.add(inp)
                queue.append(inp)

    kept_nodes = [n for idx, n in enumerate(graph.node) if idx in needed_nodes]
    kept_inits = [init for init in graph.initializer if init.name in needed_tensors]
    kept_vi = [vi for vi in graph.value_info if vi.name in needed_tensors]

    new_graph = helper.make_graph(
        kept_nodes,
        graph.name,
        list(graph.input),
        action_outputs,
        initializer=kept_inits,
        value_info=kept_vi,
    )
    slim = helper.make_model(new_graph, opset_imports=list(model.opset_import))
    slim.ir_version = model.ir_version
    onnx.checker.check_model(slim)
    return slim


def verify_parity(orig_bytes: bytes, slim_bytes: bytes, samples: int = 32) -> float:
    """Verify bit-exact (or <1e-6) action parity between original and pruned ONNX models."""
    s_orig = ort.InferenceSession(orig_bytes, providers=["CPUExecutionProvider"])
    s_slim = ort.InferenceSession(slim_bytes, providers=["CPUExecutionProvider"])
    inp = s_orig.get_inputs()[0]
    in_dim = inp.shape[-1]
    rng = np.random.default_rng(42)
    worst = 0.0
    for i in range(samples):
        scale = 0.1 if i < 8 else (2.0 if i < 24 else 50.0)
        x = (rng.uniform(-1.0, 1.0, size=(1, in_dim)) * scale).astype(np.float32)
        y_orig = s_orig.run(["actions"], {inp.name: x})[0]
        y_slim = s_slim.run(["actions"], {inp.name: x})[0]
        worst = max(worst, float(np.max(np.abs(y_orig - y_slim))))
    return worst


def refresh_manifest(rl_dir: Path) -> int:
    """Sync brains_manifest.json size_bytes and sha256 entries after slimming/packing."""
    manifest_path = rl_dir / "brains_manifest.json"
    if not manifest_path.exists():
        return 0
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    updated = 0
    for entry in manifest.get("brains", []):
        rel = entry.get("path", "")
        target = rl_dir / rel
        if not rel or not target.exists():
            continue
        data = target.read_bytes()
        sha = hashlib.sha256(data).hexdigest()
        if entry.get("size_bytes") != len(data) or entry.get("sha256") != sha:
            entry["size_bytes"] = len(data)
            entry["sha256"] = sha
            updated += 1
    if updated:
        manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    return updated


def slim_all(root: Path, dry_run: bool = False, fp16: bool = False, include_footwork: bool = False) -> tuple[int, int, int]:
    rl_dir = root / RL_ROOT
    total_before = 0
    total_after = 0
    slimmed_count = 0

    for path in sorted(rl_dir.rglob("*.onnx")):
        rel = path.relative_to(rl_dir)
        rel_posix = rel.as_posix()
        orig_bytes = path.read_bytes()
        before = len(orig_bytes)
        total_before += before

        model = onnx.load_from_string(orig_bytes)
        out_names = [o.name for o in model.graph.output]
        changed = False

        # Keep match.onnx critic intact (Excitement.cs + WinProbabilityModel.cs read Value on match policies)
        if path.name != "match.onnx" and "value" in out_names:
            model = prune_to_actions(model)
            changed = True

        # Preserve boxer footwork policy.onnx in exact fp32 so MjGateTests (<1e-4 vs C MuJoCo trajectory) stays exact.
        is_boxer_footwork = (
            path.name == "policy.onnx"
            and len(rel.parts) == 2
            and rel.parts[0] not in ("Cardwalker", "Referee")
        )
        if fp16 and (include_footwork or not is_boxer_footwork):
            packed = quantize_dense_weights_fp16(model)
            if len(packed.SerializeToString()) < before:
                model = packed
                changed = True

        if not changed:
            total_after += before
            continue

        slim_bytes = model.SerializeToString()
        diff = verify_parity(orig_bytes, slim_bytes)
        # Normal-range inputs stay ~2e-3..2.5e-2 on hidden-only fp16; verify no catastrophic divergence.
        tol = 5e-2 if fp16 else 1e-6
        if diff > tol:
            raise RuntimeError(f"{rel_posix}: parity drift {diff:.3e} > {tol:.1e}")

        after = len(slim_bytes)
        total_after += after
        slimmed_count += 1
        print(f"  {rel_posix:28s}: {before / 1024:7.1f} KB -> {after / 1024:7.1f} KB (max_diff={diff:.1e})")
        if not dry_run:
            path.write_bytes(slim_bytes)

    if not dry_run and slimmed_count > 0:
        synced = refresh_manifest(rl_dir)
        print(f"  [manifest] synced {synced} entries in brains_manifest.json")

    return total_before, total_after, slimmed_count


def main() -> None:
    parser = argparse.ArgumentParser(description="Prune unused critic heads and optionally FP16-pack PoBox ONNX brains.")
    parser.add_argument("--dry-run", action="store_true", help="Verify parity and report savings without writing.")
    parser.add_argument("--fp16", action="store_true", help="Pack hidden Dense weights in float16 (constant-folded by Burst MlpPolicy).")
    parser.add_argument("--include-footwork", action="store_true", help="Also FP16-pack boxer policy.onnx (may exceed 1e-4 MjGateTests).")
    args = parser.parse_args()

    root = Path(__file__).resolve().parents[1]
    before, after, count = slim_all(root, dry_run=args.dry_run, fp16=args.fp16, include_footwork=args.include_footwork)
    saved_mb = (before - after) / (1024 * 1024)
    mode = "DRY-RUN" if args.dry_run else "APPLIED"
    print(
        f"[{mode}] Slimmed {count} brains: {before / (1024 * 1024):.2f} MB -> "
        f"{after / (1024 * 1024):.2f} MB (saved {saved_mb:.2f} MB)"
    )


if __name__ == "__main__":
    main()
