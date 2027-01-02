global using System.Text;
global using System.Runtime.CompilerServices;
global using System.Runtime.InteropServices;

namespace BossMod
{
    public static class Service { public static TestConfig Config { get; }=new(); public static void Log(string s){} }
    public sealed class TestConfig {
        private readonly PartyRolesConfig _roles = new();
        public T Get<T>() where T:new()=>typeof(T)==typeof(PartyRolesConfig) ? (T)(object)_roles : new();
    }
    public static class UIText { public static void DrawHint(string s,object config) {} }
    public class BossComponent { public bool KeepOnPhaseChange; }
    public sealed class Bounds { public float Radius; }
    public struct WPos { public bool AlmostEqual(WPos p,float r)=>false; }
    public enum ActionType:uint { Spell=1 }
    public readonly record struct ActionID(ActionType Type,uint ID) { public uint Raw=>ID; }
    public sealed class CastData { public ActionID Action; public ulong TargetID; public float ElapsedTime,TotalTime,RemainingTime; public bool Interruptible,EventHappened; public bool IsSpell()=>Action.Type==ActionType.Spell; }
    public sealed class HP { public uint CurHP=1000,MaxHP=1000; }
    public sealed class Actor {
        public ulong InstanceID=1,TargetID; public uint OID=2; public int SpawnIndex=7;
        public Class Class=Class.MCH; public string Type="Enemy"; public bool IsTargetable=true, IsDead,IsDestroyed,IsAlly;
        public bool IsDeadOrDestroyed=>IsDead||IsDestroyed;
        public HP HPMP=new(); public CastData? CastInfo; public WPos Position;
    }
    public sealed class WorldState {
        public DateTime CurrentTime; public ushort CurrentZone=1,CurrentCFCID=1;
        public TestFrame Frame=new(); public ulong QPF=10000000; public TestClient Client=new();
        public TestParty Party=new(); public TestActors Actors=new();
    }
    public sealed class TestFrame { public uint Index; public ulong QPC; }
    public sealed class TestClient { public float? CountdownRemaining; }
    public sealed class TestParty { public Actor? Player()=>null; public List<TestMember> Members=[]; }
    public struct TestMember { public ulong ContentId; }
    public static class TestExtensions { public static T BoundSafeAt<T>(this List<T> values,int i) => i>=0&&i<values.Count?values[i]:default!; }
    public sealed class TestActors { public Dictionary<ulong,Actor> ById=[]; public Actor? Find(ulong id)=>ById.GetValueOrDefault(id); }
    public sealed class BossModule {
        public static object WindowConfig=new(); public StateMachine StateMachine=null!; public WorldState WorldState=new();
        public Actor PrimaryActor=new(); public WPos Center; public Bounds Bounds=new(); public int Errors;
        public void ActivateComponent<C>() where C:BossComponent {} public void DeactivateComponent<C>() where C:BossComponent {}
        public C? FindComponent<C>() where C:BossComponent =>null;
        public void ClearComponents(Func<BossComponent,bool> f){} public void ReportError(object? c,string s){Errors++;}
        public List<Actor> Enemies(uint id)=>[];
    }
    public static class GeneratedEnumMetadata { public static string Name(Type t,uint id)=>Enum.GetName(t,id)??id.ToString(); }
    public sealed class PartyRolesConfig {
        // Match the production enum's exact numeric order and the content-ID lookup semantics.
        public enum Assignment { MT, OT, H1, H2, M1, M2, R1, R2, Unassigned }
        public Dictionary<ulong,Assignment> Assignments=[];
        public Assignment this[ulong id]=>id!=0 ? Assignments.GetValueOrDefault(id,Assignment.Unassigned) : Assignment.Unassigned;
    }
    public enum Class { PLD,WAR,DRK,GNB,WHM,SCH,AST,SGE,MNK,DRG,NIN,SAM,RPR,VPR,BRD,MCH,DNC,BLM,SMN,RDM,PCT }
    public static class BossModuleRegistry { public sealed class Info { public Type ModuleType=typeof(BossModule); public int PlanLevel=100; } }
}
namespace BossMod.Autorotation
{
    public enum PlanExecutor { Automatic,BossMod,RotationSolver }
    public enum StrategyCondition { None,AssignedRole }
    public enum StrategyTarget { Automatic,Explicit }
    public record StrategyValue { public float ExpireIn; }
    public sealed record StrategyValueTrack(int Option,StrategyTarget Target,int TargetParam):StrategyValue { public float Offset1,Offset2; }
    public record StrategyConfig;
    public sealed record StrategyOption(string InternalName);
    public sealed record StrategyConfigTrack(string InternalName,List<StrategyOption> Options,List<ActionID> AssociatedActions):StrategyConfig;
    public sealed class StrategyValues(List<StrategyConfig> c,StrategyValue[] v) { public int Count => Math.Min(c.Count,v.Length); }
    public enum PvPCompatibility { None,PvPOnly }
    public sealed class ClassesMask { public ulong Raw; public bool this[int i]=>true; }
    public sealed class RotationModuleDefinition {
        public List<StrategyConfig> Configs=[]; public string Category=""; public PvPCompatibility PvP;
        public ClassesMask Classes=new(); public int MinLevel;
    }
    public sealed class ClassMCHUtility; public sealed class ClassBRDUtility; public sealed class GenericUtility;
    public sealed class Plan(string name,Type encounter) {
        public record struct Entry(StrategyValue Value) { public uint StateID; public float TimeSinceActivation,WindowLength; public bool Disabled; public StrategyCondition ConditionType; public int ConditionParam; }
        public readonly record struct Module(Type Type,RotationModuleDefinition Definition,List<List<Entry>> Tracks,List<StrategyValue> Defaults);
        public string Guid=""; public string Name=name; public Type Encounter=encounter; public Class Class; public int Level;
        public PlanExecutor Executor; public List<float> PhaseDurations=[]; public List<Module> Modules=[]; public List<Entry> Targeting=[];
        public Plan MakeClone()=>throw new NotSupportedException("unused");
        public void AddModule(Type t,RotationModuleDefinition d,object b)=>throw new NotSupportedException("unused");
    }
    public sealed class PlanDatabase {
        public sealed class TestPlans { public List<Plan> Plans=[]; }
        public TestPlans GetPlans(Type t,Class c)=>throw new NotSupportedException("unused");
    }
    public static class RotationModuleRegistry {
        public sealed class Entry { public RotationModuleDefinition Definition=new(); public object Builder=new(); }
        public static Dictionary<Type,Entry> OrderedModules=>throw new NotSupportedException("unused");
    }
}
