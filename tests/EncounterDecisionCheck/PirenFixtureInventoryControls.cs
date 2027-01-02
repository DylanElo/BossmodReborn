using System.Text.Json;
using System.Text.Json.Nodes;

internal static class PirenFixtureInventoryControls
{
    internal static void Run(JsonElement fixture, Action<bool, string> check)
    {
        // Parse from the actual fixture once per mutation. None of the source bytes are modified.
        PirenFixtureInventory.Validate(fixture);
        check(true, "Piren fixture inventory accepts supplied corpus");
        void Reject(string label, string reason, Action<JsonObject> mutate)
        {
            var copy = JsonNode.Parse(fixture.GetRawText())!.AsObject();
            mutate(copy);
            using var changed = JsonDocument.Parse(copy.ToJsonString());
            try
            {
                PirenFixtureInventory.Validate(changed.RootElement);
            }
            catch (InvalidDataException e)
            {
                check(e.Message == reason, label + ": " + e.Message);
                return;
            }
            // Non-InvalidDataException errors are not accepted as the desired assertion.
            check(false, label + ": mutation unexpectedly admitted");
        }

        Reject("Piren missing initial row", "wrong initial count", root =>
            root["initialStates32"]!.AsArray().RemoveAt(31));
        Reject("Piren duplicated input with a distinct ID", "duplicate initial role vector", root =>
        {
            var rows = root["initialStates32"]!.AsArray();
            var oldId = rows[31]!["id"]!.GetValue<string>();
            var replacement = rows[0]!.DeepClone();
            replacement["id"] = oldId;
            rows[31] = replacement;
        });
        Reject("Piren duplicated fixture ID", "duplicate initial ID", root =>
            root["initialStates32"]![31]!["id"] = root["initialStates32"]![0]!["id"]!.GetValue<string>());
        Reject("Piren inconsistent initial metadata", "initial metadata does not match debuffs", root =>
        {
            var row = root["initialStates32"]![0]!;
            row["supportStack"] = row["supportStack"]!.GetValue<string>() == "ST" ? "MT" : "ST";
        });
        Reject("Piren duplicate expected soaker masked by OR", "invalid or duplicate soaker role", root =>
        {
            var roles = root["initialStates32"]![0]!["set1Expected"]!["yan_pilen_priority"]!["SW"]!.AsArray();
            roles.Add(roles[0]!.DeepClone());
        });
        Reject("Piren trace with duplicate wave at unchanged count", "trace waves must be 1..9 in order", root =>
            root["divergingFullTrace8Sets"]!["steps"]![5]!["set"] = 5);
        Reject("Piren omitted unresolved wave 9", "trace waves must be 1..9 in order", root =>
            root["divergingFullTrace8Sets"]!["steps"]!.AsArray().RemoveAt(8));
        Reject("Piren wrong fixture schema", "unsupported fixture schema", root =>
            root["schemaVersion"] = "99.0");
        Reject("Piren duplicate handoff sign", "invalid handoff sign inventory", root =>
        {
            var signs = root["divergingFullTrace8Sets"]!["steps"]![7]!["handoffSigns"]!.AsObject();
            var pair = signs.Take(2).ToArray();
            signs[pair[1].Key] = pair[0].Value!.GetValue<string>();
        });
    }
}
