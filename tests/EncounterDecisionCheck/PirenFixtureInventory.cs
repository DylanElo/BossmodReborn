using System.Text.Json;

// Fixture inventory only. This describes the checked-in shared oracle's input
// domain; it does not derive expected soaker positions from BMR itself.
internal static class PirenFixtureInventory
{
    private static readonly string[] Roles = ["MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4"];
    private static readonly string[] Presets = ["yan_pilen_priority", "yan_pilen_south_adjust"];
    private static readonly string[] OtherMarkers = ["cone", "circle"];

    private static void Require(bool condition, string reason)
    {
        if (!condition)
            throw new InvalidDataException(reason);
    }

    private static string Vector(string supportStack, string dpsStack, string supportOther, string dpsOther)
    {
        Require(Roles.Take(4).Contains(supportStack) && Roles.Skip(4).Contains(dpsStack)
            && OtherMarkers.Contains(supportOther) && OtherMarkers.Contains(dpsOther)
            && supportOther != dpsOther, "invalid initial metadata");
        return string.Join(",", Roles.Select((role, slot) =>
            role == supportStack || role == dpsStack ? "stack" : slot < 4 ? supportOther : dpsOther));
    }

    private static string MetadataVector(JsonElement row) => Vector(
        row.GetProperty("supportStack").GetString()!, row.GetProperty("dpsStack").GetString()!,
        row.GetProperty("supportOtherMarker").GetString()!, row.GetProperty("dpsOtherMarker").GetString()!);

    private static Dictionary<string, string> MarkerMap(JsonElement obj, int count)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in obj.EnumerateObject())
        {
            var marker = property.Value.GetString();
            Require(Roles.Contains(property.Name) && (marker is "stack" or "cone" or "circle")
                && map.TryAdd(property.Name, marker!), "invalid or duplicate role marker");
        }
        Require(map.Count == count, "wrong role marker count");
        return map;
    }

    // A repeated role is masked by the production-side OR aggregation; fail it
    // explicitly here without changing or independently asserting the positions.
    private static void SoakerInventory(JsonElement expected)
    {
        foreach (var preset in Presets)
        {
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (var tower in new[] { "SW", "SE" })
            {
                var roles = expected.GetProperty(preset).GetProperty(tower);
                foreach (var member in roles.EnumerateArray())
                {
                    var role = member.GetProperty("role").GetString();
                    Require(role != null && Roles.Contains(role) && seen.Add(role),
                        "invalid or duplicate soaker role");
                }
                Require(roles.GetArrayLength() == 2, "wrong soaker count");
            }
        }
    }

    internal static void Validate(JsonElement root)
    {
        Require(root.GetProperty("schemaVersion").GetString() == "1.0.0"
            && root.GetProperty("encounter").GetString() == "DMU_P2_Forsaken", "unsupported fixture schema");
        Require(root.GetProperty("roles").GetProperty("order").EnumerateArray()
            .Select(role => role.GetString()).SequenceEqual(Roles), "unsupported fixture role order");

        HashSet<string> expected = new(StringComparer.Ordinal);
        foreach (var support in Roles.Take(4))
            foreach (var dps in Roles.Skip(4))
                foreach (var marker in OtherMarkers)
                    expected.Add(Vector(support, dps, marker, marker == "cone" ? "circle" : "cone"));

        var rows = root.GetProperty("initialStates32");
        Require(rows.GetArrayLength() == expected.Count, "wrong initial count");
        HashSet<string> ids = new(StringComparer.Ordinal);
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var row in rows.EnumerateArray())
        {
            var id = row.GetProperty("id").GetString();
            Require(!string.IsNullOrWhiteSpace(id) && ids.Add(id), "duplicate initial ID");
            var map = MarkerMap(row.GetProperty("initialDebuffs"), Roles.Length);
            var vector = string.Join(",", Roles.Select(role => map[role]));
            Require(vector == MetadataVector(row), "initial metadata does not match debuffs");
            Require(expected.Contains(vector), "unexpected initial role vector");
            Require(seen.Add(vector), "duplicate initial role vector");
            SoakerInventory(row.GetProperty("set1Expected"));
        }
        Require(seen.SetEquals(expected), "missing initial role vector");

        var trace = root.GetProperty("divergingFullTrace8Sets");
        _ = MetadataVector(trace.GetProperty("initial"));
        var steps = trace.GetProperty("steps").EnumerateArray().ToArray();
        Require(steps.Select(step => step.GetProperty("set").GetInt32()).SequenceEqual(Enumerable.Range(1, 9)),
            "trace waves must be 1..9 in order");
        for (int i = 0; i < 8; ++i)
        {
            _ = MarkerMap(steps[i].GetProperty("debuffs"), 4);
            SoakerInventory(steps[i]);
        }

        // Wave 9 describes unresolved follow-up metadata only. The native
        // fixture runner evaluates waves 1..8, not this metadata.
        Require(steps[8].TryGetProperty("unresolved", out _), "missing unresolved wave 9 metadata");
        HashSet<string> handoffRoles = new(StringComparer.Ordinal);
        HashSet<string> handoffSigns = new(StringComparer.Ordinal);
        foreach (var mark in steps[7].GetProperty("handoffSigns").EnumerateObject())
        {
            var sign = mark.Value.GetString();
            Require(sign != null && Roles.Contains(mark.Name) && handoffRoles.Add(mark.Name) && handoffSigns.Add(sign),
                "invalid handoff sign inventory");
        }
        Require(handoffSigns.SetEquals(new[] { "bind1", "ignore1", "bind2", "ignore2" }), "invalid handoff sign inventory");
    }
}
