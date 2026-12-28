# EncounterDecisionCheck

Runs the compiled production BMR module factories, state-machine callbacks, world-state event subscriptions and component AI hints. It does not copy production decisions into fakes or start the Dalamud plugin.

Build BMR separately into an isolated output directory, then run from the repository root:

```powershell
dotnet run --project tests/EncounterDecisionCheck -c Release -p:BmrDll=C:/absolute/isolated/BossModReborn.dll
```

The check prints the loaded DLL's SHA256. `BMR_DEPENDENCIES` overrides the default local Dalamud directory; `BMR_SQPACK` overrides the local read-only game data directory. The latter defaults to the path verified in this workstation's launcher configuration. Game data is optional: when that directory does not exist the checks run without it. No user BMR configuration is read or written.

GitHub runs these checks on every push and pull request to `main` (`.github/workflows/test.yml`).

`dmu-p2-fixtures-v1.json` is a copy of the file in the dmu-plans repository; copy it again when that one changes, or set `BMR_P2_FIXTURE` to check against another path. The M12SP1 saved-plan mitigation check needs a personal saved plan (`BMR_PLAN_ROOT`) and its mapping file (`BMR_M12_MAP`), so it prints `SKIP` where either is missing.

`Fixture.EnterState` seeks through private native transition methods only as test setup. Subsequent transitions run production callbacks from emitted real world-state operations. `Advance` updates the state machine; `Tick` also executes the module/component frame update. Casts finish only through an explicit `FinishCast` operation; advancing time does not fabricate cast events or elapsed-time updates. Reflection is used to activate internal production component types through the generated factory.

These are deterministic synthetic event traces. They do not verify live navigation, collision/pathfinding in the game, player input, or the correctness of the strategy sources themselves.

M12S phase two now has separate native decision groups for clone casts/replays, Doom, sparse parties, clockspot assignment, meteor ordering, existing positioning goals and their cleanup. DMU P5 coverage includes both Orchestra/Holy/Flare sequences, all three tower waves, reused tower actors with interleaved glow/explosion events, and all observed exaflare lines. The Portent and meteor fixtures seed native recorded-soak/tower-construction entry points; they do not replay an entire pull.

`TIMELINE_STRUCTURE` lines fingerprint state IDs, durations, links and forecast flags for comparison across DLLs. They do not imply identical callbacks or live behavior. M9/M10's pre-existing authored ID collisions are explicitly checked against their historical lists so this pass does not silently change saved plan IDs.

Route-completion checks exercise observed tether interception and final ownership, the JP BloodMana beta tank-north/three-player-south split, and M9 Ultrasonic role lanes derived from actual cage geometry. Cases include crossed or overlapping tethers, partial packets, mirrored formations, both waves, status loss, death, destruction, disconnects and reused party slots. Missing observations suppress authored assignments; native hazard avoidance remains available.

Timing checks derive nominal intervals from the pinned cactbot encounter trace and assert deadlines after real cast/portal events, including native NPC cast-finish adjustment. They test delayed starts and duplicate events; they do not measure live network jitter. DMU's one-second reused-animation tolerance is defensive matching logic, not a verified mechanic interval.

The M11S and M12S checks cover state-machine wiring, hazard shapes and deadlines, assignment logic and the opt-in WTFDIG position hints, using made-up positions. Their expected values record what the modules do today; they are not verified against the fights. The position hints they test are the existing presets, which are not the JP strategies, so update these checks when JP presets are added. A new check should be shown to fail on a deliberate mistake in the module.
