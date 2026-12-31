using System.Text.Json;
using System.Text.Json.Nodes;
using BossMod;
using BossMod.Autorotation;

internal static partial class EncounterChecks
{
    static partial void CheckM12()
    {
        RunGroup("M12 phase 1 mechanics", CheckM12Phase1);

        using var f = new Fixture("M12SLindwurm");
        AssignNavigationParty(f);
        f.EnterState(0, 0);

        RunGroup("M12 fixed mitigation exports", () => CheckM12FixedMitigationExports(f));
        RunGroup("M12 optional saved mitigation exports", () => CheckM12SavedMitigationExports(f));

        f.Module.StateMachine.Reset();
        Check(f.Module.StateMachine.ActiveState == null, "M12 reset stops state machine cleanly");
    }

    private static void CheckM12FixedMitigationExports(Fixture f)
    {
        // The frozen timeline is independent of a mutable saved player plan. This fixture needs no game data.
        // The old 85.2s window and its 1.7s edit must both be exported exactly as authored.
        var definition = new RotationModuleDefinition("test", "test", "test", "test", RotationModuleQuality.Ok, new BitMask(~0ul), 100);
        StrategyConfigTrack Track(string name, string option, ActionID action)
        {
            var track = new StrategyConfigTrack(typeof(GenericUtility.SimpleOption), name, name, 0);
            track.Options.Add(new("None", ""));
            track.Options.Add(new(option, ""));
            track.AssociatedActions.Add(action);
            return track;
        }
        definition.Configs.Add(Track("Tactician", "Use88IfNotActive", ActionID.MakeSpell(BossMod.MCH.AID.Tactician)));
        definition.Configs.Add(Track("Dismantle", "Use", ActionID.MakeSpell(BossMod.MCH.AID.Dismantle)));
        static Plan.Entry At(uint state, float offset, float length) => new(new StrategyValueTrack { Option = 1 })
        {
            StateID = state, TimeSinceActivation = offset, WindowLength = length
        };
        foreach (var edited in new[] { false, true })
        {
            var plan = new Plan("M12 mitigation fixture", f.Module.GetType()) { Class = Class.MCH, Level = 100, PhaseDurations = [438] };
            plan.Modules.Add(new(typeof(ClassMCHUtility), definition, null!,
                [
                    [At(0x101, 9.3f, 3), At(0x20111, .5f, 3), At(0x50001, 10.8f, 3), At(0x80003, .8f, edited ? 5 : 3)],
                    [At(0x10020, edited ? 4.7f : 3f, 3), At(0x30200, 4.4f, 3), At(0x60003, .6f, edited ? 8 : 3)]
                ],
                [new StrategyValueTrack(), new StrategyValueTrack()]));
            (string Track, string Option, uint Action, float Start, float Length)[] expected =
            [
                ("Tactician", "Use88IfNotActive", (uint)BossMod.MCH.AID.Tactician, 37.8f, 3),
                ("Dismantle", "Use", (uint)BossMod.MCH.AID.Dismantle, edited ? 86.9f : 85.2f, 3),
                ("Tactician", "Use88IfNotActive", (uint)BossMod.MCH.AID.Tactician, 147.2f, 3),
                ("Dismantle", "Use", (uint)BossMod.MCH.AID.Dismantle, 225.7f, 3),
                ("Tactician", "Use88IfNotActive", (uint)BossMod.MCH.AID.Tactician, 314.2f, 3),
                ("Dismantle", "Use", (uint)BossMod.MCH.AID.Dismantle, 342.8f, edited ? 8 : 3),
                ("Tactician", "Use88IfNotActive", (uint)BossMod.MCH.AID.Tactician, 401.2f, edited ? 5 : 3)
            ];
            CheckM12Exports(f, plan, expected, edited ? "edited fixture" : "frozen fixture");
        }
    }

    private static void CheckM12SavedMitigationExports(Fixture f)
    {
        // Optional read-only check of a mutable personal plan. Never use its activation times as a fixed regression baseline.
        var planRoot = Environment.GetEnvironmentVariable("BMR_PLAN_ROOT");
        var planPath = planRoot == null ? "" : Path.Combine(planRoot, "e799812d-bc3f-425d-96d2-c6ca03aa1211.json");
        if (!File.Exists(planPath) || Service.LuminaGameData == null)
        {
            Console.WriteLine("SKIP M12SP1 saved-plan mitigation export: set BMR_PLAN_ROOT and BMR_SQPACK to opt in");
            return;
        }

        var root = JsonNode.Parse(File.ReadAllText(planPath))!;
        var schemaVersion = root["version"]?.GetValue<int>() ?? 1;
        // LoadPlan performs schema conversion on a temporary copy. The saved plan is never rewritten.
        var payload = schemaVersion < 2 ? LoadPlan(root["payload"]!, schemaVersion) : root["payload"]!;
        var plan = JsonSerializer.Deserialize<Plan>(payload.ToJsonString())!;
        Dictionary<uint, (float Start, float Duration)> timeline = [];
        float start = 0;
        for (var state = f.Module.StateMachine.Phases[0].InitialState; state != null; state = state.NextStates is { Length: > 0 } next ? next[0] : null)
        {
            timeline.Add(state.ID, (start, state.Duration));
            start += state.Duration;
        }
        var expected = new List<(string Track, string Option, uint Action, float Start, float Length)>();
        var utility = payload["Modules"]!["BossMod.Autorotation.ClassMCHUtility"]!;
        foreach (var (track, action) in new[] { ("Tactician", BossMod.MCH.AID.Tactician), ("Dismantle", BossMod.MCH.AID.Dismantle) })
        {
            foreach (var entry in utility[track]?.AsArray() ?? [])
            {
                var id = Convert.ToUInt32(entry!["StateID"]!.GetValue<string>(), 16);
                var offset = entry["TimeSinceActivation"]!.GetValue<float>();
                var length = entry["WindowLength"]!.GetValue<float>();
                var option = entry["Option"]!.GetValue<string>();
                Check(timeline.TryGetValue(id, out var state), $"M12SP1 saved {track} anchor 0x{id:X8} exists");
                Check(offset >= 0 && offset <= state.Duration + .05f && length > 0,
                    $"M12SP1 saved {track} offset {offset:F1}s is within state 0x{id:X8} ({state.Duration:F1}s)");
                expected.Add((track, option, (uint)action, state.Start + offset, length));
            }
        }
        Check(expected.Count > 0, "M12SP1 saved plan contains mitigation entries");
        CheckM12Exports(f, plan, expected.OrderBy(e => e.Start).ToArray(), "saved-plan export");
    }

    private static void CheckM12Exports(Fixture f, Plan plan, (string Track, string Option, uint Action, float Start, float Length)[] expected, string source)
    {
        var execution = new PlanExecution(f.Module, plan);
        var actions = execution.GetUpcomingPlannedActions(f.World, 0, 500).OrderBy(a => a.ActivationIn).ToArray();
        Check(actions.Length == expected.Length, $"M12SP1 {source} exports {expected.Length} entries (got {actions.Length})");
        for (var i = 0; i < expected.Length; ++i)
        {
            var e = expected[i];
            var a = actions[i];
            Check(a.TrackName == e.Track && a.OptionName == e.Option && a.ActionId == e.Action &&
                Math.Abs(a.ActivationIn - e.Start) < .05f && Math.Abs(a.WindowEndIn - (e.Start + e.Length)) < .05f,
                $"M12SP1 {source} #{i + 1} {e.Track}: expected {e.Start:F1}-{e.Start + e.Length:F1}s, got {a.ActivationIn:F3}-{a.WindowEndIn:F3}s");
        }
    }
}
