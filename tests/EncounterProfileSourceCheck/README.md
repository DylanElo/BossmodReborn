# E04 encounter profile isolation

Run `python3 tests/EncounterProfileSourceCheck/generate.py` and then
`dotnet run --project tests/EncounterProfileSourceCheck -c Release`.
The generator binds real EncounterDecisionCheck RunGroup, Check,
CheckYarnTeleStrategy and DMUParty, the actual DMU config defaults,
enums/effective accessors and PartyRoles mapping declaration. The fixture
links the actual test-only EncounterProfileScope. It substitutes only
a synthetic config store and fixture AddPlayer boundary. No native
mechanics, real profile files, geometry, actions or game data tested.
It exercises successful and failing groups, nested scopes, preexisting
role map, independent profile precedence, preserved object identity and
a real test assertion following a poisoned alternate profile.
Expected red on installed source (new test harness against baseline):
5/15; green candidate: 15/15. The exact actual test group throws on
an inherited NAUR override because None was not selected effectively.

This is intentionally narrow: snapshot the DMU profile fields exercised
by tests (NAUR enable, Yarn/Piren flags, NAUR arrows/Forsaken options,
individual tele/Forsaken/Trine) and PartyRolesConfig.Assignments
dictionary identity and entries. It is not a generic settings snapshot,
nor a replacement of Service.Config with a new root. Other Savage
config field scopes, static component state and private plan fixtures
are outside this guarantee. Deliberate nested setup is retained.
Existing manual scope and existing tests are not removed.
Native full CI must confirm that all prior decision tests still pass
without accidental cross-group assumptions.
