using BossMod;
using BossMod.Dawntrail.Ultimate.DMU;

internal static partial class EncounterChecks
{
    private static bool SameSpot(WPos? spot, WPos expected) => spot is { } value && value.AlmostEqual(expected, 0.1f);

    // The components are internal to the plugin, so their spot methods are reached by reflection.
    private static WPos? ComponentSpot(BossComponent component, string method, params object[] args)
        => (WPos?)component.GetType().GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(component, args);

    private static void CheckOldTrines()
    {
        var config = Service.Config.Get<DMUConfig>();
        var previous = config.P2Trine;
        // Six outer Trine positions, compass bearings N, NE, SE, S, SW, NW as they appear on Yan Flash's diagrams.
        float[] bearings = [11, 71, 131, 191, 251, 311];
        // Yan Flash priority. Tanks: N > NW > NE > SW. Everyone else: S > SE > SW > NE.
        int[] tankOrder = [0, 5, 1, 4];
        int[] partyOrder = [3, 2, 4, 1];
        var spots = bearings.Select(b => new WPos(100 + 15.5f * MathF.Sin(b * MathF.PI / 180), 100 - 15.5f * MathF.Cos(b * MathF.PI / 180))).ToArray();
        for (var a = 0; a < 4; ++a)
        for (var b = a + 1; b < 5; ++b)
        for (var c = b + 1; c < 6; ++c)
        {
            using var f = new Fixture("DMU");
            DMUParty(f);
            f.AddActor(0x205, (uint)OID.BossP2, ActorType.Enemy, Class.None, new(100, 100));
            f.EnterState(1, f.Module.StateMachine.Phases[1].InitialState.ID);
            f.Tick();
            int[] set = [a, b, c];
            for (var i = 0; i < 3; ++i)
                f.AddActor((ulong)(0x600 + i), (uint)OID.YellowTriangle, ActorType.EventObj, Class.None, spots[set[i]]);
            config.P2Trine = DMUConfig.P2TrineStrategy.OldTrines;
            var trine = f.Activate("BossMod.Dawntrail.Ultimate.DMU.Trine");
            var tank = spots[tankOrder.First(set.Contains)];
            var party = spots[partyOrder.First(set.Contains)];
            Check(SameSpot(TrineSpot(f, trine, 0), tank), $"DMU old Trines set{a}{b}{c} MT previews the northmost 1st Trine");
            Check(SameSpot(TrineSpot(f, trine, 1), f.Module.Center + (tank - f.Module.Center).Normalized() * 18.5f),
                $"DMU old Trines set{a}{b}{c} OT takes the outer edge of the tank Trine");
            for (var slot = 2; slot < 8; ++slot)
                Check(SameSpot(TrineSpot(f, trine, slot), party), $"DMU old Trines set{a}{b}{c} role{slot} takes the southmost 1st Trine");
            Check(!SameSpot(tank, party), $"DMU old Trines set{a}{b}{c} separates tanks from the party");
        }

        // The newer method stays as it was: party clockwise from A, tanks counterclockwise from 1.
        {
            using var f = new Fixture("DMU");
            DMUParty(f);
            f.AddActor(0x205, (uint)OID.BossP2, ActorType.Enemy, Class.None, new(100, 100));
            f.EnterState(1, f.Module.StateMachine.Phases[1].InitialState.ID);
            f.Tick();
            f.World.Execute(new WaymarkState.OpWaymarkChange(Waymark.A, new(100, 0, 80)));
            f.World.Execute(new WaymarkState.OpWaymarkChange(Waymark.N1, new(88, 0, 88)));
            int[] set = [0, 2, 4];
            for (var i = 0; i < 3; ++i)
                f.AddActor((ulong)(0x600 + i), (uint)OID.YellowTriangle, ActorType.EventObj, Class.None, spots[set[i]]);
            config.P2Trine = DMUConfig.P2TrineStrategy.MidTrines;
            var trine = f.Activate("BossMod.Dawntrail.Ultimate.DMU.Trine");
            Check(SameSpot(TrineSpot(f, trine, 2), spots[0]), "DMU Mid Trines party still goes clockwise from A");
            Check(SameSpot(TrineSpot(f, trine, 0), spots[4]), "DMU Mid Trines tank still goes counterclockwise from 1");
        }
        config.P2Trine = previous;

        static WPos? TrineSpot(Fixture f, BossComponent component, int slot)
        {
            WPos? result = null;
            var method = component.GetType().GetMethod("DrawSafeSpots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            method.Invoke(component, [slot, f.World.Party[slot]!, (Action<WPos, float, uint, float>)((position, _, _, _) => result = position)]);
            return result;
        }
    }

    private static void CheckYarnForsakenSpots()
    {
        var config = Service.Config.Get<DMUConfig>();
        foreach (var yarn in new[] { true, false })
        {
            config.YarnPirenStrategy = yarn;
            using var f = new Fixture("DMU");
            DMUParty(f);
            var helper = f.AddActor(0x510, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100));
            var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.P5ForsakenBait");
            WPos? Spot() => ComponentSpot(component, "CurrentSafeSpot");
            WPos start = yarn ? new(107, 93) : new(100, 113.5f);
            WPos[] route = yarn
                ? [new(107, 107), new(93, 107), new(93, 93), new(107, 93)]
                : [new(94, 106), new(94, 94), new(106, 94), new(106, 106)];
            var name = yarn ? "Yarn" : "Kefka Bin";
            Check(SameSpot(Spot(), start), $"DMU {name} Forsaken starts at its first bait spot");
            var previous = start;
            for (var wave = 0; wave < 4; ++wave)
            {
                f.StartCast(helper, (uint)AID.ForsakenAOEBait, 5, location: previous);
                Check(SameSpot(Spot(), route[wave]), $"DMU {name} Forsaken wave {wave + 1} moves clockwise during the cast");
                f.EventCast(helper, (uint)AID.ForsakenAOEBait);
                f.FinishCast(helper);
                if (wave == 3)
                    break;
                Check(SameSpot(Spot(), route[wave]), $"DMU {name} Forsaken wave {wave + 1} holds after the bait resolves");
                ((BossMod.Components.CastCounter)component).NumCasts = 0; // the timeline does this at each following raidwide
                Check(SameSpot(Spot(), route[wave]), $"DMU {name} Forsaken wave {wave + 1} holds after the timeline resets its counter");
                previous = route[wave];
            }
            Check(Spot() == null, $"DMU {name} Forsaken shows no spot after the 4th wave");

            using var blocked = new Fixture("DMU");
            DMUParty(blocked);
            var all = blocked.Activate("BossMod.Dawntrail.Ultimate.DMU.P5ForsakenBait");
            for (var i = 0; i < route.Length; ++i)
                blocked.StartCast(blocked.AddActor((ulong)(0x520 + i), (uint)OID.Helper, ActorType.Enemy, Class.None, route[i]), (uint)AID.ForsakenAOEBait, 5, location: route[i]);
            Check(ComponentSpot(all, "CurrentSafeSpot") == null, $"DMU {name} Forsaken shows no spot when every candidate is covered");
        }
        config.YarnPirenStrategy = false;
    }
}
