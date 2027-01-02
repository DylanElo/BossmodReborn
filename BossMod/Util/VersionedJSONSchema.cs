using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BossMod;

// utility for loading versioned json configuration files, executing conversion if needed
public sealed class VersionedJSONSchema
{
    public delegate JsonNode ConvertDelegate(JsonNode input, int startingVersion, FileInfo path);

    public readonly int MinSupportedVersion;
    public readonly List<ConvertDelegate> Converters = [];

    public int CurrentVersion => MinSupportedVersion + Converters.Count;

    public (JsonDocument document, JsonElement payload) Load(FileInfo file)
    {
        var json = Serialization.ReadJson(file.FullName);
        try
        {
            var version = json.RootElement.TryGetProperty("version", out var jver) || json.RootElement.TryGetProperty("Version", out jver) ? jver.GetInt32() : 0;
            if (version < MinSupportedVersion)
            {
                throw new ArgumentException($"Config file {file.FullName} version {version} is older than supported {MinSupportedVersion}");
            }

            if (version > CurrentVersion)
            {
                throw new ArgumentException($"Config file {file.FullName} version {version} is newer than supported {CurrentVersion}");
            }

            if (!json.RootElement.TryGetProperty("payload", out var jpayload) && !json.RootElement.TryGetProperty("Payload", out jpayload))
            {
                throw new ArgumentException($"Config file {file.FullName} does not contain a payload");
            }

            // fast path: if file is of correct version, we're done
            if (version == CurrentVersion)
            {
                return (json, jpayload);
            }

            // execute the conversion
            JsonNode converted = jpayload.ValueKind switch
            {
                JsonValueKind.Object => JsonObject.Create(jpayload)!,
                JsonValueKind.Array => JsonArray.Create(jpayload)!,
                _ => throw new ArgumentException($"Config file {file.FullName} has unsupported payload type {jpayload.ValueKind}")
            };
            for (var i = version - MinSupportedVersion; i < Converters.Count; ++i)
            {
                converted = Converters[i](converted, version, file);
            }

            // Publish only after the converted payload has serialized and parsed successfully.
            // Keep the original at its path until the new file and its version backup are ready.
            var convertedDocument = SaveDocument(file.FullName, jwriter => converted.WriteTo(jwriter), file.FullName + $".v{version}");
            json.Dispose();
            return (convertedDocument, convertedDocument.RootElement.GetProperty("payload"));
        }
        catch
        {
            json.Dispose();
            throw;
        }
    }

    public JsonNode ConvertPayload(JsonElement root, FileInfo file, out int version)
    {
        version = root.TryGetProperty("version", out var jver) || root.TryGetProperty("Version", out jver) ? jver.GetInt32() : 0;
        if (version < MinSupportedVersion || version > CurrentVersion)
        {
            throw new ArgumentException($"Config file {file.FullName} version {version} is outside the supported range {MinSupportedVersion}-{CurrentVersion}");
        }

        if (!root.TryGetProperty("payload", out var jpayload) && !root.TryGetProperty("Payload", out jpayload))
        {
            throw new ArgumentException($"Config file {file.FullName} does not contain a payload");
        }

        JsonNode converted = jpayload.ValueKind switch
        {
            JsonValueKind.Object => JsonObject.Create(jpayload)!,
            JsonValueKind.Array => JsonArray.Create(jpayload)!,
            _ => throw new ArgumentException($"Config file {file.FullName} has unsupported payload type {jpayload.ValueKind}")
        };
        for (var i = version - MinSupportedVersion; i < Converters.Count; ++i)
        {
            converted = Converters[i](converted, version, file);
        }
        return converted;
    }

    public void Save(FileInfo file, Action<Utf8JsonWriter> writePayload)
    {
        using var document = SaveDocument(file.FullName, writePayload);
    }

    private JsonDocument SaveDocument(string path, Action<Utf8JsonWriter> writePayload, string? backup = null)
    {
        var temp = TemporaryPath(path);
        var version = CurrentVersion;
        var ownsTemp = false;
        try
        {
            using (var fstream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemp = true;
                using (var jwriter = Serialization.WriteJson(fstream))
                {
                    jwriter.WriteStartObject();
                    jwriter.WriteNumber("version", version);
                    jwriter.WritePropertyName("payload");
                    writePayload(jwriter);
                    jwriter.WriteEndObject();
                }
                fstream.Flush(true);
            }

            // Validate before replacing any existing file, and reuse the parsed
            // document for Load rather than re-reading a just-published file.
            var document = Serialization.ReadJson(temp);
            try
            {
                if (document.RootElement.GetProperty("version").GetInt32() != version)
                    throw new InvalidDataException("Serialized configuration has an unexpected version");
                _ = document.RootElement.GetProperty("payload");
                if (backup != null)
                    KeepVersionBackup(path, backup);

                if (backup != null || File.Exists(path))
                {
                    // Replacement owns the staged file from here. A partial
                    // platform failure may require preserving it for recovery.
                    ownsTemp = false;
                    ReplaceExisting(temp, path, File.Replace);
                }
                else
                {
                    File.Move(temp, path);
                    ownsTemp = false;
                }

                return document;
            }
            catch
            {
                document.Dispose();
                throw;
            }
        }
        finally
        {
            if (ownsTemp)
                DeleteStagingFile(temp);
        }
    }

    private static void KeepVersionBackup(string path, string backup)
    {
        if (File.Exists(backup))
            return;

        // Never move the only copy away from the live pathname, and never
        // overwrite a previously saved legacy version.
        var temp = TemporaryPath(backup);
        var ownsTemp = false;
        try
        {
            using (var source = File.OpenRead(path))
            using (var destination = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemp = true;
                source.CopyTo(destination);
                destination.Flush(true);
            }
            File.Move(temp, backup);
            ownsTemp = false;
        }
        finally
        {
            if (ownsTemp)
                DeleteStagingFile(temp);
        }
    }

    // ReplaceFile on Windows can fail after moving the original (1176/1177).
    // Use a unique recovery path even when no versioned legacy backup is needed.
    // The injected operation is solely for exercising partial failure states.
    internal static void ReplaceExisting(string temp, string path, Action<string, string, string> replace)
    {
        var rollback = path + $".rollback-{Guid.NewGuid():N}";
        try
        {
            replace(temp, path, rollback);
        }
        catch (Exception failure)
        {
            // If the original was moved, try to restore it without overwriting
            // anything that might now occupy the primary pathname.
            if (!File.Exists(path) && File.Exists(rollback))
            {
                try
                {
                    File.Move(rollback, path);
                }
                catch (Exception recovery)
                {
                    throw new IOException($"Could not replace or restore '{path}'. Retained recovery paths: '{rollback}' and '{temp}'.", new AggregateException(failure, recovery));
                }
            }

            if (File.Exists(path) && !File.Exists(rollback))
            {
                // Ordinary refusal, or successful restoration of the old file.
                DeleteStagingFile(temp);
                throw;
            }

            // The primary may not exist or may contain new/unexpected data.
            // Keep any surviving old and new copies; don't guess which to delete.
            throw new IOException($"Could not confirm replacement of '{path}'. Retained recovery paths: '{rollback}' and '{temp}'.", failure);
        }

        // Only discard the old copy after the replacement has reported success.
        DeleteStagingFile(rollback);
    }

    private static void DeleteStagingFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Service.Log($"Could not clean up versioned JSON staging file '{path}': {ex.Message}");
        }
    }

    private static string TemporaryPath(string path) => path + $".tmp-{Guid.NewGuid():N}";
}
