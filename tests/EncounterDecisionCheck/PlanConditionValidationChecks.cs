using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using BossMod;
using BossMod.Autorotation;

internal static partial class EncounterChecks
{
    private static void CheckPlanConditionValidation()
    {
        using var f = new Fixture("FRU");
        var player = f.AddPlayer(0, Class.MCH);
        var state = f.Module.StateMachine.Phases[0].InitialState.ID;
        f.EnterState(0, state);
        f.Advance(0);
        state = f.Module.StateMachine.ActiveState!.ID;
        var roleConfig = Service.Config.Get<PartyRolesConfig>();
        var original = roleConfig.Assignments.TryGetValue(1, out var previous);
        var serializer = Serialization.BuildSerializationOptions();
        var template = JsonNode.Parse(PlanShare.EncodeJson(new Plan("condition-check", f.Module.GetType()) { Class = Class.MCH, Level = 100 }))!;
        var incompleteField = typeof(Plan).GetField("IncompleteMigrationInput", BindingFlags.Instance | BindingFlags.NonPublic)!;

        try
        {
            void Case(string? condition, int param, int role, bool valid, bool admits)
            {
                roleConfig.Assignments[1] = (PartyRolesConfig.Assignment)role;
                var entry = new JsonObject
                {
                    ["StateID"] = $"0x{state:X8}", ["TimeSinceActivation"] = 0f, ["WindowLength"] = 3f,
                    ["Target"] = "Self"
                };
                if (condition != null)
                {
                    entry["ConditionType"] = condition;
                    entry["ConditionParam"] = param;
                }
                var payload = template.DeepClone();
                payload["Targeting"] = new JsonArray(entry);
                // Read the existing file payload converter directly: the separate
                // clipboard candidate rejects incomplete plans by design.
                var plan = payload.Deserialize<Plan>(serializer)!;
                var label = $"{condition ?? "absent"}/{param} role={role}";
                Check((bool)incompleteField.GetValue(plan)! == !valid, $"{label}: incomplete authored input flag");
                var definition = new RotationModuleDefinition("test", "test", "test", "test", RotationModuleQuality.Ok, new BitMask(~0ul), 100);
                var track = new StrategyConfigTrack(typeof(GenericUtility.SimpleOption), "Dismantle", "Dismantle", 0);
                track.Options.Add(new("None", ""));
                track.Options.Add(new("Use", ""));
                track.AssociatedActions.Add(ActionID.MakeSpell(BossMod.MCH.AID.Dismantle));
                definition.Configs.Add(track);
                var copied = plan.Targeting[0] with { Value = new StrategyValueTrack { Option = 1, Target = StrategyTarget.Self } };
                plan.Modules.Add(new(typeof(ClassMCHUtility), definition, null!, [[copied]], [new StrategyValueTrack()]));
                var execution = new PlanExecution(f.Module, plan);
                Check((execution.ActiveForcedTarget(f.World, 0) != null) == admits, $"{label}: forced target condition admission");
                Check((execution.ActiveEntryValue(0, 0, f.World, 0) != null) == admits, $"{label}: active plan condition admission");
                Check(execution.GetUpcomingPlannedActions(f.World, 0, 60).Any() == admits, $"{label}: legacy upcoming plan condition admission");
                var evidence = PlanOccurrenceObservationV1.Capture(Guid.NewGuid(), f.World, f.Module, execution, false, 0, player, null, 60);
                Check(evidence.Entries.Length == 1 && evidence.Entries[0].ConditionMatchesAtObservation == admits
                    && evidence.Entries[0].Stage == (admits ? "SelectedActive" : "CurrentWindowConditionNotMet"),
                    $"{label}: observer reports condition, not invented selection");
            }

            Case(null, 0, 0, true, true);
            Case("None", 0, 0, true, true);
            Case("0", 0, 0, true, true);
            Case("AssignedRole", 0, 0, true, true);
            Case("1", 7, 7, true, true);
            Case("AssignedRole", 0, 1, true, false);
            Case("AssignedRole", 8, 8, true, true); // Explicitly selectable in current UI.
            foreach (var invalid in new[] { "99", "-1", "2147483647", "-2147483648", "4294967296", "4294967297", "-4294967296", "18446744073709551615" })
                Case(invalid, 0, 0, false, false);
            foreach (var invalidRole in new[] { -1, 9, int.MinValue, int.MaxValue })
                Case("AssignedRole", invalidRole, invalidRole, false, false);
        }
        finally
        {
            if (original)
                roleConfig.Assignments[1] = previous;
            else
                roleConfig.Assignments.Remove(1);
        }
    }
}
