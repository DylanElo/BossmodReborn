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
            plan.Guid = Guid.NewGuid().ToString();
            return plan;
        }
        catch (Exception ex)
        {
            error = $"Couldn't read the plan: {ex.Message}";
            return null;
        }
    }
}
