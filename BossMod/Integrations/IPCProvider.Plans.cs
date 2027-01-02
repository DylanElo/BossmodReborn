using BossMod.Autorotation;

namespace BossMod;

sealed partial class IPCProvider
{
    private sealed record class PlanDescription(string Guid, string Name, string ModuleType, Class Class, int Level, PlanExecutor Executor, bool Selected);

    private void RegisterPlans(PlanManager planner)
    {
        var plans = planner.Plans;
        // Cooldown Planner IPC endpoints for external plugin integration (RSR)
        // Version 2 includes native BRD and MCH planned utility. Explicit RSR ownership disables the handoff.
        Register("Plan.MchWeaveHandoffVersion", () => planner.NativeRangedUtility ? 2 : 0);
        Register("Plan.GetUpcomingActions", (float lookAheadSeconds) =>
        {
            // Unreadable recovery state must not masquerade as a readable
            // empty plan (which would settle a previously admitted command).
            if (planner.RecoveryAuthorityBlocked)
                return null;
            if (planner.AuthorityPlanner is not { } execution || planner.PlanSuspended)
                return "[]";
            var actions = execution.GetUpcomingPlannedActions(_bossmod.WorldState, planner.PlayerSlot, lookAheadSeconds);
            // Keep marker windows and native ranged utility predictions visible without giving RSR a second executor.
            if (planner.BossModPressesPlannedActions)
            {
                actions.RemoveAll(a => !(a.ModuleType.EndsWith(nameof(ClassMCHUtility), StringComparison.Ordinal) && a.TrackName is "Burst" or "Tactician" or "Dismantle"
                    || a.ModuleType.EndsWith(nameof(ClassBRDUtility), StringComparison.Ordinal) && a.TrackName is "Burst" or "Troubadour" or "NaturesMinne" or "WardensPaean"));
            }
            return planner.RecoveryAuthorityBlocked ? null : ToJson(actions);
        });
        Register("Plan.GetOccurrenceObservationV1", (float lookAheadSeconds) =>
            ToJson(planner.ObservePlanOccurrences(_timelineObservationSession, lookAheadSeconds)));
        Register("Plan.IsExecutedByBossMod", () => planner.BossModPressesPlannedActions);

        var actionsChanged = Event("Plan.ActionsChanged");
        planner.PlannedActionsChanged += actionsChanged;
        _unregister.Add(() => planner.PlannedActionsChanged -= actionsChanged);

        Register("Plan.IsSuspended", () => planner.PlanSuspended);
        Register("Plan.GetSuspendReason", () => planner.SuspendReason);
        Register("Plan.SetSuspended", (bool suspended) => SetPlanSuspended(planner, suspended), true);

        Register("Plan.GetActive", () => planner.AuthorityPlanner?.Plan is { } plan ? ToJson(Describe(plan, true)) : null);
        // Recovery is a distinct storage-admission state, not an empty normal store.
        Register("Plan.RecoveryRequired", () => plans.RecoveryRequired);
        Register("Plan.GetRecoveryReason", () => plans.RecoveryRequired ? PlanDatabase.RecoveryWarning : "");
        Register("Plan.GetAll", (string? moduleType, uint classJob) =>
        {
            List<PlanDescription> result = [];
            if (FindPlanList(plans, moduleType, classJob, out _) is { } list)
            {
                for (var i = 0; i < list.Plans.Count; ++i)
                {
                    result.Add(Describe(list.Plans[i], i == list.SelectedIndex));
                }
            }
            return ToJson(result);
        });
        Register("Plan.Get", (string? guid) => FindPlan(plans, guid) is { } plan ? PlanShare.EncodeJson(plan) : null);
        Register("Plan.Select", (string? moduleType, uint classJob, string? guid) =>
        {
            if (plans.RecoveryRequired)
                return false;
            if (FindPlanList(plans, moduleType, classJob, out var module) is not { } list)
            {
                return false;
            }

            var index = string.IsNullOrEmpty(guid) ? -1 : list.Plans.FindIndex(p => p.Guid == guid);
            if (index < 0 && !string.IsNullOrEmpty(guid))
            {
                return false;
            }

            return plans.TrySelectPlan(module!, (Class)classJob, index) == PlanDatabase.PlanEditResult.Committed;
        }, true);
        Register("Plan.Import", (string? serialized, bool select) =>
        {
            if (plans.RecoveryRequired)
                return null;
            if (serialized == null || PlanShare.Decode(serialized, out _) is not { } plan)
            {
                return null;
            }

            var list = plans.GetPlans(plan.Encounter, plan.Class);
            if (list.Plans.Exists(p => p.Name == plan.Name))
            {
                plan.Name = $"{plan.Name} (imported)";
            }
            return plans.TryAddPlan(plan, select) == PlanDatabase.PlanEditResult.Committed ? plan.Guid : null;
        }, true);
        Register("Plan.Delete", (string? guid) =>
        {
            if (plans.RecoveryRequired)
                return false;
            if (FindPlan(plans, guid) is not { } plan)
            {
                return false;
            }

            if (!plans.CanModifyStoredPlan(plan))
                return false;
            return plans.TryDeletePlan(plan) == PlanDatabase.PlanEditResult.Committed;
        }, true);
    }

    private bool SetPlanSuspended(PlanManager planner, bool suspended)
    {
        if (planner.RecoveryAuthorityBlocked || planner.PlanSuspended == suspended)
        {
            return false;
        }

        if (suspended)
        {
            planner.Suspend($"Suspended by {_caller}");
        }
        else
        {
            planner.PlanSuspended = false;
        }
        return !planner.RecoveryAuthorityBlocked;
    }

    private static PlanDescription Describe(Plan plan, bool selected) => new(plan.Guid, plan.Name, plan.Encounter.FullName ?? plan.Encounter.Name, plan.Class, plan.Level, plan.Executor, selected);

    private static PlanDatabase.PlanList? FindPlanList(PlanDatabase plans, string? moduleType, uint classJob, out Type? module)
    {
        // No storage-list lookup while quarantined: GetPlans can create a bucket.
        module = null;
        if (plans.RecoveryRequired)
            return null;
        module = moduleType != null ? BossModuleRegistry.FindByTypeName(moduleType)?.ModuleType : null;
        var cls = ParseClass(classJob);
        return module != null && cls != Class.None ? plans.GetPlans(module, cls) : null;
    }

    private static Plan? FindPlan(PlanDatabase plans, string? guid)
    {
        if (plans.RecoveryRequired || string.IsNullOrEmpty(guid))
        {
            return null;
        }

        foreach (var classes in plans.Plans.Values)
        {
            foreach (var list in classes.Values)
            {
                if (list.Plans.Find(p => p.Guid == guid) is { } plan)
                {
                    return plan;
                }
            }
        }
        return null;
    }
}
