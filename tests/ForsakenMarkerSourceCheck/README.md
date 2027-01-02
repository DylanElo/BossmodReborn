# Forsaken W8 marker source fixture (offline, not live proof)

From repo root:

```sh
python3 tests/ForsakenMarkerSourceCheck/generate.py
dotnet run --project tests/ForsakenMarkerSourceCheck
```

Generation binds exact current ForsakenShapes field/pair declarations,
Update, event/icon handling, pairing, assignment, history and strategy
methods to synthetic input boundaries. It links actual BitMask.cs.
Synthetic party slots, icon values and marker reads do not represent native
packet reception, timing, real players, drawing, automation or game input.
No future event is supplied to the prefix. Sequential W1–7 synthetic
prefixes are hashed to detect behavior drift in this specific change.

The guide published at https://yan-flash.com/ultimate/yosei-ranbu#ult-phase-2
describes bind markers for cones and stop markers for circular spreads in
both JP priority and south-adjust strategies; side 1 is left, side 2 right.
Set 8 assumes the four tower takers are the original pairs. The source
fixture varies both strategy flags, all four support/DPS role-pair choices,
all six choices of two cones in four takers, eight cyclic role/slot
permutations, all 24 marker permutations, marker loss, replacement,
duplicate, nonparty, helper and recovery. The arbitrary W8 shape choices
are stress inputs, not claims that every such pattern occurs in game.

Expected: baseline intentionally fails crossed-kind controls; after the
guard, 28800/28800 controls pass, 0/4608 crossed-kind permutations accepted,
and the W1–7 prefix digest is identical. The guard only changes W8 tower
taker masks; helper hints remain assigned on invalid signs. The suite does
not validate actual marker collection, live W8, geometry, IPC, Splatoon,
or runtime behavior, and does not replace native EncounterDecisionCheck.
HistoricalForsaken fixture contains seven partial pulls, 72 snapshots,
ending at W3–W5; W6–W8 remain synthetic.

The release entry point requires a separate named ForsakenMarkerSourceCheck
gate: exact source and generated-binding hashes checked before and after
execution; runtime reports compiled source identity; independent inventory
of 384 distinct scenario receipts (75 controls and 12 crossed cases each);
the exact 28,800/28,800 terminal summary, 0/4,608 crossed acceptance and
unchanged W1–7 prefix digest. A synthetic release smoke separately tests
failed/skipped generation/execution, stale binding, incorrect source hash,
short case list (despite correct aggregate line), duplicate case and
wrong crossed count. This is offline source-fixture evidence only.
