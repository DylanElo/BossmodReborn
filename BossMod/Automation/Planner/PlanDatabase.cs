using System.IO;
using System.Text.Json;

namespace BossMod.Autorotation;

// note: plans in the database are immutable (otherwise eg. manager won't see the changes in active plan)
public sealed class PlanDatabase
{
    public record class PlanList
    {
        public int SelectedIndex = -1;
        public List<Plan> Plans = [];
    }

    public readonly Dictionary<Type, Dictionary<Class, PlanList>> Plans = [];
    public Event<Type, Class> ListModifed = new();
    public Event<Plan?, Plan?> PlanModified = new(); // (old, new); old == null if plan is added, new == null if plan is removed

    private readonly FileInfo _manifestPath;
    private readonly DirectoryInfo _planStore;
    private readonly Action<string, string, string> _replaceEditedPlan;
    private readonly Action<string, string, string> _replaceMembershipManifest;
    private readonly Action<string, string> _moveMembershipPlan;
    private string MembershipJournalPath => _manifestPath.FullName + ".membership-journal";
    private bool _membershipWriteUncertain;
    public bool MembershipRecoveryRequired => _membershipWriteUncertain;
    private readonly HashSet<string> _uncertainPlanWrites = new(StringComparer.Ordinal);
    private bool _editRecoveryRequired;
    public bool RecoveryRequired => _editRecoveryRequired || MembershipRecoveryRequired;
    public const string RecoveryWarning = "Cooldown plan recovery required. Stored plan changes are blocked. Preserve the plan files and recovery artifacts; explicit reconciliation is required. Do not rely on cached selections.";
    private const string EditJournalSuffix = ".edit-journal";

    public enum PlanEditResult { Committed, Rejected, Uncertain }

    public PlanDatabase(string rootPath) : this(rootPath, File.Replace) { }

    // The operation seam is for exercising the documented partial replacement states.
    internal PlanDatabase(string rootPath, Action<string, string, string> replaceEditedPlan)
        : this(rootPath, replaceEditedPlan, File.Replace) { }

    internal PlanDatabase(string rootPath, Action<string, string, string> replaceEditedPlan, Action<string, string, string> replaceMembershipManifest)
        : this(rootPath, replaceEditedPlan, replaceMembershipManifest, File.Move) { }

    internal PlanDatabase(string rootPath, Action<string, string, string> replaceEditedPlan, Action<string, string, string> replaceMembershipManifest, Action<string, string> moveMembershipPlan)
    {
        _replaceEditedPlan = replaceEditedPlan;
        _replaceMembershipManifest = replaceMembershipManifest;
        _moveMembershipPlan = moveMembershipPlan;
        _manifestPath = new(rootPath + ".manifest.json");
        _planStore = new(rootPath);
        // Both witnesses are authoritative before any plan-store creation,
        // manifest parsing, orphan recovery or migration takes place.
        if (!Absent(MembershipJournalPath))
        {
            _membershipWriteUncertain = true;
            TryLogEdit($"[Plan membership] Unresolved journal '{MembershipJournalPath}'; explicit recovery required");
        }
        var storeAbsent = Absent(_planStore.FullName);
        if (!storeAbsent)
        {
            try
            {
                foreach (var journal in _planStore.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                {
                    if (!journal.Name.EndsWith(".json" + EditJournalSuffix, StringComparison.OrdinalIgnoreCase))
                        continue;
                    _editRecoveryRequired = true;
                    TryLogEdit($"[Plan recovery] Unresolved edit journal '{journal.FullName}'; plan store disabled until explicit reconciliation");
                }
            }
            catch (Exception ex)
            {
                _editRecoveryRequired = true;
                TryLogEdit($"[Plan recovery] Cannot inventory edit journals: {ex.Message}");
            }
        }
        if (RecoveryRequired)
            return;
        if (storeAbsent)
        {
            try { _planStore.Create(); }
            catch (Exception ex)
            {
                _editRecoveryRequired = true;
                TryLogEdit($"[Plan recovery] Cannot initialize plan store: {ex.Message}");
                return;
            }
        }

        // first load all actually available plans
        Dictionary<string, Plan> foundPlans = [];
        var migrationReadSafe = true;
        var serOptions = Serialization.BuildSerializationOptions();
        foreach (var f in _planStore.EnumerateFiles("*.json"))
        {
            try
            {
                // Loading a legacy plan must not overwrite it before the complete
                // store and manifest have been validated.
                using var json = Serialization.ReadJson(f.FullName);
                var payload = PlanConverter.Schema.ConvertPayload(json.RootElement, f, out _);
                var plan = payload.Deserialize<Plan>(serOptions);
                if (plan != null)
                {
                    plan.Guid = f.Name[..^5];
                    foundPlans[plan.Guid] = plan;
                    migrationReadSafe &= !plan.IncompleteMigrationInput;
                }
                else
                {
                    migrationReadSafe = false;
                }
            }
            catch (Exception ex)
            {
                migrationReadSafe = false;
                Service.Log($"Failed to parse plan '{f.FullName}': {ex}");
            }
        }

        List<(Type module, Class cls)> combined = [];
        List<(PlanList List, Plan Candidate)> pendingMigrations = [];
        Dictionary<(Type module, Class cls), string> manifestOrigins = [];
        // now load the manifest, and add referenced plans to the database
        if (_manifestPath.Exists)
        {
            try
            {
                using var json = Serialization.ReadJson(_manifestPath.FullName);
                var version = json.RootElement.GetProperty("version").GetInt32();
                if (version != 0)
                    throw new InvalidDataException($"Unsupported plan manifest version {version}");
                var payload = json.RootElement.GetProperty("payload");
                foreach (var enc in payload.EnumerateObject())
                {
                    var encInfo = BossModuleRegistry.FindByTypeName(enc.Name);
                    if (encInfo == null)
                    {
                        migrationReadSafe = false;
                        Service.Log($"Error while deserializing plan database: failed to find encounter {enc.Name}");
                        continue;
                    }

                    var encData = Plans.GetOrAdd(encInfo.ModuleType);
                    foreach (var cls in enc.Value.EnumerateObject())
                    {
                        var job = GeneratedEnumMetadata.Parse<Class>(cls.Name);
                        var planList = new PlanList();
                        planList.SelectedIndex = cls.Value.GetProperty(nameof(PlanList.SelectedIndex)).GetInt32();
                        var refs = cls.Value.GetProperty(nameof(PlanList.Plans));
                        if (planList.SelectedIndex < -1 || planList.SelectedIndex >= refs.GetArrayLength())
                        {
                            migrationReadSafe = false;
                            planList.SelectedIndex = -1;
                        }
                        foreach (var planRef in refs.EnumerateArray())
                        {
                            var planGuid = planRef.GetString() ?? "";
                            if (!foundPlans.Remove(planGuid, out var plan))
                            {
                                migrationReadSafe = false;
                                Service.Log($"Error while deserializing plan database: failed to find plan '{planGuid}' for {job} {enc.Name}");
                                if (planList.SelectedIndex == planList.Plans.Count)
                                {
                                    planList.SelectedIndex = -1;
                                }
                                else if (planList.SelectedIndex > planList.Plans.Count)
                                {
                                    --planList.SelectedIndex;
                                }
                            }
                            else if (plan.Encounter != encInfo.ModuleType || plan.Class != job)
                            {
                                migrationReadSafe = false;
                                Service.Log($"Error while deserializing plan database: plan '{planGuid}' expected for {job} {enc.Name}, but is actually for {plan.Class} {plan.Encounter.FullName}");
                                foundPlans[planGuid] = plan; // add back, so that it's added to proper bucket later
                                if (planList.SelectedIndex == planList.Plans.Count)
                                {
                                    planList.SelectedIndex = -1;
                                }
                                else if (planList.SelectedIndex > planList.Plans.Count)
                                {
                                    --planList.SelectedIndex;
                                }
                            }
                            else
                            {
                                planList.Plans.Add(plan);
                            }
                        }

                        var key = (encInfo.ModuleType, job);
                        if (encData.TryGetValue(job, out var existing))
                        {
                            CombinePlanLists(existing, planList, manifestOrigins[key], enc.Name, pendingMigrations);
                            combined.Add(key);
                            manifestOrigins[key] = encInfo.ModuleType.FullName!;
                        }
                        else
                        {
                            encData[job] = planList;
                            manifestOrigins[key] = enc.Name;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                migrationReadSafe = false;
                Service.Log($"Failed to parse plan database '{_manifestPath}': {ex}");
            }
        }

        // finally, add unreferenced plans to the database
        foreach (var plan in foundPlans.Values)
        {
            Service.Log($"Found plan unreferenced by database: '{plan.Guid}' for {plan.Class} {plan.Encounter.FullName}");
            GetPlans(plan.Encounter, plan.Class).Plans.Add(plan);
        }

        if (combined.Count > 0)
        {
            // Commit once, only after all manifest buckets and the referenced files
            // have loaded. Never publish a partially migrated manifest.
            if (migrationReadSafe && TryCommitMigrations(pendingMigrations))
            {
                foreach (var (module, cls) in combined)
                    ListModifed.Fire(module, cls);
            }
            else
            {
                foreach (var (list, candidate) in pendingMigrations)
                {
                    list.Plans.Remove(candidate);
                    list.SelectedIndex = -1;
                }
                Service.Log("[Plan migration] Startup migration not committed; original plans retained");
            }
        }
    }

    private bool TryCommitMigrations(List<(PlanList List, Plan Candidate)> pending)
    {
        List<string> published = [];
        try
        {
            foreach (var (_, candidate) in pending)
            {
                var path = Path.Combine(_planStore.FullName, candidate.Guid + ".json");
                WritePlanAtomically(path, candidate, replace: false);
                published.Add(path);
            }
            WriteManifestAtomically();
            return true;
        }
        catch (Exception ex)
        {
            Service.Log($"[Plan migration] Failed to commit: {ex}");
            // Only delete newly created files; the original referenced files were
            // never touched. Failed publication must not create a selected phantom.
            foreach (var path in published)
            {
                try { File.Delete(path); }
                catch (Exception rollback) { Service.Log($"[Plan migration] Failed to remove newly created file '{path}': {rollback}"); }
            }
            return false;
        }
    }

    private void CombinePlanLists(PlanList list, PlanList added, string firstOrigin, string secondOrigin, List<(PlanList List, Plan Candidate)> pending)
    {
        var previous = pending.FindIndex(p => ReferenceEquals(p.List, list));
        if (previous >= 0)
        {
            list.Plans.Remove(pending[previous].Candidate);
            pending.RemoveAt(previous);
            list.Plans.AddRange(added.Plans);
            list.SelectedIndex = -1;
            Service.Log("[Plan migration] More than two legacy origins; retained originals without a selection");
            return;
        }
        var first = list.Plans.BoundSafeAt(list.SelectedIndex);
        var second = added.Plans.BoundSafeAt(added.SelectedIndex);
        list.Plans.AddRange(added.Plans);
        if (first != null && second != null)
        {
            // A renamed encounter alias is not a second half of DSR. Never concatenate two
            // same-phase plans or silently turn conflicting explicit owners into Automatic.
            var firstIsKnights = firstOrigin == PlanMigration.FormerDSRKnights;
            var knights = firstIsKnights ? first : second;
            var thordan = firstIsKnights ? second : first;
            if (!PlanMigration.AreComplementaryDSR(firstOrigin, secondOrigin) || !PlanMigration.CanCombine(knights, thordan))
            {
                list.SelectedIndex = -1;
                Service.Log($"[Plan migration] Two selected plans for {first.Encounter.FullName}/{first.Class}; incompatible origins, levels, modules, defaults, phase durations or owners, retained both without a selection");
                return;
            }

            var plan = PlanMigration.Combine(knights, thordan);
            list.Plans.Add(plan);
            list.SelectedIndex = list.Plans.Count - 1;
            pending.Add((list, plan));
        }
        else
        {
            var selected = first ?? second;
            list.SelectedIndex = selected != null ? list.Plans.IndexOf(selected) : -1;
        }
    }

    public PlanList GetPlans(Type module, Class cls) => Plans.GetOrAdd(module).GetOrAdd(cls); // note: adding is fine, we don't serialize empty lists anyway

    // Storage read/admission only. Preserve selected index as recovery evidence,
    // but never return a selected plan while either recovery witness is unresolved.
    public Plan? GetSelectedPlan(Type module, Class cls)
        => !RecoveryRequired && Plans.TryGetValue(module, out var byClass) && byClass.TryGetValue(cls, out var list)
            ? list.Plans.BoundSafeAt(list.SelectedIndex) : null;


    // Retain this legacy entrypoint for compatibility. Internal callers must use
    // TrySelectPlan/TryAddPlan/TryDeletePlan instead of mutating the plan list first.
    public void ModifyManifest(Type encounter, Class cls)
    {
        if (NoMembershipWrites)
            return;
        var ready = BeginMembership(Plans, "legacy-manifest", null, null, null, out var transaction);
        if (ready != PlanEditResult.Committed || transaction == null)
            return;
        var result = CompleteMembership(transaction, PublishMembershipManifest(transaction));
        if (result == PlanEditResult.Committed)
            NotifyList(encounter, cls);
    }

    private void WriteManifestAtomically()
        => WriteAtomically(_manifestPath.FullName, replace: true, temp => WriteManifestPayload(temp, Plans));

    private static void WriteManifestPayload(string temp, Dictionary<Type, Dictionary<Class, PlanList>> plans)
    {
        using var fstream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var jwriter = Serialization.WriteJson(fstream);
        jwriter.WriteStartObject();
        jwriter.WriteNumber("version", 0);
        jwriter.WriteStartObject("payload");
        foreach (var (enc, encData) in plans)
        {
            var anyPlans = false;
            foreach (var kv in encData)
            {
                if (kv.Value.Plans.Count != 0)
                {
                    anyPlans = true;
                    break;
                }
            }
            if (!anyPlans)
            {
                continue; // no plans for this encounter
            }

            jwriter.WriteStartObject(enc.FullName!);
            foreach (var (job, planList) in encData)
            {
                if (planList.Plans.Count == 0)
                {
                    continue; // no plans for this class
                }

                jwriter.WriteStartObject(job.ToString());
                jwriter.WriteNumber(nameof(PlanList.SelectedIndex), planList.SelectedIndex);
                jwriter.WriteStartArray(nameof(PlanList.Plans));
                foreach (var p in planList.Plans)
                {
                    jwriter.WriteStringValue(p.Guid);
                }

                jwriter.WriteEndArray();
                jwriter.WriteEndObject();
            }
            jwriter.WriteEndObject();
        }
        jwriter.WriteEndObject();
        jwriter.WriteEndObject();
        jwriter.Flush();
        fstream.Flush(true);
    }


    private static void WritePlanAtomically(string path, Plan plan, bool replace)
    {
        WriteAtomically(path, replace, temp =>
        {
            PlanConverter.Schema.Save(new(temp), jwriter => JsonSerializer.Serialize(jwriter, plan, Serialization.BuildSerializationOptions()));
            using var stream = new FileStream(temp, FileMode.Open, FileAccess.Write, FileShare.None);
            stream.Flush(true);
        });
    }

    // A same-directory temporary file is fully written before it replaces the
    // destination. No failed serialization or denied write truncates the old file.
    private static void WriteAtomically(string path, bool replace, Action<string> write)
    {
        var temp = path + ".tmp-" + Guid.NewGuid();
        try
        {
            write(temp);
            if (replace && File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    // This is a single-file edit, not a multi-file plan/manifest transaction.
    // Keep the old object (and do not fire events) unless publication reports
    // success and the bytes at the live path match the staged edit.
    public PlanEditResult UpdatePlan(Plan existing, Plan modified)
    {
        if (RecoveryRequired)
            return PlanEditResult.Uncertain;
        if (existing.IncompleteMigrationInput || modified.IncompleteMigrationInput ||
            existing.Guid != modified.Guid || existing.Encounter != modified.Encounter || existing.Class != modified.Class ||
            !Plans.TryGetValue(existing.Encounter, out var byClass) || !byClass.TryGetValue(existing.Class, out var list))
        {
            TryLogEdit("[Plan edit] Rejected a change to the plan identity or an unstored plan");
            return PlanEditResult.Rejected;
        }

        var index = list.Plans.FindIndex(p => ReferenceEquals(p, existing));
        if (index < 0)
        {
            TryLogEdit("[Plan edit] Rejected a stale plan object");
            return PlanEditResult.Rejected;
        }

        if (_uncertainPlanWrites.Contains(existing.Guid))
            return PlanEditResult.Uncertain;

        var path = Path.Combine(_planStore.FullName, existing.Guid + ".json");
        var staged = path + $".edit-stage-{Guid.NewGuid():N}";
        var rollback = path + $".edit-rollback-{Guid.NewGuid():N}";
        string originalHash;
        string stagedHash;
        var journal = path + EditJournalSuffix;
        string journalHash;
        try
        {
            originalHash = HashPlanFile(path);
            WritePlanAtomically(staged, modified, replace: false);
            stagedHash = HashPlanFile(staged);
        }
        catch (Exception ex)
        {
            DeleteEditArtifact(staged);
            TryLogEdit($"[Plan edit] Rejected before publication '{path}': {ex.Message}");
            return PlanEditResult.Rejected;
        }

        // Publish the recovery witness before any replacement is attempted.
        // CreateNew refuses a competing or existing unresolved transaction.
        // Even a partial marker on restart must fail closed.
        try
        {
            var journalBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1,
                guid = existing.Guid,
                primary = Path.GetFileName(path),
                staged = Path.GetFileName(staged),
                rollback = Path.GetFileName(rollback),
                priorSha256 = originalHash,
                candidateSha256 = stagedHash
            });
            using (var file = new FileStream(journal, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                file.Write(journalBytes);
                file.Flush(true);
            }
            journalHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(journalBytes));
            if (!PlanFileMatches(journal, journalHash) || !PlanFileMatches(path, originalHash))
                throw new IOException("Journal or primary changed while preparing publication");
        }
        catch (Exception ex)
        {
            _editRecoveryRequired = true;
            _uncertainPlanWrites.Add(existing.Guid);
            TryLogEdit($"[Plan recovery] Edit preparation uncertain: '{journal}', '{staged}'. {ex.Message}");
            return PlanEditResult.Uncertain;
        }

        try
        {
            _replaceEditedPlan(staged, path, rollback);
            if (!PlanFileMatches(path, stagedHash) || !PlanFileMatches(rollback, originalHash))
                throw new IOException("Primary or rollback bytes do not match the publication snapshot");
        }
        catch (Exception ex)
        {
            // Windows ReplaceFile may report failure after moving the prior
            // destination. Only restore the verified prior bytes, and never
            // overwrite anything which now occupies the primary pathname.
            var rollbackAbsent = Absent(rollback);
            if (Absent(path) && !rollbackAbsent && PlanFileMatches(rollback, originalHash))
            {
                try { File.Move(rollback, path); }
                catch (Exception restore) { TryLogEdit($"[Plan edit] Restore failed for '{path}': {restore.Message}"); }
            }

            if (PlanFileMatches(path, originalHash))
            {
                if (TryClearEditJournal(journal, journalHash))
                {
                    if (rollbackAbsent)
                        DeleteEditArtifact(staged); // ordinary refusal, no backup was observed
                    TryLogEdit($"[Plan edit] Publication rejected; prior bytes verified at '{path}'. Recovery paths if present: '{rollback}', '{staged}'. {ex.Message}");
                    return PlanEditResult.Rejected;
                }
            }

            _editRecoveryRequired = true;
            _uncertainPlanWrites.Add(existing.Guid);
            TryLogEdit($"[Plan edit] Publication uncertain at '{path}'; store writes blocked until explicit reconciliation. Retained recovery paths: '{journal}', '{rollback}', '{staged}'. {ex.Message}");
            return PlanEditResult.Uncertain;
        }

        // A verified primary and rollback are not enough if removing the
        // recovery witness fails. Retain both versions, withhold the receipt.
        if (!TryClearEditJournal(journal, journalHash))
        {
            _editRecoveryRequired = true;
            _uncertainPlanWrites.Add(existing.Guid);
            return PlanEditResult.Uncertain;
        }
        DeleteEditArtifact(rollback);
        list.Plans[index] = modified;
        // A subscriber or logger may fail after verified storage and memory
        // have committed. Never turn that into a failed/ambiguous edit receipt.
        try { PlanModified.Fire(existing, modified); }
        catch (Exception ex) { TryLogEdit($"[Plan edit] Committed, but change notification failed: {ex.Message}"); }
        TryLogEdit($"Plan saved successfully to '{path}'");
        return PlanEditResult.Committed;
    }

    private static bool TryClearEditJournal(string journal, string expectedHash)
    {
        try
        {
            if (!PlanFileMatches(journal, expectedHash))
                return false;
            File.Delete(journal);
            return Absent(journal);
        }
        catch (Exception ex)
        {
            TryLogEdit($"[Plan recovery] Could not clear journal '{journal}': {ex.Message}");
            return false;
        }
    }

    private static string HashPlanFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }

    private static bool PlanFileMatches(string path, string hash)
    {
        try { return HashPlanFile(path) == hash; }
        catch (Exception) { return false; }
    }

    private static void DeleteEditArtifact(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) { TryLogEdit($"[Plan edit] Could not remove staging artifact '{path}': {ex.Message}"); }
    }

    private static void TryLogEdit(string message)
    {
        try { Service.Log(message); }
        catch (Exception) { } // diagnostics cannot change the storage outcome
    }

    // Admission only; legacy deletion durability remains a separate concern.
    public bool CanModifyStoredPlan(Plan plan)
        => !RecoveryRequired && !_uncertainPlanWrites.Contains(plan.Guid)
            && Plans.TryGetValue(plan.Encounter, out var byClass)
            && byClass.TryGetValue(plan.Class, out var list)
            && list.Plans.Exists(p => ReferenceEquals(p, plan));

    public bool ContainsPlanGuid(string guid)
    {
        foreach (var byClass in Plans.Values)
            foreach (var list in byClass.Values)
                if (list.Plans.Exists(p => p.Guid == guid))
                    return true;
        return false;
    }

    // Legacy call signature retained; internal callers consume the explicit receipt.
    public void ModifyPlan(Plan? existing, Plan? modified)
    {
        if (existing == null && modified != null)
            TryAddPlan(modified, select: false);
        else if (existing != null && modified == null)
            TryDeletePlan(existing);
        else if (existing != null && modified != null)
            UpdatePlan(existing, modified);
    }

    private bool NoMembershipWrites => RecoveryRequired || _uncertainPlanWrites.Count != 0;

    // Exists helpers suppress I/O failures, so a false result is not proof that
    // the pathname is free. Only explicit not-found errors establish absence.
    private static bool Absent(string path)
    {
        try { _ = File.GetAttributes(path); return false; }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception) { return false; }
    }

    private PlanEditResult MembershipUncertain(string reason)
    {
        _membershipWriteUncertain = true;
        TryLogEdit($"[Plan membership] {reason}; mutation blocked until explicit recovery");
        return PlanEditResult.Uncertain;
    }

    private static PlanList CopyList(PlanList list)
        => new() { SelectedIndex = list.SelectedIndex, Plans = [.. list.Plans] };

    private Dictionary<Type, Dictionary<Class, PlanList>> ManifestFor(Type encounter, Class cls, PlanList replacement)
    {
        var snapshot = new Dictionary<Type, Dictionary<Class, PlanList>>(Plans);
        var bucket = snapshot.TryGetValue(encounter, out var byClass) ? new Dictionary<Class, PlanList>(byClass) : [];
        snapshot[encounter] = bucket;
        bucket[cls] = replacement;
        return snapshot;
    }

    private static bool ValidMembershipGuid(string guid)
        => !string.IsNullOrEmpty(guid) && guid != "." && guid != ".." &&
           !guid.Contains('/') && !guid.Contains('\\') && guid.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private sealed record MembershipTransaction(string ManifestPrimary, string ManifestStage, string ManifestRollback,
        string? ManifestPriorHash, string ManifestCandidateHash, string JournalHash);

    private static bool PriorManifestMatches(string path, string? priorHash)
        => priorHash == null ? Absent(path) : PlanFileMatches(path, priorHash);

    // Prepare every candidate before publication; the durable marker is created
    // before any primary plan or manifest pathname can be changed. Non-JSON
    // staging artifacts alone are not admitted as plans by the startup loader.
    private PlanEditResult BeginMembership(Dictionary<Type, Dictionary<Class, PlanList>> snapshot, string operation,
        string? planPrimary, string? planRecovery, string? planHash, out MembershipTransaction? transaction)
    {
        transaction = null;
        var path = _manifestPath.FullName;
        var stage = path + ".membership-stage-" + Guid.NewGuid().ToString("N");
        var rollback = path + ".membership-rollback-" + Guid.NewGuid().ToString("N");
        if (!Absent(MembershipJournalPath))
            return MembershipUncertain($"Unresolved journal '{MembershipJournalPath}' already exists");
        string? priorHash;
        string stageHash;
        try
        {
            if (Directory.Exists(path))
                return PlanEditResult.Rejected;
            priorHash = Absent(path) ? null : HashPlanFile(path);
            WriteManifestPayload(stage, snapshot);
            stageHash = HashPlanFile(stage);
        }
        catch (Exception ex)
        {
            DeleteEditArtifact(stage);
            TryLogEdit($"[Plan membership] Cannot stage manifest: {ex.Message}");
            return PlanEditResult.Rejected;
        }

        string journalHash;
        try
        {
            var journalBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1,
                operation,
                manifestPrimary = Path.GetFileName(path),
                manifestStage = Path.GetFileName(stage),
                manifestRollback = Path.GetFileName(rollback),
                manifestPriorSha256 = priorHash,
                manifestCandidateSha256 = stageHash,
                planPrimary = planPrimary == null ? null : Path.GetFileName(planPrimary),
                planRecovery = planRecovery == null ? null : Path.GetFileName(planRecovery),
                planPriorSha256 = operation == "delete" ? planHash : null,
                planCandidateSha256 = operation == "add" ? planHash : null,
            });
            using (var file = new FileStream(MembershipJournalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                file.Write(journalBytes);
                file.Flush(true);
            }
            journalHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(journalBytes));
            if (!PlanFileMatches(MembershipJournalPath, journalHash) || !PriorManifestMatches(path, priorHash) || !PlanFileMatches(stage, stageHash))
                throw new IOException("Journal, manifest or stage changed while preparing publication");
        }
        catch (Exception ex)
        {
            // A partial/foreign/inaccessible marker is evidence, not clutter.
            if (!Absent(MembershipJournalPath))
                return MembershipUncertain($"Journal preparation uncertain; retained '{MembershipJournalPath}', '{stage}': {ex.Message}");
            if (PlanFileMatches(stage, stageHash))
                DeleteEditArtifact(stage);
            return PlanEditResult.Rejected;
        }
        transaction = new(path, stage, rollback, priorHash, stageHash, journalHash);
        return PlanEditResult.Committed;
    }

    // The manifest is the commit point. Do not clean the candidate or rollback
    // here: the whole membership operation must be verified and its exact
    // journal removed before admitting a memory/event commit.
    private PlanEditResult PublishMembershipManifest(MembershipTransaction tx)
    {
        var path = tx.ManifestPrimary;
        var stage = tx.ManifestStage;
        var rollback = tx.ManifestRollback;
        var priorHash = tx.ManifestPriorHash;
        if (!PlanFileMatches(MembershipJournalPath, tx.JournalHash) || !PriorManifestMatches(path, priorHash) || !PlanFileMatches(stage, tx.ManifestCandidateHash))
            return MembershipUncertain($"Membership publication witness changed; retained '{stage}'");
        try
        {
            if (priorHash != null)
                _replaceMembershipManifest(stage, path, rollback);
            else
                File.Move(stage, path);
            if (!PlanFileMatches(path, tx.ManifestCandidateHash) || (priorHash != null && !PlanFileMatches(rollback, priorHash)))
                throw new IOException("Manifest or rollback does not match staged publication");
        }
        catch (Exception ex)
        {
            // Restore a verified prior only if the primary pathname is unoccupied.
            if (priorHash != null && Absent(path) && PlanFileMatches(rollback, priorHash))
            {
                try { File.Move(rollback, path); }
                catch (Exception restore) { TryLogEdit($"[Plan membership] Prior manifest restoration failed: {restore.Message}"); }
            }
            if (PriorManifestMatches(path, priorHash))
            {
                TryLogEdit($"[Plan membership] Manifest rejected: {ex.Message}");
                return PlanEditResult.Rejected;
            }
            return MembershipUncertain($"Manifest publication ambiguous; retained '{MembershipJournalPath}', '{stage}', '{rollback}': {ex.Message}");
        }
        return PlanEditResult.Committed;
    }

    private PlanEditResult CompleteMembership(MembershipTransaction tx, PlanEditResult receipt)
    {
        if (receipt == PlanEditResult.Uncertain)
            return receipt;
        bool manifestVerified = receipt == PlanEditResult.Committed
            ? PlanFileMatches(tx.ManifestPrimary, tx.ManifestCandidateHash) &&
              (tx.ManifestPriorHash == null || PlanFileMatches(tx.ManifestRollback, tx.ManifestPriorHash))
            : PriorManifestMatches(tx.ManifestPrimary, tx.ManifestPriorHash);
        if (!manifestVerified || !PlanFileMatches(MembershipJournalPath, tx.JournalHash))
            return MembershipUncertain("Cannot verify exact publication outcome or journal before cleanup");
        try
        {
            File.Delete(MembershipJournalPath);
            if (!Absent(MembershipJournalPath))
                throw new IOException("Membership journal still exists or its absence cannot be verified");
        }
        catch (Exception ex)
        {
            return MembershipUncertain($"Could not clear membership journal: {ex.Message}");
        }

        if (PlanFileMatches(tx.ManifestStage, tx.ManifestCandidateHash))
            DeleteEditArtifact(tx.ManifestStage);
        if (receipt == PlanEditResult.Committed && tx.ManifestPriorHash != null && PlanFileMatches(tx.ManifestRollback, tx.ManifestPriorHash))
            DeleteEditArtifact(tx.ManifestRollback);
        return receipt;
    }

    private void NotifyList(Type encounter, Class cls)
    {
        try { ListModifed.Fire(encounter, cls); }
        catch (Exception ex) { TryLogEdit($"[Plan membership] Committed, but list notification failed: {ex.Message}"); }
    }

    private void NotifyMembership(Plan? old, Plan? added, Type encounter, Class cls)
    {
        NotifyList(encounter, cls);
        try { PlanModified.Fire(old, added); }
        catch (Exception ex) { TryLogEdit($"[Plan membership] Committed, but plan notification failed: {ex.Message}"); }
    }

    public PlanEditResult TrySelectPlan(Type encounter, Class cls, int index)
    {
        if (NoMembershipWrites)
            return PlanEditResult.Uncertain;
        var list = GetPlans(encounter, cls);
        if (index < -1 || index >= list.Plans.Count)
            return PlanEditResult.Rejected;
        if (index == list.SelectedIndex)
            return PlanEditResult.Committed;
        var candidate = CopyList(list);
        candidate.SelectedIndex = index;
        var ready = BeginMembership(ManifestFor(encounter, cls, candidate), "select", null, null, null, out var tx);
        if (ready != PlanEditResult.Committed || tx == null)
            return ready;
        var receipt = CompleteMembership(tx, PublishMembershipManifest(tx));
        if (receipt != PlanEditResult.Committed)
            return receipt;
        list.SelectedIndex = index;
        NotifyList(encounter, cls);
        return PlanEditResult.Committed;
    }

    public PlanEditResult TryAddPlan(Plan plan, bool select)
    {
        if (NoMembershipWrites)
            return PlanEditResult.Uncertain;
        if (!ValidMembershipGuid(plan.Guid) || plan.IncompleteMigrationInput || ContainsPlanGuid(plan.Guid))
            return PlanEditResult.Rejected;
        var path = Path.Combine(_planStore.FullName, plan.Guid + ".json");
        if (!Absent(path))
            return PlanEditResult.Rejected;
        var stage = path + ".membership-add-" + Guid.NewGuid().ToString("N");
        string stagedHash;
        try
        {
            WritePlanAtomically(stage, plan, replace: false);
            stagedHash = HashPlanFile(stage);
        }
        catch (Exception ex)
        {
            DeleteEditArtifact(stage);
            TryLogEdit($"[Plan membership] Cannot stage new plan: {ex.Message}");
            return PlanEditResult.Rejected;
        }

        var list = GetPlans(plan.Encounter, plan.Class);
        var candidate = CopyList(list);
        candidate.Plans.Add(plan);
        if (select)
            candidate.SelectedIndex = candidate.Plans.Count - 1;
        var ready = BeginMembership(ManifestFor(plan.Encounter, plan.Class, candidate), "add", path, stage, stagedHash, out var tx);
        if (ready != PlanEditResult.Committed || tx == null)
        {
            if (ready == PlanEditResult.Rejected && PlanFileMatches(stage, stagedHash))
                DeleteEditArtifact(stage);
            return ready;
        }

        try
        {
            if (!PlanFileMatches(MembershipJournalPath, tx.JournalHash) || !Absent(path) || !PlanFileMatches(stage, stagedHash))
                return MembershipUncertain("New plan source or destination changed after journal creation");
            // No overwrite: do not replace a file unseen by the in-memory index.
            _moveMembershipPlan(stage, path);
            if (!PlanFileMatches(path, stagedHash))
                throw new IOException("New plan primary does not match staged bytes");
        }
        catch (Exception ex)
        {
            if (!Absent(path) || !PlanFileMatches(stage, stagedHash))
                return MembershipUncertain($"New plan publication uncertain; retained '{stage}': {ex.Message}");
            return CompleteMembership(tx, PlanEditResult.Rejected);
        }

        var receipt = PublishMembershipManifest(tx);
        if (receipt == PlanEditResult.Rejected)
        {
            try
            {
                if (!PlanFileMatches(path, stagedHash) || !Absent(stage))
                    throw new IOException("New plan primary or staging path changed");
                // Retain rejected bytes under a name ignored by the JSON plan loader.
                File.Move(path, stage);
                if (!Absent(path) || !PlanFileMatches(stage, stagedHash))
                    throw new IOException("Plan retirement did not preserve staged bytes");
            }
            catch (Exception ex)
            {
                return MembershipUncertain($"Could not retire new plan after manifest refusal: {ex.Message}");
            }
        }
        if (receipt == PlanEditResult.Committed && !PlanFileMatches(path, stagedHash))
            return MembershipUncertain("Committed add plan bytes changed before journal cleanup");
        receipt = CompleteMembership(tx, receipt);
        if (receipt != PlanEditResult.Committed)
            return receipt;
        list.Plans.Add(plan);
        list.SelectedIndex = candidate.SelectedIndex;
        NotifyMembership(null, plan, plan.Encounter, plan.Class);
        return PlanEditResult.Committed;
    }

    public PlanEditResult TryDeletePlan(Plan plan)
    {
        if (NoMembershipWrites)
            return PlanEditResult.Uncertain;
        if (!CanModifyStoredPlan(plan) || !ValidMembershipGuid(plan.Guid))
            return PlanEditResult.Rejected;
        var list = Plans[plan.Encounter][plan.Class];
        var index = list.Plans.FindIndex(p => ReferenceEquals(p, plan));
        var candidate = CopyList(list);
        candidate.Plans.RemoveAt(index);
        if (candidate.SelectedIndex == index)
            candidate.SelectedIndex = -1;
        else if (candidate.SelectedIndex > index)
            --candidate.SelectedIndex;

        var path = Path.Combine(_planStore.FullName, plan.Guid + ".json");
        var retired = path + ".membership-delete-" + Guid.NewGuid().ToString("N");
        string priorHash;
        try { priorHash = HashPlanFile(path); }
        catch (Exception ex)
        {
            TryLogEdit($"[Plan membership] Cannot read prior plan for delete: {ex.Message}");
            return PlanEditResult.Rejected;
        }
        var ready = BeginMembership(ManifestFor(plan.Encounter, plan.Class, candidate), "delete", path, retired, priorHash, out var tx);
        if (ready != PlanEditResult.Committed || tx == null)
            return ready;
        try
        {
            if (!PlanFileMatches(MembershipJournalPath, tx.JournalHash) || !PlanFileMatches(path, priorHash) || !Absent(retired))
                return MembershipUncertain("Delete source or retirement path changed after journal creation");
            _moveMembershipPlan(path, retired);
            if (!Absent(path) || !PlanFileMatches(retired, priorHash))
                throw new IOException("Retired plan does not match prior bytes");
        }
        catch (Exception ex)
        {
            if (PlanFileMatches(path, priorHash) && Absent(retired))
                return CompleteMembership(tx, PlanEditResult.Rejected);
            return MembershipUncertain($"Plan deletion outcome ambiguous; retained '{retired}': {ex.Message}");
        }

        var receipt = PublishMembershipManifest(tx);
        if (receipt == PlanEditResult.Rejected)
        {
            try
            {
                if (!Absent(path) || !PlanFileMatches(retired, priorHash))
                    throw new IOException("Primary or retired plan changed");
                File.Move(retired, path);
                if (!PlanFileMatches(path, priorHash))
                    throw new IOException("Restored plan differs from prior bytes");
            }
            catch (Exception ex)
            {
                return MembershipUncertain($"Could not restore retired plan after manifest refusal: {ex.Message}");
            }
        }
        if (receipt == PlanEditResult.Committed && (!Absent(path) || !PlanFileMatches(retired, priorHash)))
            return MembershipUncertain("Committed delete retirement changed before journal cleanup");
        receipt = CompleteMembership(tx, receipt);
        if (receipt != PlanEditResult.Committed)
            return receipt;
        list.Plans.RemoveAt(index);
        list.SelectedIndex = candidate.SelectedIndex;
        // Delete only the staged bytes proven identical, after manifest commit.
        if (PlanFileMatches(retired, priorHash))
            DeleteEditArtifact(retired);
        NotifyMembership(plan, null, plan.Encounter, plan.Class);
        return PlanEditResult.Committed;
    }
}
