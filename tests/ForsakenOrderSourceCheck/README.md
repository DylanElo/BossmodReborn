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

## Held-out observed late boundary (single actual progression pull)

This separate supplemental source check starts at W5 using the preceding
W4 effect targets to establish the observed pair membership, then
reconstructs W5–W8 guide snapshots and tower effects from a newly observed
successful late sequence. Run:

```sh
dotnet run --project tests/ForsakenOrderSourceCheck -c Release -- --held-out-late-observed
```

The role-only fixture `held-out-late-v1.json` includes relative times,
observed tower source positions, effect target role IDs, position snapshots,
recorded guide role/shape/group/spot, and manually observed W8 marker
assignments. It is not an uninterrupted W1–8 replay: raw map IDs, full
icon/status stream, first-wave target receipts and raw effect sequences
were not supplied. Shapes are reconstructed from observed boundary
values, active towers seeded from observed rounded coordinates with
placeholder timing, and sequence zero explicitly means unavailable.
The W6 intermediate snapshot is separately verified (previous shapes still
visible, taker assignments not yet valid). W5–8 exact priority-profile
guide points within 0.03y of captured rounded positions, all 16 actual
targets, their in-tower positions, and all four observed handoffs are
checked. No actual south-adjust pull or invalid-marker receipt is claimed.
Existing 72 historical W1–5 snapshots and 99 source controls remain
unchanged. The release gate additionally requires 80 exact named late
boundary controls and the hash of bytes actually read.

A private read-only source extraction of the separately supplied installed
Splatoon script compared all 32 W5–8 role IN/OUT memberships with BMR's
guide and actual targets, under explicit seeded prior first takers and
completed W4 count. The original script/settings are not redistributed
in this repository. Their reviewed hashes and relevant flags are retained
in fixture provenance. This is conditional membership verification,
not proof of actual rendered overlay, status freshness, first-wave
registration, live marker interpretation, or cross-plugin timing.
