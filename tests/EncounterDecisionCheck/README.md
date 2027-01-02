# EncounterDecisionCheck

Runs the compiled production BMR module factories, state-machine callbacks, world-state event subscriptions and component AI hints. It does not copy production decisions into fakes or start the Dalamud plugin.

Build BMR separately into an isolated output directory, then run from the repository root:

```powershell
dotnet run --project tests/EncounterDecisionCheck -c Release -p:BmrDll=C:/absolute/isolated/BossModReborn.dll
```

The check prints the loaded DLL's SHA256. `BMR_DEPENDENCIES` overrides the default local Dalamud directory; `BMR_SQPACK` overrides the local read-only game data directory. The latter defaults to the path verified in this workstation's launcher configuration. Game data is optional: when that directory does not exist the checks run without it. No user BMR configuration is read or written.

GitHub runs these checks on every push and pull request to `main` (`.github/workflows/test.yml`).

`dmu-p2-fixtures-v1.json` is a copy of the file in the dmu-plans repository; copy it again when that one changes, or set `BMR_P2_FIXTURE` to check against another path. M12SP1 mitigation-export checks run two fixed synthetic schedules in CI, including the historical 85.2s Dismantle opening and a +1.7s edited opening. Both verify every action ID, option, start and window end. To optionally check a personal saved plan, set `BMR_PLAN_ROOT` and `BMR_SQPACK`. That read-only check verifies the current authored anchors and exports, rather than treating personal edits as a timeline regression; v1 input is converted on a temporary copy. Neither check proves the action lands before a live damage snapshot or protects all intended hits.

`Fixture.EnterState` seeks through private native transition methods only as test setup. Subsequent transitions run production callbacks from emitted real world-state operations. `Advance` updates the state machine; `Tick` also executes the module/component frame update. Casts finish only through an explicit `FinishCast` operation; advancing time does not fabricate cast events or elapsed-time updates. Reflection is used to activate internal production component types through the generated factory.

These are deterministic synthetic event traces. They do not verify live navigation, collision/pathfinding in the game, player input, or the correctness of the strategy sources themselves.

M12S phase two now has separate native decision groups for clone casts/replays, Doom, sparse parties, clockspot assignment, meteor ordering, existing positioning goals and their cleanup. DMU P5 coverage includes both Orchestra/Holy/Flare sequences, all three tower waves, reused tower actors with interleaved glow/explosion events, and all observed exaflare lines. The Portent and meteor fixtures seed native recorded-soak/tower-construction entry points; they do not replay an entire pull.

`TIMELINE_STRUCTURE` lines fingerprint state IDs, durations, links and forecast flags for comparison across DLLs. They do not imply identical callbacks or live behavior. M9/M10's pre-existing authored ID collisions are explicitly checked against their historical lists so this pass does not silently change saved plan IDs.

Route-completion checks exercise observed tether interception and final ownership, the JP BloodMana beta tank-north/three-player-south split, and M9 Ultrasonic role lanes derived from actual cage geometry. Cases include crossed or overlapping tethers, partial packets, mirrored formations, both waves, status loss, death, destruction, disconnects and reused party slots. Missing observations suppress authored assignments; native hazard avoidance remains available.

Timing checks derive nominal intervals from the pinned cactbot encounter trace and assert deadlines after real cast/portal events, including native NPC cast-finish adjustment. They test delayed starts and duplicate events; they do not measure live network jitter. DMU's one-second reused-animation tolerance is defensive matching logic, not a verified mechanic interval.

The M11S and M12S checks cover state-machine wiring, hazard shapes and deadlines, assignment logic and the opt-in WTFDIG position hints, using made-up positions. Their expected values record what the modules do today; they are not verified against the fights. The position hints they test are the existing presets, which are not the JP strategies, so update these checks when JP presets are added. A new check should be shown to fail on a deliberate mistake in the module.

## Historical Forsaken regression (recorded event subset)

The CI gate also runs `historical-forsaken-v1.json` against the compiled production DLL.
It is a frozen, anonymized corpus derived from seven actual DMU P2 progression pulls (208 selected events,
72 event frames, 38 with two visible towers). The reference implementation is source commit
`759c8e72031225e8db7dc951dc9037c06bc0cbc9` (December 31, 2026): this is an offline reference,
not a claim that every route is correct in the live game.

The corpus retains only:
- relative frame ticks, role-slot icons (MT/OT/H1/H2/M1/M2/R1/R2), tower environmental indices;
- NPC tower resolver coordinates and spell occurrence, not player positions or action targets;
- reference wave, pair lock, tower geometry and all-role shape/group/recommended point snapshots.

A native replay of the full private log generated the reference snapshots. The test reconstructs the event subset
in a clean world with anonymous role slots and calls the production ForsakenShapes and PathOfLight components.
All snapshots must agree, including missing positions, partial icon updates, and transitions between odd/even rounds.
The fixture is not a full replay: no clone cast/A.I. timing, PvE action execution, rendered UI, player movement,
server hit snapshots, or round 5–8 resolution is verified here. Those events were not observed in these seven pulls.
The existing synthetic eight-round/role/rotation fixtures continue to run.

Capture a *candidate* fixture from a local recorded replay on the baseline commit, using a copied BMR config
with known party roles and Yarn/Piren priority (not south-adjust), and a local game data directory:

~~~powershell
dotnet run --project tests/EncounterDecisionCheck -c Release -p:BmrDll=C:/isolated/BossModReborn.dll -- --capture-forsaken C:/private/replay.log C:/private/config-copy.json D:/game/sqpack C:/private/new-forsaken.json FULL_40_CHARACTER_BASELINE_SHA
~~~

The raw log and copied configuration remain local; do not commit or upload them. Capture refuses to overwrite
an existing output. Inspect the candidate's narrow event schema and compare against the baseline before promoting
new fixtures. Keep the original v1 corpus and add a separately named historical-forsaken-*.json file; all such files are included in CI. Never regenerate expected outputs simply to make a PR pass. An intentional encounter behaviour change
must explain exactly which snapshots changed in review and preserve unrelated historical cases.

Check a candidate file before adding it:

~~~powershell
dotnet run --project tests/EncounterDecisionCheck -c Release -p:BmrDll=C:/isolated/BossModReborn.dll -- --check-historical-forsaken C:/private/new-forsaken.json
~~~

Run the standard EncounterDecisionCheck command above; CI needs no game installation, private log, or config
to execute this historical check. The existing test workflow executes this project on every PR.

## Additional synthetic DMU lifecycle and role coverage

The existing historical corpus remains seven early progression pulls; no later clear is implied. The existing Piren geometry matrix already checks all eight sets for 32 initial marker permutations and eight rotations. `DMULateSyntheticChecks.cs` adds a complementary production state-machine trace starting at the P2 Forsaken cast in the compiled DLL. It exercises both Yan Pilen variants, both Past/Future baits, all eight roles, all eight tower sets, manual set-eight marks, and the final clone bait. Native callbacks must retain the active state until the required towers and kicks resolve; waits use the expected bait side and are released at lock. The final bait cannot choose a destination without waymark A. It verifies reset and component cleanup, not server-side hit snapshots or movement.

The same check runs 48 independent Celestriad cases (six element block orders × eight cyclic role shifts), each with three waves and eight role assignments. Earlier tests fix one debuff allocation, so this matrix ensures every role rotates through all three elements and the neutral pair. The reference tower pattern and clockwise element rule are the existing Yan-derived synthetic fixture; tower creation and glow events are supplied in reverse order. Every role must have one eligible tower, and the resulting actual module hint must permit that position. It does not enumerate every possible physical tower geometry, test server latency, or prove the strategy source itself.

P4 AntiLight now also runs 32 mixed-party cases (four cardinal orientations, both physical beam sides, truth/lie, swap/no-swap), with a temporarily missing wound on R2. Previous tests covered the truth/wound matrix on a single slot and a homogeneous party on all slots; the new matrix checks role-specific beam separation and cleanup. P3 Black Hole, elemental/Blizzard, and Stomp tests remain the existing synthetic coverage. No new P3/P4 live data is available. Round 5-8 clone lock, P4 mixed roles, and P5 elemental choices are synthetic coverage, and should not be reported as observed in live runs. The separately fixed M12S export tests distinguish the fixed regression schedule from the editable personal plan.


### Piren shared-fixture inventory (independent of positioning)

The native check validates the entire input domain before comparing BMR soakers: all 32 distinct initial vectors (4 support stacks × 4 DPS stacks × 2 complementary marker layouts), unique IDs, exact role-vector metadata, ordered waves 1–9, unique SW/SE soakers, and the four distinct handoff signs. Eight waves are evaluated; wave 9 remains unresolved metadata, not an evaluated position. The same loaded fixture runs negative controls which must fail for the named invariant. No source fixture is rewritten. Each native run logs the SHA256 of the bytes actually read and whether the file was the default output copy or an explicit override.

To run just these checks without BMR, Dalamud or game data:

```sh
dotnet run --project tests/EncounterFixtureInventoryCheck -c Release
```

This source-linked test verifies coverage and fixture structure, not the correctness of the guide's expected positions, runtime action hints, or game-data profile. The native suite is still required; the SHA line is evidence of input bytes, not a release-time source/copy equality guarantee.
