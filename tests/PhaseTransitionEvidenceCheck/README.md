# Offline phase-transition source fixture
Run `python tests/PhaseTransitionEvidenceCheck/generate.py` at repository root, then `dotnet run --project tests/PhaseTransitionEvidenceCheck -c Release` using .NET SDK 10.0.404.
Links the entire actual StateMachine and TimelineObservationV1 source; generates exact production BossModule.Update and GetActor methods, FRU/DMU actor-cache updates/accessors and FRU phase predicate expressions, and exact selected StateMachineBuilder callbacks. The source generator emits SHA256 hashes for eight source files plus generated binding. Minimal one-state phase chains and synthetic actor/component boundaries, not a native encounter graph/replay/game proof.
The mandatory source-fixture gate requires exactly 15 positive assertions and verified generation receipts. The same controls expose 9/15 baseline and 15/15 narrow FRU terminal-null candidate; this is not native DLL evidence.
To investigate still-unresolved DMU actor identity and D02 fallback confidence, run the explicitly separate diagnostic:
```
dotnet run --project tests/PhaseTransitionEvidenceCheck -c Release -- --unresolved-diagnostics
```
It deliberately returns exit 1 if all six EXPECTED-RED diagnostics remain reproducible (exit 2 if controls or diagnostic inventory change). This command is never invoked by the release entry point. The expected-red cases are not passing release gates or verified fixes.
