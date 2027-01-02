using BossMod;
// Model only the read-only input boundaries used by the extracted methods.
// Synthetic values of icon IDs intentionally aren't claimed to be captured native packets.
enum AID { ThePathOfLight = 17 }
enum IconID { TowerSpreadIcon = 100, TowerConeIcon, TowerStackIcon }
enum Sign { Bind1, Ignore1, Bind2, Ignore2 }
record Actor(ulong InstanceID, Job Class);
record ActionRef(uint ID);
// The W8 fixture has anonymous zero-sequence effects; the separate order suite covers identified receipts.
record ActorCastEvent(ActionRef Action, uint GlobalSequence = 0);
enum Job { Support, DPS }
static class JobExtensions { public static bool IsSupport(this Job c)=> c==Job.Support; }
sealed class RaidState(int[] mapping) {
    public Actor? this[int slot] => (uint)slot<8 ? new((ulong)(slot+100), Array.IndexOf(mapping,slot)<4 ? Job.Support : Job.DPS) : null;
    public int FindSlot(ulong id) => id>=100 && id<108 ? (int)id-100 : -1;
    public int[] Slots => mapping;
}
sealed class WaymarkInput {
    readonly ulong[] targets = new ulong[4];
    public ulong this[Sign s] { get => targets[(int)s]; set => targets[(int)s]=value; }
}
sealed class WorldInput { public readonly WaymarkInput Waymarks = new(); }
sealed class BossModule(int[] slots) { public readonly RaidState Raid = new(slots); public readonly WorldInput WorldState = new(); }
abstract class BossComponent(BossModule module) {
    protected RaidState Raid => module.Raid;
    protected WorldInput WorldState => module.WorldState;
    public virtual void Update() {}
    public virtual void OnEventCast(Actor actor,ActorCastEvent ev) {}
    public virtual void OnEventIcon(Actor actor,uint icon,ulong target) {}
}
sealed class PartyRolesConfig {
    public enum Assignment : byte { MT, OT, H1, H2, M1, M2, R1, R2 }
    public int[] SlotsPerAssignment(RaidState r) => r.Slots;
}
sealed class DMUConfig {
    public enum P2ForsakenStrategy { South_Adjust, Kroxy_Rinon_Melee_Flex, LPDU, Meow_Markerless, Meow_DN_ZENITH_Markers, ForsakenNone }
    public P2ForsakenStrategy Forsaken = P2ForsakenStrategy.ForsakenNone;
    public bool YarnPirenStrategy=true;
    public bool YarnPirenSouthAdjust;
}
static class Service {
    public static ConfigStore Config = new();
    public sealed class ConfigStore {
        readonly DMUConfig dmu = new();
        readonly PartyRolesConfig roles = new();
        public T Get<T>() where T : class => typeof(T)==typeof(DMUConfig) ? (T)(object)dmu : (T)(object)roles;
    }
}
