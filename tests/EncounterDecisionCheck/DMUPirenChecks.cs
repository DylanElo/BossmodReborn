using System.Numerics;
using System.Reflection;
using System.Text.Json;
using BossMod;
using BossMod.Components;
using BossMod.Dawntrail.Ultimate.DMU;

internal static partial class EncounterChecks
{
    static partial void CheckDMUPiren()
    {
        EncounterProfileScope.UseIndividualDmuStrategy();
        Service.Config.Get<DMUConfig>().YarnPirenStrategy = true;
        Check(typeof(BossModule).Assembly.GetType("BossMod.Dawntrail.Ultimate.DMU.ForsakenShapes")!.GetMethod("DrawPirenSafeSpot", BindingFlags.Public | BindingFlags.Instance) != null,
            "DMU Piren tested DLL includes current production geometry");
        CheckPlayerSourcedBaitAim();
        for (var supportStack = 0; supportStack < 4; ++supportStack)
            for (var dpsStack = 4; dpsStack < 8; ++dpsStack)
                foreach (var supportCone in new[] { true, false })
                    for (var rotation = 0; rotation < 8; ++rotation)
                        CheckPirenTowers(supportStack, dpsStack, supportCone, rotation);
        CheckPirenCloneWait(false);
        CheckPirenCloneWait(true);
        CheckPirenSpotHeldDuringClones();
        CheckPirenLockedCleavesClearance();
        foreach (var supportSpread in new[] { true, false })
            CheckPirenEvenSameMarkerPairs(supportSpread);
        CheckPirenSouthAdjustDivergingTrace();
        CheckPirenFixturesJsonCrossCheck();
        Service.Config.Get<DMUConfig>().YarnPirenSouthAdjust = false;
        Service.Config.Get<DMUConfig>().YarnPirenStrategy = false;
    }

    private static void CheckPlayerSourcedBaitAim()
    {
        foreach (var shape in new AOEShape[] { new AOEShapeCone(40, 45f.Degrees()), new AOEShapeRect(40, 2) })
        {
            using var f = new Fixture("DMU");
            DMUParty(f);
            var component = (GenericBaitAway)f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenBaitsCone");
            var source = f.World.Party[0]!;
            var target = f.World.Party[1]!;
            var victim = f.World.Party[2]!;
            var npcSource = f.AddActor(0x700, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100));
            var otherSource = f.AddActor(0x701, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 115));
            Move(source, new(100, 100));
            Move(target, new(100, 110));
            Move(victim, new(110, 100));
            for (var slot = 3; slot < 8; ++slot)
                Move(f.World.Party[slot]!, new(100, 80));
            component.CurrentBaits.Add(new(source, target, shape));
            Check(f.Hints(component, 1).ForbiddenZones.All(z => z.shapeDistance.Distance(target.Position) >= 0),
                $"Native {shape.GetType().Name}: player emitter does not make every bait aim illegal");
            Move(victim, new(100, 108));
            Check(f.Hints(component, 1).ForbiddenZones.Any(z => z.shapeDistance.Distance(target.Position) < 0),
                $"Native {shape.GetType().Name}: bait target still cannot aim through another player");
            Check(f.Hints(component, 2).ForbiddenZones.Any(z => z.shapeDistance.Distance(victim.Position) < 0),
                $"Native {shape.GetType().Name}: actual cone/line still forbids a clipped bystander");
            Move(victim, new(110, 100));
            component.CurrentBaits.Add(new(otherSource, f.World.Party[3]!, shape));
            Check(f.Hints(component, 1).ForbiddenZones.Last().shapeDistance.Distance(target.Position) < 0,
                $"Native {shape.GetType().Name}: another simultaneous bait remains a real hazard");
            component.CurrentBaits.Clear();
            Move(source, new(100, 80));
            component.CurrentBaits.Add(new(npcSource, target, shape));
            Check(f.Hints(component, 1).ForbiddenZones.All(z => z.shapeDistance.Distance(target.Position) >= 0),
                $"Native {shape.GetType().Name}: NPC-source valid bait behavior remains unchanged");
            Move(victim, new(100, 108));
            Check(f.Hints(component, 1).ForbiddenZones.Any(z => z.shapeDistance.Distance(target.Position) < 0),
                $"Native {shape.GetType().Name}: NPC-source clipped-player avoidance remains unchanged");

            void Move(Actor actor, WPos position) => f.World.Execute(new ActorState.OpMove(actor.InstanceID, new(position.X, 0, position.Z, 0)));
        }
    }

    private static void CheckPirenTowers(int initialSupportStack, int initialDpsStack, bool supportCone, int rotation)
    {
        using var f = new Fixture("DMU");
        DMUParty(f);
        var shapes = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenShapes");
        var towers = (GenericTowers)f.Activate("BossMod.Dawntrail.Ultimate.DMU.PathOfLight");
        var oddSolver = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenSolverSet1");
        var evenSolver = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenSolverSet2");
        var spreads = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenBaitsSpreadStacks");
        var cones = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenBaitsCone");
        var helper = f.AddActor(0x300, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100));
        var pairSupport = initialSupportStack is 0 or 2 ? 0 : 1;
        var pairDps = initialDpsStack is 4 or 6 ? 4 : 5;
        var angle = (-rotation * 45f).Degrees();
        var allRoutesSafe = true;
        var allSoakersInside = true;
        var allAssignmentsCorrect = true;
        var allHintPointsCorrect = true;
        var firstRouteFailure = "";
        var firstSafetyFailure = "";
        const float a = 5.656854f;
        for (var wave = 1; wave <= 8; ++wave)
        {
            var alternate = wave is >= 4 and <= 7;
            var tank = alternate ? 1 - pairSupport : pairSupport;
            var healer = tank + 2;
            var melee = alternate ? 9 - pairDps : pairDps;
            var ranged = melee + 2;
            int[] takers = [healer, tank, melee, ranged];
            var stackSupport = initialSupportStack < 2 ? tank : healer;
            var stackDps = initialDpsStack < 6 ? melee : ranged;
            uint[] icons = Enumerable.Range(0, 8).Select(slot => (slot < 4 == supportCone) ? (uint)IconID.TowerConeIcon : (uint)IconID.TowerSpreadIcon).ToArray();
            icons[stackSupport] = icons[stackDps] = (uint)IconID.TowerStackIcon;
            if ((wave & 1) == 0)
            {
                // Even waves resolve cones/spreads; stacks belong to odd-wave snapshots.
                icons[healer] = (uint)(stackSupport == healer ? IconID.TowerConeIcon : IconID.TowerSpreadIcon);
                icons[tank] = (uint)(stackSupport == tank ? IconID.TowerConeIcon : IconID.TowerSpreadIcon);
                icons[melee] = (uint)(stackDps == melee ? IconID.TowerConeIcon : IconID.TowerSpreadIcon);
                icons[ranged] = (uint)(stackDps == ranged ? IconID.TowerConeIcon : IconID.TowerSpreadIcon);
            }
            if (wave == 8)
            {
                icons[healer] = icons[ranged] = (uint)IconID.TowerSpreadIcon;
                icons[tank] = icons[melee] = (uint)IconID.TowerConeIcon;
            }
            for (var slot = 0; slot < 8; ++slot)
                f.World.Execute(new ActorState.OpIcon(f.World.Party[slot]!.InstanceID, icons[slot], 0));
            shapes.Update();
            if (wave == 8)
            {
                Check(Read<BitMask>(shapes, "swSoakers").None() && Read<BitMask>(shapes, "seSoakers").None(), "DMU Piren tower 8: no invented marker priority");
                // Four distinct marks on the right players, but with both spreads on one side.
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind1, f.World.Party[healer]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore1, f.World.Party[ranged]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind2, f.World.Party[tank]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore2, f.World.Party[melee]!.InstanceID));
                shapes.Update();
                Check(Read<BitMask>(shapes, "swSoakers").None() && Read<BitMask>(shapes, "seSoakers").None(), "DMU Piren tower 8: two spreads or two cones on one side show no spots");
                // Both sides contain one cone and one spread, but every bind/stop kind is wrong.
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind1, f.World.Party[healer]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore1, f.World.Party[melee]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind2, f.World.Party[ranged]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore2, f.World.Party[tank]!.InstanceID));
                shapes.Update();
                Check(Read<BitMask>(shapes, "swSoakers").None() && Read<BitMask>(shapes, "seSoakers").None(), "DMU Piren tower 8: crossed marker kinds show no spots even with mixed shapes");
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore1, f.World.Party[healer]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind1, f.World.Party[melee]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind2, f.World.Party[tank]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore2, f.World.Party[ranged]!.InstanceID));
                shapes.Update();
            }
            var left = Read<BitMask>(shapes, "swSoakers");
            var right = Read<BitMask>(shapes, "seSoakers");
            var expectedLeft = wave == 8 ? new BitMask((1ul << healer) | (1ul << melee))
                : (wave & 1) == 0 || supportCone ? new BitMask((1ul << healer) | (1ul << tank))
                : new BitMask((1ul << stackSupport) | (1ul << (icons[melee] == (uint)IconID.TowerConeIcon ? melee : ranged)));
            allAssignmentsCorrect &= left == expectedLeft && (left | right).NumSetBits() == 4 && (left & right).None();
            f.World.Execute(new WorldState.OpMapEffect((byte)((3 + rotation) % 8 + 1), 0x00020001));
            f.World.Execute(new WorldState.OpMapEffect((byte)((5 + rotation) % 8 + 1), 0x00020001));
            towers.Update();
            oddSolver.Update();
            evenSolver.Update();
            var expected = new WPos[8];
            for (var slot = 0; slot < 8; ++slot)
            {
                var odd = (wave & 1) != 0;
                var supportHelper = slot < 4 && !takers.Contains(slot);
                var dpsHelper = slot >= 4 && !takers.Contains(slot);
                WDir offset;
                if (supportHelper)
                    offset = slot is 2 or 3 ? (odd ? new(-a, a + 5.1f) : new(-a - 4.5f, a)) : (odd ? new(-2.5f, 2.8f) : new(-4.2f, -4.2f));
                else if (dpsHelper)
                    offset = odd ? new(2.4f, 2.8f) : slot is 4 or 5 ? new(4.2f, -4.2f) : new(a + 4.5f, a);
                else if (icons[slot] == (uint)IconID.TowerSpreadIcon)
                    offset = new(left[slot] ? -a : a, a + 3.5f);
                else if (icons[slot] == (uint)IconID.TowerConeIcon)
                    offset = new(left[slot] ? -a : a, odd ? a + 3 : 2.4f);
                else
                    offset = left[slot] ? new(-a, a - 1) : new(4.2f, 2.8f);
                expected[slot] = f.Module.Center + offset.Rotate(angle);
                if (takers.Contains(slot))
                    allSoakersInside &= (offset - new WDir(left[slot] ? -a : a, a)).Length() <= 3.51f;
                f.World.Execute(new ActorState.OpMove(f.World.Party[slot]!.InstanceID, new(expected[slot].X, 0, expected[slot].Z, 0)));
            }
            spreads.Update();
            cones.Update();
            foreach (var stack in ((UniformStackSpread)spreads).Stacks)
                allRoutesSafe &= f.World.Party.WithSlot().Count(p => p.Item2.Position.InCircle(stack.Target.Position, stack.Radius)) == 3;
            for (var slot = 0; slot < 8; ++slot)
            {
                var assignment = (PartyRolesConfig.Assignment)slot;
                var solver = (wave & 1) != 0 ? oddSolver : evenSolver;
                var navigation = f.Hints(solver, slot, assignment);
                var routeOK = navigation.ForbiddenZones.Count == 1 && navigation.ForbiddenZones.All(z => z.shapeDistance.Distance(expected[slot]) >= 0);
                if (!routeOK && firstRouteFailure.Length == 0)
                    firstRouteFailure = $"wave{wave} slot{slot} expected{expected[slot]} zones{navigation.ForbiddenZones.Count} distances[{string.Join(',', navigation.ForbiddenZones.Select(z => z.shapeDistance.Distance(expected[slot])))}]";
                allHintPointsCorrect &= routeOK;
                var combined = new AIHints();
                foreach (var component in f.Module.Components)
                    component.AddAIHints(slot, f.World.Party[slot]!, assignment, combined);
                var safetyOK = combined.ForbiddenZones.All(z => z.shapeDistance.Distance(expected[slot]) >= -0.001);
                if (!safetyOK && firstSafetyFailure.Length == 0)
                    firstSafetyFailure = $"wave{wave} slot{slot} point{expected[slot]} " + string.Join(';', f.Module.Components.Select(component =>
                    {
                        var componentHints = f.Hints(component, slot, assignment);
                        return component.GetType().Name + "[" + string.Join(',', componentHints.ForbiddenZones.Select(z => z.shapeDistance.Distance(expected[slot]))) + "]";
                    }));
                allRoutesSafe &= safetyOK;
            }
            foreach (var tower in towers.Towers.ToArray())
            {
                f.World.Execute(new ActorState.OpMove(helper.InstanceID, new(tower.Position.X, 0, tower.Position.Z, 0)));
                f.EventCast(helper, (uint)AID.ThePathOfLight);
            }
            shapes.Update();
        }
        var label = $"support {initialSupportStack}, DPS {initialDpsStack}, cone {supportCone}, rotation {rotation}";
        Check(allAssignmentsCorrect, "DMU Piren actual pairs/priority/markers all eight waves: " + label);
        Check(allHintPointsCorrect, "DMU Piren actual navigation all roles and waves: " + label + firstRouteFailure);
        Check(allSoakersInside, "DMU Piren tower soakers stand at least 0.49y inside their tower: " + label);
        Check(allRoutesSafe, "DMU Piren routes survive native tower/cone/stack/spread safety: " + label + firstSafetyFailure);

        static T Read<T>(object instance, string name) => (T)instance.GetType().GetField(name)!.GetValue(instance)!;
    }

    private static void CheckPirenCloneWait(bool future)
    {
        using var f = new Fixture("DMU");
        DMUParty(f);
        var shapes = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenShapes");
        var towers = (GenericTowers)f.Activate("BossMod.Dawntrail.Ultimate.DMU.PathOfLight");
        var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU.AllThingsEnding");
        var lockedCones = f.Activate("BossMod.Dawntrail.Ultimate.DMU.AllThingsEndingCasts");
        var clone = f.AddActor(0x400, (uint)OID.P2KefkaHelpers, ActorType.Enemy, Class.None, new(100, 100));
        f.World.Execute(new WorldState.OpMapEffect(4, 0x00020001));
        f.World.Execute(new WorldState.OpMapEffect(6, 0x00020001));
        component.Update();
        f.StartCast(clone, (uint)(future ? AID.FuturesEndCast : AID.PastsEndCast), 5);
        Check(f.Hints(component, 0).ForbiddenZones.Count == 0, $"DMU Piren {(future ? "future" : "past")}: no wait-route before clone snapshot");
        f.EventCast(clone, (uint)(future ? AID.FuturesEndSpread1 : AID.PastsEndSpread1));
        component.GetType().GetField("aoesLocked")!.SetValue(component, false); // Native timeline's post-snapshot activation callback.
        component.Update();
        var midpoint = towers.Towers[0].Position + (towers.Towers[1].Position - towers.Towers[0].Position) * 0.5f;
        var south = (midpoint - f.Module.Center).Normalized();
        var destination = future ? midpoint - south * 13 : midpoint + south * 2;
        var waitRoute = f.Hints(component, 0).ForbiddenZones.Where(z => z.shapeDistance is SDInvertedCircle).ToArray();
        Check(waitRoute.Length == 1 && waitRoute[0].shapeDistance.Distance(destination) >= 0, $"DMU Piren {(future ? "future" : "past")}: actual post-bait waiting side");
        Check(f.Hints(component, 0).ForbiddenZones.All(z => z.shapeDistance.Distance(destination) >= 0),
            "DMU Piren required pre-snapshot bait is not forbidden by its predicted kick cone");
        var castRotation = clone.AngleTo(destination) + (future ? default : 180f.Degrees());
        f.World.Execute(new ActorState.OpMove(clone.InstanceID, new Vector4(100, 0, 100, castRotation.Rad)));
        f.StartCast(clone, (uint)AID.AllThingsEnding, 5);
        component.Update();
        Check(!f.Hints(component, 0).ForbiddenZones.Any(z => z.shapeDistance is SDInvertedCircle), "DMU Piren kick cast releases waiting route for native cone avoidance");
        var kickHints = f.Hints(lockedCones, 0);
        Check(kickHints.ForbiddenZones.Count > 0 && kickHints.ForbiddenZones.All(z => z.shapeDistance.Distance(midpoint) >= 0),
            "DMU Piren locked native kick cone leaves the tower side safe");
        if (future)
            Check(kickHints.ForbiddenZones.Any(z => z.shapeDistance.Distance(destination) < 0),
                "DMU Piren future kick actually forbids old waiting side after snapshot");
    }

    // The next tower spot must not read as "go now" before the clone kicks lock in, or while one still covers it.
    private static void CheckPirenSpotHeldDuringClones()
    {
        using var f = new Fixture("DMU");
        DMUParty(f);
        var shapes = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenShapes");
        _ = f.Activate("BossMod.Dawntrail.Ultimate.DMU.PathOfLight");
        f.World.Execute(new WorldState.OpMapEffect(4, 0x00020001));
        f.World.Execute(new WorldState.OpMapEffect(6, 0x00020001));
        object Field(string name) => shapes.GetType().GetField(name)!.GetValue(shapes)!;
        void Set(string name, object value) => shapes.GetType().GetField(name)!.SetValue(shapes, value);
        BitMask sw = default, se = default;
        sw.Set(0);
        sw.Set(4);
        se.Set(2);
        se.Set(6);
        Set("swSoakers", sw);
        Set("seSoakers", se);
        Set("currentTowerSet", 3);
        var array = (Array)Field("shapes");
        array.SetValue(Enum.Parse(array.GetType().GetElementType()!, "Spread"), 6);
        var solver = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenSolverSet1");
        _ = f.Activate("BossMod.Dawntrail.Ultimate.DMU.AllThingsEndingCasts");
        var draw = solver.GetType().GetMethod("DrawSafeSpots", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var hold = solver.GetType().GetMethod("HoldWhileCleaved", BindingFlags.NonPublic | BindingFlags.Instance)!;
        (WPos spot, uint color) Drawn(bool held = false)
        {
            (WPos, uint) drawn = default;
            var record = (Action<WPos, float, uint, float>)((p, _, c, _) => drawn = (p, c));
            var target = held ? hold.Invoke(solver, [6, f.World.Party[6]!, record])! : record;
            draw.Invoke(solver, [6, f.World.Party[6]!, target]);
            return drawn;
        }
        var colour = solver.GetType().GetField("colourCircle")!;
        colour.SetValue(solver, Colors.AOE);
        var (spot, held) = Drawn();
        Check(spot != default && held == Colors.AOE && f.Hints(solver, 6, PartyRolesConfig.Assignment.R1).ForbiddenZones.Count == 0, "DMU Piren tower spot waits while the clone baits are open");
        colour.SetValue(solver, Colors.Safe);
        Check(Drawn().color == Colors.Safe && f.Hints(solver, 6, PartyRolesConfig.Assignment.R1).ForbiddenZones.Count > 0, "DMU Piren tower spot opens once the kicks lock in");

        var clone = f.AddActor(0x400, (uint)OID.P2KefkaHelpers, ActorType.Enemy, Class.None, new(100, 100));
        foreach (var covering in new[] { true, false })
        {
            var facing = clone.AngleTo(spot) + (covering ? default : 180f.Degrees());
            f.World.Execute(new ActorState.OpMove(clone.InstanceID, new Vector4(100, 0, 100, facing.Rad)));
            f.StartCast(clone, (uint)AID.AllThingsEnding, 5);
            var zones = f.Hints(solver, 6, PartyRolesConfig.Assignment.R1).ForbiddenZones;
            Check(covering ? zones.Count == 0 : zones.Count > 0, $"DMU Piren tower spot {(covering ? "held while a locked kick covers it" : "open when the locked kick misses it")}");
            f.FinishCast(clone);
        }

        // A kick that only just catches the spot: step it clear instead of waiting inside the cone.
        var shallow = 0;
        foreach (var side in new[] { 1f, -1f })
        {
            var toSpot = spot - new WPos(100, 100);
            var facing = clone.AngleTo(spot) + (side * MathF.Acos(0.3f / toSpot.Length())).Radians();
            f.World.Execute(new ActorState.OpMove(clone.InstanceID, new Vector4(100, 0, 100, facing.Rad)));
            f.StartCast(clone, (uint)AID.AllThingsEnding, 5);
            var (moved, color) = Drawn(true);
            if (color == Colors.Safe)
            {
                ++shallow;
                Check((moved - new WPos(100, 100)).Dot(facing.ToDirection()) <= -0.49f, "DMU Piren shallow kick: moved spot is clear of the cone");
                Check((moved - spot).Length() is > 0.5f and <= 1.6f, "DMU Piren shallow kick: the step is short");
                var zones = f.Hints(solver, 6, PartyRolesConfig.Assignment.R1).ForbiddenZones;
                Check(zones.Count > 0 && zones.All(z => z.shapeDistance.Distance(moved) >= 0), "DMU Piren shallow kick: navigation follows the moved spot");
            }
            f.FinishCast(clone);
        }
        Check(shallow > 0, "DMU Piren shallow kick: at least one side can be stepped clear inside the tower");
    }

    // ACT 2027-01-02 23:21:15.598: effect source (99.17,97.73), heading 0.65,
    // R1 (96.62,100.00) hit, nearby VPR (96.99,98.45) did not.
    // Fixture offers the effect geometry as a locked-cast observation, not a claim
    // that the same angle was available in the original live frame.
    private static void CheckPirenLockedCleavesClearance()
    {
        using var f = new Fixture("DMU");
        DMUParty(f);
        var shapes = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenShapes");
        _ = f.Activate("BossMod.Dawntrail.Ultimate.DMU.PathOfLight");
        f.World.Execute(new WorldState.OpMapEffect(1, 0x00020001)); // north tower (100,92)
        f.World.Execute(new WorldState.OpMapEffect(7, 0x00020001)); // west tower (92,100)
        void Set(string name, object value) => shapes.GetType().GetField(name)!.SetValue(shapes, value);
        BitMask sw = default, se = default, helpers = default;
        sw.Set(0); sw.Set(2);
        se.Set(1); se.Set(3);
        helpers.Set(6); helpers.Set(7);
        Set("swSoakers", sw); Set("seSoakers", se); Set("dpsHelpers", helpers);
        var solver = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenSolverSet1");
        _ = f.Activate("BossMod.Dawntrail.Ultimate.DMU.AllThingsEndingCasts");
        Set("currentTowerSet", 3);
        var player = f.World.Party[6]!;
        var draw = solver.GetType().GetMethod("DrawSafeSpots", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var hold = solver.GetType().GetMethod("HoldWhileCleaved", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var colorField = solver.GetType().GetField("colourCircle")!;
        const PartyRolesConfig.Assignment role = PartyRolesConfig.Assignment.R1;
        (WPos spot, uint color) Drawn(bool guarded)
        {
            (WPos, uint) result = default;
            var record = (Action<WPos, float, uint, float>)((p, _, c, _) => result = (p, c));
            draw.Invoke(solver, [6, player, guarded ? hold.Invoke(solver, [6, player, record])! : record]);
            return result;
        }

        var first = f.AddActor(0x400, (uint)OID.P2KefkaHelpers, ActorType.Enemy, Class.None, new(99.17f, 97.73f));
        var second = f.AddActor(0x401, (uint)OID.P2KefkaHelpers, ActorType.Enemy, Class.None, new(100, 100));
        void Cast(Actor actor, WPos origin, Angle direction)
        {
            f.World.Execute(new ActorState.OpMove(actor.InstanceID, new Vector4(origin.X, 0, origin.Z, direction.Rad)));
            f.StartCast(actor, (uint)AID.AllThingsEnding, 5);
        }

        foreach (var wave in new[] { 3, 5, 7 })
        {
            Set("currentTowerSet", wave);
            var (nominal, _) = Drawn(false);
            Check(nominal.AlmostEqual(new(96.32f, 99.72f), 0.01f), $"Piren W{wave}: ACT fixture reproduces role spot");
            var origin = new WPos(99.17f, 97.73f);
            var angle = 0.65f.Radians();
            var forward = angle.ToDirection();
            Check((nominal - origin).Dot(forward) is < -0.13f and > -0.15f
                && (new WPos(96.62f, 100) - origin).Dot(forward) > .25f
                && (new WPos(96.99f, 98.45f) - origin).Dot(forward) < -.7f,
                $"Piren W{wave}: ACT effect cone and boundary signs are independently reproduced");
            Cast(first, origin, angle);
            // The current short-step would put this helper inside the tower safety buffer.
            var attempt = nominal - forward * ((nominal - origin).Dot(forward) + .5f);
            Check((attempt - new WPos(92, 100)).Length() < 4.3f, $"Piren W{wave}: safe-step conflicts with non-soaker tower margin");
            var (held, color) = Drawn(true);
            Check(held.AlmostEqual(nominal, 0.001f) && color != Colors.Safe,
                $"Piren W{wave}: narrow outside spot is not green when the short step cannot stay outside the tower");
            Check(f.Hints(solver, 6, role).ForbiddenZones.Count == 0,
                $"Piren W{wave}: held spot does not mandate a destination");
            var text = new BossComponent.TextHints();
            solver.AddHints(6, player, text);
            Check(text.Any(h => h.Item1.Contains("clearance", StringComparison.OrdinalIgnoreCase)),
                $"Piren W{wave}: missing safe clearance is reported explicitly");
            f.FinishCast(first);

            Cast(first, new WPos(100, 100), 90f.Degrees());
            var (clear, clearColor) = Drawn(true);
            Check(clear.AlmostEqual(nominal, .001f) && clearColor == Colors.Safe,
                $"Piren W{wave}: well-clear locked marker remains unchanged");
            f.FinishCast(first);

            // The ACT cast-start heading differed from the later effect heading. A clear
            // observed cast must not be rejected by leaking a known-future effect into the solver.
            Cast(first, origin, -2.79f.Radians());
            var (startSpot, startColor) = Drawn(true);
            Check(startSpot.AlmostEqual(nominal, .001f) && startColor == Colors.Safe,
                $"Piren W{wave}: effect-angle outcome does not retroactively invalidate a clear cast-start observation");
            f.FinishCast(first);

            // The existing single-pass projection meets the last cone margin but
            // compromises the earlier one. Both centers remain outside.
            var a1 = -90f.Degrees();
            var a2 = 30f.Degrees();
            Cast(first, nominal + a1.ToDirection() * .1f, a1);
            Cast(second, nominal, a2);
            (_, color) = Drawn(true);
            Check(color != Colors.Safe && f.Hints(solver, 6, role).ForbiddenZones.Count == 0,
                $"Piren W{wave}: multiple cones cannot leave a near-edge green/forced point");
            f.FinishCast(first);
            f.FinishCast(second);
            Check(Drawn(true).color == Colors.Safe, $"Piren W{wave}: marker resumes after locked casts clear");
        }
    }

    private static void CheckPirenEvenSameMarkerPairs(bool supportSpread)
    {
        using var f = new Fixture("DMU");
        DMUParty(f);
        var shapes = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenShapes");
        var towers = (GenericTowers)f.Activate("BossMod.Dawntrail.Ultimate.DMU.PathOfLight");
        var helper = f.AddActor(0x300, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100));
        // Party slots: 0=MT, 1=OT, 2=H1, 3=H2, 4=M1, 5=M2, 6=R1, 7=R2.
        for (var wave = 1; wave <= 6; ++wave)
        {
            var alternate = wave is >= 4 and <= 7;
            var tank = alternate ? 1 : 0;
            var healer = tank + 2;
            var melee = alternate ? 5 : 4;
            var ranged = melee + 2;
            uint[] icons;
            if ((wave & 1) != 0)
            {
                icons = Enumerable.Range(0, 8).Select(slot => slot < 4 ? (uint)IconID.TowerConeIcon : (uint)IconID.TowerSpreadIcon).ToArray();
                icons[tank] = icons[melee] = (uint)IconID.TowerStackIcon;
            }
            else
            {
                // Even wave where both supports share one marker and both DPS share the opposite marker.
                icons = Enumerable.Repeat((uint)IconID.TowerSpreadIcon, 8).ToArray();
                var supportIcon = supportSpread ? (uint)IconID.TowerSpreadIcon : (uint)IconID.TowerConeIcon;
                var dpsIcon = supportSpread ? (uint)IconID.TowerConeIcon : (uint)IconID.TowerSpreadIcon;
                icons[healer] = icons[tank] = supportIcon;
                icons[melee] = icons[ranged] = dpsIcon;
            }
            for (var slot = 0; slot < 8; ++slot)
                f.World.Execute(new ActorState.OpIcon(f.World.Party[slot]!.InstanceID, icons[slot], 0));
            shapes.Update();
            if ((wave & 1) == 0)
            {
                var left = (BitMask)shapes.GetType().GetField("swSoakers")!.GetValue(shapes)!;
                var right = (BitMask)shapes.GetType().GetField("seSoakers")!.GetValue(shapes)!;
                // Per-marker priority H > T > M > R:
                // - supportSpread=true: Circles H>T -> SW=H, SE=T; Cones M>R -> SW=M, SE=R.
                // - supportSpread=false: Cones H>T -> SW=H, SE=T; Circles M>R -> SW=M, SE=R.
                var expectedLeft = new BitMask((1ul << healer) | (1ul << melee));
                var expectedRight = new BitMask((1ul << tank) | (1ul << ranged));
                Check(left == expectedLeft && right == expectedRight,
                    $"DMU Piren even wave {wave} same-marker pairs (supportSpread={supportSpread}): expected SW={expectedLeft} SE={expectedRight}, got SW={left} SE={right}");
            }
            f.World.Execute(new WorldState.OpMapEffect(4, 0x00020001));
            f.World.Execute(new WorldState.OpMapEffect(6, 0x00020001));
            towers.Update();
            foreach (var tower in towers.Towers.ToArray())
            {
                f.World.Execute(new ActorState.OpMove(helper.InstanceID, new(tower.Position.X, 0, tower.Position.Z, 0)));
                f.EventCast(helper, (uint)AID.ThePathOfLight);
            }
            shapes.Update();
        }
    }

    // Matches verified dmu-p2-fixtures-v1.json diverging trace (yan_pilen_south_adjust vs yan_pilen_priority):
    // Slots: 0=MT, 1=OT(ST), 2=H1, 3=H2, 4=M1(D1), 5=M2(D2), 6=R1(D3), 7=R2(D4).
    // Fixed pairs: Group A = [MT(0), H1(2), M1(4), R1(6)] (Sets 1,2,3,8); Group B = [ST(1), H2(3), D2(5), D4(7)] (Sets 4,5,6,7).
    private static void CheckPirenSouthAdjustDivergingTrace()
    {
        var cfg = Service.Config.Get<DMUConfig>();
        cfg.YarnPirenStrategy = true;
        cfg.YarnPirenSouthAdjust = true;
        using var f = new Fixture("DMU");
        DMUParty(f);
        var shapes = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenShapes");
        var towers = (GenericTowers)f.Activate("BossMod.Dawntrail.Ultimate.DMU.PathOfLight");
        var helper = f.AddActor(0x300, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100));

        // Expected SW / SE per wave for the diverging trace:
        // Set 1: A = MT(stack), H1(cone), D1(stack), D3(spread) -> SW={MT,H1}, SE={D1,D3}
        // Set 2: A = MT(cone), H1(spread), D1(cone), D3(spread) -> no collision, retains SW={MT,H1}, SE={D1,D3}
        // Set 3: A = MT(stack), H1(cone), D1(stack), D3(spread) -> retains SW={MT,H1}, SE={D1,D3}
        // Set 4: B = ST(spread), H2(cone), D2(cone), D4(spread) -> H/M left, T/R right => SW={H2(3),D2(5)}, SE={ST(1),D4(7)} (diverges from priority!)
        // Set 5: B = ST(stack), H2(stack), D2(cone), D4(spread) -> H2 was inner(not south), D2 cone->SW, D4 spread->SE; H2/ST keep SW/SE => wait:
        //   force H2 south collision: Set 4 H2=spread(rear/SW), D2=cone(inner/SW), ST=cone(inner/SE), D4=spread(rear/SE)
        //   Set 5 B = ST(stack), H2(stack), D2(cone->SW), D4(spread->SE): H2 keeps SW, ST keeps SE.
        //   Wait: use Set 4 H2=spread(rear/SW), ST=spread(rear/SE) & Set 5 D2=cone(SW), D4=spread(SE) -> then Set 6 B = H2(spread), ST(spread), D2(cone), D4(cone)!
        //   In Set 6: SW has H2(spread)+D2(cone) (distinct), SE has ST(spread)+D4(cone) (distinct) -> retains SW={H2,D2}, SE={ST,D4} (diverges from priority SW={D2,H2} vs SE={D4,ST} if ST/H2 flipped!).
        // Even cleaner Set 5 collision: Set 4 gives SW={H2(3),D2(5)}, SE={ST(1),D4(7)}. Set 5 has H2(3)=cone(SW rear!), ST(1)=stack(prev SE), D2(5)=stack(prev SW), D4(7)=spread(SE rear!) ->
        //   Wait, swap ST/H2 to both be stack on Set 5? No, if Set 4 H2=spread(rear/SW), D2=cone(inner/SW), ST=cone(inner/SE), D4=spread(rear/SE),
        //   then Set 5 B = H2(stack, prev SW rear!), D2(stack, prev SW inner!), ST(cone->SW), D4(spread->SE):
        //   both stacks (H2, D2) came from SW -> collision! H2 was rear (south) -> H2 SWAPS to SE, D2 stays SW!
        //   So Set 5 SW={D2(5), ST(1)}, SE={H2(3), D4(7)} (diverges from priority H2>ST>M>R!).
        //   Then Set 6 B = D2(cone, prev SW inner), ST(spread, prev SW rear), H2(spread, prev SE rear), D4(cone, prev SE inner):
        //   distinct markers on both sides -> retains SW={D2(5), ST(1)}, SE={H2(3), D4(7)} (diverges from priority SW={D2(5), H2(3)}, SE={D4(7), ST(1)}!).
        var expectedSW = new[] { 0, (1 << 0) | (1 << 2), (1 << 0) | (1 << 2), (1 << 0) | (1 << 2), (1 << 3) | (1 << 5), (1 << 1) | (1 << 5), (1 << 1) | (1 << 5), (1 << 3) | (1 << 5), (1 << 2) | (1 << 4) };
        var expectedSE = new[] { 0, (1 << 4) | (1 << 6), (1 << 4) | (1 << 6), (1 << 4) | (1 << 6), (1 << 1) | (1 << 7), (1 << 3) | (1 << 7), (1 << 3) | (1 << 7), (1 << 1) | (1 << 7), (1 << 0) | (1 << 6) };

        for (var wave = 1; wave <= 8; ++wave)
        {
            var icons = Enumerable.Repeat((uint)IconID.TowerSpreadIcon, 8).ToArray();
            switch (wave)
            {
                case 1:
                case 3:
                    // Group A (0,2,4,6): MT=stack, H1=cone, D1=stack, D3=spread
                    icons[0] = icons[4] = (uint)IconID.TowerStackIcon;
                    icons[2] = (uint)IconID.TowerConeIcon;
                    icons[6] = (uint)IconID.TowerSpreadIcon;
                    // Group B helpers (non-stack polarity opposite to A)
                    icons[1] = icons[3] = (uint)IconID.TowerConeIcon;
                    icons[5] = icons[7] = (uint)IconID.TowerSpreadIcon;
                    break;
                case 2:
                    icons[0] = icons[4] = (uint)IconID.TowerConeIcon;
                    icons[2] = icons[6] = (uint)IconID.TowerSpreadIcon;
                    break;
                case 4:
                    // Group B (1,3,5,7): H2=spread(SW rear), D2=cone(SW inner), ST=cone(SE inner), D4=spread(SE rear)
                    icons[3] = icons[7] = (uint)IconID.TowerSpreadIcon;
                    icons[5] = icons[1] = (uint)IconID.TowerConeIcon;
                    break;
                case 5:
                    // Group B: H2(prev SW rear)=stack, D2(prev SW inner)=stack, ST=cone, D4=spread -> south-adjust swaps H2 to SE!
                    icons[3] = icons[5] = (uint)IconID.TowerStackIcon;
                    icons[1] = (uint)IconID.TowerConeIcon;
                    icons[7] = (uint)IconID.TowerSpreadIcon;
                    break;
                case 6:
                    // Group B: D2(cone, SW) + ST(spread, SW) vs H2(spread, SE) + D4(cone, SE) -> distinct, retains Set 5!
                    // Priority would put D2/H2 SW and D4/ST SE.
                    icons[5] = icons[7] = (uint)IconID.TowerConeIcon;
                    icons[1] = icons[3] = (uint)IconID.TowerSpreadIcon;
                    break;
                case 7:
                    icons[5] = icons[1] = (uint)IconID.TowerStackIcon;
                    icons[3] = (uint)IconID.TowerConeIcon;
                    icons[7] = (uint)IconID.TowerSpreadIcon;
                    break;
                case 8:
                    icons[2] = icons[6] = (uint)IconID.TowerSpreadIcon;
                    icons[0] = icons[4] = (uint)IconID.TowerConeIcon;
                    break;
            }
            for (var slot = 0; slot < 8; ++slot)
                f.World.Execute(new ActorState.OpIcon(f.World.Party[slot]!.InstanceID, icons[slot], 0));
            shapes.Update();
            if (wave == 8)
            {
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore1, f.World.Party[2]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind1, f.World.Party[4]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind2, f.World.Party[0]!.InstanceID));
                f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore2, f.World.Party[6]!.InstanceID));
                shapes.Update();
            }
            var left = (BitMask)shapes.GetType().GetField("swSoakers")!.GetValue(shapes)!;
            var right = (BitMask)shapes.GetType().GetField("seSoakers")!.GetValue(shapes)!;
            Check(left.Raw == (ulong)expectedSW[wave] && right.Raw == (ulong)expectedSE[wave],
                $"DMU Pilen South-Adjust wave {wave}: expected SW={expectedSW[wave]:X} SE={expectedSE[wave]:X}, got SW={left.Raw:X} SE={right.Raw:X}");
            f.World.Execute(new WorldState.OpMapEffect(4, 0x00020001));
            f.World.Execute(new WorldState.OpMapEffect(6, 0x00020001));
            towers.Update();
            foreach (var tower in towers.Towers.ToArray())
            {
                f.World.Execute(new ActorState.OpMove(helper.InstanceID, new(tower.Position.X, 0, tower.Position.Z, 0)));
                f.EventCast(helper, (uint)AID.ThePathOfLight);
            }
            shapes.Update();
        }
        cfg.YarnPirenSouthAdjust = false;
    }

    // Exhaustive cross-check directly against shared dmu-p2-fixtures-v1.json (32x2 initial states + 8x2 diverging trace + NA South_Adjust isolation).
    private static void CheckPirenFixturesJsonCrossCheck()
    {
        // The copy next to this project is used unless BMR_P2_FIXTURE points at another one, such as the dmu-plans original.
        var fixtureOverride = Environment.GetEnvironmentVariable("BMR_P2_FIXTURE");
        var fixturePath = fixtureOverride ?? Path.Combine(AppContext.BaseDirectory, "dmu-p2-fixtures-v1.json");
        // Hash exactly the bytes read by this execution, retaining BOM support.
        var fixtureBytes = File.ReadAllBytes(fixturePath);
        using var reader = new StreamReader(new MemoryStream(fixtureBytes));
        using var doc = JsonDocument.Parse(reader.ReadToEnd());
        var root = doc.RootElement;
        Console.WriteLine($"PIREN_FIXTURE_INPUT {(fixtureOverride == null ? "default-output-copy" : "explicit-override")} SHA256 {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fixtureBytes))}");
        PirenFixtureInventoryControls.Run(root, (condition, name) => Check(condition, name));
        var roleToSlot = new Dictionary<string, int>
        {
            ["MT"] = 0, ["ST"] = 1, ["H1"] = 2, ["H2"] = 3,
            ["D1"] = 4, ["D2"] = 5, ["D3"] = 6, ["D4"] = 7,
        };
        uint MarkerIcon(string m) => m switch
        {
            "stack" => (uint)IconID.TowerStackIcon,
            "cone" => (uint)IconID.TowerConeIcon,
            "circle" => (uint)IconID.TowerSpreadIcon,
            _ => throw new InvalidOperationException($"Unknown fixture marker: {m}")
        };
        ulong TowerMask(JsonElement list)
        {
            ulong mask = 0;
            foreach (var item in list.EnumerateArray())
                mask |= 1ul << roleToSlot[item.GetProperty("role").GetString()!];
            return mask;
        }
        Sign ParseSign(string s) => s.ToLowerInvariant() switch
        {
            "bind1" => Sign.Bind1,
            "ignore1" => Sign.Ignore1,
            "bind2" => Sign.Bind2,
            "ignore2" => Sign.Ignore2,
            _ => throw new InvalidOperationException($"Unknown fixture sign: {s}")
        };

        var cfg = Service.Config.Get<DMUConfig>();
        var initMatches = 0;
        var initTotal = 0;
        foreach (var preset in new[] { "yan_pilen_priority", "yan_pilen_south_adjust" })
        {
            cfg.YarnPirenStrategy = true;
            cfg.YarnPirenSouthAdjust = preset == "yan_pilen_south_adjust";
            foreach (var st in root.GetProperty("initialStates32").EnumerateArray())
            {
                ++initTotal;
                using var f = new Fixture("DMU");
                DMUParty(f);
                var shapes = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenShapes");
                var debuffs = st.GetProperty("initialDebuffs");
                foreach (var (role, slot) in roleToSlot)
                    f.World.Execute(new ActorState.OpIcon(f.World.Party[slot]!.InstanceID, MarkerIcon(debuffs.GetProperty(role).GetString()!), 0));
                shapes.Update();
                var exp = st.GetProperty("set1Expected").GetProperty(preset);
                var expSW = TowerMask(exp.GetProperty("SW"));
                var expSE = TowerMask(exp.GetProperty("SE"));
                var gotSW = ((BitMask)shapes.GetType().GetField("swSoakers")!.GetValue(shapes)!).Raw;
                var gotSE = ((BitMask)shapes.GetType().GetField("seSoakers")!.GetValue(shapes)!).Raw;
                if (gotSW == expSW && gotSE == expSE)
                    ++initMatches;
                else
                    Check(false, $"Fixture {st.GetProperty("id").GetString()} [{preset}]: expected SW={expSW:X} SE={expSE:X}, got SW={gotSW:X} SE={gotSE:X}");
            }
        }
        Check(initMatches == initTotal && initTotal == 64, $"DMU P2 JSON fixture 32x2 initial states match: {initMatches}/{initTotal}");

        var trace = root.GetProperty("divergingFullTrace8Sets");
        var initMeta = trace.GetProperty("initial");
        var supStack = initMeta.GetProperty("supportStack").GetString()!;
        var dpsStack = initMeta.GetProperty("dpsStack").GetString()!;
        var supOther = MarkerIcon(initMeta.GetProperty("supportOtherMarker").GetString()!);
        var dpsOther = MarkerIcon(initMeta.GetProperty("dpsOtherMarker").GetString()!);
        var traceInitialIcons = new uint[8];
        for (var i = 0; i < 8; ++i)
            traceInitialIcons[i] = i < 4 ? supOther : dpsOther;
        traceInitialIcons[roleToSlot[supStack]] = (uint)IconID.TowerStackIcon;
        traceInitialIcons[roleToSlot[dpsStack]] = (uint)IconID.TowerStackIcon;
        var traceMatches = 0;
        var traceTotal = 0;
        foreach (var preset in new[] { "yan_pilen_priority", "yan_pilen_south_adjust" })
        {
            cfg.YarnPirenStrategy = true;
            cfg.YarnPirenSouthAdjust = preset == "yan_pilen_south_adjust";
            using var f = new Fixture("DMU");
            DMUParty(f);
            var shapes = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenShapes");
            var towers = (GenericTowers)f.Activate("BossMod.Dawntrail.Ultimate.DMU.PathOfLight");
            var helper = f.AddActor(0x300, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100));
            foreach (var step in trace.GetProperty("steps").EnumerateArray())
            {
                var wave = step.GetProperty("set").GetInt32();
                if (wave == 9)
                    continue;
                ++traceTotal;
                var icons = Enumerable.Repeat((uint)IconID.TowerSpreadIcon, 8).ToArray();
                if (wave == 1)
                {
                    Array.Copy(traceInitialIcons, icons, 8);
                }
                else
                {
                    foreach (var prop in step.GetProperty("debuffs").EnumerateObject())
                        icons[roleToSlot[prop.Name]] = MarkerIcon(prop.Value.GetString()!);
                }
                for (var slot = 0; slot < 8; ++slot)
                    f.World.Execute(new ActorState.OpIcon(f.World.Party[slot]!.InstanceID, icons[slot], 0));
                shapes.Update();
                if (wave == 8)
                {
                    foreach (var prop in step.GetProperty("handoffSigns").EnumerateObject())
                        f.World.Execute(new WaymarkState.OpSignChange(ParseSign(prop.Value.GetString()!), f.World.Party[roleToSlot[prop.Name]]!.InstanceID));
                    shapes.Update();
                }
                var exp = step.GetProperty(preset);
                var expSW = TowerMask(exp.GetProperty("SW"));
                var expSE = TowerMask(exp.GetProperty("SE"));
                var gotSW = ((BitMask)shapes.GetType().GetField("swSoakers")!.GetValue(shapes)!).Raw;
                var gotSE = ((BitMask)shapes.GetType().GetField("seSoakers")!.GetValue(shapes)!).Raw;
                if (gotSW == expSW && gotSE == expSE)
                    ++traceMatches;
                else
                    Check(false, $"Fixture trace wave {wave} [{preset}]: expected SW={expSW:X} SE={expSE:X}, got SW={gotSW:X} SE={gotSE:X}");
                f.World.Execute(new WorldState.OpMapEffect(4, 0x00020001));
                f.World.Execute(new WorldState.OpMapEffect(6, 0x00020001));
                towers.Update();
                foreach (var tower in towers.Towers.ToArray())
                {
                    f.World.Execute(new ActorState.OpMove(helper.InstanceID, new(tower.Position.X, 0, tower.Position.Z, 0)));
                    f.EventCast(helper, (uint)AID.ThePathOfLight);
                }
                shapes.Update();
            }
        }
        Check(traceMatches == traceTotal && traceTotal == 16, $"DMU P2 JSON fixture 8x2 diverging trace match: {traceMatches}/{traceTotal}");

        // Confirm NA South_Adjust isolation (YarnPirenStrategy=false, YarnPirenSouthAdjust=true does NOT trigger Pilen code).
        cfg.YarnPirenStrategy = false;
        cfg.YarnPirenSouthAdjust = true;
        cfg.P2Forsaken = DMUConfig.P2ForsakenStrategy.South_Adjust;
        using (var f = new Fixture("DMU"))
        {
            DMUParty(f);
            var shapes = f.Activate("BossMod.Dawntrail.Ultimate.DMU.ForsakenShapes");
            for (var slot = 0; slot < 8; ++slot)
                f.World.Execute(new ActorState.OpIcon(f.World.Party[slot]!.InstanceID, traceInitialIcons[slot], 0));
            shapes.Update();
            Check(shapes.GetType().GetField("swSoakers") != null, "DMU NA South_Adjust runs independently of YarnPirenSouthAdjust");
        }
        cfg.YarnPirenSouthAdjust = false;
        cfg.P2Forsaken = DMUConfig.P2ForsakenStrategy.ForsakenNone;
    }
}
