using BossMod;
using BossMod.Components;
using P1 = BossMod.Dawntrail.Savage.M12SLindwurm;

// M12S phase 1. Mechanic checks do not depend on a strategy. WTFDIG checks only ask whether the positions
// of the default (non-JP) strategy are safe. Where a fight position is not in the module (the boss sitting
// north of the arena, the cleaving head sitting to one side) it is assumed, not taken from a replay.
internal static partial class EncounterChecks
{
    private const string P1N = "BossMod.Dawntrail.Savage.M12SLindwurm.";

    private static void CheckM12Phase1()
    {
        RunGroup("M12 opener wiring", CheckM12Opener);
        RunGroup("M12 curtain call wiring", CheckM12CurtainWiring);
        RunGroup("M12 slaughtershed wiring", CheckM12SlaughtershedWiring);
        RunGroup("M12 mortal slayer orbs", CheckM12MortalSlayer);
        RunGroup("M12 puddle waves", CheckM12Spotlight);
        RunGroup("M12 ravenous reach", CheckM12Reach);
        RunGroup("M12 act 1 stack and spread", CheckM12Act1StackSpread);
        RunGroup("M12 directed cones", CheckM12DirectedCones);
        RunGroup("M12 blobs and busters", CheckM12Busters);
        RunGroup("M12 cruel coil", CheckM12Coil);
        RunGroup("M12 roiling mass towers", CheckM12RoilingMass);
        RunGroup("M12 cell chains", CheckM12CellChains);
        RunGroup("M12 bring down the house", CheckM12Platforms);
        RunGroup("M12 metamitosis towers", CheckM12Metamitosis);
        RunGroup("M12 snake busters", CheckM12SnakeBusters);
        RunGroup("M12 curtain call spreads", CheckM12CurtainSpreads);
        RunGroup("M12 slaughtershed cleaves and knockbacks", CheckM12Slaughtershed);
        RunGroup("M12 WTFDIG safety", CheckM12Wtfdig);
    }

    private static void CheckM12Opener()
    {
        using var f = SavageFixture("M12SLindwurm");
        f.EnterState(0, 0);
        Check(f.Module.Info!.PlanLevel == 100, "M12 level 100 planning enabled");
        Check(IsActive(f, "P1WTFDIGPositions"), "M12 position hints are active from the pull");
        f.StartCast(f.Boss, (uint)P1.AID.TheFixer, 5);
        f.Advance(0);
        Check(f.Module.StateMachine.ActiveState?.ID == 1 && IsActive(f, "TheFixer") && (f.State(1).EndHint & StateMachine.StateHint.Raidwide) != 0,
            "M12 opening cast is forecast as a raidwide");
        Check(f.Errors.Count == 0, "M12 opener reports no module errors: " + string.Join("; ", f.Errors));
    }

    private static void CheckM12CurtainWiring()
    {
        using var f = SavageFixture("M12SLindwurm");
        f.EnterState(0, 0x40000);
        f.TransitionTo(0x40030);
        var burst = (GenericAOEs)f.Module.Components.Single(c => c.GetType().Name == "Burst");
        bool Risky() => (bool)burst.GetType().GetField("Risky")!.GetValue(burst)!;
        Check(!Risky(), "M12 curtain call blobs are not yet dangerous while chains form");
        f.TransitionTo(0x40043);
        f.Advance(3.1);
        Check(Risky(), "M12 curtain call blobs turn dangerous after the chain break");
    }

    private static void CheckM12SlaughtershedWiring()
    {
        using var f = SavageFixture("M12SLindwurm");
        f.EnterState(0, 0x60001);
        object Draw(string name)
        {
            var component = f.Module.Components.Single(c => c.GetType().Name == name);
            return component.GetType().GetField("Draw")!.GetValue(component)!;
        }
        f.TransitionTo(0x60004);
        Check(!(bool)Draw("SerpentineScourge") && !(bool)Draw("RaptorKnuckles"), "M12 cleaves and knockbacks stay hidden before the blobs explode");
        f.EventCast(Helper(f, 0x600, new(100, 100)), (uint)P1.AID.Burst);
        f.Advance(0);
        Check((bool)Draw("SerpentineScourge") && (bool)Draw("RaptorKnuckles"), "M12 blob explosion reveals cleaves and knockbacks");
    }

    private static void CheckM12MortalSlayer()
    {
        using var f = SavageFixture("M12SLindwurm");
        Move(f, f.Boss, new(100, 80));
        var slayer = (GenericStackSpread)f.Activate(P1N + "MortalSlayer");
        Helper(f, 0x500, new(92, 100), (uint)P1.OID.RedOrb);
        Helper(f, 0x501, new(108, 100), (uint)P1.OID.GreenOrb);
        Helper(f, 0x502, new(92, 105), (uint)P1.OID.RedOrb);
        Helper(f, 0x503, new(108, 105), (uint)P1.OID.GreenOrb);
        // two players nearest the boss on each side, the rest stacked far behind
        Place(f, [new(95, 90), new(95, 110), new(105, 90), new(105, 110), new(96, 112), new(104, 112), new(94, 113), new(106, 113)]);
        slayer.Update();
        Check(slayer.Spreads.Count == 0, "M12 orbs are not announced early");
        f.Advance(6);
        slayer.Update();
        CheckSlots([.. slayer.Spreads.Select(s => SlotOf(f, s.Target)).Order()], [0, 2], "M12 each orb hits the player nearest the boss on its side");
        Check(slayer.Spreads.All(s => s.Radius == 6), "M12 orb radius is 6");
        CheckSeconds(f, slayer.Spreads[0].Activation, 4.7, "M12 first orb pair deadline");
        Move(f, Player(f, 0), new(95, 114));
        slayer.Update();
        CheckSlots([.. slayer.Spreads.Select(s => SlotOf(f, s.Target)).Order()], [1, 2], "M12 orb target follows the nearest player");
        f.EventCast(f.Boss, (uint)P1.AID.MortalSlayerTank);
        f.EventCast(f.Boss, (uint)P1.AID.MortalSlayerSpread);
        slayer.Update();
        Check(slayer.Spreads.Count == 0, "M12 the next pair waits its turn");
        f.Advance(3);
        slayer.Update();
        CheckSeconds(f, slayer.Spreads[0].Activation, 4.7, "M12 second orb pair is three seconds after the first");
    }

    private static void CheckM12Spotlight()
    {
        using var f = SavageFixture("M12SLindwurm");
        var puddles = f.Activate(P1N + "PhagocyteSpotlight");
        int Waves() => (int)puddles.GetType().GetField("NumBaits")!.GetValue(puddles)!;
        bool Finished() => (bool)puddles.GetType().GetField("Finished")!.GetValue(puddles)!;
        var helpers = new[] { Helper(f, 0x600, new(90, 90)), Helper(f, 0x601, new(91, 90)) };
        for (var wave = 1; wave <= 4; ++wave)
        {
            foreach (var helper in helpers)
                f.StartCast(helper, (uint)P1.AID.PhagocyteSpotlightPlayer, 3);
            Check(Waves() == wave, $"M12 puddle wave {wave} is counted once however many casts it has");
            Check(Finished() == (wave == 4), $"M12 puddles are {(wave == 4 ? "" : "not ")}finished at wave {wave}");
            foreach (var helper in helpers)
                f.FinishCast(helper);
            f.Advance(2);
        }
    }

    private static void CheckM12Reach()
    {
        using var f = SavageFixture("M12SLindwurm");
        var reach = (GenericAOEs)f.Activate(P1N + "RavenousReach");
        GiveStatus(f, Player(f, 3), (uint)P1.SID.RottingFlesh, 30);
        var head = Helper(f, 0x600, new(110, 100));
        Move(f, head, new(110, 100), -90);
        f.StartCast(head, (uint)P1.AID.RavenousReach, 10.6f);
        Check((float)reach.GetType().GetProperty("SafeSide")!.GetValue(reach)! == 1, "M12 head in the east makes the east side safe to stand behind");
        Check(!AOEs(f, reach)[0].Risky, "M12 cleave is not yet urgent");
        f.Advance(6);
        var aoe = AOEs(f, reach)[0];
        WPos west = new(90, 100), east = new(115, 100);
        Check(aoe.Risky && aoe.Check(west) && !aoe.Check(east), "M12 cleave covers the side the head faces");
        bool Forbidden(int slot, WPos position) => f.Hints(reach, slot).ForbiddenZones.Any(z => z.shapeDistance.Contains(position));
        Check(Forbidden(0, west) && !Forbidden(0, east), "M12 a clean player is kept out of the cone");
        Check(!Forbidden(3, west) && Forbidden(3, east), "M12 a rotting player is sent into the cone");
        BossComponent.TextHints Text(int slot, WPos position)
        {
            Move(f, Player(f, slot), position);
            var text = new BossComponent.TextHints();
            reach.AddHints(slot, Player(f, slot), text);
            return text;
        }
        Check(Text(3, east).Any(h => h.Item2) && !Text(3, west).Any(h => h.Item2), "M12 a rotting player is warned until inside the cone");
        f.EventCast(head, (uint)P1.AID.RavenousReach);
        Check(AOEs(f, reach).Length == 0, "M12 cleave clears after its hit");
    }

    private static void CheckM12Act1StackSpread()
    {
        using var f = SavageFixture("M12SLindwurm");
        f.Activate(P1N + "Act1Assignments");
        var mechanic = (GenericStackSpread)f.Activate(P1N + "Act1StackSpread");
        foreach (var slot in new[] { 0, 1, 2, 3 })
            GiveStatus(f, Player(f, slot), (uint)P1.SID.BurstingGrotesquerie, 25);
        GiveStatus(f, Player(f, 4), (uint)P1.SID.SharedGrotesquerie, 25);
        mechanic.Update();
        CheckSlots([.. mechanic.Spreads.Select(s => SlotOf(f, s.Target))], [0, 1, 2, 3], "M12 bursting players spread");
        var stack = mechanic.Stacks.Single();
        var forbidden = stack.ForbiddenPlayers;
        CheckSlots([.. Everyone.Where(s => forbidden[s])], [0, 1, 2, 3], "M12 bursting players stay out of the shared stack");
        Check(stack.Target == Player(f, 4) && stack.MinSize == 4 && stack.Radius == 6 && mechanic.Spreads.All(s => s.Radius == 6), "M12 four-player stack and radius 6");
        CheckSeconds(f, stack.Activation, 25, "M12 stack deadline follows the debuff");
        f.EventCast(f.Boss, (uint)P1.AID.BurstingGrotesquerie);
        f.EventCast(f.Boss, (uint)P1.AID.SharedGrotesquerie);
        Check(mechanic.Spreads.Count == 0 && mechanic.Stacks.Count == 0, "M12 stack and spread clear on their hits");
    }

    private static void CheckM12DirectedCones()
    {
        // a player facing south: front is south, right is west, back is north, left is east
        (ushort extra, WPos hit, string side)[] sides = [(0x40C, new(100, 110), "front"), (0x40D, new(90, 100), "right"), (0x40E, new(100, 90), "back"), (0x40F, new(110, 100), "left")];
        foreach (var (extra, hit, side) in sides)
        {
            using var f = SavageFixture("M12SLindwurm");
            var cones = (GenericBaitAway)f.Activate(P1N + "DirectedGrotesquerie");
            var player = Player(f, 0);
            Move(f, player, new(100, 100));
            GiveStatus(f, player, (uint)P1.SID.Direction, 30, 0, extra);
            var bait = cones.CurrentBaits.Single();
            foreach (var other in sides)
                Check(bait.Shape.Check(other.hit, player.Position, bait.Rotation) == (other.hit == hit), $"M12 {side} cone {(other.hit == hit ? "covers" : "misses")} the {other.side}");
            GiveStatus(f, player, (uint)P1.SID.DirectedGrotesquerie, 12, 1);
            CheckSeconds(f, cones.CurrentBaits.Single().Activation, 12, $"M12 {side} cone deadline follows the debuff");
            f.EventCast(f.Boss, (uint)P1.AID.HemorrhagicProjectionP1);
            Check(cones.CurrentBaits.Count == 0, $"M12 {side} cone clears on its hit");
        }
    }

    private static void CheckM12Busters()
    {
        using var f = SavageFixture("M12SLindwurm");
        var burst = (GenericAOEs)f.Activate(P1N + "Burst");
        var buster = (GenericBaitAway)f.Activate(P1N + "VisceralBurst");
        var party = (GenericStackSpread)f.Activate(P1N + "FourthWallFusion");
        var blob = Helper(f, 0x600, new(90, 95), (uint)P1.OID.BurstBlob);
        f.World.Execute(new ActorState.OpEventObjectAnimation(blob.InstanceID, 0x0010, 0x0020));
        var aoe = AOEs(f, burst).Single();
        Check(aoe.Origin.AlmostEqual(blob.Position, 0.1f) && aoe.Check(new(101.9f, 95)) && !aoe.Check(new(102.1f, 95)), "M12 big blob is a radius 12 circle where it sits");
        CheckSeconds(f, aoe.Activation, 6.7, "M12 big blob deadline");
        f.EventCast(Helper(f, 0x601, new(90, 95)), (uint)P1.AID.Burst);
        Check(AOEs(f, burst).Length == 0, "M12 big blob clears on its hit");

        Icon(f, Player(f, 0), (uint)P1.IconID.VisceralBurst);
        Icon(f, Player(f, 2), (uint)P1.IconID.FourthWallFusion);
        Icon(f, Player(f, 1), (uint)P1.IconID.VisceralBurst);
        CheckSlots([.. buster.CurrentBaits.Select(b => SlotOf(f, b.Target))], [0, 1], "M12 tankbusters follow the tank markers");
        CheckSeconds(f, buster.CurrentBaits[0].Activation, 5.2, "M12 tankbuster deadline");
        var stack = party.Stacks.Single();
        var forbidden = stack.ForbiddenPlayers;
        CheckSlots([.. Everyone.Where(s => forbidden[s])], [0, 1], "M12 marked tanks stay out of the party stack");
        Check(stack.Target == Player(f, 2) && stack.MinSize == 6 && stack.Radius == 6, "M12 six-player party stack");

        Place(f, [new(90, 90), new(110, 90), new(100, 105), new(100, 105), new(95, 90), new(100, 105), new(100, 105), new(100, 105)]);
        var actor = Player(f, 4);
        var zones = f.Hints(buster, 4).ForbiddenZones;
        Check(zones.Any(z => z.shapeDistance.Contains(actor.Position)), "M12 a player next to a tankbuster is told to move");
        Check(!zones.Any(z => z.shapeDistance.Contains(new(100, 105))), "M12 the party spot away from both tanks is allowed");
    }

    private static void CheckM12Coil()
    {
        for (var index = 2; index <= 9; ++index)
        {
            using var f = SavageFixture("M12SLindwurm");
            var coil = f.Activate(P1N + "CruelCoil");
            f.World.Execute(new WorldState.OpMapEffect((byte)index, 0x00010001));
            var gap = (Angle?)coil.GetType().GetField("Gap")!.GetValue(coil);
            Check(gap != null, $"M12 coil effect {index} opens a gap");
            var direction = gap!.Value.ToDirection();
            var center = new WPos(100, 100);
            Check(f.Module.Arena.InBounds(center + 11.5f * direction), $"M12 coil {index} can be crossed through the gap");
            Check(!f.Module.Arena.InBounds(center - 11.5f * direction), $"M12 coil {index} blocks the opposite side");
        }

        using var fight = SavageFixture("M12SLindwurm");
        var spinning = (GenericAOEs)fight.Activate(P1N + "CruelCoil");
        var constrictor = (GenericAOEs)fight.Activate(P1N + "Constrictor");
        fight.EventCast(fight.Boss, (uint)P1.AID.SkinsplitterBoss);
        var ring = AOEs(fight, spinning).Single();
        Check(!ring.Check(new(100, 92)) && ring.Check(new(100, 89)) && !ring.Check(new(100, 85)), "M12 skinsplitter hits only the coil ring");
        CheckSeconds(fight, ring.Activation, 0.5, "M12 skinsplitter deadline");
        for (var spin = 2; spin <= 6; ++spin)
            fight.EventCast(fight.Boss, (uint)P1.AID.SkinsplitterBoss);
        Check(AOEs(fight, constrictor).Length == 0, "M12 constrictor is not shown before the seventh spin");
        fight.EventCast(fight.Boss, (uint)P1.AID.SkinsplitterBoss);
        var squeeze = AOEs(fight, constrictor).Single();
        Check(squeeze.Check(new(100, 87.5f)) && !squeeze.Check(new(100, 86.5f)), "M12 constrictor is a radius 13 circle");
        CheckSeconds(fight, squeeze.Activation, 5.9, "M12 constrictor deadline");
    }

    // MT, OT, H1, H2 are alpha and M1, M2, R1, R2 are beta, each in chain order 1 to 4.
    private static void GiveChainDebuffs(Fixture f)
    {
        uint[] order = [(uint)P1.SID.FirstInLine, (uint)P1.SID.SecondInLine, (uint)P1.SID.ThirdInLine, (uint)P1.SID.FourthInLine];
        foreach (var slot in Everyone)
        {
            GiveStatus(f, Player(f, slot), slot < 4 ? (uint)P1.SID.BondsOfFleshAlpha : (uint)P1.SID.BondsOfFleshBeta, 30);
            GiveStatus(f, Player(f, slot), order[slot % 4], 60, 1);
        }
    }

    private static void CheckM12RoilingMass()
    {
        using var f = SavageFixture("M12SLindwurm");
        f.Activate(P1N + "Act2Assignments");
        var mass = (GenericTowers)f.Activate(P1N + "RoilingMass");
        GiveChainDebuffs(f);
        for (var i = 0; i < 8; ++i)
            Timeline(f, Helper(f, (ulong)(0x700 + i), new(86 + 4 * i, 100), (uint)P1.OID.BloodVessel), 0x2488);
        Check(mass.Towers.Count == 8, "M12 four blob towers and four chain towers");
        // chain order n soaks tower ((n + 1) % 4) + 1
        int[] soakers = [2, 3, 0, 1, 6, 7, 4, 5];
        for (var i = 0; i < 8; ++i)
        {
            var tower = mass.Towers[i];
            var forbidden = tower.ForbiddenSoakers;
            CheckSlots([.. Everyone.Where(s => !forbidden[s])], [soakers[i]], $"M12 {(i < 4 ? "blob" : "chain")} tower {i % 4 + 1} belongs to one player");
            Check(tower.Shape is AOEShapeCircle { Radius: 3 } && tower.MinSoakers == 1, $"M12 tower {i} takes one player in radius 3");
            CheckSeconds(f, tower.Activation, i < 4 ? 23.1 + 5 * i : 4, $"M12 tower {i} deadline");
        }
        var first = f.World.Actors.Find(0x700)!;
        f.EventCast(first, (uint)P1.AID.RoilingMassBlob);
        Check(mass.Towers.Count == 7 && mass.Towers.All(t => !t.Position.AlmostEqual(first.Position, 1)), "M12 a soaked tower is removed");
    }

    private static void CheckM12CellChains()
    {
        using var f = SavageFixture("M12SLindwurm");
        f.Activate(P1N + "Act2Assignments");
        f.Activate(P1N + "CruelCoil");
        var spreads = (GenericStackSpread)f.Activate(P1N + "CellChainSpread");
        var chains = f.Activate(P1N + "CellChains");
        GiveChainDebuffs(f);
        Tether(f, Player(f, 0), (uint)P1.TetherID.CellChain, Player(f, 4));
        CheckSlots([.. spreads.Spreads.Select(s => SlotOf(f, s.Target)).Order()], [0, 4], "M12 both ends of a new chain spread");
        CheckSlots([.. Everyone.Where(s => (bool)Call(chains, "Chained", s)!)], [0, 4], "M12 both ends are chained");
        Untether(f, Player(f, 0));
        Check(spreads.Spreads.Count == 0, "M12 breaking the chain clears its spreads");
        CheckSlots([.. Everyone.Where(s => (bool)Call(chains, "Broken", s)!)], [0, 4], "M12 both ends are recorded as broken");

        for (var index = 2; index <= 9; ++index)
        {
            f.World.Execute(new WorldState.OpMapEffect((byte)index, 0x00010001));
            var gap = ((index - 2) * -45f + 180f).Degrees();
            var outside = (WPos)Call(chains, "BreakSpot", gap, true)!;
            var inside = (WPos)Call(chains, "BreakSpot", gap, false)!;
            var center = new WPos(100, 100);
            Check(f.Module.Arena.InBounds(outside) && f.Module.Arena.InBounds(inside), $"M12 coil {index} break spots are reachable");
            Check((outside - center).Length() > 13.5f && (inside - center).Length() < 9, $"M12 coil {index} break spots are on either side of the coil");
            Check((outside - inside).Length() > 14, $"M12 coil {index} break spots are far enough apart to snap the chain");
        }
    }

    // Centres of the four platforms left standing for each safe pattern.
    private static readonly WPos[] CardinalPlatforms = [new(100, 90), new(100, 110), new(85, 100), new(115, 100)];
    private static readonly WPos[] CornerPlatforms = [new(85, 90), new(115, 90), new(85, 110), new(115, 110)];

    private static void CheckM12Platforms()
    {
        foreach (var cardinals in new[] { true, false })
        {
            using var f = SavageFixture("M12SLindwurm");
            var house = (GenericAOEs)f.Activate(P1N + "BringDownTheHouse");
            var snake = Helper(f, 0x600, cardinals ? new(85, 87) : new(100, 87));
            f.StartCast(snake, (uint)P1.AID.GrandEntranceAppear1, 3);
            var aoes = AOEs(f, house);
            var (safe, unsafeSpots) = cardinals ? (CardinalPlatforms, CornerPlatforms) : (CornerPlatforms, CardinalPlatforms);
            var name = cardinals ? "cardinals" : "intercardinals";
            Check(safe.All(p => !aoes.Any(a => a.Check(p))), $"M12 {name} pattern leaves those platforms safe");
            Check(unsafeSpots.All(p => aoes.Any(a => a.Check(p))), $"M12 {name} pattern marks the other platforms");
            f.World.Execute(new WorldState.OpMapEffect(0, cardinals ? 0x00020001u : 0x02000100u));
            Check(safe.All(p => f.Module.Arena.InBounds(p)) && unsafeSpots.All(p => !f.Module.Arena.InBounds(p)), $"M12 {name} floor collapse leaves those platforms");
            f.World.Execute(new WorldState.OpMapEffect(0, 0x00080004));
            Check(safe.Concat(unsafeSpots).All(p => f.Module.Arena.InBounds(p)), $"M12 floor is restored after {name}");
        }
    }

    private static void CheckM12Metamitosis()
    {
        foreach (var cardinals in new[] { true, false })
        foreach (var support in new[] { true, false })
        foreach (var (extra, direction) in new (ushort, WDir)[] { (0x436, new(0, -1)), (0x437, new(1, 0)), (0x438, new(0, 1)), (0x439, new(-1, 0)) })
        {
            using var f = SavageFixture("M12SLindwurm");
            f.Activate(P1N + "BringDownTheHouse");
            var preview = f.Activate(P1N + "MetamitosisPreview");
            var type = preview.GetType();
            GiveStatus(f, Player(f, 0), (uint)P1.SID.Direction, 30, 0, extra);
            Check(((WDir[])type.GetField("Directions")!.GetValue(preview)!)[0] == direction, $"M12 tower debuff {extra:X} flies the right way");
            f.World.Execute(new WorldState.OpMapEffect(0, cardinals ? 0x00020001u : 0x02000100u));
            var pattern = f.Module.Components.Single(c => c.GetType().Name == "BringDownTheHouse").GetType().GetField("Safe")!.GetValue(f.Module.Components.Single(c => c.GetType().Name == "BringDownTheHouse"))!;
            var spot = (WPos)type.GetMethod("PlatformSpot")!.Invoke(null, [pattern, direction, support])!;
            var tower = (WPos)type.GetMethod("TowerSpot")!.Invoke(null, [spot, direction])!;
            var what = $"M12 {(cardinals ? "cardinal" : "corner")} {(support ? "support" : "DPS")} spot for {extra:X}";
            Check(f.Module.Arena.InBounds(spot), what + " is on a platform");
            Check(f.Module.Arena.InBounds(tower), what + " drops its tower on a platform");
        }

        using var fight = SavageFixture("M12SLindwurm");
        var mitosis = (GenericStackSpread)fight.Activate(P1N + "MitoticPhase");
        GiveStatus(fight, Player(fight, 5), (uint)P1.SID.MitoticPhase, 20);
        var spread = mitosis.Spreads.Single();
        Check(spread.Target == Player(fight, 5) && spread.Radius == 9, "M12 mitotic phase is a radius 9 spread");
        CheckSeconds(fight, spread.Activation, 21.7, "M12 mitotic phase deadline");
    }

    private static void CheckM12SnakeBusters()
    {
        using var f = SavageFixture("M12SLindwurm");
        var split = (GenericBaitAway)f.Activate(P1N + "SplitScourge");
        Place(f, [new(91, 96), new(109, 96), new(98, 106), new(102, 106), new(98, 108), new(102, 108), new(97, 110), new(103, 110)]);
        foreach (var (id, position) in new (ulong, WPos)[] { (0x600, new(90, 90)), (0x601, new(110, 90)) })
            Timeline(f, Helper(f, id, position, (uint)P1.OID.SnakeHead), 0x11D3);
        split.Update();
        CheckSlots([.. split.CurrentBaits.Select(b => SlotOf(f, b.Target)).Order()], TankSlots, "M12 each snake head baits the nearest player");
        var forbidden = split.ForbiddenPlayers;
        CheckSlots([.. Everyone.Where(s => forbidden[s])], NonTankSlots, "M12 only tanks may take the snake lines");
        CheckSeconds(f, split.CurrentBaits[0].Activation, 7.4, "M12 snake line deadline");
        f.EventCast(f.Boss, (uint)P1.AID.SplitScourge);
        split.Update();
        Check(split.CurrentBaits.Count == 0, "M12 snake lines clear on their hit");

        var venom = (GenericStackSpread)f.Activate(P1N + "VenomousScourge");
        Place(f, [new(99, 96), new(101, 96), new(82, 100), new(118, 100), new(84, 108), new(116, 108), new(86, 92), new(114, 92)]);
        venom.Update();
        CheckSlots([.. venom.Spreads.Select(s => SlotOf(f, s.Target)).Order()], NonTankSlots, "M12 venom marks the three outermost players on each side");
        Check(venom.Spreads.All(s => s.Radius == 5), "M12 venom radius is 5");
    }

    private static void CheckM12CurtainSpreads()
    {
        using var f = SavageFixture("M12SLindwurm");
        var curtain = (GenericStackSpread)f.Activate(P1N + "CurtainCallSpread");
        GiveStatus(f, Player(f, 0), (uint)P1.SID.BurstingGrotesquerie, 20);
        GiveStatus(f, Player(f, 4), (uint)P1.SID.RottingFlesh, 20);
        var type = curtain.GetType();
        var safe = (BitMask)type.GetField("Safe")!.GetValue(curtain)!;
        var soak = (BitMask)type.GetField("Soak")!.GetValue(curtain)!;
        Check(safe[0] && !soak[0] && soak[4] && !safe[4], "M12 curtain call separates the players who dodge from those who soak");
        CheckSlots([.. curtain.Spreads.Select(s => SlotOf(f, s.Target))], [0, 4], "M12 both kinds of debuff spread");
        Check(curtain.Spreads.All(s => s.Radius == 6), "M12 curtain call spread radius is 6");
        GiveStatus(f, Player(f, 0), 0, 0);
        Check(curtain.Spreads.Count == 1 && (int)type.GetField("NumFinished")!.GetValue(curtain)! == 1, "M12 a resolved burst is removed and counted");
    }

    private static void CheckM12Slaughtershed()
    {
        using var f = SavageFixture("M12SLindwurm");
        var markers = (GenericStackSpread)f.Activate(P1N + "SlaughtershedStackSpread");
        foreach (var slot in new[] { 0, 1, 2, 3 })
            Icon(f, Player(f, slot), (uint)P1.IconID.SlaughtershedSpread);
        Icon(f, Player(f, 6), (uint)P1.IconID.SlaughtershedStack);
        CheckSlots([.. markers.Spreads.Select(s => SlotOf(f, s.Target))], [0, 1, 2, 3], "M12 slaughtershed spread markers");
        var stack = markers.Stacks.Single();
        var forbidden = stack.ForbiddenPlayers;
        CheckSlots([.. Everyone.Where(s => forbidden[s])], [0, 1, 2, 3], "M12 spread targets stay out of the slaughtershed stack");
        Check(stack.Target == Player(f, 6) && stack.MinSize == 4, "M12 slaughtershed four-player stack");
        CheckSeconds(f, stack.Activation, 5.1, "M12 slaughtershed stack deadline");

        var cleaves = (GenericAOEs)f.Activate(P1N + "SerpentineScourge");
        SetFlag(cleaves, "Draw", true);
        f.EventCast(f.Boss, (uint)P1.AID.SerpentineScourgeEastWest);
        var first = AOEs(f, cleaves).Single();
        Check(first.Check(new(115, 100)) && !first.Check(new(85, 100)), "M12 east-first cleave hits the east half first");
        CheckSeconds(f, first.Activation, 13.6, "M12 first cleave deadline");
        f.EventCast(f.Boss, (uint)P1.AID.SerpentineScourge);
        var second = AOEs(f, cleaves).Single();
        Check(second.Check(new(85, 100)) && !second.Check(new(115, 100)), "M12 then the west half");

        var fists = (GenericKnockback)f.Activate(P1N + "RaptorKnuckles");
        SetFlag(fists, "Draw", true);
        f.EventCast(f.Boss, (uint)P1.AID.RaptorKnucklesWestEast);
        foreach (var x in new[] { 82f, 118f })
        {
            var knockback = fists.ActiveKnockbacks(0, Player(f, 0))[0];
            Check(knockback.Origin.AlmostEqual(new(x, 89), 0.1f) && knockback.Distance == 30, $"M12 knockback comes from x={x} and throws 30");
            var stand = (WPos)fists.GetType().GetMethod("StandSpot")!.Invoke(null, [knockback.Origin])!;
            var landing = stand + knockback.Distance * (stand - knockback.Origin).Normalized();
            Check(f.Module.Arena.InBounds(stand) && f.Module.Arena.InBounds(landing), $"M12 standing spot for x={x} keeps the player on the arena");
            f.EventCast(f.Boss, (uint)P1.AID.RaptorKnuckles);
        }
        Check(fists.ActiveKnockbacks(0, Player(f, 0)).Length == 0, "M12 both knockbacks resolve");
    }

    private static void CheckM12Wtfdig()
    {
        var config = Service.Config.Get<P1.M12SLindwurmConfig>();
        var saved = (config.UseWTFDIG, config.WTFDIGMortalSlayer);
        WithConfig(() => config.UseWTFDIG = true, () => (config.UseWTFDIG, config.WTFDIGMortalSlayer) = saved, () =>
        {
            foreach (var strategy in new[] { P1.M12SLindwurmConfig.WTFDIGMortal.Roles, P1.M12SLindwurmConfig.WTFDIGMortal.Toxic })
            {
                config.WTFDIGMortalSlayer = strategy;
                RunGroup($"M12 WTFDIG orbs ({strategy})", () => CheckM12WtfdigOrbs(strategy == P1.M12SLindwurmConfig.WTFDIGMortal.Toxic));
            }
            foreach (var side in new[] { 1, -1 })
            {
                RunGroup($"M12 WTFDIG act 1 (head {side})", () => CheckM12WtfdigAct1(side));
                foreach (var cardinals in new[] { true, false })
                    RunGroup($"M12 WTFDIG curtain call ({(cardinals ? "cardinal" : "corner")}, head {side})", () => CheckM12WtfdigCurtain(side, cardinals));
            }
            RunGroup("M12 WTFDIG blobs and busters", CheckM12WtfdigBusters);
            RunGroup("M12 WTFDIG venom", CheckM12WtfdigVenom);
            RunGroup("M12 WTFDIG snake busters", CheckM12WtfdigSnakeBusters);
            RunGroup("M12 WTFDIG curtain chains", CheckM12WtfdigChains);
        });
    }

    // Whoever the strategy sends to an orb must be the player the game would pick for it.
    private static void CheckM12WtfdigOrbs(bool conga)
    {
        using var f = SavageFixture("M12SLindwurm");
        Move(f, f.Boss, new(100, 80));
        var slayer = (GenericStackSpread)f.Activate(P1N + "MortalSlayer");
        var positions = f.Activate(P1N + "P1WTFDIGPositions");
        // purple orbs in the west, so under the role strategy supports go west and DPS east
        (bool tank, bool west)[] orbs = [(true, true), (false, false), (true, true), (false, false), (false, true), (false, false), (false, true), (false, false)];
        for (var i = 0; i < orbs.Length; ++i)
            Helper(f, (ulong)(0x500 + i), new(orbs[i].west ? 92 : 108, 90 + 2 * i), (uint)(orbs[i].tank ? P1.OID.RedOrb : P1.OID.GreenOrb));
        var hit = new List<int>();
        f.Advance(6);
        for (var pair = 0; pair < 4; ++pair)
        {
            var spots = WtfdigPartySpots(f, positions, $"M12 orb pair {pair + 1}");
            Place(f, spots);
            slayer.Update();
            var targets = slayer.Spreads.Select(s => SlotOf(f, s.Target)).Order().ToArray();
            var soakers = new[] { 2 * pair, 2 * pair + 1 }
                .Select(i => (int)(PartyRolesConfig.Assignment)Call(slayer, "Soaker", i, conga)!).Order().ToArray();
            CheckSlots(targets, soakers, $"M12 orb pair {pair + 1} is taken by the players the strategy names");

            foreach (var i in new[] { 2 * pair, 2 * pair + 1 })
            {
                var soaker = (int)(PartyRolesConfig.Assignment)Call(slayer, "Soaker", i, conga)!;
                Check(spots[soaker].X < 100 == orbs[i].west, $"M12 orb {i + 1} soaker is sent to the orb's side");
            }
            foreach (var spread in slayer.Spreads)
                CheckSlots(Within(f, spread.Target.Position, spread.Radius), [SlotOf(f, spread.Target)], $"M12 orb pair {pair + 1} blast hits only its soaker");
            hit.AddRange(targets);
            f.EventCast(f.Boss, (uint)P1.AID.MortalSlayerTank);
            f.EventCast(f.Boss, (uint)P1.AID.MortalSlayerSpread);
            f.Advance(3);
        }
        CheckSlots([.. hit.Order()], Everyone, "M12 every player takes exactly one orb");
    }

    private static GenericAOEs StartReach(Fixture f, int side)
    {
        var reach = (GenericAOEs)f.Activate(P1N + "RavenousReach");
        var head = Helper(f, 0x690, new(100 + 10 * side, 100));
        Move(f, head, new(100 + 10 * side, 100), -90 * side);
        f.StartCast(head, (uint)P1.AID.RavenousReach, 10.6f);
        return reach;
    }

    // Walks the puddle baits, finishing each cast. Only the two latest puddles are compared, because the
    // longer corner route ends where it began.
    private static List<WPos> BaitPuddles(Fixture f, BossComponent positions, int waves, string what)
    {
        List<WPos> dropped = [];
        for (var wave = 0; wave < waves; ++wave)
        {
            var spots = WtfdigPartySpots(f, positions, $"{what} puddle {wave + 1}");
            Check(spots.All(s => s.AlmostEqual(spots[0], 0.1f)), $"{what} puddle {wave + 1} is baited together");
            Check(dropped.TakeLast(2).All(p => !spots[0].InCircle(p, 5)), $"{what} puddle {wave + 1} is baited clear of the two before it");
            var helper = Helper(f, (ulong)(0x680 + wave), spots[0]);
            f.StartCast(helper, (uint)P1.AID.PhagocyteSpotlightPlayer, 3);
            f.FinishCast(helper);
            dropped.Add(spots[0]);
            f.Advance(1.5);
        }
        return dropped;
    }

    private static void CheckM12WtfdigAct1(int side)
    {
        using var f = SavageFixture("M12SLindwurm");
        f.Activate(P1N + "PhagocyteSpotlight");
        f.Activate(P1N + "Act1Assignments");
        var reach = StartReach(f, side);
        var positions = f.Activate(P1N + "P1WTFDIGPositions");
        positions.Update();
        BaitPuddles(f, positions, 4, "M12 act 1");

        var mechanic = (GenericStackSpread)f.Activate(P1N + "Act1StackSpread");
        foreach (var slot in new[] { 0, 1, 2, 3 })
            GiveStatus(f, Player(f, slot), (uint)P1.SID.BurstingGrotesquerie, 10);
        GiveStatus(f, Player(f, 4), (uint)P1.SID.SharedGrotesquerie, 10);
        positions.Update();
        Place(f, WtfdigPartySpots(f, positions, "M12 act 1 stack and spread"));
        CheckSlots(HitBy(f, AOEs(f, reach)[0]), [], "M12 act 1 spots are clear of the cleave");
        CheckSpreadsAlone(f, mechanic.Spreads, "M12 act 1 spread");
        CheckSlots(Within(f, Player(f, 4).Position, 6), [4, 5, 6, 7], "M12 act 1 stack holds its four players");
    }

    private static void CheckM12WtfdigCurtain(int side, bool cardinals)
    {
        using var f = SavageFixture("M12SLindwurm");
        var house = f.Activate(P1N + "BringDownTheHouse");
        house.OnMapEffect(0, cardinals ? 0x00020001u : 0x02000100u);
        house.OnMapEffect(0, 0x00080004);
        f.Activate(P1N + "PhagocyteSpotlight");
        var reach = StartReach(f, side);
        var curtain = (GenericStackSpread)f.Activate(P1N + "CurtainCallSpread");
        foreach (var slot in Everyone)
            GiveStatus(f, Player(f, slot), slot < 4 ? (uint)P1.SID.BurstingGrotesquerie : (uint)P1.SID.RottingFlesh, 20);
        var positions = f.Activate(P1N + "P1WTFDIGPositions");
        positions.Update();
        var puddles = BaitPuddles(f, positions, 5, "M12 curtain call");
        if (cardinals)
            Check(puddles.Take(3).All(p => p.Z < 90), "M12 the first curtain call puddles go along the north edge");
        else
            Check(puddles.All(p => p.X < 100 && p.Z < 100), "M12 curtain call puddles stay on the northwest platform");
        Place(f, WtfdigPartySpots(f, positions, "M12 curtain call spread"));
        CheckSlots(HitBy(f, AOEs(f, reach)[0]), [4, 5, 6, 7], "M12 only the rotting players are in the cleave");
        CheckSpreadsAlone(f, curtain.Spreads, "M12 curtain call spread");
    }

    private static void CheckM12WtfdigBusters()
    {
        using var f = SavageFixture("M12SLindwurm");
        var burst = (GenericAOEs)f.Activate(P1N + "Burst");
        var buster = (GenericBaitAway)f.Activate(P1N + "VisceralBurst");
        f.Activate(P1N + "FourthWallFusion");
        var positions = f.Activate(P1N + "P1WTFDIGPositions");
        // Blobs down the middle, so each group has to be sent out to its own side. These are not replay positions:
        // with blobs that leave the middle free, the hints put tanks and party almost on top of each other.
        foreach (var (id, position) in new (ulong, WPos)[] { (0x600, new(100, 92)), (0x601, new(100, 108)) })
            f.StartCast(Helper(f, id, position), (uint)P1.AID.Burst, 8);
        Icon(f, Player(f, 0), (uint)P1.IconID.VisceralBurst);
        Icon(f, Player(f, 1), (uint)P1.IconID.VisceralBurst);
        positions.Update();
        Place(f, WtfdigPartySpots(f, positions, "M12 blobs and busters"));
        foreach (var aoe in AOEs(f, burst))
            CheckSlots(HitBy(f, aoe), [], $"M12 nobody stands in the blob at ({aoe.Origin.X:f0}, {aoe.Origin.Z:f0})");
        foreach (var bait in buster.CurrentBaits)
            CheckSlots(Within(f, bait.Target.Position, 6), TankSlots, "M12 tankbuster reaches only the tanks");
        CheckSlots(Within(f, Player(f, 2).Position, 6), NonTankSlots, "M12 the other six stack together");
    }

    private static void CheckM12WtfdigVenom()
    {
        foreach (var cardinals in new[] { true, false })
        {
            using var f = SavageFixture("M12SLindwurm");
            var house = f.Activate(P1N + "BringDownTheHouse");
            house.OnMapEffect(0, cardinals ? 0x00020001u : 0x02000100u);
            house.OnMapEffect(0, 0x00080004);
            var venom = (GenericStackSpread)f.Activate(P1N + "VenomousScourge");
            var positions = f.Activate(P1N + "P1WTFDIGPositions");
            var name = cardinals ? "cardinal" : "corner";
            Place(f, WtfdigPartySpots(f, positions, $"M12 {name} venom"));
            venom.Update();
            CheckSlots([.. venom.Spreads.Select(s => SlotOf(f, s.Target)).Order()], NonTankSlots, $"M12 {name} venom goes to the six non-tanks");
            CheckSpreadsAlone(f, venom.Spreads, $"M12 {name} venom");
        }
    }

    private static void CheckM12WtfdigSnakeBusters()
    {
        foreach (var cardinals in new[] { true, false })
        {
            using var f = SavageFixture("M12SLindwurm");
            var house = f.Activate(P1N + "BringDownTheHouse");
            house.OnMapEffect(0, cardinals ? 0x00020001u : 0x02000100u);
            house.OnMapEffect(0, 0x00080004);
            var split = (GenericBaitAway)f.Activate(P1N + "SplitScourge");
            foreach (var (id, position) in new (ulong, WPos)[] { (0x600, new(90, 90)), (0x601, new(110, 90)) })
                Timeline(f, Helper(f, id, position, (uint)P1.OID.SnakeHead), 0x11D3);
            var positions = f.Activate(P1N + "P1WTFDIGPositions");
            var name = cardinals ? "cardinal" : "corner";
            var spots = WtfdigPartySpots(f, positions, $"M12 {name} snake busters");
            Place(f, spots);
            split.Update();
            Check(spots[0].X < 100 && spots[1].X > 100, $"M12 {name} snake busters: MT baits west and OT east");
            CheckSlots([.. split.CurrentBaits.Select(b => SlotOf(f, b.Target)).Order()], TankSlots, $"M12 {name} snake heads bait the tanks");
            foreach (var bait in split.CurrentBaits)
                CheckSlots(HitBy(f, bait), [SlotOf(f, bait.Target)], $"M12 {name} snake line hits only its tank");
        }
    }

    private static void CheckM12WtfdigChains()
    {
        using var f = SavageFixture("M12SLindwurm");
        var chains = f.Activate(P1N + "CurtainCallChains");
        var positions = f.Activate(P1N + "P1WTFDIGPositions");
        var middle = WtfdigPartySpots(f, positions, "M12 before chains");
        Check(middle.All(s => s.AlmostEqual(new(100, 100), 0.1f)), "M12 party gathers in the middle before chains");
        foreach (var slot in new[] { 0, 1, 2, 3 })
            Tether(f, Player(f, slot), (uint)P1.TetherID.CellChain, Player(f, slot + 4));
        chains.Update();
        var spots = WtfdigPartySpots(f, positions, "M12 chain break");
        foreach (var slot in new[] { 0, 1, 2, 3 })
        {
            Check((spots[slot] - spots[slot + 4]).Length() > 20, $"M12 {SlotNames[slot]} and {SlotNames[slot + 4]} spots are far enough to break the chain");
            Check(Math.Abs(spots[slot].Z - spots[slot + 4].Z) < 0.1f, $"M12 {SlotNames[slot]} and {SlotNames[slot + 4]} break straight across");
            for (var other = slot + 1; other < 4; ++other)
                Check(Math.Abs(spots[slot].Z - spots[other].Z) > 5, $"M12 {SlotNames[slot]} and {SlotNames[other]} chains have their own lanes");
        }
    }
}
