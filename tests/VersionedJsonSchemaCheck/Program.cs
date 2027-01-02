using BossMod;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text;

internal static class Program
{
    private const string Legacy = "{\n  // preserve the original bytes\n  \"Version\": 0,\n  \"Payload\": { \"number\": 7, \"label\": \"元\", },\n}\n";
    private const string Current = "{\"version\":1,\"payload\":{\"number\":7}}";
    private const string PriorBackup = "original preexisting backup, do not replace\n";
    private static int _checks, _failures;

    private sealed class WriteFailure : Exception { }
    private sealed class LazyFailure { }
    private sealed class FailingConverter(Action called) : JsonConverter<LazyFailure>
    {
        public override LazyFailure Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, LazyFailure value, JsonSerializerOptions options)
        {
            called();
            writer.WriteStartObject();
            writer.WriteString("partial", new string('x', 131072));
            writer.Flush();
            throw new WriteFailure();
        }
    }

    private static void Check(bool condition, string message)
    {
        ++_checks;
        if (!condition)
        {
            ++_failures;
            Console.WriteLine($"FAIL: {message}");
        }
    }

    private static void EqualBytes(string path, string text, string label)
        => Check(File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(text)), label);

    private static void Throws<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, message); return; }
        catch (Exception ex) { Check(false, $"{message}: unexpected {ex.GetType().Name}: {ex.Message}"); return; }
        Check(false, $"{message}: expected {typeof(T).Name}");
    }

    private static void ThrowsFileError(Action action, string message)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Check(true, message);
            return;
        }
        catch (Exception ex) { Check(false, $"{message}: unexpected {ex.GetType().Name}: {ex.Message}"); return; }
        Check(false, $"{message}: expected a filesystem error");
    }

    private static void Run(string name, Action<string> test)
    {
        var dir = Directory.CreateTempSubdirectory("bmr-schema-check-");
        try
        {
            test(Path.Combine(dir.FullName, "plan.json"));
        }
        catch (Exception ex)
        {
            Check(false, $"{name}: unexpected {ex}");
        }
        finally
        {
            foreach (var entry in dir.EnumerateFileSystemInfos())
                Check(entry.Name is "plan.json" or "plan.json.v0" or "plan.json.v1", $"{name}: unexpected staging file {entry.Name}");
            dir.Delete(true);
        }
        Console.WriteLine($"Checked {name}");
    }

    private static VersionedJSONSchema Schema(Action? converted = null)
    {
        var schema = new VersionedJSONSchema();
        schema.Converters.Add((node, startingVersion, file) =>
        {
            converted?.Invoke();
            node["migratedFrom"] = startingVersion;
            return node;
        });
        return schema;
    }

    private static void Read(VersionedJSONSchema schema, FileInfo file, Action<JsonElement> check)
    {
        var (document, payload) = schema.Load(file);
        using (document)
        {
            check(payload);
        }
    }

    private static void WritePayloadThenFail(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("partial", new string('x', 131072));
        writer.Flush();
        throw new WriteFailure();
    }

    public static int Main()
    {
        Run("existing-file save, partial serialization", path =>
        {
            File.WriteAllText(path, Current);
            Throws<WriteFailure>(() => Schema().Save(new(path), writer =>
            {
                EqualBytes(path, Current, "old file readable during write callback");
                WritePayloadThenFail(writer);
            }), "partial-write failure propagates");
            EqualBytes(path, Current, "failed Save preserves previous bytes");
            Check(!File.Exists(path + ".v0"), "ordinary save creates no legacy backup");
        });
        Run("new-file save fails before publication", path =>
        {
            Throws<WriteFailure>(() => Schema().Save(new(path), writer =>
            {
                Check(!File.Exists(path), "new file not visible while incomplete");
                WritePayloadThenFail(writer);
            }), "new-file serialization error propagates");
            Check(!File.Exists(path), "failed Save creates no final file");
        });
        Run("save incomplete payload", path =>
        {
            File.WriteAllText(path, Current);
            Throws<InvalidOperationException>(() => Schema().Save(new(path), _ => { }), "writer structural error propagates");
            EqualBytes(path, Current, "invalid empty callback preserves previous bytes");
        });
        Run("save invalid raw JSON", path =>
        {
            File.WriteAllText(path, Current);
            Throws<JsonException>(() => Schema().Save(new(path), writer => writer.WriteRawValue("{bad", skipInputValidation: true)), "malformed staged output rejected");
            EqualBytes(path, Current, "invalid staged output preserves previous bytes");
        });
        Run("normal save and read object/array/scalar/null", path =>
        {
            var schema = Schema();
            foreach (var value in new[] { "{\"number\":7,\"text\":\"元\"}", "[1,2,3]", "9", "null" })
            {
                var input = JsonDocument.Parse(value);
                using (input)
                    schema.Save(new(path), writer => input.RootElement.WriteTo(writer));
                Read(schema, new(path), payload => Check(JsonNode.DeepEquals(JsonNode.Parse(value), JsonNode.Parse(payload.GetRawText())), $"round-trip {value}"));
            }
            using var output = Serialization.ReadJson(path);
            Check(output.RootElement.GetProperty("version").GetInt32() == 1, "current envelope version retained");
            Check(output.RootElement.TryGetProperty("payload", out _), "lowercase envelope payload preserved");
            Check(!File.Exists(path + ".v0"), "current saves leave no backup");
        });
        Run("legacy migration and idempotent reload", path =>
        {
            var runs = 0;
            var schema = Schema(() => ++runs);
            File.WriteAllText(path, Legacy);
            var file = new FileInfo(path);
            Read(schema, file, payload =>
            {
                Check(payload.GetProperty("number").GetInt32() == 7, "legacy integer retained");
                Check(payload.GetProperty("label").GetString() == "元", "legacy Unicode retained");
                Check(payload.GetProperty("migratedFrom").GetInt32() == 0, "converter starting version retained");
            });
            Check(file.FullName == path, "Load does not change caller's FileInfo path");
            EqualBytes(path + ".v0", Legacy, "legacy backup is exact original byte sequence");
            var before = File.ReadAllBytes(path);
            Read(schema, file, payload => Check(payload.GetProperty("migratedFrom").GetInt32() == 0, "second Load reads current payload"));
            Check(runs == 1, "second Load does not rerun migration");
            Check(before.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "current Load is not a rewrite");
            EqualBytes(path + ".v0", Legacy, "second Load does not alter backup");
        });
        Run("legacy migration retains preexisting backup", path =>
        {
            File.WriteAllText(path, Legacy);
            File.WriteAllText(path + ".v0", PriorBackup);
            var schema = Schema();
            Read(schema, new(path), payload => Check(payload.GetProperty("migratedFrom").GetInt32() == 0, "existing-backup migration did not skip conversion"));
            EqualBytes(path + ".v0", PriorBackup, "prior legacy backup unchanged");
            var bytes = File.ReadAllBytes(path);
            Read(schema, new(path), _ => { });
            Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes), "second load with prior backup remains unchanged");
        });
        foreach (var prior in new[] { false, true })
            Run($"migration failed while serializing (prior backup={prior})", path =>
            {
                File.WriteAllText(path, Legacy);
                if (prior)
                    File.WriteAllText(path + ".v0", PriorBackup);
                var calls = 0;
                var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
                options.Converters.Add(new FailingConverter(() => ++calls));
                var typeInfo = (JsonTypeInfo<LazyFailure>)options.GetTypeInfo(typeof(LazyFailure));
                var schema = new VersionedJSONSchema();
                schema.Converters.Add((node, _, _) => new JsonObject { ["original"] = node, ["failure"] = JsonValue.Create(new LazyFailure(), typeInfo) });
                var file = new FileInfo(path);
                Throws<WriteFailure>(() => Read(schema, file, _ => { }), "lazy write failure propagates");
                Check(calls == 1, "failure was raised by serialization, not conversion");
                EqualBytes(path, Legacy, "failed legacy Save leaves old primary bytes intact");
                Check(file.FullName == path, "failed legacy Load preserves caller's FileInfo");
                if (prior)
                    EqualBytes(path + ".v0", PriorBackup, "failed Save leaves existing backup untouched");
                else
                    Check(!File.Exists(path + ".v0"), "failed serialization does not create a version backup");
                // Retry exercise is independent of the failed converter, on the same original pathname.
                Read(Schema(), new(path), payload => Check(payload.GetProperty("migratedFrom").GetInt32() == 0, "legacy recovery retries conversion"));
                EqualBytes(path + ".v0", prior ? PriorBackup : Legacy, "retry preserves exact expected original backup");
            });
        Run("legacy converter error", path =>
        {
            File.WriteAllText(path, Legacy);
            var schema = new VersionedJSONSchema();
            schema.Converters.Add((_, _, _) => throw new WriteFailure());
            Throws<WriteFailure>(() => Read(schema, new(path), _ => { }), "converter error propagates");
            EqualBytes(path, Legacy, "converter failure remains non-destructive");
            Check(!File.Exists(path + ".v0"), "converter failure creates no version backup");
        });
        Run("backup publication blocked", path =>
        {
            File.WriteAllText(path, Legacy);
            Directory.CreateDirectory(path + ".v0");
            Throws<IOException>(() => Read(Schema(), new(path), _ => { }), "directory collision refuses migration");
            EqualBytes(path, Legacy, "backup collision does not replace original");
            Check(Directory.Exists(path + ".v0"), "collision directory retained");
            Directory.Delete(path + ".v0");
            Read(Schema(), new(path), payload => Check(payload.GetProperty("number").GetInt32() == 7, "retry after backup collision succeeds"));
            EqualBytes(path + ".v0", Legacy, "retry creates exact versioned backup");
        });
        Run("final publication blocked", path =>
        {
            // Portable destination-type collision, after the writer completes.
            Directory.CreateDirectory(path);
            var wrote = false;
            ThrowsFileError(() => Schema().Save(new(path), writer =>
            {
                writer.WriteNumberValue(1);
                wrote = true;
            }), "directory collision refuses save");
            Check(wrote, "writer completes before publish failure");
            Check(Directory.Exists(path), "destination directory is preserved");
        });
        Run("ConvertPayload remains a non-publishing conversion", path =>
        {
            File.WriteAllText(path, Legacy);
            var file = new FileInfo(path);
            using var document = Serialization.ReadJson(path);
            var result = Schema().ConvertPayload(document.RootElement, file, out var version);
            Check(version == 0 && result["migratedFrom"]!.GetValue<int>() == 0, "non-publishing conversion returns legacy starting version and converted payload");
            EqualBytes(path, Legacy, "ConvertPayload does not change source bytes");
            Check(file.FullName == path && !File.Exists(path + ".v0"), "ConvertPayload does not move source or create backup");
        });

        // Windows file sharing is enforced by the filesystem, unlike Unix rename
        // semantics. This exercises File.Replace failure after the staged write.
        if (OperatingSystem.IsWindows())
        {
            Run("existing file locked against replacement", path =>
            {
                File.WriteAllText(path, Current);
                var wrote = false;
                using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    ThrowsFileError(() => Schema().Save(new(path), writer =>
                    {
                        writer.WriteNumberValue(1);
                        wrote = true;
                    }), "locked original refuses replace");
                    Check(wrote, "staged callback finished even while final file was locked");
                    EqualBytes(path, Current, "failed replace preserves locked original");
                }
                Schema().Save(new(path), writer => writer.WriteNumberValue(1));
                Read(Schema(), new(path), payload => Check(payload.GetInt32() == 1, "retry after unlock publishes"));
            });
            Run("legacy file locked after backup publication", path =>
            {
                File.WriteAllText(path, Legacy);
                using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    ThrowsFileError(() => Read(Schema(), new(path), _ => { }), "locked legacy primary refuses replace");
                    EqualBytes(path, Legacy, "failed replace preserves locked legacy original");
                    EqualBytes(path + ".v0", Legacy, "successful backup is retained after failed replace");
                }
                Read(Schema(), new(path), payload => Check(payload.GetProperty("migratedFrom").GetInt32() == 0, "retry after unlock converts legacy file"));
                EqualBytes(path + ".v0", Legacy, "retry leaves first backup intact");
            });
        }
        else
            Console.WriteLine("SKIP: two Windows mandatory file-sharing publication checks");

        Run("injected replacement refuses before moving either file", path =>
        {
            File.WriteAllText(path, Current);
            var stage = path + ".candidate";
            const string candidate = "{\"version\":1,\"payload\":9}";
            File.WriteAllText(stage, candidate);
            Throws<WriteFailure>(() => VersionedJSONSchema.ReplaceExisting(stage, path, (source, destination, backup) =>
            {
                Check(source == stage && destination == path && backup != destination && backup != destination + ".v0", "replace receives a distinct recovery path");
                throw new WriteFailure();
            }), "ordinary refusal retains original exception type");
            EqualBytes(path, Current, "ordinary replace refusal leaves old primary byte-exact");
            Check(!File.Exists(stage), "ordinary replace refusal cleans stage");
        });
        Run("injected replacement moves original to recovery path then fails", path =>
        {
            File.WriteAllText(path, Current);
            File.WriteAllText(path + ".v0", PriorBackup);
            var stage = path + ".candidate";
            const string candidate = "{\"version\":1,\"payload\":9}";
            File.WriteAllText(stage, candidate);
            string? rollback = null;
            Throws<WriteFailure>(() => VersionedJSONSchema.ReplaceExisting(stage, path, (source, destination, backup) =>
            {
                rollback = backup;
                File.Move(destination, backup);
                throw new WriteFailure();
            }), "partial replacement restores before preserving original failure");
            EqualBytes(path, Current, "original primary restored byte-exact");
            EqualBytes(path + ".v0", PriorBackup, "partial replace leaves independent version backup");
            Check(rollback != null && !File.Exists(rollback) && !File.Exists(stage), "successful restoration does not leave extra recovery copies");
            Schema().Save(new(path), writer => writer.WriteNumberValue(9));
            Read(Schema(), new(path), payload => Check(payload.GetInt32() == 9, "retry after restoration succeeds"));
        });
        Run("injected replacement cannot restore into occupied primary path", path =>
        {
            File.WriteAllText(path, Current);
            var stage = path + ".candidate";
            const string candidate = "{\"version\":1,\"payload\":9}";
            File.WriteAllText(stage, candidate);
            string? rollback = null;
            try
            {
                VersionedJSONSchema.ReplaceExisting(stage, path, (source, destination, backup) =>
                {
                    rollback = backup;
                    File.Move(destination, backup);
                    Directory.CreateDirectory(destination);
                    throw new WriteFailure();
                });
                Check(false, "failed restoration surfaces an error");
            }
            catch (IOException ex)
            {
                Check(ex.InnerException is AggregateException aggregate && aggregate.InnerExceptions[0] is WriteFailure && ex.Message.Contains(stage, StringComparison.Ordinal), "failed restoration reports original error and recovery path");
            }
            Check(Directory.Exists(path), "recovery doesn't overwrite occupied destination");
            EqualBytes(rollback!, Current, "failed restoration retains old bytes");
            EqualBytes(stage, candidate, "failed restoration retains complete candidate");
            Directory.Delete(path);
            File.Move(rollback!, path);
            File.Delete(stage);
            EqualBytes(path, Current, "operator can retrieve original from recovery path");
        });
        Run("injected replacement publishes candidate then reports failure", path =>
        {
            File.WriteAllText(path, Current);
            var stage = path + ".candidate";
            const string candidate = "{\"version\":1,\"payload\":9}";
            File.WriteAllText(stage, candidate);
            string? rollback = null;
            try
            {
                VersionedJSONSchema.ReplaceExisting(stage, path, (source, destination, backup) =>
                {
                    rollback = backup;
                    File.Move(destination, backup);
                    File.Move(source, destination);
                    throw new WriteFailure();
                });
                Check(false, "ambiguous publication is not reported as success");
            }
            catch (IOException ex)
            {
                Check(ex.InnerException is WriteFailure && ex.Message.Contains(rollback!, StringComparison.Ordinal), "ambiguous publication reports old-copy path");
            }
            EqualBytes(path, candidate, "ambiguous publication does not overwrite occupied primary");
            EqualBytes(rollback!, Current, "ambiguous publication retains old bytes");
            File.Delete(rollback!);
        });
        Run("injected replacement loses primary without rollback (outside documented contract)", path =>
        {
            File.WriteAllText(path, Current);
            var stage = path + ".candidate";
            const string candidate = "{\"version\":1,\"payload\":9}";
            File.WriteAllText(stage, candidate);
            try
            {
                VersionedJSONSchema.ReplaceExisting(stage, path, (_, destination, _) =>
                {
                    File.Delete(destination);
                    throw new WriteFailure();
                });
                Check(false, "lost primary must not report success");
            }
            catch (IOException ex)
            {
                Check(ex.InnerException is WriteFailure && ex.Message.Contains(stage, StringComparison.Ordinal), "missing recovery copy reports surviving candidate path");
            }
            Check(!File.Exists(path), "test cannot recover lost original under fabricated filesystem violation");
            EqualBytes(stage, candidate, "last complete candidate is retained");
            File.Move(stage, path);
        });

        Run("strict version checks and no write on unsupported payload", path =>
        {
            var schema = Schema();
            foreach (var invalid in new[] { "{\"version\":-1,\"payload\":{}}", "{\"version\":2,\"payload\":{}}", "{\"version\":0}", "{\"version\":0,\"payload\":5}" })
            {
                File.WriteAllText(path, invalid);
                Throws<ArgumentException>(() => Read(schema, new(path), _ => { }), "legacy validation error");
                EqualBytes(path, invalid, "invalid input stays byte-exact");
                Check(!File.Exists(path + ".v0"), "invalid input creates no backup");
            }
        });
        Run("array legacy and nonzero starting version", path =>
        {
            const string old = "{\"version\":1,\"payload\":[1,2]}";
            File.WriteAllText(path, old);
            var schema = new VersionedJSONSchema();
            schema.Converters.Add((_, _, _) => throw new InvalidOperationException("old converter must not execute"));
            schema.Converters.Add((node, version, _) =>
            {
                node.AsArray().Add(version + 2);
                return node;
            });
            schema.Converters.Add((node, version, _) =>
            {
                node.AsArray().Add(version + 3);
                return node;
            });
            Read(schema, new(path), payload => Check(payload.ValueKind == JsonValueKind.Array && payload.EnumerateArray().Select(item => item.GetInt32()).SequenceEqual(new[] { 1, 2, 3, 4 }), "array conversion calls correct startingVersion"));
            EqualBytes(path + ".v1", old, "nonzero legacy backup version");
            using var document = Serialization.ReadJson(path);
            Check(document.RootElement.GetProperty("version").GetInt32() == 3, "nonzero starting version envelope");
        });
        Console.WriteLine($"{_checks - _failures}/{_checks} assertions passed");
        return _failures == 0 ? 0 : 1;
    }
}
