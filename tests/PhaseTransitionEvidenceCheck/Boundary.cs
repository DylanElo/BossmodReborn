global using System.Text;
global using System.Runtime.CompilerServices;
namespace BossMod;
public class Actor {
 public ulong InstanceID; public uint OID; public int SpawnIndex; public string Type="BattleNPC"; public bool IsTargetable=true,InCombat=true,IsDead,IsDestroyed,IsAlly;
 public bool IsDeadOrDestroyed=>IsDead||IsDestroyed;
 public (uint CurHP,uint MaxHP) HPMP=(100,100);
 public float HPRatio=>HPMP.CurHP/(float)HPMP.MaxHP;
 public ulong TargetID;
 public CastInfo? CastInfo;
}
public class CastInfo {
 public (uint ID,string Type,uint Raw) Action;
 public ulong TargetID; public float ElapsedTime,TotalTime,RemainingTime;public bool Interruptible,EventHappened;
}
public class ActorList {
 public List<Actor> Actors=[];
 public Actor? Find(ulong id)=>Actors.FirstOrDefault(a=>a.InstanceID==id);
}
public class Party { public Actor? Player()=>null; }
public class WorldState {
 public DateTime CurrentTime=new(2026,1,1);
 public ActorList Actors=new(); public Party Party=new(); public (uint Index,ulong QPC) Frame=(1,1);public ulong QPF=1000;
 public ushort CurrentZone=1,CurrentCFCID=1;
}
public class BossComponent { public virtual void Update(){}}
public class MarkerComponent:BossComponent {}
public partial class BossModule(WorldState ws,Actor primary) {
 public WorldState WorldState=ws;
 public Actor PrimaryActor=primary;
 public StateMachine StateMachine=new([]);
 public List<BossComponent> Components=[];
 public List<string> Errors=[];
 protected bool CheckPull()=>PrimaryActor.IsTargetable&&PrimaryActor.InCombat;
 protected virtual void UpdatePreModuleActivation(){}
 protected virtual void UpdateModule(){}
 public List<Actor> Enemies(uint id)=>WorldState.Actors.Actors.Where(a=>a.OID==id).ToList();
 public T? FindComponent<T>() where T:BossComponent=>Components.OfType<T>().FirstOrDefault();
 public void ReportError(object? _,string s)=>Errors.Add(s);
 public static object WindowConfig=new();
}
public static class Service{public static void Log(string s){}}
public static class UIText{public static void DrawHint(string a,object b){}}
public static class GeneratedEnumMetadata{public static string Name(Type t,uint v)=>v.ToString();}
