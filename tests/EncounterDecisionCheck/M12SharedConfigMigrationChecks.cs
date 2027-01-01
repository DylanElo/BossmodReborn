using System.Text.Json.Nodes;
using BossMod;
using BossMod.Autorotation;
using S2 = BossMod.Dawntrail.Savage.M12SLindwurm;

internal static partial class EncounterChecks
{
    // Synthetic files only. Never read installed settings, profiles or plans in this check.
    private static void CheckM12SharedConfigMigration()
    {
        void Load(string nodes, Action<ConfigRoot, S2.M12SLindwurmConfig> check)
        {
            var dir = Directory.CreateTempSubdirectory("bmr-m12-config-");
            try
            {
                var file = new FileInfo(Path.Combine(dir.FullName, "synthetic.json"));
                File.WriteAllText(file.FullName, "{\"Format\":1,\"Nodes\":" + nodes + ",\"Profiles\":{}}");
                var root = new ConfigRoot();
                root.Initialize();
                root.LoadFromFile(file);
                check(root, root.Get<S2.M12SLindwurmConfig>());
                root.Flush();
            }
            finally { dir.Delete(true); }
        }

        Load("""
            {"encounter.m12s2lindwurm":{"Version":1,"Values":{
                "Rep1Strategy":"Static","Rep2Strategy":"Ushiko",
                "Rep3Roles":["Defam2","Stack4","Defam1","Stack1","Defam4","Stack2","Defam3","Stack3"],
                "ShowLindwurmsPortentHints":false}}}
            """, (root, cfg) =>
        {
            Check(!cfg.UseWTFDIG && !cfg.UseP2WTFDIG, "split V1 P2 opt-in remains off without a P1 node");
            Check(cfg.Replication1 == S2.M12SLindwurmConfig.Replication1Strategy.Static, "split V1 Rep1 preserved");
            Check(cfg.Replication2 == S2.Replication2Strategy.Ushiko && cfg.GetReplication2().RelativeNorth == S2.Clockspot.E, "split V1 JP strategy retained at east marker");
            Check(cfg.GetReplication3().Roles.Select(r => r.ToString()).SequenceEqual(new[] { "Defam2","Stack4","Defam1","Stack1","Defam4","Stack2","Defam3","Stack3" }),
                "split V1 custom role order retained");
            Check(!cfg.ShowLindwurmsPortentHints, "split V1 positional hint preference retained");
            Check(root.SetTransient(["encounter.m12s2lindwurm", "UseWTFDIG", "true"]).Count == 0 && cfg.UseP2WTFDIG && !cfg.UseWTFDIG,
                "former P2 setting path toggles P2 only");
        });

        Load("""
            {"encounter.m12slindwurm":{"Version":1,"Values":{"UseWTFDIG":true,"WTFDIGMortalSlayer":1}},
             "encounter.m12s2lindwurm":{"Version":1,"Values":{"UseWTFDIG":false,"Rep2Strategy":"Ushiko"}}}
            """, (_, cfg) =>
        {
            Check(cfg.UseWTFDIG && !cfg.UseP2WTFDIG, "split P1 enabled, P2 disabled stays independent");
            Check(cfg.Mortal == S2.M12SLindwurmConfig.WTFDIGMortal.Toxic, "legacy numeric Mortal Slayer choice retains actual meaning");
            Check(cfg.Replication2 == S2.Replication2Strategy.Ushiko, "P1 opt-in cannot replace P2 JP strategy");
        });
        Load("""
            {"encounter.m12s2lindwurm":{"Version":1,"Values":{"UseWTFDIG":true}}}
            """, (_, cfg) =>
        {
            Check(!cfg.UseWTFDIG && cfg.UseP2WTFDIG, "split P2 enabled, P1 default disabled stays independent");
            Check(cfg.Replication1 == S2.M12SLindwurmConfig.Replication1Strategy.CloneRelative
                && cfg.Replication2 == S2.Replication2Strategy.DN && cfg.Idyllic == S2.M12SLindwurmConfig.IdyllicStrategy.DN,
                "enabled split defaults do not silently switch to new unified presets");
        });
        Load("""
            {"encounter.m12s2lindwurm":{"Version":1,"Values":{"UseWTFDIG":true,"Rep2Strategy":3,"WTFDIGIdyllic":5}},
             "encounter.m12slindwurm":{"Version":1,"Values":{"UseWTFDIG":true}}}
            """, (_, cfg) =>
        {
            Check(cfg.UseWTFDIG && cfg.UseP2WTFDIG, "both split opt-ins retained regardless of node order");
            Check(cfg.Replication2 == S2.Replication2Strategy.Ushiko && cfg.Idyllic == S2.M12SLindwurmConfig.IdyllicStrategy.EmergencyMeeting,
                "legacy numeric Ushiko and Emergency Meeting retained");
        });
        Load("""
            {"encounter.m12slindwurm":{"Version":2,"Values":{"UseWTFDIG":true,"WTFDIGReplication1Strategy":"Static",
                "WTFDIGReplication2Strategy":"BananaCodex","WTFDIGIdyllic":"CaroUptime"}}}
            """, (_, cfg) =>
        {
            Check(cfg.UseWTFDIG && cfg.UseP2WTFDIG, "upstream unified V2 opt-in retained in both phases");
            Check(cfg.Replication1 == S2.M12SLindwurmConfig.Replication1Strategy.Static && cfg.Replication2 == S2.Replication2Strategy.BananaCodex
                && cfg.Idyllic == S2.M12SLindwurmConfig.IdyllicStrategy.CaroUptime, "upstream unified V2 explicit presets retained");
        });
    }

    private static void CheckRenamedPlanSelection()
    {
        const string oldP2 = "BossMod.Dawntrail.Savage.M12S2Lindwurm.M12S2TheLindwurm";
        var type = typeof(S2.M12S2TheLindwurm);
        var currentP2 = type.FullName!;
        Check(BossModuleRegistry.FindByTypeName(oldP2)?.ModuleType == type, "legacy P2 encounter alias resolves exact renamed module");
        Check(!PlanMigration.AreComplementaryDSR(oldP2, currentP2), "renamed P2 aliases are not complementary phases");
        Check(PlanMigration.AreComplementaryDSR(PlanMigration.FormerDSRKnights, PlanMigration.FormerDSRThordan),
            "only complementary original DSR origins are eligible for combine");

        using var f = LindwurmFixture();
        var state = f.Module.StateMachine.Phases[0].InitialState.ID;
        var dir = Directory.CreateTempSubdirectory("bmr-m12-plans-");
        try
        {
            var store = Path.Combine(dir.FullName, "plans");
            Directory.CreateDirectory(store);
            JsonObject PlanFile(string encounter, string owner) => new()
            {
                ["version"] = PlanConverter.Schema.CurrentVersion,
                ["payload"] = new JsonObject
                {
                    ["Name"] = "synthetic", ["Encounter"] = encounter, ["Class"] = "MCH", ["Level"] = 100,
                    ["Executor"] = owner, ["PhaseDurations"] = new JsonArray(600f), ["Modules"] = new JsonObject(),
                    ["Targeting"] = new JsonArray(new JsonObject { ["StateID"] = $"0x{state:X8}", ["TimeSinceActivation"] = .5f, ["WindowLength"] = 3f })
                }
            };
            static JsonObject Selected(string id) => new() { ["MCH"] = new JsonObject { ["SelectedIndex"] = 0, ["Plans"] = new JsonArray(id) } };
            void Manifest(bool duplicate)
            {
                var payload = new JsonObject { [oldP2] = Selected("old") };
                if (duplicate) payload[currentP2] = Selected("new");
                File.WriteAllText(store + ".manifest.json", new JsonObject { ["version"] = 0, ["payload"] = payload }.ToJsonString());
            }
            File.WriteAllText(Path.Combine(store, "old.json"), PlanFile(oldP2, "RotationSolver").ToJsonString());
            Manifest(false);
            var existing = new PlanDatabase(store).GetPlans(type, Class.MCH);
            Check(existing.SelectedIndex == 0 && existing.Plans.Count == 1 && existing.Plans[0].Executor == PlanExecutor.RotationSolver,
                "single selected legacy P2 plan remains selected with unchanged owner");
            Check(existing.Plans[0].Targeting[0].StateID == state && existing.Plans[0].Targeting[0].TimeSinceActivation == .5f
                && existing.Plans[0].Targeting[0].WindowLength == 3f, "renamed P2 plan anchor/offset/window unchanged");

            File.WriteAllText(Path.Combine(store, "new.json"), PlanFile(currentP2, "BossMod").ToJsonString());
            Manifest(true);
            var aliases = new PlanDatabase(store).GetPlans(type, Class.MCH);
            Check(aliases.Plans.Count == 2 && aliases.SelectedIndex == -1 && Directory.GetFiles(store, "*.json").Length == 2,
                "competing selected aliases preserve both original plans and never invent a combined plan");
            Check(aliases.Plans.Any(p => p.Executor == PlanExecutor.RotationSolver) && aliases.Plans.Any(p => p.Executor == PlanExecutor.BossMod),
                "competing aliases preserve explicit executors");
        }
        finally { dir.Delete(true); }
    }
}
