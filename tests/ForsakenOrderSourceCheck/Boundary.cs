using BossMod;
using BossMod.Components;
namespace BossMod
{
    enum Sign { Bind1, Ignore1, Bind2, Ignore2 }
    record Actor(ulong InstanceID, Job Class, WPos Position);
    record ActionRef(uint ID);
    record ActorCastEvent(ActionRef Action,uint GlobalSequence=0) {
        internal readonly List<Target> Targets=[];
        internal record Target(ulong ID);
    }
    enum Job { Support, DPS }
    static class JobExtensions { public static bool IsSupport(this Job c)=> c==Job.Support; }
    sealed class PartyState {
        public const int MaxPartySize=8;
        public readonly (ulong ContentId,ulong InstanceId)[] Members=Enumerable.Range(0,8).Select(i=>((ulong)(i+1),(ulong)(100+i))).ToArray();
        public Actor? this[int slot] => (uint)slot<8 ? new((ulong)(slot+100), slot<4?Job.Support:Job.DPS,new(100,100)) : null;
        public int FindSlot(ulong id) => id>=100 && id<108 ? (int)id-100 : -1;
    }
    sealed class WaymarkInput { readonly ulong[] targets=new ulong[4];public ulong this[Sign s] {get=>targets[(int)s];set=>targets[(int)s]=value;} }
    sealed class WorldInput {
        public readonly WaymarkInput Waymarks=new();
        public DateTime CurrentTime = new(2027,1,1);
        public DateTime FutureTime(double sec)=>CurrentTime.AddSeconds(sec);
    }
    sealed class ArenaInput { public readonly WPos Center=new(100,100); }
    sealed class BossModule {
        public readonly PartyState Raid=new(); public readonly WorldInput WorldState=new(); public readonly ArenaInput Arena=new();
        private readonly List<BossComponent> _components=[];
        public void Add(BossComponent c)=>_components.Add(c);
        public T? FindComponent<T>() where T:BossComponent => _components.OfType<T>().FirstOrDefault();
    }
    abstract class BossComponent(BossModule module) {
        protected BossModule Module=>module;
        protected PartyState Raid=>module.Raid; protected WorldInput WorldState=>module.WorldState; protected ArenaInput Arena=>module.Arena;
        public virtual void Update() {}
        public virtual void OnMapEffect(byte index,uint state) {}
        public virtual void OnEventCast(Actor caster,ActorCastEvent ev) {}
        public virtual void OnEventIcon(Actor actor,uint icon,ulong target) {}
    }
    sealed class PartyRolesConfig {
        public enum Assignment { MT, OT, H1, H2, M1, M2, R1, R2 }
        public Assignment this[ulong contentId] => (Assignment)(contentId-1);
        public int[] SlotsPerAssignment(PartyState r)=>Enumerable.Range(0,8).ToArray();
    }
    sealed class DMUConfig {
        public enum P2ForsakenStrategy { South_Adjust, Kroxy_Rinon_Melee_Flex, LPDU, Meow_Markerless, Meow_DN_ZENITH_Markers, ForsakenNone }
        public P2ForsakenStrategy Forsaken=P2ForsakenStrategy.ForsakenNone;
        public bool YarnPirenStrategy=true; public bool YarnPirenSouthAdjust;
    }
    static class Service {
        public static readonly ConfigStore Config=new();
        public sealed class ConfigStore {
            readonly DMUConfig dmu=new(); readonly PartyRolesConfig roles=new();
            public T Get<T>() where T:class => typeof(T)==typeof(DMUConfig)?(T)(object)dmu:(T)(object)roles;
        }
    }
}
namespace BossMod.Components
{
    class GenericTowers(BossModule module,uint aid):BossComponent(module) {
        public readonly uint WatchedAction=aid;
        public struct Tower(WPos pos,float radius,int min,int max,BitMask mask,DateTime activation) {
            public WPos Position=pos; public DateTime Activation=activation;
        }
        public readonly List<Tower> Towers=[];
    }
}
