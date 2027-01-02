using BossMod;
using BossMod.Dawntrail.Ultimate.DMU;

internal static partial class EncounterChecks
{
    static partial void CheckDMUNavigation()
    {
        RunGroup("DMU teleport", CheckTeleTrouncingNavigation);
        RunGroup("DMU Yarn teleport strategy", CheckYarnTeleStrategy);
        RunGroup("DMU Yarn melee inner", CheckYarnMeleeInnerNavigation);
        RunGroup("DMU Yarn gravity", CheckYarnGravitasNavigation);
        RunGroup("DMU Yarn gravity Double Trouble", CheckYarnGravityDoubleTroubleNavigation);
        RunGroup("DMU Yarn gravity puddle soak", CheckGravityPuddleSoakNavigation);
        RunGroup("DMU Yarn teleport Double Trouble", CheckYarnTeleDoubleTroubleNavigation);
        RunGroup("DMU EU boss split", () => CheckDecisiveBattleNavigation());
        RunGroup("DMU Yarn boss split", () => CheckDecisiveBattleNavigation(true));
        RunGroup("DMU forked water", CheckForkedWaterNavigation);
        foreach (var rotation in new[] { 0, 90, 180, 270 })
        {
            RunGroup($"DMU Yarn beam first {rotation}", () => CheckForkedWaterNavigation(true, true, rotation));
            RunGroup($"DMU Yarn fixed second {rotation}", () => CheckForkedWaterNavigation(true, false, rotation));
        }
        RunGroup("DMU Yarn unknown beam", () => CheckForkedWaterNavigation(true, true, 0, false));
        RunGroup("DMU P4 required color hits", CheckAntiLightNavigation);
        RunGroup("DMU P4 bait snapshot lifecycle", CheckP4BaitSnapshotNavigation);
        RunGroup("DMU P4 state-owned route stages", CheckP4WaterStageNavigation);
        RunGroup("DMU P5 observed flood navigation", CheckFloodNavigation);
    }

    private static void DMUParty(Fixture f)
    {
        var config = Service.Config.Get<PartyRolesConfig>();
        config.Assignments.Clear();
        Class[] jobs = [Class.WAR, Class.PLD, Class.WHM, Class.SCH, Class.VPR, Class.SAM, Class.MCH, Class.BRD];
        for (var i = 0; i < 8; ++i)
        {
            f.AddPlayer(i, jobs[i]);
            config.Assignments[(ulong)i + 1] = (PartyRolesConfig.Assignment)i;
        }
    }

    private static void CheckTeleTrouncingNavigation()
    {
        EncounterProfileScope.UseIndividualDmuStrategy();
        foreach (var strategy in Enum.GetValues<DMUConfig.P1TeleTrouncingStrategy>().Where(x => x != DMUConfig.P1TeleTrouncingStrategy.TeleTrouncingNone))
        {
            Service.Config.Get<DMUConfig>().P1TeleTrouncing = strategy;
            using var f = new Fixture("DMU");
            DMUParty(f);
            var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.TeleTrouncing");
            var player = f.World.Party[0]!;
            Check(f.Hints(component, 0).ForbiddenZones.Count == 0, $"DMU {strategy}: unknown arrows do not move");
            f.Status(player, 0, new(4877, 0, f.Now.AddSeconds(7), 0));
            Check(f.Hints(component, 0).ForbiddenZones.Count == 0, $"DMU {strategy}: incomplete arrows do not move");
            f.Status(player, 1, new(5080, 0, f.Now.AddSeconds(10), 0));
            var first = f.Hints(component, 0).ForbiddenZones.Single();
            var (firstPoint, secondPoint) = strategy switch
            {
                DMUConfig.P1TeleTrouncingStrategy.Modified_Xolo => (new WPos(87.750f, 88.030f), new WPos(87.750f, 93.570f)),
                DMUConfig.P1TeleTrouncingStrategy.Filipino_Box => (new WPos(88f, 88f), new WPos(88f, 94f)),
                _ => (new WPos(112f, 94f), new WPos(112f, 100f))
            };
            Check(first.shapeDistance.Distance(firstPoint) > 0 && first.shapeDistance.Distance(secondPoint) < 0, $"DMU {strategy}: actual first arrow destination");
            Check(first.activation == f.Now.AddSeconds(7), $"DMU {strategy}: first arrow snapshot deadline");
            Check(f.Hints(component, 1).ForbiddenZones.Count == 0, $"DMU {strategy}: local arrow route not shared with foreign slot");
            f.Status(player, 0, default);
            var second = f.Hints(component, 0).ForbiddenZones.Single();
            Check(second.shapeDistance.Distance(secondPoint) > 0 && second.shapeDistance.Distance(firstPoint) < 0, $"DMU {strategy}: status loss advances actual route");
            Check(second.activation == f.Now.AddSeconds(10), $"DMU {strategy}: second arrow snapshot deadline");
            f.Status(player, 1, default);
            Check(f.Hints(component, 0).ForbiddenZones.Count == 0, $"DMU {strategy}: finished arrows release navigation");
        }
        Service.Config.Get<DMUConfig>().P1TeleTrouncing = DMUConfig.P1TeleTrouncingStrategy.Modified_Xolo;
    }

    private static void CheckDecisiveBattleNavigation(bool yarn = false)
    {
        Service.Config.Get<DMUConfig>().YarnPirenStrategy = yarn;
        using var f = new Fixture("DMU");
        DMUParty(f);
        var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.TheDecisiveBattle");
        var chaos = f.AddActor(0x201, 0x4C33, ActorType.Enemy, Class.None, new(90, 100));
        var exdeath = f.AddActor(0x202, 0x4C35, ActorType.Enemy, Class.None, new(110, 100));
        f.StartCast(chaos, 49890, 3);
        Check(f.Hints(component, 0).ForbiddenZones.Count == 0, "DMU decisive battle: partial boss observations do not route");
        f.StartCast(exdeath, 49891, 3);
        for (var i = 0; i < 8; ++i)
        {
            var assignment = (PartyRolesConfig.Assignment)i;
            var zone = f.Hints(component, i, assignment).ForbiddenZones.Single();
            var goesChaos = yarn ? i is 1 or 3 or 4 or 5 : i is 0 or 2 or 4 or 5;
            Check(zone.shapeDistance.Distance(goesChaos ? chaos.Position : exdeath.Position) > 0 && zone.shapeDistance.Distance(goesChaos ? exdeath.Position : chaos.Position) < 0,
                $"DMU {(yarn ? "Yarn" : "EU")} decisive battle: actual {assignment} boss selection");
            Check(Math.Abs((zone.activation - f.Now).TotalSeconds - (3f + ActorCastInfo.NPCFinishDelay)) < 0.001, $"DMU decisive battle: {assignment} NPC-adjusted cast deadline");
        }
        Check(f.Hints(component, 0, PartyRolesConfig.Assignment.Unassigned).ForbiddenZones.Count == 0, "DMU decisive battle: unassigned role does not guess");
        Service.Config.Get<PartyRolesConfig>().Assignments.Clear();
        Check(f.Hints(component, 0).ForbiddenZones.Count == 0, "DMU decisive battle: incomplete party assignments do not guess");
        f.FinishCast(chaos);
        Check(f.Hints(component, 0).ForbiddenZones.Count == 0, "DMU decisive battle: cast finish releases route");
        Service.Config.Get<DMUConfig>().YarnPirenStrategy = false;
    }

    private static void CheckYarnTeleStrategy()
    {
        EncounterProfileScope.UseIndividualDmuStrategy();
        var config = Service.Config.Get<DMUConfig>();
        config.P1TeleTrouncing = DMUConfig.P1TeleTrouncingStrategy.Freaky_Arrow;
        config.YarnPirenStrategy = true;
        Check(config.TeleTrouncingStrategy() == DMUConfig.P1TeleTrouncingStrategy.Modified_Xolo, "DMU Yarn: P1 arrows always use Modified Xolo");
        config.P1TeleTrouncing = DMUConfig.P1TeleTrouncingStrategy.TeleTrouncingNone;
        Check(config.TeleTrouncingStrategy() == DMUConfig.P1TeleTrouncingStrategy.TeleTrouncingNone, "DMU Yarn: None still disables the arrow hints");
        config.YarnPirenStrategy = false;
        config.P1TeleTrouncing = DMUConfig.P1TeleTrouncingStrategy.Freaky_Arrow;
        Check(config.TeleTrouncingStrategy() == DMUConfig.P1TeleTrouncingStrategy.Freaky_Arrow, "DMU non-Yarn: picked arrow strategy is kept");
        config.P1TeleTrouncing = DMUConfig.P1TeleTrouncingStrategy.Modified_Xolo;
    }

    private static void CheckYarnMeleeInnerNavigation()
    {
        EncounterProfileScope.UseIndividualDmuStrategy();
        // Preserve the original effective non-Yarn test choice explicitly, not through test order.
        Service.Config.Get<DMUConfig>().P1TeleTrouncing = DMUConfig.P1TeleTrouncingStrategy.Modified_Xolo;
        var expected = new WPos[] { new(95.5f, 95.5f), new(104.5f, 95.5f), new(90.75f, 109.25f), new(109.25f, 109.25f), new(95.5f, 104.5f), new(104.5f, 104.5f), new(90.75f, 90.75f), new(109.25f, 90.75f) };
        foreach (var yarn in new[] { true, false })
        {
            Service.Config.Get<DMUConfig>().YarnPirenStrategy = yarn;
            using var f = new Fixture("DMU");
            DMUParty(f);
            f.Activate("BossMod.Dawntrail.Ultimate.DMU.DoubleTroubleTrapStacksTeleTrouncing");
            var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.TeleTrouncingTethers");
            if (yarn)
                Check(f.Hints(component, 0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count == 0, "DMU Yarn melee-inner: no route before the sleep tethers are observed");
            // Actual statue tethers on every support sleep target.
            for (var i = 0; i < 4; ++i)
            {
                var statue = f.AddActor((ulong)(0x400 + i), 0x4C31, ActorType.Enemy, Class.None, new(107, 43));
                f.World.Execute(new ActorState.OpTether(statue.InstanceID, new(45, f.World.Party[i]!.InstanceID)));
            }
            for (var i = 0; i < 8; ++i)
            {
                var assignment = (PartyRolesConfig.Assignment)i;
                var zones = f.Hints(component, i, assignment).ForbiddenZones;
                if (yarn)
                {
                    Check(zones.Count == 1 && zones[0].shapeDistance.Distance(expected[i]) >= 0 && zones[0].shapeDistance.Distance(new(100, 100)) < 0,
                        $"DMU Yarn melee-inner: actual {assignment} route is its fixed spread spot");
                    var ring = i is 0 or 1 or 4 or 5 ? 7f : 15f;
                    Check((expected[i] - f.Module.Center).Length() < ring, $"DMU Yarn melee-inner: {assignment} stays in selected ring");
                }
                else
                {
                    Check(zones.Count == 1 && zones[0].shapeDistance.Distance(expected[i]) < 0, $"DMU non-Yarn: {assignment} does not use the Yarn spread spot");
                }
            }
            Check(f.Hints(component, 0, PartyRolesConfig.Assignment.Unassigned).ForbiddenZones.Count == 0, "DMU melee-inner: unassigned role does not guess a spot");
            if (!yarn)
                continue;
            // Sleep landing releases the route.
            for (var i = 0; i < 4; ++i)
                f.Status(f.World.Party[i]!, 0, new(4894, 0, f.Now.AddSeconds(30), 0));
            Check(f.Hints(component, 0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count == 0, "DMU Yarn melee-inner: sleep debuff releases route");
        }
        Service.Config.Get<DMUConfig>().YarnPirenStrategy = false;
    }

    private static void CheckForkedWaterNavigation() => CheckForkedWaterNavigation(false);

    private static void CheckForkedWaterNavigation(bool yarn, bool firstSet = false, int rotation = 0, bool observeNeo = true)
    {
        Service.Config.Get<DMUConfig>().YarnPirenStrategy = yarn;
        foreach (var truth in new[] { true, false })
        {
            using var f = new Fixture("DMU");
            DMUParty(f);
            if (yarn)
                f.EnterState(3, f.Module.StateMachine.Phases[3].InitialState.ID);
            f.Activate("BossMod.Dawntrail.Ultimate.DMU.GrandCrossOrder");
            var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForkedWater");
            component.GetType().GetField("FirstSet")!.SetValue(component, firstSet);
            var beamNorth = new WDir(0, -1).Rotate(rotation.Degrees());
            var neo = f.AddActor(0x301, 0x4C36, ActorType.Enemy, Class.None, f.Module.Center + beamNorth * 20f);
            if (yarn && observeNeo)
                f.Module.Update();
            f.Status(neo, 0, new(2056, truth ? (ushort)0x462 : (ushort)0x461, f.Now.AddSeconds(20), 0));
            f.Status(f.World.Party[2]!, 0, new(5545, 0, f.Now.AddSeconds(8), 0));
            f.Status(f.World.Party[6]!, 0, new(5544, 0, f.Now.AddSeconds(8), 0));
            component.Update();
            if (yarn && firstSet && !observeNeo)
            {
                var missing = f.Hints(component, 2, PartyRolesConfig.Assignment.H1);
                var native = f.Hints(component, 2, PartyRolesConfig.Assignment.Unassigned);
                Check(missing.ForbiddenZones.Count == native.ForbiddenZones.Count, "DMU Yarn first water: unobserved Neo does not guess a beam route");
                Check(missing.ForbiddenZones.Count > 0, "DMU Yarn first water: unknown beam retains native stack/spread safety");
                continue;
            }
            foreach (var slot in Enumerable.Range(0, 8))
            {
                var zones = f.Hints(component, slot, (PartyRolesConfig.Assignment)slot).ForbiddenZones;
                // Yan's first set puts the lone spreads north-east (support) and south-east (DPS) of Neo's north.
                var expected = (slot, truth) switch { (2, false) => yarn && firstSet ? new WPos(111, 89) : new WPos(88, 100), (6, true) => yarn && firstSet ? new WPos(111, 111) : new WPos(112, 100), _ => slot < 4 ? new WPos(100, 88) : new WPos(100, 112) };
                if (yarn && firstSet)
                    expected = f.Module.Center + (expected - f.Module.Center).Rotate(rotation.Degrees());
                Check(zones.Count > 0 && zones[^1].shapeDistance.Distance(expected) > 0 && zones[^1].shapeDistance.Distance(new(100, 100)) < 0,
                    $"DMU forked water: actual {(truth ? "truth" : "lie")} slot {slot} stack/spread destination");
                Check(f.ModuleHints(slot, (PartyRolesConfig.Assignment)slot).ForbiddenZones.All(z => z.shapeDistance.Distance(expected) >= 0),
                    $"DMU forked water: {(truth ? "truth" : "lie")} slot {slot} selected destination survives combined stack/spread safety");
            }
            component.GetType().GetField("active")!.SetValue(component, false);
            Check(f.Hints(component, 2, PartyRolesConfig.Assignment.H1).ForbiddenZones.Count == 0, "DMU forked water: overlap gate suppresses inherited and route movement");
            component.GetType().GetField("active")!.SetValue(component, true);
            for (var i = 0; i < 4; ++i) f.EventCast(neo, 47896);
            component.Update();
            Check(f.Hints(component, 2, PartyRolesConfig.Assignment.H1).ForbiddenZones.Count == 0, "DMU forked water: actual fourth cast releases route");
        }
        Service.Config.Get<DMUConfig>().YarnPirenStrategy = false;
    }

    private static void CheckYarnGravitasNavigation()
    {
        foreach (var yarn in new[] { true, false })
        {
            Service.Config.Get<DMUConfig>().YarnPirenStrategy = yarn;
            using var f = new Fixture("DMU");
            DMUParty(f);
            var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.Gravitas");
            component.GetType().GetField("side")!.SetValue(component, P1GravitasData.Side.NORTH);
            for (var i = 0; i < 4; ++i)
            {
                var statue = f.AddActor((ulong)(0x500 + i), 0x4C31, ActorType.Enemy, Class.None, new(102.5f, 22.5f));
                f.World.Execute(new ActorState.OpTether(statue.InstanceID, new(45, f.World.Party[i]!.InstanceID)));
            }
            // Default plays the first stack on the north set; Yarn starts south.
            WPos mine = yarn ? new(100, 109) : new(100, 91), other = yarn ? new(100, 91) : new(100, 109);
            for (var i = 0; i < 8; ++i)
            {
                var zones = f.Hints(component, i, (PartyRolesConfig.Assignment)i).ForbiddenZones;
                Check(zones.Count > 0 && zones[^1].shapeDistance.Distance(mine) >= 0 && zones[^1].shapeDistance.Distance(other) < 0,
                    $"DMU {(yarn ? "Yarn" : "default")} gravity: first stack route for slot{i}");
            }
        }
        Service.Config.Get<DMUConfig>().YarnPirenStrategy = false;
    }

    private static void CheckYarnGravityDoubleTroubleNavigation()
    {
        var config = Service.Config.Get<DMUConfig>();
        config.YarnPirenStrategy = true;
        // Yellow orb cleaves the east half, purple the west half.
        foreach (var (orb, cleavesWest) in new[] { (OID.YellowOrb, false), (OID.PurpleOrb, true) })
        {
            using var f = new Fixture("DMU");
            DMUParty(f);
            var wave = f.Activate("BossMod.Dawntrail.Ultimate.DMU.GravitationalWave");
            var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.DoubleTroubleTrapStacksGravitas");
            component.GetType().GetField("resolving")!.SetValue(component, true);
            Check(f.Hints(component, 0).ForbiddenZones.Count == 0, "DMU Yarn gravity Double Trouble: no route before the debuffs");
            var orbActor = f.AddActor(0x600, (uint)orb, ActorType.EventObj, Class.None, new(100, 100));
            f.World.Execute(new ActorState.OpEventObjectAnimation(orbActor.InstanceID, 0x40, 0x80));
            // One support (slot 0) and one DPS (slot 4) hold the debuff.
            f.Status(f.World.Party[0]!, 0, new(5078, 0, f.Now.AddSeconds(8), 0));
            f.Status(f.World.Party[4]!, 0, new(5078, 0, f.Now.AddSeconds(8), 0));

            CheckSpots(true);
            var caster = f.AddActor(0x601, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100));
            f.EventCast(caster, (uint)AID.GravitationalWave);
            CheckSpots(false);

            void CheckSpots(bool cleavePending)
            {
                for (var i = 0; i < 8; ++i)
                {
                    var support = i < 4;
                    var holder = i is 0 or 4;
                    var x = support ? (holder ? 95.5f : 97f) : (holder ? 104.5f : 103f);
                    var z = holder ? 100f : support ? 97f : 103f;
                    // While the cleave is pending, the side it covers waits just across the centre line.
                    if (cleavePending && support == cleavesWest)
                        x = support ? 101.5f : 98.5f;
                    var zones = f.Hints(component, i, (PartyRolesConfig.Assignment)i).ForbiddenZones;
                    Check(zones.Count == 1 && zones[0].shapeDistance.Distance(new(x, z)) > 0.9f,
                        $"DMU Yarn gravity Double Trouble: slot{i} route, {(cleavesWest ? "west" : "east")} cleave {(cleavePending ? "pending" : "resolved")}");
                }
            }
        }
        config.YarnPirenStrategy = false;
    }

    private static void CheckGravityPuddleSoakNavigation()
    {
        var config = Service.Config.Get<DMUConfig>();
        WPos north = new(100, 91), south = new(100, 109);
        foreach (var yarn in new[] { true, false })
        {
            config.YarnPirenStrategy = yarn;
            using var f = new Fixture("DMU");
            DMUParty(f);
            var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.GravitasPuddles");
            // One support (slot 0) and one DPS (slot 4) hold the debuff.
            f.Status(f.World.Party[0]!, 0, new(5078, 0, f.Now.AddSeconds(8), 0));
            f.Status(f.World.Party[4]!, 0, new(5078, 0, f.Now.AddSeconds(8), 0));
            var northPuddle = f.AddActor(0x700, (uint)OID.GravitasPuddles, ActorType.EventObj, Class.None, north);
            var southPuddle = f.AddActor(0x701, (uint)OID.GravitasPuddles, ActorType.EventObj, Class.None, south);
            f.World.Execute(new ActorState.OpEventObjectAnimation(northPuddle.InstanceID, 0x10, 0x20));
            f.World.Execute(new ActorState.OpEventObjectAnimation(southPuddle.InstanceID, 0x10, 0x20));
            for (var i = 0; i < 8; ++i)
            {
                var support = i < 4;
                var holder = i is 0 or 4;
                // Yarn splits by role only; the other strategies keep their debuff swap.
                var soakNorth = yarn ? support : support == holder;
                var zones = f.Hints(component, i, (PartyRolesConfig.Assignment)i).ForbiddenZones;
                Check(zones.Count == 1 && zones[0].shapeDistance.Distance(soakNorth ? north : south) > 0 && zones[0].shapeDistance.Distance(soakNorth ? south : north) < 0,
                    $"DMU {(yarn ? "Yarn" : "non-Yarn")} puddle soak: slot{i} goes {(soakNorth ? "north" : "south")}");
            }
        }
        config.YarnPirenStrategy = false;
    }

    private static void CheckYarnTeleDoubleTroubleNavigation()
    {
        EncounterProfileScope.UseIndividualDmuStrategy();
        var config = Service.Config.Get<DMUConfig>();
        var saved = config.P1TeleTrouncing;
        // The saved arrow setting stays on its default: the preset alone has to pick the spots.
        config.P1TeleTrouncing = DMUConfig.P1TeleTrouncingStrategy.Freaky_Arrow;
        foreach (var yarn in new[] { true, false })
        {
            config.YarnPirenStrategy = yarn;
            using var f = new Fixture("DMU");
            DMUParty(f);
            var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.DoubleTroubleTrapStacksTeleTrouncing");
            component.GetType().GetField("resolving")!.SetValue(component, true);
            f.Status(f.World.Party[0]!, 0, new(5078, 0, f.Now.AddSeconds(8), 0));
            f.Status(f.World.Party[4]!, 0, new(5078, 0, f.Now.AddSeconds(8), 0));
            for (var i = 0; i < 8; ++i)
            {
                var support = i < 4;
                var holder = i is 0 or 4;
                var x = support ? (holder ? 92f : 95f) : (holder ? 108f : 105f);
                var spot = yarn ? new WPos(x, 100) : support ? (holder ? new WPos(94, 94) : new WPos(96, 96)) : (holder ? new WPos(106, 106) : new WPos(104, 104));
                var zones = f.Hints(component, i, (PartyRolesConfig.Assignment)i).ForbiddenZones;
                Check(zones.Count == 1 && zones[0].shapeDistance.Distance(spot) > 0.9f, $"DMU {(yarn ? "Yarn" : "non-Yarn")} teleport Double Trouble: slot{i} route");
            }
        }
        config.YarnPirenStrategy = false;
        config.P1TeleTrouncing = saved;
    }
}
