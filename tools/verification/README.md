# Release verification: stage 1 (single repository)
CI-only slice maintains existing numeric-tag process and plugin file allowlist. Tag still sets exact version, builds once, runs actual EncounterDecisionCheck against the built DLL, verifies copied/loaded test DLL SHA matches build, checks data-mode evidence, then packages exactly the tested files and verifies all ZIP members and manifest SHA again immediately before upload. No rebuild after test. This is not yet cross-repo promotion from an earlier tag-independent artifact.

## Run cheap checks (PowerShell 7)
    ./tools/verification/Test-ReleaseEvidence.ps1
    ./tools/verification/Test-ReleaseEntrypoint.ps1 -Plugin BMR
The second runs actual orchestration in a unique temporary synthetic git checkout with fake CLI responses, not a native/game test. It proves stale test DLL, missing actual-game-data source, wrong no-data label, altered/stale package and mismatched receipt fail closed, plus exact success route. No upload, release, native build or game files touched; numeric tag guard is locally simulated.

## Full gate (Windows; safe game-closed local only)
Use exact SDK 10.0.404 (tracked global.json, known installed and available). Restore plugin with --locked-mode. Download Dalamud archive once and optionally require independent verified SHA through DALAMUD_ARCHIVE_SHA256; if unset manifest explicitly says recorded, not pinned. Build plugin in original CI path or tag build output. Then:
    ./tools/verification/Invoke-EncounterReleaseChecks.ps1 -BuildDirectory BossMod/bin/Release -DalamudArchive <same archive used for SDK> -EvidenceDirectory <new empty dir> -DataProfile no-game-data
    ./tools/verification/Invoke-EncounterReleaseChecks.ps1 -BuildDirectory BossMod/bin/Release -DalamudArchive <same archive used for SDK> -EvidenceDirectory <different new empty dir> -DataProfile actual-game-data -Sqpack <explicit valid sqpack directory>

No-game-data always uses a deliberately absent sentinel directory and verifies the real test log declares fallback. Actual-game-data requires the explicit ffxiv/000000.win32.index to exist and rejects a no-data log; the real test uses Lumina loader and reports the test copy SHA. This indicates the test profile used, not proof every assertion reads game sheets. CI registry test and tag Publish intentionally run no-game-data, clearly labeled; actual-data and copied real plan migration remain separate local paired release gates, not satisfied from CI alone. User-specific data stays local. Record source commit/tree, toolchain and locks, archive SHA/pin status, built file SHA, exact test-copy/log/group result, selected profile and package SHA. Last publication check compares current tag/source/profile and staged ZIP/gate receipts. This prevents accidental byte or profile drift, not malicious CI signing or loaded-runtime attestation. If upstream migration fixes alter base, rebase then rerun all gates; do not change historical fixtures to green.

The DMU W8 marker source fixture is an additional mandatory named gate,
not a replacement for EncounterDecisionCheck or Windows schema checks.
It binds actual assignment methods and BitMask code, checks 384 unique
synthetic scenarios / 28,800 assertions / 4,608 invalid crossed-kind
permutations, and preserves the frozen W1–7 source prefix. It records
source/binding hashes and exact result receipts. Native CI and captured
real W8/Splatoon agreement are separate, outstanding evidence.
ForsakenOrderSourceCheck is an additional required named D05 gate:
source/fixture and generated binding identity, actual fixture copy hash,
72 exact historical subset snapshots and 27 synthetic/inventory controls.
Its independent case inventory requires 99 unique positives. Separate
expected-red unresolved diagnostics are not invoked by the release gate,
and any diagnostic output mixed into release evidence is rejected.
This is partial source-linked event reconstruction, not native replay.

The existing ForsakenOrderSourceCheck additionally requires a separate
80-case held-out W5–8 observed-boundary supplement from one later pull.
Its original 99-case/72-frame inventory remains exact; actual late
fixture copy digest, compiled source identity and all 80 distinct named
results are separately verified in the same named gate. No additional
native runtime, live invalid-marker, or full sequential replay claim.

EncounterProfileSourceCheck is a required additional named gate for E04's
narrow DMU test-profile and party role isolation. It checks exact 15 named
source-fixture receipts, compiled/actual source identities and generated
binding digest. Python is set up on both hosted workflows. It does not
stand in for native EncounterDecisionCheck, actual game-data provenance
or full runtime profile tests.

The PlanOccurrenceObservationCheck source/wire fixture is an independent
additional required gate (71 exact named controls including frozen wire
comparison). It keeps the old 58-case inventory and adds 13 role-boundary
controls. This test-only union requires both profile and occurrence source
gates in addition to the six deployed release gates; they are not native
runtime or RSR authority evidence.
