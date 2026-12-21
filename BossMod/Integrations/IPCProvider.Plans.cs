using BossMod.Autorotation;
using System.Text.Json;

namespace BossMod;

sealed partial class IPCProvider
{
    private void RegisterPlans(BossModuleManager bossmod, PlanManager autorotation)
    {
        // Cooldown Planner IPC endpoints for external plugin integration (RSR)
        // Version 2 includes native BRD and MCH planned utility. Explicit RSR ownership disables the handoff.
        Register("Plan.MchWeaveHandoffVersion", () => autorotation.Planner?.Plan is { Executor: not PlanExecutor.RotationSolver } ? 2 : 0);
        // returns a JSON-serialized array of PlanExecution.PlannedAction entries, resolved along the currently active plan branch
        Register("Plan.GetUpcomingActions", (float lookAheadSeconds) =>
        {
            var planner = autorotation.Planner;
            if (planner == null)
            {
                return "[]";
            }

            var actions = planner.GetUpcomingPlannedActions(bossmod.WorldState, autorotation.PlayerSlot, lookAheadSeconds);
            // Keep marker windows and native ranged utility predictions visible without giving RSR a second executor.
            if (autorotation.BossModPressesPlannedActions)
            {
                actions.RemoveAll(a => !(a.ModuleType.EndsWith(nameof(ClassMCHUtility), StringComparison.Ordinal) && a.TrackName is "Burst" or "Tactician" or "Dismantle"
                    || a.ModuleType.EndsWith(nameof(ClassBRDUtility), StringComparison.Ordinal) && a.TrackName is "Burst" or "Troubadour" or "NaturesMinne" or "WardensPaean"));
            }
            return JsonSerializer.Serialize(actions);
        });

        // push notification: fired whenever the active plan changes
        var plannedActionsChangedProvider = Service.PluginInterface.GetIpcProvider<object>("BossMod.Plan.ActionsChanged");
        void OnPlannedActionsChanged() => plannedActionsChangedProvider.SendMessage();
        autorotation.PlannedActionsChanged += OnPlannedActionsChanged;
        _disposeActions += () => autorotation.PlannedActionsChanged -= OnPlannedActionsChanged;
    }
}
