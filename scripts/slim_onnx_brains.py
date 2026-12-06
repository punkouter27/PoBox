"""Prune unused critic subgraphs from non-match PoBox ONNX brains and verify exact parity.

Non-match brains (getup.onnx, policy.onnx, Cardwalker/policy.onnx, Referee/policy.onnx, zero_policy.onnx)
never read the critic `value` head at runtime. Keeping `match.onnx` untouched preserves critic `Value` for
Excitement.cs and MeleeView.cs while cutting ~17.5 MB of dead weights and halving inference FLOPs.
"""

from __future__ import annotations

import argparse
from pathlib import Path
import numpy as np
import onnx
from onnx import helper
import onnxruntime as ort

RL_ROOT = Path("Assets/_Project/RL_Models")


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


def slim_all(root: Path, dry_run: bool = False) -> tuple[int, int, int]:
    rl_dir = root / RL_ROOT
    total_before = 0
    total_after = 0
    slimmed_count = 0

    for path in sorted(rl_dir.rglob("*.onnx")):
        rel = path.relative_to(rl_dir)
        orig_bytes = path.read_bytes()
        before = len(orig_bytes)
        total_before += before

        # Keep match.onnx critic intact (Excitement.cs + MeleeView.cs read Value on match policies)
        if path.name == "match.onnx":
            total_after += before
            continue

        model = onnx.load_from_string(orig_bytes)
        out_names = [o.name for o in model.graph.output]
        if "value" not in out_names:
            total_after += before
            continue

        slim = prune_to_actions(model)
        slim_bytes = slim.SerializeToString()
        diff = verify_parity(orig_bytes, slim_bytes)
        if diff > 1e-6:
            raise RuntimeError(f"{rel}: parity drift {diff:.3e} > 1e-6")

        after = len(slim_bytes)
        total_after += after
        slimmed_count += 1
        print(f"  {str(rel):28s}: {before / 1024:7.1f} KB -> {after / 1024:7.1f} KB (max_diff={diff:.1e})")
        if not dry_run:
            path.write_bytes(slim_bytes)

    return total_before, total_after, slimmed_count


def main() -> None:
    parser = argparse.ArgumentParser(description="Prune unused critic heads from non-match PoBox ONNX brains.")
    parser.add_argument("--dry-run", action="store_true", help="Verify parity and report savings without writing.")
    args = parser.parse_args()

    root = Path(__file__).resolve().parents[1]
    before, after, count = slim_all(root, dry_run=args.dry_run)
    saved_mb = (before - after) / (1024 * 1024)
    mode = "DRY-RUN" if args.dry_run else "APPLIED"
    print(
        f"[{mode}] Slimmed {count} brains: {before / (1024 * 1024):.2f} MB -> "
        f"{after / (1024 * 1024):.2f} MB (saved {saved_mb:.2f} MB)"
    )


if __name__ == "__main__":
    main()
