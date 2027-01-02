# Versioned JSON persistence checks

This executable links the exact production `VersionedJSONSchema.cs` and
`Serialization.cs`, with only the unrelated generated game-type registry
stubbed. It uses fresh temporary directories, never user data or a game client.

Run with .NET SDK 10.0.404:

```
dotnet run --project tests/VersionedJsonSchemaCheck/VersionedJsonSchemaCheck.csproj -c Release
```

Tests cover ordinary saves (new/existing file), injected partial-write and
malformed-output failures, current object/array/scalar/null round trips,
uppercase legacy envelope with comments/trailing commas, exact-byte legacy
backups, preservation of an existing version backup, caller FileInfo identity,
retry/idempotence, subsequent converter versions, conversion/backup/destination
errors, and the existing non-publishing ConvertPayload API. On Windows, two
additional tests exercise mandatory share-mode locks and replacement failure,
including legacy backup retention before retry. They explicitly skip elsewhere.

The stock utility writes into the final path with FileMode.Create and moves the
legacy primary away before writing. An injected exception after a 128 KiB
partial write is not a speculative "crash may happen" result: the original
primary really is changed and cannot be re-opened, despite the exception;
reloading a migrated caller FileInfo also points at the old backup.

The fix is a single-file publication boundary, not a general database
transaction. It stages a full JSON envelope in the same directory, flushes it,
validates it using the real parser, retains an original-byte version backup
without replacing any previous one, then uses File.Replace (existing primary)
or File.Move (new primary). It does not promise recovery from power failure or
arbitrary concurrent external writers; it does not roll back side effects
performed by a converter. A valid backup may survive a publication failure
and the next Load must retain it. Cleanup cannot be guaranteed if the filesystem
revokes directory permissions.

At the audited revision, PlanDatabase and ConfigRoot use ConvertPayload for
loading and PlanDatabase already wraps its Save in an outer atomic staging
operation. This standalone utility defect is not evidence of lost live plans.
Existing native integration/Windows artifact gates remain mandatory.

## Windows replacement failure boundary

A Windows ReplaceFile failure can occur after pathnames have changed (Win32
1176/1177). See Microsoft's [ReplaceFileW return values](https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-replacefilew#return-value).
Passing no backup is therefore insufficient to promise rollback. Existing-file
replacement now supplies a fresh per-write rollback filename, distinct from
the immutable version backup. Only a reported-success replacement permits
discarding that rollback copy. In the failed case, the code attempts a
non-overwriting restore when the primary is absent; when the outcome is
ambiguous or restoration fails, surviving copies are deliberately retained
and their locations are included in the error. Ordinary refusal and successful
restore clean the stage; cleanup I/O errors are logged.

The five deterministic injected failure cases exercise actual files and the
same production recovery helper: refusal, relocated original, blocked restore,
candidate published despite error, and a deliberately stronger failure than
the documented backup contract (no primary or rollback left). The last case
can only preserve the candidate, not recreate missing original bytes. These
are simulated filesystem outcomes, not native Windows error-code injection.
The two real Windows lock tests and full native gate still need to run.
