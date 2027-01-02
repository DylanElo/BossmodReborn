using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
namespace BossMod
{
    public enum Class { None, MCH }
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
        public int Level=100;
        public PlanExecutor Executor;
        [JsonIgnore] public bool IncompleteMigrationInput;
        [JsonIgnore] public bool ThrowSerialize;
    }
    public enum PlanExecutor { Automatic, RotationSolver }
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

namespace BossMod.Autorotation
{
    public sealed class PlanManager(PlanDatabase db)
    {
        public PlanDatabase Plans { get; }=db;
        public Execution? Planner;
        public bool RecoveryAuthorityBlocked=>Plans.RecoveryRequired;
        public Execution? AuthorityPlanner=>RecoveryAuthorityBlocked?null:Planner;
        public bool NativeRangedUtility=>AuthorityPlanner?.Plan is { Executor:not PlanExecutor.RotationSolver };

        public bool PlanSuspended;
        public string SuspendReason="";
        public bool BossModPressesPlannedActions;
        public int PlayerSlot;
        public event Action? PlannedActionsChanged;
        public void Suspend(string s) => SuspendReason=s;
        public object ObservePlanOccurrences(object session,float lookAhead)=>new();
        public void StubEmit() => PlannedActionsChanged?.Invoke();
    }
    public sealed class Execution
    {
        public Plan? Plan;
        public sealed record Upcoming(string ModuleType,string TrackName);
        public List<Upcoming> GetUpcomingPlannedActions(object world,int slot,float seconds)=>[];
    }
    public sealed class ClassMCHUtility { }
    public sealed class ClassBRDUtility { }
    public static class PlanShare
    {
        public static int Decodes;
        public static Plan Decode(string text,out string err) {err="";Decodes++;return new(){Guid=text,Name="Imported"};}
        public static string EncodeJson(Plan p)=>p.Name;
    }
}
namespace BossMod
{
    using BossMod.Autorotation;
    sealed partial class IPCProvider
    {
        readonly Dictionary<string,Delegate> _handlers=[];
        readonly List<Action> _unregister=[];
        readonly object _timelineObservationSession=new();
        readonly WorldBoundary _bossmod=new();
        readonly string _caller="offline";
        sealed class WorldBoundary {public object WorldState=new();}
        public IPCProvider(PlanManager m)=>RegisterPlans(m);
        public bool Has(string name)=>_handlers.ContainsKey(name);
        public object? Invoke(string name,params object?[] args)=>_handlers.TryGetValue(name,out var h)?h.DynamicInvoke(args):null;
        private void Register<T>(string name,Func<T> f,bool command=false)=>_handlers.Add(name,f);
        private void Register<T1,T>(string name,Func<T1,T> f,bool command=false)=>_handlers.Add(name,f);
        private void Register<T1,T2,T>(string name,Func<T1,T2,T> f,bool command=false)=>_handlers.Add(name,f);
        private void Register<T1,T2,T3,T>(string name,Func<T1,T2,T3,T> f,bool command=false)=>_handlers.Add(name,f);
        private static Action Event(string name)=>()=>{};
        private static string ToJson(object o)=>JsonSerializer.Serialize(o);
        private static Class ParseClass(uint cls)=>(Class)cls;
    }
}
