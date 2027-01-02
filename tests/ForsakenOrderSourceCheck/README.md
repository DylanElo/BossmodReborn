# D05 Forsaken event ordering source fixture

```sh
python3 tests/ForsakenOrderSourceCheck/generate.py
dotnet run --project tests/ForsakenOrderSourceCheck -c Release
dotnet run --project tests/ForsakenOrderSourceCheck -c Release -- --unresolved-diagnostics
```

The first run is the required positive test. The second intentionally
reports unresolved observations and exits 1 when all four reproduce.
Neither simulates live movement or marker creation.

The generated binding uses exact PathOfLight, ForsakenShapes and
historical Snapshot logic and actual BitMask, Angle, WPos/WDir math.
A synthetic world/actor/component registry is the boundary; no native
DLL, full encounter state machine, game action delivery or real player
positions. The untouched anonymized 7-pull corpus is replayed into those
source methods, matching all 72 snapshots including 4 active towers
when next-wave maps precede previous resolves. This is the existing
recorded event subset, not a replay of full logs or proof of later waves.
Corpus does not include raw effect sequence or target data; zero sequence
preserves its existing reconstruction.

Two minimal changes: exact same-frame active map-position and activation
observation does not create a second tower; a nonzero repeated
(caster, GlobalSequence) tower action effect doesn't count as a new wave
receipt. Distinct next wave towers, missing-map but observed action
effects, legacy zero-sequence behavior and new module reset are
preserved. Duplicate controls are isolated from healthy paths and run
both JP variants. Installed source 93/99, candidate 99/99. History
matches 72/72 on both. Native synthetic controls separately added;
native build and full tests still required.

Four unresolved diagnostics remain intentionally separate: zero-sequence
duplicates, delayed same-position map events without generation identity,
retained shape from an earlier wave during sparse/late icon updates,
and known repeated effect still changing PathOfLight.SpellsAt. The last
cannot safely change target-snapshot accounting without captured target
and packet provenance. Existing observed sparse icons and overlap make
blanket cache-reset or two-tower cap incorrect. Do not use these
diagnostics as successful release evidence, and do not infer a new
movement or marker rule. Full native/historical replay and actual later
wave evidence remain HOLD.
