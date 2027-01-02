// Explicit modeled game boundary; production guide, enums and coordinate math are linked, not copied.
namespace BossMod
{
    enum ActorType { Player }
    record ActionRef(uint ID);
    record ActorCastInfo(ActionRef Action, bool EventHappened = false);
    record ActorCastEvent(ActionRef Action);
    record ActorStatus(DateTime ExpireAt);
    sealed class Actor(ulong id, uint oid, WPos position)
    {
        public readonly ulong InstanceID = id;
        public readonly uint OID = oid;
        public WPos Position = position;
        public bool IsDeadOrDestroyed;
        public ActorCastInfo? CastInfo;
        public readonly Dictionary<uint, ActorStatus> Statuses = [];
        public ActorStatus? FindStatus(uint sid) => Statuses.GetValueOrDefault(sid);
    }
    sealed class PartyState
    {
        public const int MaxPartySize = 8;
        public readonly Actor?[] Players = new Actor?[8];
        public Actor? this[int slot] => Players[slot];
    }
    sealed class WorldInput { public DateTime CurrentTime = new(2027,1,3); }
    sealed class ArenaBounds { public float Radius=20f; }
    sealed class ArenaInput
    {
        public readonly ArenaBounds Bounds = new();
        public readonly List<(WPos position,float radius,uint color)> Circles=[];
        public void ZoneCircleOutline(WPos p,float radius,uint color,float thickness) => Circles.Add((p,radius,color));
    }
    static class Colors { public const uint Safe=1,PlayerInteresting=2; }
    sealed class BossModule
    {
        public readonly WPos Center = new(100,100);
        public readonly PartyState Raid = new();
        public readonly WorldInput WorldState = new();
        public readonly ArenaInput Arena = new();
        public readonly Dawntrail.Ultimate.DMU.Crystals Crystals = new();
        public T? FindComponent<T>() where T:class => Crystals as T;
        public DateTime CastFinishAt(ActorCastInfo spell) => WorldState.CurrentTime.AddSeconds(8);
    }
    class BossComponent(BossModule module)
    {
        public BossModule Module=>module;
        protected PartyState Raid=>module.Raid;
        protected WorldInput WorldState=>module.WorldState;
        protected ArenaInput Arena=>module.Arena;
        public class TextHints : List<(string,bool)> { public void Add(string msg,bool risk=true)=>Add((msg,risk)); }
        public virtual void OnCastStarted(Actor caster,ActorCastInfo spell){}
        public virtual void OnEventCast(Actor caster,ActorCastEvent spell){}
        public virtual void AddHints(int slot,Actor actor,TextHints hints){}
        public virtual void DrawArenaForeground(int slot,Actor actor){}
        public virtual void AddAIHints(){}
    }
    sealed class PartyRolesConfig
    {
        public enum Assignment { MT,OT,H1,H2,M1,M2,R1,R2,Unassigned }
        public bool Valid=true;
        public int[] Slots=Enumerable.Range(0,8).ToArray();
        public int[] SlotsPerAssignment(PartyState p) => Valid ? Slots : [];
    }
    static class Service
    {
        public static readonly ConfigStore Config=new();
        public sealed class ConfigStore
        {
            readonly Dawntrail.Ultimate.DMU.DMUConfig dmu=new();
            readonly PartyRolesConfig roles=new();
            public T Get<T>() where T:class => typeof(T)==typeof(Dawntrail.Ultimate.DMU.DMUConfig)?(T)(object)dmu:(T)(object)roles;
        }
    }
}
namespace BossMod.Dawntrail.Ultimate.DMU
{
    sealed class DMUConfig { public bool YarnPirenStrategy=true; }
    sealed class Crystals
    {
        public readonly List<(Actor actor,uint colour)> crystals=[];
        public (Actor actor,uint colour) StoredCrystal(uint oid) => crystals.FirstOrDefault(a=>a.actor.OID==oid);
    }
}
