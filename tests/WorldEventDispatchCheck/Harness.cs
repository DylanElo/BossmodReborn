global using System.Runtime.InteropServices;
using System.Collections.Concurrent;
using System.Diagnostics;
namespace BossMod
{
partial class WorldState
{
    public sealed record Operation(int Id)
    {
        public void Execute(WorldState ws) { ws.Mutations.Add(Id); ws.Applied.Fire(this); }
    }
    public List<int> Mutations {get;}=[];
    public Event<Operation> Applied {get;}=new();
    public Event<Operation> Modified {get;}=new();
}
partial class WorldStateGameSync
{
    private readonly WorldState _ws;
    private readonly WorldEventDispatch<WorldState.Operation> _events = new();
    private int _updating;
    public WorldEventDispatch<WorldState.Operation> Queue => _events;
    public bool DirectFault;
    public WorldStateGameSync(WorldState ws) => _ws=ws;
    private void UpdateCore(TimeSpan p)
    {
        if (DirectFault) _ws.Execute(new(99));
        _events.DispatchGlobal(_ws.Execute);
        DispatchActorEvents(1);
        DispatchActorEvents(2);
    }
}
class LoggerStub
{
    public bool Throw;
    public int Calls;
    public void Error(Exception e,string text) { ++Calls; if(Throw) throw new InvalidOperationException("logging fault"); }
    public void Error(string text) { ++Calls; if(Throw) throw new InvalidOperationException("logging fault"); }
}
class NotificationStub
{
    public string? Title, Content;
    public TimeSpan InitialDuration;
    public Dalamud.Interface.ImGuiNotification.NotificationType Type;
}
class NotificationsStub { public void AddNotification(NotificationStub n) {} }
class FrameworkStub
{
    public bool IsInFrameworkUpdateThread=true;
    public Task<T> RunOnFrameworkThread<T>(Func<T> f)=>Task.Run(f);
}
class ConfigStub { public T Get<T>() where T:new()=>new(); }
static class Service
{
    public static ConfigStub Config=new();
    public static void Log(string text) {}
    public static LoggerStub Logger=new();
    public static NotificationsStub? Notifications=new();
    public static FrameworkStub Framework=new();
    public static GateFactoryStub PluginInterface=new();
}
class Countable {public int Calls; public void Update()=>++Calls; public void Clear()=>++Calls; public void Execute()=>++Calls;}
class Camera : Countable
{
    public static Camera? Instance;
    public int BorderClears;
    public void UpdateScreenRiskBorder(bool en,bool risk,uint color,float intensity) { if (!en) ++BorderClears; }
    public void DrawWorldPrimitives()=>++Calls;
    public void ClearInvalidObservationPrimitives()=>++BorderClears;
}
class Amex
{
    public int AutoQueue=77;
    public bool MoveMightInterruptCast=true;
    public int Gather;
    public void FinishActionGather()=>++Gather;
}
class Movement
{
    public object? DesiredDirection=new(), DesiredSpinDirection=new();
    public bool MovementBlocked=true;
}
class Ai { public Countable Controller=new(); }
class BroadcastStub { public int Releases; public void ReleaseHeldInputs()=>++Releases; }
partial class FrameUpdate
{
    private readonly WorldState ws;
    private readonly WorldStateGameSync wsSync;
    public readonly Amex amex=new();
    public readonly Movement movementOverride=new();
    public readonly Countable hints=new(),dtr=new(),partyRoles=new(),hintExecutor=new();
    public readonly Ai ai=new();
    public readonly BroadcastStub broadcast=new();
    private TimeSpan _prevUpdateTime;
    public int Encounters,Build,Plan,Move,Draw;
    public FrameUpdate(WorldState ws,WorldStateGameSync sync) { this.ws=ws; wsSync=sync; }
    private void UpdateEncounters()=>++Encounters;
    private void BuildEncounterHints()=>++Build;
    private void RunPlan()=>++Plan;
    private void RunAutomovement()=>++Move;
    private void DrawInterface()=>++Draw;
}
class CallContext
{
    public SourcePluginStub? SourcePlugin;
}
class SourcePluginStub { public string? InternalName; }
interface ICallGateProvider { CallContext? GetContext(); int SubscriptionCount {get;} }
class GateStub : ICallGateProvider
{
    public CallContext? GetContext()=>null;
    public int SubscriptionCount=>Receiver==null?0:1;
    public Action? Receiver=()=>{};
    public void SendMessage()=>Receiver?.Invoke();
}
class GateFactoryStub
{
    private readonly Dictionary<string,GateStub> _gates=new();
    public GateStub GetIpcProvider<T>(string name)
    {
        if(!_gates.TryGetValue(name,out var gate)) _gates.Add(name,gate=new());
        return gate;
    }
}
class BossStub(WorldState w) { public WorldState WorldState=>w; }
partial class IPCProvider
{
    private const string UnknownCaller="unknown", Prefix="test";
    private readonly BossStub _bossmod;
    private string _caller=UnknownCaller;
    private Action? _sendPlanAuthorityRevocation;
    private int _planAuthorityRevoked;
    private readonly ConcurrentQueue<(string Name, Action Send)> _events=[];
    public IPCProvider(WorldState w)=>_bossmod=new(w);
    public T Request<T>(Func<T> f)=>Invoke(new GateStub(),f);
    public void Queue(string name, Action send)=>Enqueue(new GateStub(),name,send);
    public Action BindEvent(string name,Action action)
    {
        Service.PluginInterface.GetIpcProvider<object>(Prefix+name).Receiver=action;
        return Event(name);
    }
}
}
namespace Dalamud.Interface.ImGuiNotification
{
    public enum NotificationType { Error }
}

namespace BossMod.AI { sealed class AIConfig { public bool BroadcastToSlaves { get; set; } } }
namespace Dalamud.Game.ClientState.Keys { public enum VirtualKey { F10, T, G, SPACE, NUMPAD0, NUMPAD2, NUMPAD4, NUMPAD6, NUMPAD8 } }
