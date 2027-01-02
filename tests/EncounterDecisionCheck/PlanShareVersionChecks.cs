using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using BossMod;
using BossMod.Autorotation;

internal static partial class EncounterChecks
{
    private static void CheckPlanShareVersionValidation()
    {
        var fixtureType = BossModuleRegistry.RegisteredModules.Values.Single(x => x.ModuleType.Name == "FRU").ModuleType;
        var good = new Plan("test", fixtureType) { Class = Class.MCH, Level = 100, Executor = PlanExecutor.RotationSolver };
        var payload = JsonNode.Parse(PlanShare.EncodeJson(good))!;
        string Envelope(int version, JsonNode plan) => new JsonObject { ["version"] = version, ["payload"] = plan.DeepClone() }.ToJsonString();
        string Compressed(string text)
        {
            using var output = new MemoryStream();
            using (var writer = new DeflateStream(output, CompressionLevel.SmallestSize, true))
                writer.Write(Encoding.UTF8.GetBytes(text));
            return PlanShare.Prefix + Convert.ToBase64String(output.ToArray());
        }
        foreach (var compressed in new[] { false, true })
        {
            string Input(string text) => compressed ? Compressed(text) : text;
            var label = compressed ? "compressed" : "plain";
            var raw = PlanShare.Decode(Input(payload.ToJsonString()), out _);
            Check(raw != null && raw.Encounter == good.Encounter && raw.Class == good.Class && raw.Level == good.Level && raw.Executor == good.Executor,
                $"{label} current raw plan preserves encounter, class, level and owner");
            for (var version = PlanConverter.Schema.MinSupportedVersion; version <= PlanConverter.Schema.CurrentVersion; ++version)
            {
                var plan = PlanShare.Decode(Input(Envelope(version, payload)), out _);
                Check(plan != null && plan.Encounter == good.Encounter && plan.Executor == good.Executor,
                    $"{label} supported clipboard plan v{version} remains readable");
            }
            foreach (var version in new[] { int.MinValue, PlanConverter.Schema.MinSupportedVersion - 1, PlanConverter.Schema.CurrentVersion + 1, int.MaxValue })
                Check(PlanShare.Decode(Input(Envelope(version, payload)), out var error) == null && error.Contains("outside the supported range", StringComparison.Ordinal),
                    $"{label} unsupported clipboard plan v{version} rejected before conversion");
            var badModule = payload.DeepClone();
            badModule["Modules"]!["Unknown.Module"] = new JsonObject();
            // The generated rotation registry needs game data. Do not confuse a
            // registry initialization failure with successful authored-module validation.
            if (Service.LuminaGameData != null)
                Check(PlanShare.Decode(Input(badModule.ToJsonString()), out var moduleError) == null && moduleError.Contains("unrecognized or incomplete", StringComparison.Ordinal),
                    $"{label} clipboard unknown authored module cannot silently disappear");
            else
                Console.WriteLine($"NOTE {label} unknown-module semantic validation requires the mandatory game-data profile");
            var baseJson = payload.ToJsonString();
            foreach (var (caseName, replaced) in new (string, string)[]
            {
                ("infinite phase", baseJson.Replace("\"PhaseDurations\":[]", "\"PhaseDurations\":[1e999]")),
                ("wrapped class", baseJson.Replace("\"Class\":\"MCH\"", "\"Class\":\"287\"")),
                ("zero level", baseJson.Replace("\"Level\":100", "\"Level\":0")),
                ("wrapped waymark", baseJson.Replace("\"Targeting\":[]", "\"Targeting\":[{\"StateID\":\"0x00000000\",\"TimeSinceActivation\":0,\"WindowLength\":1,\"Target\":\"PointWaymark\",\"TargetParam\":256}]"))
            })
            {
                Check(replaced != baseJson && PlanShare.Decode(Input(replaced), out var reason) == null && reason.Length > 0,
                    $"{label} malformed authored {caseName} rejected in real encounter registry");
            }
            var badOwner = payload.DeepClone();
            badOwner["Executor"] = "UnknownOwner";
            Check(PlanShare.Decode(Input(Envelope(PlanConverter.Schema.CurrentVersion, badOwner)), out var ownerError) == null && ownerError.Contains("unrecognized or incomplete", StringComparison.Ordinal),
                $"{label} clipboard invalid owner cannot silently become Automatic");
            Check(PlanShare.Decode(Input("{}"), out var badError) == null && badError.Contains("doesn't contain", StringComparison.Ordinal),
                $"{label} non-plan input remains rejected");
        }

        // A large plan-shaped payload with only harmless trailing JSON whitespace:
        // the boundary tests do not allocate a huge encounter or execute a plan.
        const int limit = 16 * 1024 * 1024;
        var valid = payload.ToJsonString();
        var exactly = valid + new string(' ', limit - valid.Length);
        var beyond = exactly + " ";
        Check(PlanShare.Decode(exactly, out _) != null, "raw plan exactly at import size limit remains readable");
        Check(PlanShare.Decode(beyond, out var rawError) == null && rawError.Contains("size limit", StringComparison.Ordinal),
            "raw plan beyond import size limit rejected before parse");
        Check(PlanShare.Decode(Compressed(exactly), out _) != null, "compressed plan exactly at expanded size limit remains readable");
        Check(PlanShare.Decode(Compressed(beyond), out var expandedError) == null && expandedError.Contains("size limit", StringComparison.Ordinal),
            "small compressed plan with excessive expansion rejected during streaming");
        Check(PlanShare.Decode(PlanShare.Prefix + new string('A', limit), out var compressedError) == null && compressedError.Contains("size limit", StringComparison.Ordinal),
            "oversized encoded input rejected before base64 decode");
    }
}
