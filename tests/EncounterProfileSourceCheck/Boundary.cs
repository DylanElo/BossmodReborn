using BossMod.Dawntrail.Ultimate.DMU;
namespace BossMod
{
    // Boundary stub: no runtime registry, fixture geometry or game information.
    internal enum Class { WAR, PLD, WHM, SCH, VPR, SAM, MCH, BRD }
    internal static class Service
    {
        internal static readonly ConfigStore Config = new();
        internal sealed class ConfigStore
        {
            private readonly DMUConfig _dmu = new();
            private readonly PartyRolesConfig _roles = new();
            internal T Get<T>() where T:class => typeof(T)==typeof(DMUConfig)?(T)(object)_dmu:(T)(object)_roles;
        }
    }
}
internal sealed class Fixture
{
    internal void AddPlayer(int slot, BossMod.Class job) {}
}
