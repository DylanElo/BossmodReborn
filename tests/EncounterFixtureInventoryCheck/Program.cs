using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

var path = Path.Combine(AppContext.BaseDirectory, "dmu-p2-fixtures-v1.json");
var bytes = File.ReadAllBytes(path);
Console.WriteLine("FIXTURE_SHA256 " + Convert.ToHexString(SHA256.HashData(bytes)));
using var doc = JsonDocument.Parse(bytes);
int passed = 0, failed = 0;
void Check(bool condition, string name)
{
    Console.WriteLine((condition ? "PASS " : "FAIL ") + name);
    if (condition) ++passed; else ++failed;
}
PirenFixtureInventoryControls.Run(doc.RootElement, Check);

// Row order and JSON member order are not coverage semantics. The in-memory
// negative controls must still work when a permitted fixture has another order.
var reversed = JsonNode.Parse(doc.RootElement.GetRawText())!.AsObject();
reversed["initialStates32"] = new JsonArray(reversed["initialStates32"]!.AsArray()
    .Reverse().Select(row => row!.DeepClone()).ToArray());
var step8 = reversed["divergingFullTrace8Sets"]!["steps"]![7]!;
step8["handoffSigns"] = new JsonObject(step8["handoffSigns"]!.AsObject().Reverse()
    .Select(pair => new KeyValuePair<string, JsonNode?>(pair.Key, pair.Value!.DeepClone())));
using var reversedDoc = JsonDocument.Parse(reversed.ToJsonString());
Console.WriteLine("REORDERED valid input control");
PirenFixtureInventoryControls.Run(reversedDoc.RootElement, Check);
Console.WriteLine($"Piren fixture inventory: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
