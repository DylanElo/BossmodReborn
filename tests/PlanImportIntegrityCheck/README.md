# Clipboard plan integrity source fixture

This suite exercises the actual source-linked PlanShare, JsonPlanConverter, PlanMigration,
ClassRole and GeneratedEnumMetadata. Strategy value/configuration and role/waymark
declarations are exact extracted source slices; `extract.py --check` verifies freshness.
Synthetic Encounter/Module registries and version schema isolate this boundary from
Dalamud/game data. Existing native EncounterDecisionCheck covers production version
conversion and includes additional malformed clipboard inputs for the real encounter registry.

```sh
python tests/PlanImportIntegrityCheck/extract.py --check
dotnet run --project tests/PlanImportIntegrityCheck -c Release
```

Expected: 1/1 extraction and 96/96 acceptance/rejection controls. Plain and deflated
inputs independently cover typed numeric/enum validation and legacy-valid normalized
plan output. COMPAT lines are SHA256 of the existing serializer's normalized accepted
plan (not the source input). Compare them to the pinned base with the same fixture.
Unknown opaque fields retain the existing converter behavior, which may omit them;
this is not lossless round-trip certification. The raw/expanded limit is UTF-16
characters, not a general RAM bound. No actual plan files are opened or modified.

Not tested: real module/encounter level and action availability, state/branch
membership, migration losing obsolete state IDs, actual copied plans, native/UI/IPC
execution or release. A green fixture is not approval to merge or deploy.
