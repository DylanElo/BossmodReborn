using System.Text.Json;
using System.Text.Json.Nodes;

namespace BossMod.Dawntrail.Savage.M12SLindwurm;

static class M12SLindwurmConfigMigration
{
    private const string FormerP2Config = "BossMod.Dawntrail.Savage.M12S2Lindwurm.M12S2LindwurmConfig";

    // Stable V1 stored independent phase configurations. Preserve which phase actually opted in.
    public static JsonNode Run(JsonNode node, int originalVersion, bool formerKey)
    {
        if (node["Values"] is JsonObject values)
        {
            if (formerKey)
                MoveSplitP2(values);
            else
                KeepSplitP1(values);
        }
        return node;
    }

    // Upstream V2 introduced a single toggle. Preserve that exact unified opt-in if a V2 config
    // is imported, but never copy a split V1 P1 toggle over the independently migrated P2 choice.
    public static JsonNode RunUnifiedV2(JsonNode node, int originalVersion, bool formerKey)
    {
        if (originalVersion == 2 && node["Values"] is JsonObject values && !values.ContainsKey(nameof(M12SLindwurmConfig.UseP2WTFDIG)))
            values[nameof(M12SLindwurmConfig.UseP2WTFDIG)] = Enabled(values, nameof(M12SLindwurmConfig.UseWTFDIG));
        return node;
    }

    public static void MergePhases(JsonObject payload)
    {
        var key = typeof(M12SLindwurmConfig).FullName!;
        if (payload[key] is JsonObject current)
            KeepSplitP1(current);
        if (!payload.TryRemoveNode(FormerP2Config, out var former) || former is not JsonObject values)
            return;

        MoveSplitP2(values);
        var merged = (payload[key] ??= new JsonObject()).AsObject();
        foreach (var (name, value) in values)
            if (!merged.ContainsKey(name))
                merged[name] = value?.DeepClone();
    }

    private static bool Enabled(JsonObject values, string name) => values[name]?.GetValueKind() == JsonValueKind.True;

    private static void KeepSplitP1(JsonObject values)
    {
        // The new enums insert "Default" at index zero. Older numeric choices must retain
        // their semantic label rather than adopting the new ordinal.
        var mortal = nameof(M12SLindwurmConfig.WTFDIGMortalSlayer);
        NormalizeLegacyEnum(values, mortal, ["Roles", "Toxic"]);
        if (Enabled(values, nameof(M12SLindwurmConfig.UseWTFDIG)) && !values.ContainsKey(mortal))
            values[mortal] = nameof(M12SLindwurmConfig.WTFDIGMortal.Roles);
    }

    private static void MoveSplitP2(JsonObject values)
    {
        var enabled = Enabled(values, nameof(M12SLindwurmConfig.UseWTFDIG));
        values[nameof(M12SLindwurmConfig.UseP2WTFDIG)] = enabled;
        values.Remove(nameof(M12SLindwurmConfig.UseWTFDIG));

        var rep1 = nameof(M12SLindwurmConfig.Rep1Strategy);
        var rep2 = nameof(M12SLindwurmConfig.Rep2Strategy);
        var idyllic = nameof(M12SLindwurmConfig.WTFDIGIdyllic);
        NormalizeLegacyEnum(values, rep1, ["CloneRelative", "DN", "Static", "Caro", "BananaCodex"]);
        NormalizeLegacyEnum(values, rep2, ["DN", "BananaCodex", "CloneZone", "Ushiko"]);
        NormalizeLegacyEnum(values, idyllic, ["DN", "DNUptime", "Cozy", "Caro", "CaroUptime", "EmergencyMeeting"]);
        if (enabled && !values.ContainsKey(idyllic))
            values[idyllic] = nameof(M12SLindwurmConfig.IdyllicStrategy.DN);

        Keep(rep1, nameof(M12SLindwurmConfig.WTFDIGReplication1Strategy), nameof(M12SLindwurmConfig.Replication1Strategy.CloneRelative));
        Keep(rep2, nameof(M12SLindwurmConfig.WTFDIGReplication2Strategy), nameof(Replication2Strategy.DN));

        void Keep(string from, string to, string unchanged)
        {
            var chosen = values[from] is JsonValue value && value.TryGetValue(out string? name) && name != null ? name : unchanged;
            // Split V1 used the direct Rep1/Rep2 settings even with WTFDIG enabled.
            if ((enabled || chosen != unchanged) && !values.ContainsKey(to))
                values[to] = chosen;
        }
    }

    private static void NormalizeLegacyEnum(JsonObject values, string field, string[] oldNames)
    {
        if (values[field] is JsonValue value && value.TryGetValue<int>(out var ordinal) && (uint)ordinal < (uint)oldNames.Length)
            values[field] = oldNames[ordinal];
    }
}
