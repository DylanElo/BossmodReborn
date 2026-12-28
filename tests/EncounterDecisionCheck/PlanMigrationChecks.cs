using System.Text.Json.Nodes;
using BossMod;
using BossMod.Autorotation;

// Plans saved before the 2026-12-27 upstream merge are anchored to the fork's replaced M11S and M12S P1 timelines.
internal static partial class EncounterChecks
{
    private const string M11Encounter = "BossMod.Dawntrail.Savage.M11STheTyrant.M11STheTyrant";
    private const string M12Encounter = "BossMod.Dawntrail.Savage.M12SLindwurm.M12SLindwurm";

    // Old state, its duration, and the current state that ends on the same mechanic. The binding is the specification;
    // durations of the current states are read from the real module.
    private static readonly (uint Old, float Duration, uint New)[] M11Mechanics =
    [
        (0x0u, 5.6f, 0x0u), (0x1u, 5f, 0x1u), (0x10u, 7.1f, 0x11u), (0x1000u, 7.4f, 0x12u), (0x1010u, 13.3f, 0x101u), (0x1020u, 9.8f, 0x111u),
        (0x1030u, 24.5f, 0x201u), (0x1040u, 7.1f, 0x211u), (0x1050u, 10.1f, 0x214u), (0x1070u, 23.5f, 0x230u), (0x1080u, 6f, 0x241u), (0x1090u, 12.4f, 0x10001u),
        (0x1098u, 6.7f, 0x10010u), (0x10A0u, 4.2f, 0x10011u), (0x10B0u, 5f, 0x10020u), (0x10C0u, 5.9f, 0x10101u), (0x10D0u, 7.4f, 0x10102u), (0x10E0u, 15.1f, 0x20001u),
        (0x10F0u, 5.7f, 0x20011u), (0x1110u, 34.9f, 0x20040u), (0x1120u, 13.1f, 0x20052u), (0x1200u, 12.2f, 0x30001u), (0x1210u, 13.5f, 0x30011u), (0x1300u, 17.3f, 0x30031u),
        (0x1310u, 8f, 0x30042u), (0x1320u, 10.1f, 0x30045u), (0x1330u, 10f, 0x30048u), (0x1340u, 10f, 0x3004Bu), (0x1350u, 12.7f, 0x30101u), (0x1358u, 1.1f, 0x30102u),
        (0x1360u, 3.6f, 0x30103u), (0x1370u, 12.2f, 0x40001u), (0x1380u, 2f, 0x40010u), (0x1390u, 9.1f, 0x40020u), (0x20u, 5f, 0x40021u), (0x1400u, 13.1f, 0x40030u),
        (0x1410u, 14.9f, 0x40044u), (0x1420u, 17.2f, 0x40060u), (0x1430u, 14.9f, 0x40074u), (0x1450u, 13.8f, 0x40091u), (0x1460u, 9.6f, 0x40092u), (0x1470u, 10.7f, 0x400A1u),
        (0x1500u, 11.1f, 0x50001u), (0x1510u, 13.5f, 0x50011u), (0x1600u, 9.1f, 0x50031u), (0x1610u, 7.3f, 0x50100u), (0x30u, 5f, 0x50101u), (0x1700u, 7.1f, 0x50110u),
        (0x1710u, 16f, 0x50120u), (0x1720u, 9.6f, 0x50131u), (0x1730u, 4.3f, 0x50132u), (0x1740u, 8.3f, 0x50201u), (0x1800u, 13.9f, 0x60001u), (0x1810u, 19.1f, 0x61001u),
        (0x1820u, 21.1f, 0x62001u), (0x1900u, 18.1f, 0x70000u), (0x1901u, 8f, 0x70001u)
    ];
    private static readonly uint[] M11Unmatched = [0x1060u, 0x1100u, 0x1220u, 0x1440u, 0x1520u];

    private static readonly (uint Old, float Duration, uint New)[] M12Mechanics =
    [
        (0x0u, 15.6f, 0x1u), (0x10u, 25.2f, 0x110u), (0x20u, 9.1f, 0x113u), (0x30u, 20.1f, 0x10001u), (0x50u, 8.5f, 0x10020u), (0x60u, 0.3f, 0x10021u),
        (0x70u, 8.7f, 0x10030u), (0x80u, 0.6f, 0x10031u), (0x90u, 10f, 0x10101u), (0x100u, 12.2f, 0x20001u), (0x160u, 2f, 0x20112u), (0x180u, 2f, 0x20114u),
        (0x1A0u, 2f, 0x20116u), (0x1C0u, 2f, 0x20117u), (0x1E0u, 6f, 0x20200u), (0x1F0u, 11.5f, 0x30002u), (0x200u, 17.7f, 0x30101u), (0x210u, 3.1f, 0x30102u),
        (0x230u, 4.6f, 0x30110u), (0x240u, 2.4f, 0x30120u), (0x250u, 2.6f, 0x30140u), (0x260u, 7.4f, 0x30200u), (0x270u, 2.4f, 0x30210u), (0x280u, 9.2f, 0x30301u),
        (0x290u, 12.1f, 0x40001u), (0x2A0u, 14.8f, 0x40020u), (0x2B0u, 12.9f, 0x40050u), (0x2C0u, 9.1f, 0x40102u), (0x2D0u, 25.8f, 0x50010u), (0x2E0u, 9.1f, 0x50013u),
        (0x2F0u, 15.1f, 0x60001u), (0x10000u, 2.4f, 0x60002u), (0x10010u, 8.7f, 0x60003u), (0x10020u, 0.4f, 0x60004u), (0x10030u, 6.1f, 0x60010u), (0x10040u, 4.7f, 0x60011u),
        (0x10100u, 6.6f, 0x70001u), (0x20000u, 2.4f, 0x70002u), (0x20010u, 8.7f, 0x70003u), (0x20020u, 0.4f, 0x70004u), (0x20030u, 6.1f, 0x70010u), (0x20040u, 4.6f, 0x70011u),
        (0x20100u, 6.7f, 0x80001u), (0x30000u, 2.4f, 0x80002u), (0x30010u, 8.7f, 0x80003u), (0x30020u, 0.4f, 0x80004u), (0x30030u, 6.1f, 0x80010u), (0x30040u, 4.6f, 0x80011u)
    ];
    private static readonly uint[] M12Unmatched = [0x40u, 0x110u, 0x120u, 0x130u, 0x140u, 0x150u, 0x170u, 0x190u, 0x1B0u, 0x1D0u, 0x220u, 0x40000u, 0x40010u, 0x40020u];

    static partial void CheckPlanMigration()
    {
        RunGroup("M11 plan migration", () => CheckMigratedTimeline("M11STheTyrant", M11Encounter, M11Mechanics, M11Unmatched));
        RunGroup("M12 plan migration", () => CheckMigratedTimeline("M12SLindwurm", M12Encounter, M12Mechanics, M12Unmatched));

        RunGroup("plan migration leaves other plans alone", () =>
        {
            const string m9 = "BossMod.Dawntrail.Savage.M09SVampFatale.M09SVampFatale";
            Check(Migrate(m9, 1, (0x1080, 3.4f))[0] == (0x1080, 3.4f), "another encounter keeps its anchor");
            Check(Migrate(M11Encounter, 2, (0x10, 3f))[0] == (0x10, 3f), "a plan already in the current version is not migrated again");
            var current = Migrate(M11Encounter, 1, (0x10, 3f), (0x50201, 1f));
            Check(current[0] == (0x10, 3f) && current[1] == (0x50201, 1f), "an old-version plan that already uses current states is left alone");
            Check(Migrate(M11Encounter, 1, (0x1080, 3.4f), (0xDEAD, 1f))[1] == (0xDEAD, 1f), "an unknown state is kept rather than guessed");
        });

        RunGroup("plan migration keeps everything but the anchor", () =>
        {
            var plan = V1Plan(M11Encounter, (0x1080, 3.4f));
            plan["Targeting"] = new JsonArray(new JsonObject { ["StateID"] = "0x00001740", ["TimeSinceActivation"] = 1f, ["WindowLength"] = 3f, ["Target"] = "Self" });
            var before = plan.DeepClone();
            var after = LoadPlan(plan, 1);
            Check(after["Targeting"]![0]!["StateID"]!.GetValue<string>() == "0x00050200", "targeting entries migrate too");
            foreach (var node in new[] { before, after })
                foreach (var entry in new[] { Entries(node)[0]!, node["Targeting"]![0]! })
                {
                    entry["StateID"] = null;
                    entry["TimeSinceActivation"] = null;
                }
            Check(JsonNode.DeepEquals(before, after), "options, comments, windows, defaults and phase durations are unchanged");
        });
    }

    private static void CheckMigratedTimeline(string moduleName, string encounter, (uint Old, float Duration, uint New)[] mechanics, uint[] unmatched)
    {
        using var f = new Fixture(moduleName);
        Dictionary<uint, (float Start, float Duration)> timeline = [];
        var start = 0f;
        for (var s = f.Module.StateMachine.Phases[0].InitialState; s != null; s = s.NextStates is { Length: > 0 } next ? next[0] : null)
        {
            timeline[s.ID] = (start, s.Duration);
            start += s.Duration;
        }

        foreach (var (old, duration, target) in mechanics)
        {
            foreach (var time in new[] { duration * 0.25f, duration * 0.75f })
            {
                var (id, offset) = Migrate(encounter, 1, (old, time))[0];
                Check(timeline.TryGetValue(id, out var state) && offset >= 0f && offset <= state.Duration + 0.11f,
                    $"{moduleName} {old:X}+{time:f1}: {id:X}+{offset:f1} lies inside a current state");
                var (targetStart, targetDuration) = timeline[target];
                var lead = targetStart + targetDuration - state.Start - offset;
                // the first state is entered on pull, so an entry there cannot move earlier than 0
                Check(MathF.Abs(lead - (duration - time)) < 0.15f || old == 0u && id == 0u && offset == 0f,
                    $"{moduleName} {old:X}+{time:f1}: still {duration - time:f1}s before its mechanic (got {lead:f1}s)");
            }
        }
        foreach (var old in unmatched)
            Check(timeline.ContainsKey(Migrate(encounter, 1, (old, 0.1f))[0].State), $"{moduleName} {old:X}: resolves to a current state");
    }

    private static JsonArray Entries(JsonNode plan) => plan["Modules"]!["BossMod.Autorotation.ClassMCHUtility"]!["Tactician"]!.AsArray();

    private static JsonObject V1Plan(string encounter, params (uint State, float Time)[] entries) => new()
    {
        ["Name"] = "test", ["Encounter"] = encounter, ["Class"] = "MCH", ["Level"] = 100, ["PhaseDurations"] = new JsonArray(400f),
        ["Modules"] = new JsonObject
        {
            ["BossMod.Autorotation.ClassMCHUtility"] = new JsonObject
            {
                ["Tactician"] = new JsonArray([.. entries.Select(e => new JsonObject
                {
                    ["Option"] = "Use88IfNotActive", ["StateID"] = $"0x{e.State:X8}", ["TimeSinceActivation"] = e.Time, ["WindowLength"] = 3f, ["Comment"] = "note"
                })]),
                ["_defaults"] = new JsonObject { ["Tactician"] = "None" }
            }
        },
        ["Targeting"] = new JsonArray()
    };

    // Runs the real load path, including the versioned file rewrite, on a temporary file.
    private static JsonNode LoadPlan(JsonNode plan, int version)
    {
        var dir = Directory.CreateTempSubdirectory("bmr-plan-");
        try
        {
            var file = new FileInfo(Path.Combine(dir.FullName, "plan.json"));
            File.WriteAllText(file.FullName, new JsonObject { ["version"] = version, ["payload"] = plan.DeepClone() }.ToJsonString());
            var (document, payload) = PlanConverter.Schema.Load(file);
            using (document)
                return JsonNode.Parse(payload.GetRawText())!;
        }
        finally
        {
            dir.Delete(true);
        }
    }

    private static (uint State, float Time)[] Migrate(string encounter, int version, params (uint State, float Time)[] entries)
        => [.. Entries(LoadPlan(V1Plan(encounter, entries), version)).Select(e => (
            Convert.ToUInt32(e!["StateID"]!.GetValue<string>(), 16), e["TimeSinceActivation"]!.GetValue<float>()))];
}
