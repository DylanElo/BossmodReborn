using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BossMod.Autorotation;

public static class PlanShare
{
    public const string Prefix = "BMRPLAN1:";

    // Limit both the clipboard text and decompressed JSON, before deserializing.
    // Measured in UTF-16 characters; large enough for ordinary plan files.
    private const int ImportCharacterLimit = 16 * 1024 * 1024;

    public static string EncodeJson(Plan plan) => JsonSerializer.Serialize(plan, Serialization.BuildSerializationOptions());

    public static string Encode(Plan plan)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(plan, Serialization.BuildSerializationOptions());
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.SmallestSize, true))
        {
            deflate.Write(json);
        }
        return Prefix + Convert.ToBase64String(output.ToArray());
    }

    public static bool LooksLikePlan(string text)
    {
        var trimmed = text.TrimStart();
        return trimmed.StartsWith(Prefix, StringComparison.Ordinal) || trimmed.StartsWith('{') && trimmed.Contains("\"Encounter\"", StringComparison.Ordinal);
    }

    public static Plan? Decode(string text, out string error)
    {
        error = "";
        try
        {
            if (text.Length > ImportCharacterLimit)
                throw new InvalidDataException("Encoded plan exceeds the import size limit.");

            var trimmed = text.Trim();
            string json;
            if (trimmed.StartsWith(Prefix, StringComparison.Ordinal))
            {
                var bytes = Convert.FromBase64String(trimmed[Prefix.Length..]);
                using var input = new DeflateStream(new MemoryStream(bytes), CompressionMode.Decompress);
                using var reader = new StreamReader(input);
                var expanded = new StringBuilder();
                var buffer = new char[4096];
                int count;
                while ((count = reader.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (expanded.Length > ImportCharacterLimit - count)
                        throw new InvalidDataException("Expanded plan exceeds the import size limit.");
                    expanded.Append(buffer, 0, count);
                }
                json = expanded.ToString();
            }
            else
            {
                json = trimmed;
            }

            var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var version = PlanConverter.Schema.CurrentVersion;
            if (node is JsonObject root && root.TryGetPropertyValue("payload", out var payload) && payload != null)
            {
                version = root.TryGetPropertyValue("version", out var jv) && jv != null ? jv.GetValue<int>() : 0;
                node = payload.DeepClone();
            }
            if (node is not JsonObject obj || !obj.ContainsKey(nameof(Plan.Encounter)))
            {
                error = "The clipboard doesn't contain a cooldown plan.";
                return null;
            }

            if (version < PlanConverter.Schema.MinSupportedVersion || version > PlanConverter.Schema.CurrentVersion)
            {
                error = $"The clipboard plan version {version} is outside the supported range {PlanConverter.Schema.MinSupportedVersion}-{PlanConverter.Schema.CurrentVersion}.";
                return null;
            }

            var finfo = new FileInfo("<clipboard>");
            var converters = PlanConverter.Schema.Converters;
            for (var i = version - PlanConverter.Schema.MinSupportedVersion; i < converters.Count; ++i)
            {
                node = converters[i](node, version, finfo);
            }

            ValidateAuthoredInput(node!.AsObject());
            var plan = node.Deserialize<Plan>(Serialization.BuildSerializationOptions());
            if (plan == null)
            {
                error = "The plan is for an encounter that isn't supported.";
                return null;
            }
            if (plan.IncompleteMigrationInput)
            {
                error = "The clipboard plan contains unrecognized or incomplete authored settings; no partial plan was imported.";
                return null;
            }
            ValidateDecodedPlan(plan);
            plan.Guid = Guid.NewGuid().ToString();
            return plan;
        }
        catch (Exception ex)
        {
            error = $"Couldn't read the plan: {ex.Message}";
            return null;
        }
    }
    // Check raw enums before the generated parser can truncate numbers.
    // Only inspect fields understood by the actual converter. Opaque fields
    // and existing persisted plans keep their prior behavior.
    private static void ValidateAuthoredInput(JsonObject plan)
    {
        var cls = ReadEnum<Class>(plan[nameof(Plan.Class)]!);
        if (cls.GetRole() == Role.None || plan[nameof(Plan.Level)]!.GetValue<int>() <= 0)
            throw new InvalidDataException("Invalid combat class or level.");
        foreach (var module in plan[nameof(Plan.Modules)]!.AsObject())
        {
            var type = RotationModuleRegistry.FindType(module.Key);
            if (type == null || !RotationModuleRegistry.Modules.TryGetValue(type, out var md))
                continue; // the converter rejects unknown authored modules
            foreach (var track in module.Value!.AsObject())
            {
                // Only track entries deserialize target fields; scalars and
                // default option names have their own existing representation.
                if (md.Definition.Configs.Find(c => c.InternalName == track.Key) is StrategyConfigTrack)
                    foreach (var entry in track.Value!.AsArray())
                        ValidateTargetName(entry!.AsObject());
            }
        }
        foreach (var entry in plan[nameof(Plan.Targeting)]!.AsArray())
            ValidateTargetName(entry!.AsObject());
    }

    private static void ValidateTargetName(JsonObject entry)
    {
        if (entry.TryGetPropertyValue(nameof(StrategyValueTrack.Target), out var authoredTarget))
            ReadEnum<StrategyTarget>(authoredTarget!);
    }

    // Check values actually decoded by the production converter, including
    // upgraded phase timings and scalar defaults. Finite negative pre-pull
    // offsets and zero-length authored windows remain legal.
    private static void ValidateDecodedPlan(Plan plan)
    {
        foreach (var phase in plan.PhaseDurations)
            RequireFinite(phase, "phase duration", nonnegative: true);
        foreach (var module in plan.Modules)
        {
            foreach (var value in module.Defaults)
                ValidateValue(value);
            foreach (var track in module.Tracks)
                foreach (var entry in track)
                    ValidateEntry(entry);
        }
        foreach (var entry in plan.Targeting)
            ValidateEntry(entry);
    }

    private static void ValidateEntry(Plan.Entry entry)
    {
        RequireFinite(entry.TimeSinceActivation, "start offset");
        RequireFinite(entry.WindowLength, "window length", nonnegative: true);
        ValidateValue(entry.Value);
    }

    private static void ValidateValue(StrategyValue value)
    {
        if (value is StrategyValueFloat scalar)
            RequireFinite(scalar.Value, "scalar value");
        if (value is not StrategyValueTrack track)
            return;
        // NaN is the internal sentinel for an omitted priority override.
        if (!float.IsNaN(track.PriorityOverride))
            RequireFinite(track.PriorityOverride, "priority override");
        RequireFinite(track.Offset1, "first target offset");
        RequireFinite(track.Offset2, "second target offset");
        var param = track.TargetParam;
        const StrategyPartyFiltering knownFilters = StrategyPartyFiltering.IncludeSelf | StrategyPartyFiltering.ExcludeTanks
            | StrategyPartyFiltering.ExcludeHealers | StrategyPartyFiltering.ExcludeMelee | StrategyPartyFiltering.ExcludeRanged
            | StrategyPartyFiltering.ExcludeNoPredictedDamage;
        var valid = track.Target switch
        {
            StrategyTarget.Count => false,
            StrategyTarget.PartyByAssignment => (uint)param < (uint)PartyRolesConfig.Assignment.Unassigned,
            StrategyTarget.PartyWithLowestHP or StrategyTarget.PartyByFilter => ((StrategyPartyFiltering)param & ~knownFilters) == 0,
            StrategyTarget.EnemyWithHighestPriority => Enum.IsDefined((StrategyEnemySelection)param),
            StrategyTarget.PointWaymark => (uint)param < (uint)Waymark.Count,
            // OID is encoded by the existing signed int field, then interpreted
            // as uint at resolution. Do not reject its high-bit representation.
            _ => true
        };
        if (!valid)
            throw new InvalidDataException("Invalid target or target parameter.");
    }

    private static T ReadEnum<T>(JsonNode value) where T : struct, Enum
    {
        var name = value.GetValue<string>();
        if (name.Contains(',') || !Enum.TryParse<T>(name, out var parsed) || !Enum.IsDefined(parsed))
            throw new InvalidDataException($"Invalid {typeof(T).Name} '{name}'.");
        return parsed;
    }

    private static void RequireFinite(float number, string name, bool nonnegative = false)
    {
        if (!float.IsFinite(number) || nonnegative && number < 0)
            throw new InvalidDataException($"Invalid {name}: expected a finite{(nonnegative ? " nonnegative" : "")} number.");
    }
}
