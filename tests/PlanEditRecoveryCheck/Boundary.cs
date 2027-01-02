using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
namespace BossMod
{
    public enum Class { MCH }
    public sealed class EncounterStub { }
    public static class Service { public static bool ThrowLog; public static void Log(string s) { if (ThrowLog) throw new IOException("fixture logger fault"); } }
    public sealed class Event<T,U>
    {
        public Action<T,U>? Observer;
        public void Fire(T a,U b) => Observer?.Invoke(a,b);
    }
    public static class BossModuleRegistry
    {
        public sealed record Info(Type ModuleType);
        public static Info? FindByTypeName(string s) => s == typeof(EncounterStub).FullName ? new(typeof(EncounterStub)) : null;
    }
    public static class GeneratedEnumMetadata { public static T Parse<T>(string s) where T: struct, Enum => Enum.Parse<T>(s); }
    public static class Extensions
    {
        public static V GetOrAdd<K,V>(this Dictionary<K,V> d,K k) where K:notnull where V:new() => d.TryGetValue(k,out var v)?v:d[k]=new();
        public static T? BoundSafeAt<T>(this List<T> l,int i) where T:class => i>=0&&i<l.Count?l[i]:null;
    }
    public static class Serialization
    {
        public static JsonDocument ReadJson(string path) => JsonDocument.Parse(File.ReadAllBytes(path));
        public static JsonSerializerOptions BuildSerializationOptions() => new() { IncludeFields=true };
        public static Utf8JsonWriter WriteJson(Stream stream) => new(stream);
    }
}
namespace BossMod.Autorotation
{
    public sealed class Plan
    {
        private string _name="";
        public string Name { get => ThrowSerialize ? throw new IOException("fixture serialization failure") : _name; set => _name=value; }
        public string Guid="";
        [JsonIgnore] public Type Encounter=typeof(EncounterStub);
        public Class Class=Class.MCH;
        [JsonIgnore] public bool IncompleteMigrationInput;
        [JsonIgnore] public bool ThrowSerialize;
    }
    public static class PlanMigration
    {
        public const string FormerDSRKnights="unused";
        public static bool AreComplementaryDSR(string a,string b)=>false;
        public static bool CanCombine(Plan a,Plan b)=>false;
        public static Plan Combine(Plan a,Plan b)=>throw new NotSupportedException();
    }
    public static class PlanConverter
    {
        public static readonly StubSchema Schema=new();
        public sealed class StubSchema
        {
            public JsonNode ConvertPayload(JsonElement root,FileInfo f,out int version)
            {version=root.GetProperty("version").GetInt32();return JsonNode.Parse(root.GetProperty("payload").GetRawText())!;}
            public void Save(FileInfo f,Action<Utf8JsonWriter> write)
            {
                using var stream=new FileStream(f.FullName,FileMode.CreateNew);
                using var w=new Utf8JsonWriter(stream);
                w.WriteStartObject();w.WriteNumber("version",0);w.WritePropertyName("payload");write(w);w.WriteEndObject();w.Flush();stream.Flush(true);
            }
        }
    }
}
