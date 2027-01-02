# Malformed authored condition boundary (D08)

Base BossMod Reborn main 7d3c91d2. This source-slice regression links the
complete real GeneratedEnumMetadata parser and extracts the real
JsonPlanConverter.ReadEntryFields and PlanExecution.FilterEntry methods,
the Plan.Entry record and actual role/condition enums. The generated
enum registration reproduces the source generator's enum-underlying-int
cast; unrelated StrategyValue and party actors are deliberately stubs.

```
python tests/PlanConditionCheck/extract.py
dotnet run --project tests/PlanConditionCheck/PlanConditionCheck.csproj -c Release
```

The stock parser accepts undefined numeric enum strings, and overflowing
numeric strings can truncate to valid enum members (including None).
The stock plan selector makes any unknown condition unconditional. Also,
an invalid AssignedRole condition can match the same malformed stored
assignment directly, regardless of the valid-role mapping APIs.

The candidate marks unsupported authored conditions and out-of-domain role
parameters incomplete; aliases that truncated to valid members instead
retain an invalid runtime sentinel. Existing disk JSON still parses as an
incomplete plan for these numeric cases; it isn't silently treated as an
unconditional entry. The runtime explicitly accepts None, matches valid
AssignedRole conditions (including explicitly selectable Unassigned), and
rejects undefined conditions/invalid role values. Unknown textual enum
names retain the prior parse error behavior.

This patch is independent of clipboard import validation. Once that
separate candidate rejects IncompleteMigrationInput, malformed authored
conditions will also be rejected before import. It does not rewrite files,
change valid plan timelines, validate all strategy/target fields, or prove
anything about a live combat incident.

The native EncounterDecisionCheck counterpart passes through the actual
disk JSON converter and checks incomplete status, forced target, active entry,
legacy action export and occurrence selection status. Native Windows build
and both data profiles remain necessary.

The invalid-condition sentinel also reaches the existing plan editor's
condition filter list. Undefined conditions previously yielded a null
filter label passed to ImGui.Button. A narrow guard now emits only
non-null FilterKey values. The exact FilterKey/GetSupportedFilters slice
test preserves normal MT/Unassigned labels and omits invalid ones. This is
not an ImGui rendering test of all malformed plan-editor inputs.
