using System.Numerics;
using BossMod;
using BossMod.Dawntrail.Ultimate.DMU;

internal static partial class EncounterChecks
{
    // Expected values are transcribed from reading the Yan Flash diagrams; they do not prove the reading itself.
    static partial void CheckDMUYanFlash()
    {
        var config = Service.Config.Get<DMUConfig>();
        var previous = config.YarnPirenStrategy;
        config.YarnPirenStrategy = true;
        CheckYarnGravenImage3();
        CheckYarnBlizzardSpread();
        CheckYarnAntiLight();
        CheckYarnGravitasSpread();
        CheckYarnLimitCut();
        config.YarnPirenStrategy = previous;
    }

    private static void CheckYarnGravitasSpread()
    {
        // Slots are MT, OT, H1, H2, M1, M2, R1, R2. West/east must not change between the two sets.
        (float x, float z)[] first = [(-8.5f, 0), (8.5f, 0), (-12f, 13f), (12f, 13f), (-8.5f, 0), (8.5f, 0), (-12f, 13f), (12f, 13f)];
        using var f = new Fixture("DMU");
        DMUParty(f);
        var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.Gravitas");
        // NORTH is the component's name for the first set, which Yarn plays with the puddles south.
        foreach (var (side, mirror) in new[] { (P1GravitasData.Side.NORTH, 1f), (P1GravitasData.Side.SOUTH, -1f) })
        {
            component.GetType().GetField("side")!.SetValue(component, side);
            for (var slot = 0; slot < 8; ++slot)
            {
                var spot = ComponentSpot(component, "SpreadSpot", (PartyRolesConfig.Assignment)slot);
                WPos expected = new(100 + first[slot].x, 100 + mirror * first[slot].z);
                Check(SameSpot(spot, expected), $"DMU Yarn gravity spread, puddle side {side} slot {slot}: {spot} expected {expected}");
                // Furthest-reaching puddles seen in pulls on 30 Dec; a spread within 10y of one sets it off.
                if (first[slot].z != 0)
                    foreach (var puddle in new WPos[] { new(98.4f, 109.5f), new(101.3f, 109.9f), new(101.3f, 107.2f), new(99, 109.4f) })
                        Check((spot!.Value - new WPos(puddle.X, 100 + mirror * (puddle.Z - 100))).Length() > 10.3f, $"DMU Yarn gravity spread clears puddle {puddle}: {spot}");
            }
        }
    }

    // Yan's macros: from where Kefka's first dash lands, the numbers line up going the opposite way to Kefka's turn,
    // #1 half a step from the landing and each next one 45 degrees further.
    private static void CheckYarnLimitCut()
    {
        for (var arrival = 0; arrival < 360; arrival += 45)
        foreach (var turn in new[] { 1, -1 }) // 1 is a clockwise Kefka
        {
            using var f = new Fixture("DMU");
            DMUParty(f);
            var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.UltimaBlasterLimitCut");
            var center = new WPos(100, 100);
            WDir Clockwise(WDir dir, float degrees) => dir.Rotate((-degrees).Degrees());
            var land = Clockwise(new(0, -1), arrival);
            var first = f.AddActor(0x930, (uint)OID.Helper, ActorType.Enemy, Class.None, center - land * 20f);
            var second = f.AddActor(0x931, (uint)OID.Helper, ActorType.Enemy, Class.None, center - Clockwise(land, 45f * turn) * 20f);
            f.EventCast(first, (uint)AID.UltimaBlaster);
            f.EventCast(second, (uint)AID.UltimaBlaster);
            uint[] icons = [(uint)IconID.OrbNumber1, (uint)IconID.OrbNumber2, (uint)IconID.OrbNumber3, (uint)IconID.OrbNumber4,
                (uint)IconID.OrbNumber5, (uint)IconID.OrbNumber6, (uint)IconID.OrbNumber7, (uint)IconID.OrbNumber8];
            for (var slot = 0; slot < 8; ++slot)
                component.OnEventIcon(f.World.Party[slot]!, icons[slot], f.World.Party[slot]!.InstanceID);
            for (var slot = 0; slot < 8; ++slot)
            {
                var expected = center + Clockwise(land, -turn * (22.5f + 45f * slot)) * 19f;
                var zone = f.Hints(component, slot, (PartyRolesConfig.Assignment)slot).ForbiddenZones[^1].shapeDistance;
                Check(zone.Distance(expected) > 0.5f && zone.Distance(center) < 0,
                    $"DMU Yarn limit cut landing {arrival} turn {turn}: #{slot + 1} stands where Yan's macro puts it, {expected}");
            }
        }
    }

    private static Actor AddFacing(Fixture f, ulong id, WPos position, float degrees)
    {
        var actor = f.AddActor(id, (uint)OID.Helper, ActorType.Enemy, Class.None, position);
        f.World.Execute(new ActorState.OpMove(id, new Vector4(position.X, 0, position.Z, degrees.Degrees().Rad)));
        return actor;
    }

    private static void CheckYarnGravenImage3()
    {
        // Slots are MT, OT, H1, H2, M1, M2, R1, R2; offsets from centre for the four thunder patterns.
        (float x, float z)[][] spread =
        [
            [(-6.3f, 6.3f), (-7.7f, 7.7f), (-7.7f, 6.3f), (-6.3f, 7.7f)],
            [(6.3f, 7.7f), (7.7f, 6.3f), (7.7f, 7.7f), (6.3f, 6.3f)],
            [(5.5f, 18f), (-5.5f, 18f), (5.5f, 18f), (-5.5f, 18f)],
            [(18f, -5.5f), (18f, 5.5f), (18f, 5.5f), (18f, -5.5f)],
            [(-7.7f, -6.3f), (-6.3f, -7.7f), (-6.3f, -6.3f), (-7.7f, -7.7f)],
            [(7.7f, -7.7f), (6.3f, -6.3f), (6.3f, -7.7f), (7.7f, -6.3f)],
            [(-18f, -5.5f), (-18f, 5.5f), (-18f, 5.5f), (-18f, -5.5f)],
            [(5.5f, -18f), (-5.5f, -18f), (5.5f, -18f), (-5.5f, -18f)],
        ];
        (bool alongNorthwest, float first, float second)[] patterns = [(true, -15f, 5f), (true, -5f, 15f), (false, -15f, 5f), (false, -5f, 15f)];
        for (var p = 0; p < 4; ++p)
        foreach (var stack in new[] { false, true })
        {
            using var f = new Fixture("DMU");
            DMUParty(f);
            f.Activate("BossMod.Dawntrail.Ultimate.DMU.LightningSafeSpots");
            var fire = f.Activate("BossMod.Dawntrail.Ultimate.DMU.GravenImage3FlagrantFire");
            var (alongNorthwest, first, second) = patterns[p];
            fire.OnEventIcon(f.World.Party[0]!, (uint)(stack ? IconID.P1StackIcon : IconID.P1SpreadIcon), f.World.Party[0]!.InstanceID);
            for (var slot = 0; slot < 8; ++slot)
                Check(ComponentSpot(fire, "YarnSpot", (PartyRolesConfig.Assignment)slot) == default(WPos),
                    $"DMU Yarn Graven 3: no spot for slot {slot} before the thunder shows");
            var degrees = alongNorthwest ? 45f : 135f;
            var across = alongNorthwest ? new WDir(1, -1).Normalized() : new WDir(1, 1).Normalized();
            var index = 0ul;
            foreach (var lane in new[] { first, second })
            {
                var origin = new WPos(100, 100) + across * lane - degrees.Degrees().ToDirection() * 20f;
                f.StartCast(AddFacing(f, 0x900 + index++, origin, degrees), (uint)AID.ThrummingThunderIII, 5);
            }
            for (var slot = 0; slot < 8; ++slot)
            {
                var row = stack ? (slot >= 4 ? 4 : 1) : slot;
                var expected = new WPos(100 + spread[row][p].x, 100 + spread[row][p].z);
                var assignment = (PartyRolesConfig.Assignment)slot;
                Check(SameSpot(ComponentSpot(fire, "YarnSpot", assignment), expected),
                    $"DMU Yarn Graven 3 pattern {p + 1} {(stack ? "stack" : "spread")} slot {slot}: {ComponentSpot(fire, "YarnSpot", assignment)} expected {expected}");
                var zones = f.Hints(fire, slot, assignment).ForbiddenZones;
                Check(zones.Count == 1 && zones[0].shapeDistance.Distance(expected) > 0 && zones[0].shapeDistance.Distance(new(100, 100)) < 0,
                    $"DMU Yarn Graven 3 pattern {p + 1} slot {slot}: navigation goes to the same spot");
            }
        }
    }

    private static void CheckYarnBlizzardSpread()
    {
        (float east, float south)[] offsets = [(-5, -10), (5, -10), (-5, -10), (5, -10), (-5, 9), (5, 9), (-5, 9), (5, 9)];
        // Facing of the middle line: north is the side it starts from.
        foreach (var facing in new[] { 0f, 90f, 180f, 270f })
        {
            using var f = new Fixture("DMU");
            DMUParty(f);
            var blizzard = f.Activate("BossMod.Dawntrail.Ultimate.DMU.P3Blizzard");
            var exdeath = f.AddActor(0x910, (uint)OID.Exdeath, ActorType.Enemy, Class.None, new(100, 100));
            var north = -facing.Degrees().ToDirection();
            f.StartCast(AddFacing(f, 0x911, new WPos(100, 100) + north * 20f, facing), (uint)AID.LookUponMeAndDespairAOE, 5);
            for (var slot = 0; slot < 8; ++slot)
                Check(ComponentSpot(blizzard, "YarnSpot", (PartyRolesConfig.Assignment)slot) == null, $"DMU Yarn Blizzard: nothing before the bait cast, slot {slot}");
            f.StartCast(exdeath, (uint)AID.BlizzardIIICast, 3);
            for (var slot = 0; slot < 8; ++slot)
                Check(SameSpot(ComponentSpot(blizzard, "YarnSpot", (PartyRolesConfig.Assignment)slot), new(100, 100)), $"DMU Yarn Blizzard: centre bait, slot {slot}");
            var puddles = 0ul;
            void Puddle() => f.StartCast(f.AddActor(0x920 + puddles++, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100)), (uint)AID.BlizzardIIIBaitCast, 3);
            for (var i = 0; i < 8; ++i)
                Puddle();
            for (var slot = 0; slot < 8; ++slot)
            {
                var expected = new WPos(100, 100) + north.OrthoR() * offsets[slot].east - north * offsets[slot].south;
                var assignment = (PartyRolesConfig.Assignment)slot;
                Check(SameSpot(ComponentSpot(blizzard, "YarnSpot", assignment), expected),
                    $"DMU Yarn Blizzard facing {facing} slot {slot}: {ComponentSpot(blizzard, "YarnSpot", assignment)} expected {expected}");
                var zones = f.Hints(blizzard, slot, assignment).ForbiddenZones;
                Check(zones.Count == 1 && zones[0].shapeDistance.Distance(expected) > 0, $"DMU Yarn Blizzard slot {slot}: navigation goes to the spread spot");
            }
            Puddle();
            Check(ComponentSpot(blizzard, "YarnSpot", PartyRolesConfig.Assignment.R1) == null, "DMU Yarn Blizzard: released once the second puddles drop");
        }

        {
            // Towers known early must not pull soakers off their spread spots.
            using var f = new Fixture("DMU");
            DMUParty(f);
            var blizzard = f.Activate("BossMod.Dawntrail.Ultimate.DMU.P3Blizzard");
            var stack = f.Activate("BossMod.Dawntrail.Ultimate.DMU.KnockDown");
            var stomp = f.Activate("BossMod.Dawntrail.Ultimate.DMU.StompAMole");
            f.StartCast(AddFacing(f, 0x911, new(100, 80), 0), (uint)AID.LookUponMeAndDespairAOE, 5);
            f.StartCast(f.AddActor(0x910, (uint)OID.Exdeath, ActorType.Enemy, Class.None, new(100, 100)), (uint)AID.BlizzardIIICast, 3);
            stack.OnEventIcon(f.World.Party[0]!, (uint)IconID.StackShare, f.World.Party[0]!.InstanceID);
            f.StartCast(f.Boss, (uint)AID.StompAMoleCast, 5);
            stomp.Update();
            Check(f.Hints(stomp, 6).ForbiddenZones.Count == 0, "DMU Yarn Stomp: tower waits while the second puddles are still to drop");
            for (var i = 0; i < 9; ++i)
                f.StartCast(f.AddActor((ulong)(0x920 + i), (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100)), (uint)AID.BlizzardIIIBaitCast, 3);
            Check(f.Hints(stomp, 6).ForbiddenZones.Count == 1, "DMU Yarn Stomp: tower returns after the second puddles drop");
        }
    }

    private static void CheckYarnAntiLight()
    {
        // Neo Exdeath north and east of the arena.
        foreach (var facing in new[] { 0f, 270f })
        foreach (var correctOnLeft in new[] { false, true })
        {
            using var f = new Fixture("DMU");
            DMUParty(f);
            f.Activate("BossMod.Dawntrail.Ultimate.DMU.GrandCrossOrder");
            var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.AntiLight");
            var north = -facing.Degrees().ToDirection();
            var east = north.OrthoR();
            var neo = f.AddActor(0x700, (uint)OID.NeoExdeath, ActorType.Enemy, Class.None, new WPos(100, 100) + north * 20f);
            for (var set = 0; set < 3; ++set)
            {
                f.Status(neo, 0, new(2056, 0x462, f.Now.AddSeconds(30), 0));
                f.StartCast(neo, 47892, 9);
                f.FinishCast(neo);
                f.Status(neo, 0, default);
            }
            // Death with a black wound needs white; a truthful, unswapped Flood keeps it.
            for (var slot = 0; slot < 8; ++slot)
            {
                f.Status(f.World.Party[slot]!, 0, new(1382u, 0, f.Now.AddSeconds(6), 0));
                f.Status(f.World.Party[slot]!, 1, new(4888u, 0, f.Now.AddSeconds(6), 0));
            }
            var side = correctOnLeft ? -1f : 1f;
            var white = AddFacing(f, 0x701, new WPos(100, 100) + north * 20f + east * (10.5f * side), facing);
            var black = AddFacing(f, 0x702, new WPos(100, 100) + north * 20f - east * (10.5f * side), facing);
            f.StartCast(white, 50068, 5.5f);
            f.StartCast(black, 50069, 5.5f);
            f.StartCast(neo, 50081, 5);
            component.Update();
            for (var slot = 0; slot < 8; ++slot)
            {
                var expected = new WPos(100, 100) + east * (7f * side) - north * (slot < 4 ? -9f : 9f);
                var assignment = (PartyRolesConfig.Assignment)slot;
                var spot = ComponentSpot(component, "YarnSpot", slot, assignment);
                Check(SameSpot(spot, expected), $"DMU Yarn anti-light facing {facing} left {correctOnLeft} slot {slot}: {spot} expected {expected}");
                var hints = f.Hints(component, slot, assignment);
                Check(hints.GoalZones.Count == 1 && hints.ForbiddenZones.All(z => z.shapeDistance.Distance(expected) >= 0),
                    $"DMU Yarn anti-light slot {slot}: preference spot lies inside the required beam");
            }
            f.Status(f.World.Party[0]!, 1, default);
            component.Update();
            Check(ComponentSpot(component, "YarnSpot", 0, PartyRolesConfig.Assignment.MT) == null && f.Hints(component, 0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count == 0,
                "DMU anti-light: no half is picked before the wound colour is known");
        }
    }
}
