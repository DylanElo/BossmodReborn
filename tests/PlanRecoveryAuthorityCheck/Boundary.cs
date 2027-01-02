global using System.Text;
global using System.Text.Json;
namespace BossMod
{
    public enum Class { MCH, None }
    public struct WPos { }
    public enum HintSource { Automovement, Module, Plan, Encounter }
    public sealed class AIHints
    {
        public Actor? ForcedTarget;
        public HintSource ForcedTargetSource;
        public int PlanActions;
        public void SetForcedTarget(Actor? target, HintSource source) { ForcedTarget=target; ForcedTargetSource=source; }
    }
    public sealed class LoggerStub { public bool Throw; public void Error(Exception e,string msg) { if(Throw) throw new IOException("log fault"); } }
    public static class Service { public static ConfigStub Config=new(); public static LoggerStub Logger=new(); public static void Log(string msg){} }
    public sealed class ConfigStub { public T Get<T>() where T:new()=>new(); }
    public sealed class Event<T> { public event Action<T>? Changed; public IDisposable Subscribe(Action<T> a){Changed+=a;return new Subscription(()=>Changed-=a);} public void Fire(T value)=>Changed?.Invoke(value); }
    public sealed class Event2<T,U> { public event Action<T,U>? Changed; public IDisposable Subscribe(Action<T,U> a){Changed+=a;return new Subscription(()=>Changed-=a);} public void Fire(T a,U b)=>Changed?.Invoke(a,b); }
    public sealed class Subscription(Action dispose):IDisposable { public void Dispose()=>dispose(); }
    public sealed class EventSubscriptions(params IDisposable[] entries):IDisposable { public void Dispose(){foreach(var entry in entries)entry.Dispose();} }
    public sealed class Actor
    {
        public ulong InstanceID=123, TargetID=456;
        public int SpawnIndex=1;
        public Class Class=Class.MCH;
        public int Level=100;
        public bool InCombat=true,IsDead;
        public object[] Statuses=[new()];
    }
    public readonly record struct ActorCastEvent(ActionID Action,uint SourceSequence,ulong MainTargetID);
    public readonly record struct ActionID(uint ID);
    public sealed class Actors
    {
        public readonly Event<Actor> Added=new(), Removed=new(),ClassChanged=new(),InCombatChanged=new(),IsDeadChanged=new();
        public readonly Event2<Actor,ActorCastEvent> CastEvent=new();
        public readonly Event2<Actor,int> StatusGain=new(),StatusLose=new();
        public readonly Dictionary<ulong,Actor> ById=[];
        public Actor? Find(ulong id)=>ById.GetValueOrDefault(id);
    }
    public sealed class PartyState
    {
        public const int PlayerSlot=0;
        public sealed record Member(ulong InstanceId);
        public sealed record OpModified(int Slot);
        public Member[] Members=[new(123)];
        public Actor? Player;
        public Actor? this[int slot]=>slot==0?Player:null;
        public Event<OpModified> Modified=new();
    }
    public sealed class ClientState
    {
        public sealed record OpCountdownChange(float? Value);
        public sealed record Requested(uint SourceSequence,ActionID Action,ulong TargetID);
        public sealed record OpActionRequest(Requested Request);
        public float? CountdownRemaining;
        public Event<OpActionRequest> ActionRequested=new();
        public Event<OpCountdownChange> CountdownChanged=new();
    }
    public sealed class WorldState
    {
        public sealed record FrameInfo(uint Index,ulong QPC);
        public FrameInfo Frame=new(1,1000);
        public DateTime CurrentTime=DateTime.UnixEpoch.AddSeconds(1);
        public ulong QPF=100;
        public ushort CurrentZone=10,CurrentCFCID=20;
        public bool IsPvPArea;
        public Actors Actors=new();
        public PartyState Party=new();
        public ClientState Client=new();
        public Event<bool> IsPvPAreaChanged=new();
    }
    public sealed class StateMachine
    {
        public sealed record State(uint ID,float Duration);
        public State? ActiveState=new(1,10);
        public Guid ObservationIdentity=Guid.NewGuid();
        public ulong ActivationSequence=1,TransitionSequence=1;
        public DateTime LastUpdatedAt=DateTime.UnixEpoch.AddSeconds(1),LastTransitionAt=DateTime.UnixEpoch;
        public float TimeSinceTransition=1;
        public int ActivePhaseIndex;
    }
    public sealed class BossModule
    {
        public Actor PrimaryActor=new(){InstanceID=456};
        public StateMachine StateMachine=new();
        public Actor GetDefaultTarget(int slot)=>PrimaryActor;
    }
    public sealed class BossModuleManager(WorldState world)
    {
        public WorldState WorldState=world;
        public BossModule? ActiveModule=new();
        public BossModule[] LoadedModules=[];
    }
    public static class BossModuleRegistry
    {
        public sealed record Info(Type ModuleType);
        public static Info? FindByTypeName(string name)=>new(typeof(BossModule));
    }
    public static class Extensions { public static T? BoundSafeAt<T>(this List<T> list,int index) where T:class=>index>=0&&index<list.Count?list[index]:null; }
    sealed partial class IPCProvider
    {
        private readonly BossModuleManager _bossmod;
        private readonly Guid _timelineObservationSession=Guid.NewGuid();
        private readonly string _caller="fixture";
        private readonly List<Action> _unregister=[];
        public int ChangeEvents;
        public bool HasPlanDerivedTimeline(Autorotation.PlanManager manager)=>CurrentStateData(manager)!=null;
        public Dictionary<string,Delegate> Endpoints=[];
        public IPCProvider(Autorotation.PlanManager manager){_bossmod=manager.Bossmods;RegisterPlans(manager);}
        private void Register<T>(string name, Func<T> f,bool command=false)=>Endpoints.Add(name,f);
        private void Register<T1,T>(string name, Func<T1,T> f,bool command=false)=>Endpoints.Add(name,f);
        private void Register<T1,T2,T>(string name, Func<T1,T2,T> f,bool command=false)=>Endpoints.Add(name,f);
        private void Register<T1,T2,T3,T>(string name, Func<T1,T2,T3,T> f,bool command=false)=>Endpoints.Add(name,f);
        private Action Event(string name)=>()=>++ChangeEvents;
        private static string ToJson<T>(T value)=>JsonSerializer.Serialize(value);
        private static Class ParseClass(uint c)=>(Class)c;
    }
}
namespace BossMod.Autorotation
{
    public enum PlanExecutor{Automatic,BossMod,RotationSolver}
    public enum StrategyTarget{Automatic,EnemyWithHighestPriority,Explicit}
    public sealed record Forced(StrategyTarget Target,int TargetParam);
    public enum PvPCompatibility{None,PvPOnly,Any}
    public class RotationModuleDefinition
    {
        public bool[] Classes=[true,true];
        public int MinLevel=1,MaxLevel=100;
        public bool CanUseWhileRoleplaying=true;
        public PvPCompatibility PvP;
    }
    public interface IRotationModuleData
    {
        Type Type{get;}
        RotationModuleDefinition Definition{get;}
        Func<IRotationModuleHost,Actor,StrategyModule> Builder{get;}
    }
    public sealed record ModuleData(Type Type,RotationModuleDefinition Definition,Func<IRotationModuleHost,Actor,StrategyModule> Builder):IRotationModuleData;
    public interface IRotationModuleHost {}
    public sealed class StrategyModule(PlanManager manager)
    {
        public static int Executed,Disposed;
        public static Action? OnExecute,OnDispose;
        public bool WantsLoSFix=>true;
        public void Execute(object values,Actor? target,float delay,bool moving){++Executed;++manager.Hints.PlanActions;OnExecute?.Invoke();}
        public void Dispose(){++Disposed;OnDispose?.Invoke();}
        public string DescribeState()=>"fixture";
    }
    public sealed class ClassMCHUtility;
    public sealed class ClassBRDUtility;
    public static class RotationModuleRegistry { public static bool IsAutomovementModule(Type t)=>false; }
    public static class PlanFactory { public static bool IsActionModule(RotationModuleDefinition d)=>true; }
    public static class Integrity { public static bool Accept(Type t,Func<IRotationModuleHost,Actor,StrategyModule> b)=>true; }
    public static class Transformation { public static bool IsTransformStatus(object? v)=>false; public static bool HasTransformationStatus(Actor a)=>false; }
    public sealed class PlannerConfig
    {
        public bool ResumePlanOnCombatEnd=true,PlannedPullSafety=true,SuspendPlanOnDeath=true,SuspendPlanOnLuring=true;
        public float EarlyPullThreshold=2;
    }
    public sealed class Plan
    {
        public string Guid="selected",Name="fixture plan";
        public Type Encounter=typeof(BossModule);
        public Class Class=Class.MCH;
        public int Level=100;
        public PlanExecutor Executor=PlanExecutor.BossMod;
        public List<ModuleData> Modules=[];
    }
    public sealed class PlanDatabase
    {
        public sealed class PlanList { public int SelectedIndex=-1; public List<Plan> Plans=[]; }
        public Dictionary<Type,Dictionary<Class,PlanList>> Plans=[];
        public bool RecoveryRequired;
        public const string RecoveryWarning="Fixture recovery";
        public enum PlanEditResult { Committed,Rejected,Uncertain }
        public PlanEditResult TrySelectPlan(Type module,Class job,int index)=>PlanEditResult.Rejected;
        public PlanEditResult TryAddPlan(Plan plan,bool select)=>PlanEditResult.Rejected;
        public PlanEditResult TryDeletePlan(Plan plan)=>PlanEditResult.Rejected;
        public int CreatingLookups;
        public PlanList GetPlans(Type mod,Class job)
        {
            if(!Plans.TryGetValue(mod,out var jobs)){++CreatingLookups;Plans[mod]=jobs=[];}
            if(!jobs.TryGetValue(job,out var list)){++CreatingLookups;jobs[job]=list=new();}
            return list;
        }
        public Plan? GetSelectedPlan(Type mod,Class job)=>!RecoveryRequired&&Plans.TryGetValue(mod,out var jobs)&&jobs.TryGetValue(job,out var l)?l.Plans.BoundSafeAt(l.SelectedIndex):null;
        public bool CanModifyStoredPlan(Plan p)=>!RecoveryRequired;
        public void ModifyManifest(Type mod,Class job){}
        public void ModifyPlan(Plan? a,Plan? b){}
    }
    public static class PlanShare{public static Plan? Decode(string s,out object? v){v=null;return null;}public static string EncodeJson(Plan p)=>JsonSerializer.Serialize(p.Guid);}
    public sealed class PlanExecution(BossModule module,Plan? plan)
    {
        public sealed class StateData;
        public BossModule Module=module;
        public Plan? Plan=plan;
        public Guid ObservationIdentity=Guid.NewGuid();
        public Forced? ActiveForcedTarget(WorldState w,int slot)=>Plan!=null?new(StrategyTarget.Explicit,1):null;
        public object? ActiveStrategyOverrides(int i,WorldState w,int slot)=>new object();
        public record ActionRow(string ModuleType,string TrackName);
        public static Action? OnUpcomingRead,OnObservationRead;
        public List<ActionRow> GetUpcomingPlannedActions(WorldState world,int slot,float lookAhead)
        {OnUpcomingRead?.Invoke();return Plan!=null?[new(nameof(ClassMCHUtility),"Tactician")]:[];}
        public StateData FindCurrentStateData()=>new();
        public PlanOccurrenceObservationV1.EntryObservation[] ObserveOccurrences(WorldState world,int slot,float horizon,bool prepull,out float? vt,out bool? clamped,out bool truncated)
        {OnObservationRead?.Invoke();vt=1;clamped=false;truncated=false;return [];}
    }
    public sealed class TargetResolver(WorldState w,AIHints hints,BossModuleManager b,Func<int> slot)
    {
        public Actor? ResolveTargetOverride(StrategyTarget target,int param)=>b.ActiveModule?.PrimaryActor;
        public IEnumerable<Actor> ResolveTargetOverrideParty(StrategyTarget t,int i)=>[];
        public IEnumerable<Actor> ResolvePartyMembers(StrategyTarget t,int param)=>[];
        public WPos ResolveTargetLocation(StrategyTarget t,int p,float a,float b)=>new();
    }
    public sealed class LineOfSightFix { }
    public sealed class LineOfSightFixer(WorldState w,AIHints hints,Func<int> slot,Func<bool> wants):IDisposable
    { public LineOfSightFix? Fix=>wants()?new():null;public void Dispose(){} }
}
