using System.Text.Json;
using System.Text.Json.Nodes;
using BossMod;
using BossMod.Autorotation;

internal static partial class EncounterChecks
{
    static partial void CheckM12()
    {
        using var f = new Fixture("M12SLindwurm");
        AssignNavigationParty(f);
        f.EnterState(0, 0);
        Check(f.Module.Info!.PlanLevel == 100, "M12 level 100 planning enabled");
        Check(f.States().Any(), "M12 upstream state machine populated");
        var wtfd = f.Activate("BossMod.Dawntrail.Savage.M12SLindwurm.WTFDIGPositions");
        var reach = f.Activate("BossMod.Dawntrail.Savage.M12SLindwurm.RavenousReach");
        var spread = f.Activate("BossMod.Dawntrail.Savage.M12SLindwurm.CurtainCallSpread");
        var burst = f.Activate("BossMod.Dawntrail.Savage.M12SLindwurm.Burst");
        Check(wtfd != null && reach != null && spread != null && burst != null, "M12 upstream WTFDIG and CurtainCall components activate");
        Check(f.ModuleHints(0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count >= 0, "M12 upstream hints evaluate without error");

        // Regression 2: replay all 7 saved M12SP1 mitigation entries against upstream's new semantic state IDs
        // using read-only mapping copy (NEVER writes to Dylan's saved plan file).
        const string mapPath = @"C:\Users\dylan\Projects\dmu-plans\artifacts\m12sp1-mitigation-map-v1.json";
        var planRoot = Environment.GetEnvironmentVariable("BMR_PLAN_ROOT") ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "XIVLauncher", "pluginConfigs", "BossModReborn", "autorot", "plans");
        var planPath = Path.Combine(planRoot, "e799812d-bc3f-425d-96d2-c6ca03aa1211.json");
        if (File.Exists(mapPath) && File.Exists(planPath))
        {
            using var mapDoc = JsonDocument.Parse(File.ReadAllText(mapPath));
            var entries = mapDoc.RootElement.GetProperty("entries").EnumerateArray().ToArray();
            Check(entries.Length == 7, "M12SP1 mitigation map defines all 7 entries");
            var mapLookup = new Dictionary<(string track, string oldState, float oldOffset), (string newState, float newOffset, float targetSec, string beat)>();
            foreach (var e in entries)
            {
                mapLookup[(e.GetProperty("track").GetString()!, e.GetProperty("oldStateId").GetString()!, e.GetProperty("oldOffsetSec").GetSingle())] =
                    (e.GetProperty("newStateId").GetString()!, e.GetProperty("newOffsetSec").GetSingle(), e.GetProperty("targetActivationSec").GetSingle(), e.GetProperty("semanticBeat").GetString()!);
            }

            var root = JsonNode.Parse(File.ReadAllText(planPath))!;
            var schemaVersion = root["version"]?.GetValue<int>() ?? 1;
            var payload = root["payload"]!;
            float[] expectedTimes;
            if (schemaVersion >= 2)
            {
                // Plan already migrated to schema v2 (PlanTimelineMigration preserves lead time before each mechanic).
                expectedTimes = [37.8f, 85.2f, 147.2f, 225.7f, 314.2f, 342.8f, 401.2f];
            }
            else
            {
                foreach (var track in payload["Modules"]!["BossMod.Autorotation.ClassMCHUtility"]!.AsObject())
                {
                    if (track.Value is not JsonArray arr) continue;
                    foreach (var item in arr)
                    {
                        var key = (track.Key, item!["StateID"]!.GetValue<string>(), item["TimeSinceActivation"]!.GetValue<float>());
                        if (mapLookup.TryGetValue(key, out var mapped))
                        {
                            item["StateID"] = mapped.newState;
                            item["TimeSinceActivation"] = mapped.newOffset;
                        }
                    }
                }
                expectedTimes = entries.Select(e => e.GetProperty("targetActivationSec").GetSingle()).ToArray();
            }
            var plan = JsonSerializer.Deserialize<Plan>(payload.ToJsonString())!;
            var execution = new PlanExecution(f.Module, plan);
            var actions = execution.GetUpcomingPlannedActions(f.World, 0, 500).OrderBy(a => a.ActivationIn).ToArray();
            Check(actions.Length == 7, $"M12SP1 PlanExecution retains all 7 remapped mitigation entries (got {actions.Length})");
            for (var i = 0; i < entries.Length; ++i)
            {
                var expected = expectedTimes[i];
                var beat = entries[i].GetProperty("semanticBeat").GetString()!;
                var track = entries[i].GetProperty("track").GetString()!;
                Check(Math.Abs(actions[i].ActivationIn - expected) < 0.05f && actions[i].TrackName == track,
                    $"M12SP1 mitigation #{i + 1} {track} ({beat}, schema v{schemaVersion}): expected {expected:F1}s, got {actions[i].ActivationIn:F3}s");
            }
        }

        f.Module.StateMachine.Reset();
        Check(f.Module.StateMachine.ActiveState == null, "M12 reset stops state machine cleanly");
    }
}
