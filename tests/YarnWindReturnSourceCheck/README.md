# DMU P3 Mana return reference

This source-linked check compiles the actual `YarnWindReturnGuide.cs`, DMU enums, WPos/WDir and Angle against an explicitly modeled encounter boundary. It does not load Dalamud, native actor dispatch, a game replay, or the user's game. Run with .NET SDK 10.0.404:

```
dotnet run --project tests/YarnWindReturnSourceCheck -c Release
```

The exact 464 named assertions cover 5 source radii (8.52, 9.99, 10.00, 10.01, 12.00) x four intercardinals x all eight roles, cast order, no pre-lock return text/circle, urgent text after lock before Vacuum observation, same neutral source-observation circle for all roles, head/tail guidance, effect lifecycle, duplicate late starts, already-completed cast hydration, missing/invalid role and supports, moving/interrupted/expired source, legacy profile, nonfinite coordinates and conservative geometric clearance. The real native component test is part of `EncounterDecisionCheck/DMUWindChecks.cs` and separately exercises actual cast/status hydration in production assembly.

Held-out observations from the 00:02:55.513 damage event: Exdeath cast origin (93.34,94.68), party supports (97.95,97.43), (96.60,97.09), (97.09,97.64), (97.83,97.76), R1 edge (113.09,113.77), Chaos cast origin (92.70,93.03). These are fixed runtime coordinates, **not** reconstructed UI or exact ground snapshot. The observed support centroid (97.3675,97.48) is shown as a neutral reference only. Existing `HeadTailWind` positional AI gate is untouched; no new AI zone, steering, movement hint, status mutation or routing instruction is added.

The circle requires a valid actual Vacuum source and live clustered support observations, center-facing relationship and modeled correct-facing 10y landing clearance; prior to Umbra impact it also requires a unique expected R1 bait near the opposite arena edge and separation from that likely bait (not a damage falloff guarantee). It is intentionally **not** a green safe spot or a substitute for respecting raid buffs, correct facing, party coordination or the observed casts. If observations are unavailable or disagree, the guide displays return/stack/facing text only. The native duty replay and live visibility remain unverified.

Baseline 13aee01c: `UmbraSmash.DrawSafeSpots` stops at cast start, and `HeadTailWind.AddAIHints` adds a positional constraint only for center-radius >10. The actual Exdeath radius ~8.52 does not satisfy the latter. The prior module offers a text hint but no visual return spot. This candidate does not change older AI behavior, timing hints, or other DMU phases.
