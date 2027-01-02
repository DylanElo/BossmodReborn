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
    private readonly HashSet<string> _uncertainPlanWrites = new(StringComparer.Ordinal);

    public enum PlanEditResult { Committed, Rejected, Uncertain }

    public PlanDatabase(string rootPath) : this(rootPath, File.Replace) { }

    // The operation seam is for exercising the documented partial replacement states.
    internal PlanDatabase(string rootPath, Action<string, string, string> replaceEditedPlan)
    {
        _replaceEditedPlan = replaceEditedPlan;
        _manifestPath = new(rootPath + ".manifest.json");
        _planStore = new(rootPath);
        if (!_planStore.Exists)
        {
            _planStore.Create();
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

    // should be called when plans are added/removed/reordered/selection changed
    public void ModifyManifest(Type encounter, Class cls)
    {
        ListModifed.Fire(encounter, cls);
        try
        {
            WriteManifestAtomically();
            Service.Log($"Manifest saved successfully to '{_manifestPath.FullName}'");
        }
        catch (Exception ex)
        {
            Service.Log($"Failed to write manifest to '{_manifestPath.FullName}': {ex}");
        }
    }

    private void WriteManifestAtomically()
    {
        WriteAtomically(_manifestPath.FullName, replace: true, temp =>
        {
            using var fstream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var jwriter = Serialization.WriteJson(fstream);
            jwriter.WriteStartObject();
            jwriter.WriteNumber("version", 0);
            jwriter.WriteStartObject("payload");
            foreach (var (enc, encData) in Plans)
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
        });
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
        try
        {
            originalHash = HashPlanFile(path);
            WritePlanAtomically(staged, modified, replace: false);
            stagedHash = HashPlanFile(staged);
            if (!PlanFileMatches(path, originalHash))
            {
                _uncertainPlanWrites.Add(existing.Guid);
                TryLogEdit($"[Plan edit] Primary changed while staging '{path}'; retained '{staged}', reload required");
                return PlanEditResult.Uncertain;
            }
        }
        catch (Exception ex)
        {
            DeleteEditArtifact(staged);
            TryLogEdit($"[Plan edit] Rejected before publication '{path}': {ex.Message}");
            return PlanEditResult.Rejected;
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
            var hasRollback = File.Exists(rollback);
            if (!File.Exists(path) && hasRollback && PlanFileMatches(rollback, originalHash))
            {
                try { File.Move(rollback, path); }
                catch (Exception restore) { TryLogEdit($"[Plan edit] Restore failed for '{path}': {restore.Message}"); }
            }

            if (PlanFileMatches(path, originalHash))
            {
                if (!hasRollback)
                    DeleteEditArtifact(staged); // ordinary refusal, no backup was observed
                TryLogEdit($"[Plan edit] Publication rejected; prior bytes verified at '{path}'. Recovery paths if present: '{rollback}', '{staged}'. {ex.Message}");
                return PlanEditResult.Rejected;
            }

            _uncertainPlanWrites.Add(existing.Guid);
            TryLogEdit($"[Plan edit] Publication uncertain at '{path}'; edits and deletes blocked until reload. Retained recovery paths if present: '{rollback}', '{staged}'. {ex.Message}");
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
        => !_uncertainPlanWrites.Contains(plan.Guid)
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

    // either existing or modified should be non-null
    public void ModifyPlan(Plan? existing, Plan? modified)
    {
        if ((existing ?? modified) is { } plan && _uncertainPlanWrites.Contains(plan.Guid))
        {
            TryLogEdit($"[Plan edit] Mutation blocked for uncertain plan '{plan.Guid}'; reload required");
            return;
        }

        if (existing == null)
        {
            // A stale editor must not recreate a GUID already stored by someone else.
            if (modified == null || ContainsPlanGuid(modified.Guid))
            {
                TryLogEdit("[Plan edit] Rejected duplicate or missing new plan");
                return;
            }
            // add new plan
            SavePlan(modified);
            GetPlans(modified!.Encounter, modified.Class).Plans.Add(modified);
            ModifyManifest(modified.Encounter, modified.Class);
        }
        else if (modified == null)
        {
            // Refuse stale or uncertain objects before deleting any file.
            if (!CanModifyStoredPlan(existing))
            {
                TryLogEdit("[Plan edit] Delete refused for stale or uncertain plan");
                return;
            }
            // delete existing plan (legacy durability is unchanged)
            DeletePlan(existing);
            var plans = Plans[existing.Encounter][existing.Class];
            var index = plans.Plans.IndexOf(existing);
            plans.Plans.RemoveAt(index);
            if (plans.SelectedIndex == index)
            {
                plans.SelectedIndex = -1;
            }
            else if (plans.SelectedIndex > index)
            {
                --plans.SelectedIndex;
            }

            ModifyManifest(existing.Encounter, existing.Class);
        }
        else if (existing.Guid == modified.Guid && existing.Encounter == modified.Encounter && existing.Class == modified.Class)
        {
            UpdatePlan(existing, modified);
            return; // UpdatePlan owns the durable edit and event
        }
        else
        {
            Service.Log("Trying to change guid/encounter/class of a plan, which is not supported");
            return;
        }

        PlanModified.Fire(existing, modified);
    }

    private void SavePlan(Plan plan)
    {
        var filename = $"{_planStore.FullName}/{plan.Guid}.json";
        try
        {
            WritePlanAtomically(filename, plan, replace: true);
            Service.Log($"Plan saved successfully to '{filename}'");
        }
        catch (Exception ex)
        {
            Service.Log($"Failed to write database to '{filename}': {ex}");
        }
    }

    private void DeletePlan(Plan plan)
    {
        var filename = $"{_planStore.FullName}/{plan.Guid}.json";
        try
        {
            new FileInfo(filename).Delete();
            Service.Log($"Plan '{filename}' deleted successfully");
        }
        catch (Exception ex)
        {
            Service.Log($"Failed to delete plan '{filename}': {ex}");
        }
    }
}
