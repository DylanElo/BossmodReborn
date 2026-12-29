using BossMod;
using BossMod.Components;
using M9 = BossMod.Dawntrail.Savage.M09SVampFatale;

// M9S: who takes which Hell in a Cell tower and where each role drops its Aetherletting puddle.
// Expected values are the JP Game8 (Nukemaru) strategy: towers clockwise from north are tank, melee, ranged, healer,
// MT light party first; puddles clockwise from NNW are MT, D4, H2, D2, ST, D1, H1, D3.
internal static partial class EncounterChecks
{
    private const string M9Name = "BossMod.Dawntrail.Savage.M09SVampFatale.";

    static partial void CheckM09RoleSpots()
    {
        foreach (var game8 in new[] { true, false })
        {
            RunGroup($"M9 Hell in a Cell tower order ({(game8 ? "Game8" : "Hector")})", () =>
            {
                using var f = SavageFixture("M09SVampFatale");
                var config = Service.Config.Get<M9.M09SVampFataleConfig>();
                var (assign, order) = (config.Assignments, config.EnableTowerOrder);
                WithConfig(() =>
                {
                    config.Assignments = game8 ? M9.M09SVampFataleConfig.AssignmentStrategy.Game8 : M9.M09SVampFataleConfig.AssignmentStrategy.Hector;
                    config.EnableTowerOrder = true;
                }, () => (config.Assignments, config.EnableTowerOrder) = (assign, order), () =>
                {
                    var towers = (GenericTowers)f.Activate(M9Name + "BloodyBondage");
                    // north, east, south, west
                    WPos[] spots = [Clock(0, 10), Clock(2, 10), Clock(4, 10), Clock(6, 10)];
                    // MT/H1/M1/R1 then OT/H2/M2/R2, each as the index of their tower clockwise from north
                    int[] expected = game8 ? [0, 0, 3, 3, 1, 1, 2, 2] : [0, 0, 1, 1, 2, 2, 3, 3];
                    var deadline = true;
                    for (var wave = 0; wave < 2; ++wave)
                    {
                        Actor[] casters = [.. Enumerable.Range(0, 4).Select(i => Helper(f, 0x500u + (ulong)(wave * 4 + i), spots[i]))];
                        // cast order is not clockwise order
                        foreach (var i in new[] { 2, 0, 3, 1 })
                            f.StartCast(casters[i], (uint)M9.AID.BloodyBondage, 6, location: spots[i]);
                        foreach (var slot in Everyone.Where(s => s % 2 == wave))
                        {
                            var hints = f.Hints(towers, slot, (PartyRolesConfig.Assignment)slot);
                            // the tower is either the only one not forbidden, or the one the goal points at
                            int[] picked = hints.ForbiddenZones.Count > 0
                                ? [.. Enumerable.Range(0, 4).Where(t => hints.ForbiddenZones.All(z => z.shapeDistance.Distance(spots[t]) > 0))]
                                : [.. Enumerable.Range(0, 4).Where(t => hints.GoalZones.Any(g => g(spots[t]) > 0))];
                            Check(picked.SequenceEqual([expected[slot]]),
                                $"M9 {(game8 ? "Game8" : "Hector")} wave {wave + 1} {SlotNames[slot]} takes tower {expected[slot] + 1} clockwise from north (got {string.Join(',', picked.Select(p => p + 1))})");
                            deadline &= game8 == (hints.ForbiddenZones.Count > 0);
                        }
                        foreach (var caster in casters)
                        {
                            f.EventCast(caster, (uint)M9.AID.BloodyBondage);
                            f.FinishCast(caster);
                        }
                    }
                    Check(deadline, "M9 Game8 has you in the tower when the cast ends, Hector only walks you there");
                });
            });

            RunGroup($"M9 Aetherletting puddle spots ({(game8 ? "Game8" : "Hector")})", () =>
            {
                using var f = SavageFixture("M09SVampFatale");
                var config = Service.Config.Get<M9.M09SVampFataleConfig>();
                var (assign, stat) = (config.Assignments, config.EnableStaticAetherlettingPuddle);
                WithConfig(() =>
                {
                    config.Assignments = game8 ? M9.M09SVampFataleConfig.AssignmentStrategy.Game8 : M9.M09SVampFataleConfig.AssignmentStrategy.Hector;
                    config.EnableStaticAetherlettingPuddle = true;
                }, () => (config.Assignments, config.EnableStaticAetherlettingPuddle) = (assign, stat), () =>
                {
                    var puddles = f.Activate(M9Name + "AetherlettingPuddle");
                    foreach (var slot in Everyone)
                        f.StartCast(Helper(f, 0x500u + (ulong)slot, new(100, 100)), (uint)M9.AID.AetherlettingPuddle, 5, Player(f, slot).InstanceID);
                    // degrees: south 0, east 90, north 180. MT, OT, H1, H2, M1, M2, R1, R2.
                    float[] bearing = [-157.5f, 22.5f, -67.5f, 112.5f, -22.5f, 67.5f, -112.5f, 157.5f];
                    foreach (var slot in Everyone)
                    {
                        var hints = f.Hints(puddles, slot, (PartyRolesConfig.Assignment)slot);
                        var spot = new WPos(100, 100) + 18f * bearing[slot].Degrees().ToDirection();
                        Check(hints.GoalZones.Count == 1 && hints.GoalZones[0](spot) > 0, $"M9 {(game8 ? "Game8" : "Hector")} {SlotNames[slot]} drops their puddle at bearing {bearing[slot]}");
                    }
                });
            });
        }
    }
}
