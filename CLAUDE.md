Read AGENTS.md.

Two things in it are easy to miss and expensive to get wrong:

- **PoBox is a Unity app: it does not use the UNITE framework or the PoPunkouterSoftware repo** (owner rule; only
  Unreal apps use them). All RL training here uses this repo's own pipeline (`Training/train_box.py`,
  `Training/train_getup.py`, `Training/tools/train_resilient.py`, `queue_runner.py`, `exam_v2.py`) and is launched
  from this repo. Do not
  adopt UNITE contracts, sidecars, `unite_train.py` or PoPunkouterSoftware's job queue. No GPU training without the
  owner's approval, one GPU job at a time.
- **Shipped brains keep running.** Do not reorder observations so an old brain fits a new loader.
