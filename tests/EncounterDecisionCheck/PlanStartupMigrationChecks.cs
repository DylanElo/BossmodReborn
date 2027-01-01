using System.Text.Json.Nodes;
using BossMod;
using BossMod.Autorotation;

internal static partial class EncounterChecks
{
    // This test uses only synthetic temp stores; production config/plan files are never read.
    private static void CheckStartupPlanMigrationSafety()
    {
        const string knights = "BossMod.Endwalker.Ultimate.DSW1.DSW1";
        const string thordan = "BossMod.Endwalker.Ultimate.DSW2.DSW2";
        var type = BossModuleRegistry.FindByTypeName(knights)!.ModuleType;
        Check(type == BossModuleRegistry.FindByTypeName(thordan)!.ModuleType, "legacy DSR origins resolve same encounter");
        var dir = Directory.CreateTempSubdirectory("bmr-startup-migration-");
        try
        {
            JsonObject OldPlan(string origin, int level, string? value)
            {
                JsonObject modules = new();
                if (value != null)
                    modules["BossMod.Autorotation.ClassMCHUtility"] = new JsonObject
                    {
                        ["_defaults"] = new JsonObject { ["Tactician"] = value },
                        ["Tactician"] = new JsonArray(new JsonObject { ["Option"] = "Use88IfNotActive",
                            ["StateID"] = "0x00000000", ["TimeSinceActivation"] = 1f, ["WindowLength"] = 3f })
                    };
                return new()
                {
                    ["version"] = 1, // native converter must not overwrite legacy inputs on startup
                    ["payload"] = new JsonObject
                    {
                        ["Name"] = "synthetic", ["Encounter"] = origin, ["Class"] = "MCH", ["Level"] = level,
                        ["Executor"] = "RotationSolver", ["PhaseDurations"] = new JsonArray(126.8f, 41.6f),
                        ["Modules"] = modules, ["Targeting"] = new JsonArray(new JsonObject
                        {
                            ["StateID"] = "0x00000000", ["TimeSinceActivation"] = 1f,
                            ["WindowLength"] = 3f, ["Target"] = "Self"
                        })
                    }
                };
            }
            string Store(string name, int kLevel = 90, int tLevel = 90, string? kDefault = null, string? tDefault = null,
                bool malformedLaterBucket = false, bool missingLaterPlan = false)
            {
                var store = Path.Combine(dir.FullName, name, "plans");
                Directory.CreateDirectory(store);
                File.WriteAllText(Path.Combine(store, "knights.json"), OldPlan(knights, kLevel, kDefault).ToJsonString());
                File.WriteAllText(Path.Combine(store, "thordan.json"), OldPlan(thordan, tLevel, tDefault).ToJsonString());
                JsonObject Entry(string guid) => new() { ["MCH"] = new JsonObject { ["SelectedIndex"] = 0, ["Plans"] = new JsonArray(guid) } };
                JsonObject payload = new() { [knights] = Entry("knights"), [thordan] = Entry("thordan") };
                if (malformedLaterBucket)
                    payload["BossMod.Dawntrail.Savage.M09SVampFatale.M09SVampFatale"] =
                        new JsonObject { ["MCH"] = new JsonObject { ["SelectedIndex"] = "invalid", ["Plans"] = new JsonArray() } };
                if (missingLaterPlan)
                    payload["BossMod.Dawntrail.Savage.M09SVampFatale.M09SVampFatale"] = Entry("not-present");
                File.WriteAllText(store + ".manifest.json", new JsonObject { ["version"] = 0, ["payload"] = payload }.ToJsonString());
                return store;
            }
            PlanDatabase.PlanList Load(string store) => new PlanDatabase(store).GetPlans(type, Class.MCH);
            (string Knights, string Thordan) Originals(string store) =>
                (File.ReadAllText(Path.Combine(store, "knights.json")), File.ReadAllText(Path.Combine(store, "thordan.json")));
            int CountFiles(string store) => Directory.GetFiles(store).Length;

            // Compatible legacy pair: original files persist, selection/converted anchors and retry are stable.
            var positive = Store("compatible");
            var posOriginal = Originals(positive);
            var current = Load(positive);
            Check(current.Plans.Count == 3 && current.SelectedIndex == 2 && CountFiles(positive) == 3,
                "startup compatible DSR migration commits one selected combined plan");
            var chosen = current.Plans[current.SelectedIndex];
            Check(chosen.Executor == PlanExecutor.RotationSolver && chosen.Level == 90 && chosen.PhaseDurations.Count == 4,
                "compatible DSR selection preserves level/owner and both phase lengths");
            Check(chosen.Targeting.Count == 2 && chosen.Targeting[0].StateID == 0u && chosen.Targeting[1].StateID == 0x01000000u
                && chosen.Targeting.All(e => e.TimeSinceActivation == 1f && e.WindowLength == 3f),
                "compatible DSR migration keeps both anchor identities, offsets and windows");
            Check(!ReferenceEquals(chosen.Targeting[0].Value, current.Plans[0].Targeting[0].Value),
                "combined DSR targeting does not share mutable strategy value with original");
            var manifest = File.ReadAllText(positive + ".manifest.json");
            var again = Load(positive);
            Check(again.Plans.Count == 3 && again.SelectedIndex == 2 && again.Plans[again.SelectedIndex].Guid == chosen.Guid
                && File.ReadAllText(positive + ".manifest.json") == manifest && CountFiles(positive) == 3,
                "startup compatible DSR migration is idempotent");
            Check(Originals(positive) == posOriginal, "startup preserves legacy source-plan bytes even after a successful combine");

            var diffLevel = Store("different-level", 90, 100);
            var levelOriginal = Originals(diffLevel);
            var level = Load(diffLevel);
            Check(level.Plans.Count == 2 && level.SelectedIndex == -1 && CountFiles(diffLevel) == 2 && Originals(diffLevel) == levelOriginal,
                "startup different DSR levels preserve both without selecting or modifying either");
            Check(Load(diffLevel).SelectedIndex == -1 && CountFiles(diffLevel) == 2, "incompatible DSR selection remains unset after reload");

            // Independent of game data: real production compatibility method must reject changed defaults
            // and module presence; do not rely solely on actual registry initialization.
            var k = new Plan("synthetic", type) { Class = Class.MCH, Level = 90, Executor = PlanExecutor.RotationSolver,
                PhaseDurations = [126.8f, 41.6f] };
            var t = new Plan("synthetic", type) { Class = Class.MCH, Level = 90, Executor = PlanExecutor.RotationSolver,
                PhaseDurations = [126.8f, 41.6f, 80f] };
            k.Modules.Add(new(typeof(Plan), null!, null!, [[]], [new StrategyValueTrack { Option = 1 }]));
            t.Modules.Add(new(typeof(Plan), null!, null!, [[]], [new StrategyValueTrack { Option = 0 }]));
            Check(!PlanMigration.CanCombine(k, t), "different default values prohibit DSR combination");
            t.Modules[0].Defaults[0] = new StrategyValueTrack { Option = 1 };
            Check(PlanMigration.CanCombine(k, t), "identical defaults/levels/modules allow DSR combination");
            t.Modules.Clear();
            Check(!PlanMigration.CanCombine(k, t), "unmatched module presence prohibits implicit whole-fight defaults");

            if (Service.LuminaGameData != null)
            {
                var different = Store("different-default", kDefault: "Use88IfNotActive", tDefault: "None");
                var old = Originals(different);
                var diff = Load(different);
                Check(diff.Plans.Count == 2 && diff.SelectedIndex == -1 && CountFiles(different) == 2 && Originals(different) == old,
                    "native registry different DSR defaults preserve both without selecting");
                var same = Store("same-default", kDefault: "None", tDefault: "None");
                var sameList = Load(same);
                Check(sameList.Plans.Count == 3 && sameList.SelectedIndex == 2
                    && sameList.Plans[sameList.SelectedIndex].Modules.Count > 0,
                    "native registry compatible DSR default control retains utility module");
                var lost = Store("unknown-default", kDefault: "NotAnOption", tDefault: "None");
                var lostManifest = File.ReadAllText(lost + ".manifest.json");
                var lostOld = Originals(lost);
                var lostList = Load(lost);
                Check(lostList.Plans.Count == 2 && lostList.SelectedIndex == -1 && CountFiles(lost) == 2
                    && File.ReadAllText(lost + ".manifest.json") == lostManifest && Originals(lost) == lostOld,
                    "unrecognized authored default blocks startup rewrite and auto-selection");
            }
            else Console.WriteLine("NOTE native registry DSR utility-default store tests require actual game data; pure default controls ran");

            var locked = Store("manifest-lock");
            var lockedManifest = File.ReadAllText(locked + ".manifest.json");
            var lockedOld = Originals(locked);
            PlanDatabase.PlanList failed;
            using (var hold = File.Open(locked + ".manifest.json", FileMode.Open, FileAccess.Read, FileShare.Read))
                failed = Load(locked);
            Check(failed.Plans.Count == 2 && failed.SelectedIndex == -1 && CountFiles(locked) == 2,
                "denied manifest replacement rolls back new startup plan and selection");
            Check(File.ReadAllText(locked + ".manifest.json") == lockedManifest && Originals(locked) == lockedOld,
                "denied manifest replacement leaves original manifest and plans intact");
            var recovered = Load(locked);
            Check(recovered.Plans.Count == 3 && recovered.SelectedIndex == 2 && CountFiles(locked) == 3,
                "retry after denied manifest replacement creates exactly one combined plan");
            Check(Load(locked).Plans.Count == 3 && CountFiles(locked) == 3, "retry is idempotent with no orphan or duplicate");

            foreach (var (path, reason) in new[] { (Store("malformed-later-bucket", malformedLaterBucket: true), "malformed"),
                    (Store("missing-later-plan", missingLaterPlan: true), "missing plan") })
            {
                var oldManifest = File.ReadAllText(path + ".manifest.json");
                var oldPlans = Originals(path);
                var partial = Load(path);
                Check(partial.Plans.Count == 2 && partial.SelectedIndex == -1 && CountFiles(path) == 2
                    && File.ReadAllText(path + ".manifest.json") == oldManifest && Originals(path) == oldPlans,
                    $"later {reason} in manifest prevents partial startup commit and leaves source originals intact");
            }
        }
        finally { dir.Delete(true); }
    }
}
