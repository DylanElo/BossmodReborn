using BossMod;
using BossMod.Components;
using BossMod.Dawntrail.Ultimate.DMU;

internal static partial class EncounterChecks
{
    // Native synthetic event source, not a captured duplicate live packet.
    // Do not collapse anonymous legacy receipts or assume the next map pair
    // cannot arrive before the previous pair's effects.
    private static void CheckForsakenObservationDuplicates()
    {
        var cfg = Service.Config.Get<DMUConfig>();
        var old = (cfg.YarnPirenStrategy, cfg.YarnPirenSouthAdjust);
        try
        {
            cfg.YarnPirenStrategy = true;
            foreach (var south in new[] { false, true })
            {
                cfg.YarnPirenSouthAdjust = south;
                using var f = new Fixture("DMU");
                DMUParty(f);
                var shapes = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenShapes");
                var towers = (GenericTowers)f.Activate("BossMod.Dawntrail.Ultimate.DMU.PathOfLight");
                var helper = f.AddActor(0x300, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100));
                for (var slot = 0; slot < 8; ++slot)
                {
                    var icon = slot is 0 or 4 ? IconID.TowerStackIcon : slot < 4 ? IconID.TowerConeIcon : IconID.TowerSpreadIcon;
                    f.World.Execute(new ActorState.OpIcon(f.World.Party[slot]!.InstanceID, (uint)icon, 0));
                }
                void Map(byte index) => f.World.Execute(new WorldState.OpMapEffect(index, 0x00020001));
                void Resolve(WPos pos, uint sequence)
                {
                    f.World.Execute(new ActorState.OpMove(helper.InstanceID, new(pos.X, 0, pos.Z, 0)));
                    f.World.Execute(new ActorState.OpCastEvent(helper.InstanceID,
                        new(new(ActionType.Spell, (uint)AID.ThePathOfLight), 0, 0, 1, default, sequence, 0, default)));
                    shapes.Update();
                    towers.Update();
                }
                int Wave() => Read<int>(shapes, "currentTowerSet");
                Map(3); Map(5); Map(3);
                Check(towers.Towers.Count == 2, $"DMU Forsaken ({south}): identical same-frame active map observation creates no extra tower");
                var earlier = towers.Towers.ToArray();
                Map(2); Map(4);
                Check(towers.Towers.Count == 4, $"DMU Forsaken ({south}): next observed map pair may overlap the previous pair");
                Resolve(earlier[0].Position, 101);
                Check(Wave() == 1 && towers.Towers.Count == 3, $"DMU Forsaken ({south}): one observed resolution cannot advance wave");
                f.World.Frame.Timestamp = f.Now.AddSeconds(0.1);
                Resolve(earlier[0].Position, 101);
                Check(Wave() == 1 && towers.Towers.Count == 3, $"DMU Forsaken ({south}): same identified repeated resolution does not advance wave");
                Resolve(earlier[1].Position, 102);
                Check(Wave() == 2 && towers.Towers.Count == 2, $"DMU Forsaken ({south}): distinct second effect advances and preserves next towers");
                var next = towers.Towers.ToArray();
                Resolve(next[0].Position, 103);
                Check(Wave() == 2, $"DMU Forsaken ({south}): same helper with a distinct global sequence remains a new effect");
                Resolve(next[1].Position, 104);
                Check(Wave() == 3 && towers.Towers.Count == 0, $"DMU Forsaken ({south}): next two distinct effects complete next wave");
            }
        }
        finally { (cfg.YarnPirenStrategy, cfg.YarnPirenSouthAdjust) = old; }
    }
}
