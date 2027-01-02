namespace BossMod {
 public enum Positional { Any, Flank, Rear, Front }
 public static class Environment {public static long TickCount64;}
}
namespace Dalamud.Plugin.Ipc {
 public interface ICallGateSubscriber<T>{bool HasFunction{get;} T InvokeFunc();}
 public interface ICallGateSubscriber<T,R>{void InvokeAction(T value);void Subscribe(Action<T> action);void Unsubscribe(Action<T> action);}
 public interface ICallGateSubscriber<T1,T2,R>{void InvokeAction(T1 a,T2 b);}
 public sealed class Gate<T>:ICallGateSubscriber<T>{
  public bool Available=true,Fault=false;
  public T Value=default!;
  public int Polls;
  public bool HasFunction=>Available;
  public T InvokeFunc(){Polls++;if(!Available||Fault)throw new InvalidOperationException("provider unavailable");return Value;}
 }
 public sealed class EventGate<T,R>:ICallGateSubscriber<T,R>{
  public bool CanSubscribe=true;
  public Action<T>? Subscriber;
  public void InvokeAction(T value)=>Subscriber?.Invoke(value);
  public void Subscribe(Action<T> action){if(!CanSubscribe)throw new InvalidOperationException("event absent");Subscriber+=action;}
  public void Unsubscribe(Action<T> action)=>Subscriber-=action;
  public void LostSubscription()=>Subscriber=null;
 }
 public sealed class ActionGate<T1,T2,R>:ICallGateSubscriber<T1,T2,R>{public void InvokeAction(T1 a,T2 b){}}
}
namespace Dalamud.Plugin {
 using Dalamud.Plugin.Ipc;
 public interface IDalamudPluginInterface {
  IReadOnlyList<Plugin> InstalledPlugins {get;}
  ICallGateSubscriber<T> GetIpcSubscriber<T>(string name);
  ICallGateSubscriber<T,R> GetIpcSubscriber<T,R>(string name);
  ICallGateSubscriber<T1,T2,R> GetIpcSubscriber<T1,T2,R>(string name);
 }
 public sealed class Plugin{public bool IsLoaded=true;public string Name="Rotation Solver Reborn";}
 public sealed class FakePlugin:IDalamudPluginInterface {
  public Plugin P=new();
  public Gate<byte> Pos=new();
  public Gate<bool> Active=new(){Value=true};
  public EventGate<byte,object?> Event=new();
  public IReadOnlyList<Plugin> InstalledPlugins=>new[]{P};
  public ICallGateSubscriber<T> GetIpcSubscriber<T>(string name)=>(ICallGateSubscriber<T>)(object)(name.EndsWith("GetDesiredPositional")?(object)Pos:Active);
  public ICallGateSubscriber<T,R> GetIpcSubscriber<T,R>(string name)=>name.EndsWith("DesiredPositionalChanged")?(ICallGateSubscriber<T,R>)(object)Event:new EventGate<T,R>();
  public ICallGateSubscriber<T1,T2,R> GetIpcSubscriber<T1,T2,R>(string name)=>new ActionGate<T1,T2,R>();
 }
}
