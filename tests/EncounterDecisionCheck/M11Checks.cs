using BossMod;
using BossMod.Components;
using M11 = BossMod.Dawntrail.Savage.M11STheTyrant;

// M11S. Mechanic and default-position checks do not depend on a strategy.
// WTFDIG checks only ask whether the positions of the default (non-JP) strategy are safe.
internal static partial class EncounterChecks
{
    private const string M11N = "BossMod.Dawntrail.Savage.M11STheTyrant.";

    static partial void CheckM11()
    {
        RunGroup("M11 state machine wiring", CheckM11Wiring);
        RunGroup("M11 axe tankbuster and spreads", CheckM11RawSteelAxe);
        RunGroup("M11 scythe tank cones and party stack", CheckM11RawSteelScythe);
        RunGroup("M11 trophy weapon order", CheckM11WeaponOrder);
        RunGroup("M11 trophy weapon positions", CheckM11WeaponPositions);
        RunGroup("M11 ultimate weapon order", CheckM11UltimateOrder);
        RunGroup("M11 tornado baits", CheckM11Tornadoes);
        RunGroup("M11 great wall of fire", CheckM11GreatWall);
        RunGroup("M11 meteor line stacks", CheckM11Fireball);
        RunGroup("M11 line of sight behind comets", CheckM11LineOfSight);
        RunGroup("M11 split arena", CheckM11SplitArena);
        RunGroup("M11 split arena lines and towers", CheckM11SplitTowers);
        RunGroup("M11 ecliptic stampede towers", CheckM11StampedeTowers);
        RunGroup("M11 heartbreak kick", CheckM11HeartbreakKick);
        RunGroup("M11 WTFDIG safety", CheckM11Wtfdig);
    }

    private static void CheckM11Wiring()
    {
        using var f = SavageFixture("M11STheTyrant");
        f.EnterState(0, 0);
        Check(f.Module.Info!.PlanLevel == 100, "M11 level 100 planning enabled");
        Check(IsActive(f, "WTFDIGPositions") && IsActive(f, "ArenaChanges"), "M11 position hints and arena tracking are active from the pull");
        f.StartCast(f.Boss, (uint)M11.AID.CrownOfArcadia, 5);
        f.Advance(0);
        Check(f.Module.StateMachine.ActiveState?.ID == 1 && IsActive(f, "CrownOfArcadia"), "M11 opening raidwide cast starts its state");
        Check((f.State(1).EndHint & StateMachine.StateHint.Raidwide) != 0, "M11 opening raidwide is forecast");
        f.FinishCast(f.Boss);
        f.Advance(0);
        f.StartCast(f.Boss, (uint)M11.AID.RawSteelTrophyAxe, 2);
        f.Advance(0);
        Check(f.Module.StateMachine.ActiveState?.ID == 0x11 && IsActive(f, "RawSteelTrophyAxe") && IsActive(f, "RawSteelTrophyScythe"),
            "M11 first trophy cast activates both possible tankbuster components");
        Check(f.Errors.Count == 0, "M11 opener reports no module errors: " + string.Join("; ", f.Errors));
    }

    private static void CheckM11RawSteelAxe()
    {
        using var f = SavageFixture("M11STheTyrant");
        BossTargets(f, Player(f, 1));
        var axe = (GenericStackSpread)f.Activate(M11N + "RawSteelTrophyAxe");
        f.StartCast(f.Boss, (uint)M11.AID.RawSteelTrophyAxe, 2);
        Check(axe.Stacks.Count == 1 && axe.Stacks[0].Target == Player(f, 1), "M11 axe stacks on the tank the boss is targeting");
        var forbidden = axe.Stacks[0].ForbiddenPlayers;
        CheckSlots([.. Everyone.Where(s => !forbidden[s])], TankSlots, "M11 axe stack is for tanks only");
        CheckSlots([.. Everyone.Where(s => axe.Spreads.Any(x => x.Target == Player(f, s)))], NonTankSlots, "M11 axe spreads go to every non-tank");
        Check(axe.Spreads.All(s => s.Radius == 6), "M11 axe spread radius is 6");
        CheckSeconds(f, axe.Stacks[0].Activation, 8.3, "M11 axe tank stack deadline");
        CheckSeconds(f, axe.Spreads[0].Activation, 9.4, "M11 axe spread deadline");
        f.EventCast(f.Boss, (uint)M11.AID.RawSteel_TankStack);
        Check(axe.Stacks.Count == 0 && axe.Spreads.Count == 6, "M11 axe tank hit clears the stack and keeps the spreads");
        f.EventCast(f.Boss, (uint)M11.AID.RawSteel_Impact);
        Check(axe.Spreads.Count == 0, "M11 axe spread hit clears the spreads");
    }

    private static void CheckM11RawSteelScythe()
    {
        using var f = SavageFixture("M11STheTyrant");
        var tanks = (GenericBaitAway)f.Activate(M11N + "RawSteelTrophyScythe");
        var party = (GenericBaitStack)f.Activate(M11N + "RawSteelTrophyScytheStack");
        f.StartCast(f.Boss, (uint)M11.AID.RawSteelTrophyScythe, 2);
        CheckSlots([.. Everyone.Where(s => tanks.CurrentBaits.Any(b => b.Target == Player(f, s)))], TankSlots, "M11 scythe cones are aimed at both tanks");
        Check(party.CurrentBaits.Count == 1 && party.CurrentBaits[0].Target == Player(f, 2), "M11 scythe party cone is aimed at a healer");
        var forbidden = party.CurrentBaits[0].Forbidden;
        CheckSlots([.. Everyone.Where(s => forbidden[s])], TankSlots, "M11 scythe party cone excludes the tanks");
        CheckSeconds(f, party.CurrentBaits[0].Activation, 9.4, "M11 scythe deadline");
        f.EventCast(f.Boss, (uint)M11.AID.RawSteel_TankCones);
        f.EventCast(f.Boss, (uint)M11.AID.RawSteel_HeavyHitter);
        Check(tanks.CurrentBaits.Count == 0 && party.CurrentBaits.Count == 0, "M11 scythe hits clear the cones");
    }

    // Three weapons added out of order; the boss faces north, so they resolve clockwise: east, south, west.
    private static (Actor sword, Actor axe, Actor scythe) AddTrophyWeapons(Fixture f)
    {
        f.StartCast(f.Boss, (uint)M11.AID.TrophyWeapons, 3);
        f.FinishCast(f.Boss);
        var scythe = Helper(f, 0x720, new(85, 100));
        var axe = Helper(f, 0x710, new(100, 115));
        var sword = Helper(f, 0x700, new(115, 100));
        Timeline(f, scythe, 0x11D3);
        Timeline(f, axe, 0x11D2);
        Timeline(f, sword, 0x11D1);
        Move(f, f.Boss, new(100, 100), 180);
        f.StartCast(f.Boss, (uint)M11.AID.AssaultEvolved, 6);
        return (sword, axe, scythe);
    }

    private static void CheckM11WeaponOrder()
    {
        using var f = SavageFixture("M11STheTyrant");
        var weapons = f.Activate(M11N + "AssaultWeapons");
        var aoe = (GenericAOEs)f.Activate(M11N + "AssaultWeaponAOE");
        var axeStack = (GenericStackSpread)f.Activate(M11N + "AssaultAxeStack");
        var swordStacks = (GenericBaitAway)f.Activate(M11N + "AssaultSwordStacks");
        var cones = (GenericBaitAway)f.Activate(M11N + "AssaultScytheCones");
        var (sword, axe, scythe) = AddTrophyWeapons(f);
        void Update()
        {
            weapons.Update();
            aoe.Update();
            axeStack.Update();
            swordStacks.Update();
            cones.Update();
        }

        Update();
        var active = AOEs(f, aoe);
        Check(active.Length == 2 && active[0].Shape is AOEShapeCross && active[0].Origin == sword.Position
            && active[1].Shape is AOEShapeCircle && active[1].Origin == axe.Position, "M11 weapons resolve clockwise from the boss facing: sword, then axe");
        CheckSeconds(f, active[0].Activation, 8.5, "M11 first weapon deadline");
        CheckSeconds(f, active[1].Activation, 13.7, "M11 second weapon deadline");
        Check(active[0].Risky && !active[1].Risky, "M11 only the current weapon is dangerous");
        Check(swordStacks.CurrentBaits.Count == 2 && axeStack.Stacks.Count == 0 && cones.CurrentBaits.Count == 0, "M11 sword brings two healer lines only");

        f.EventCast(sword, (uint)M11.AID.AssaultEvolved_SwordCross);
        Update();
        Check(axeStack.Stacks.Count == 1 && axeStack.Stacks[0].Target == Player(f, 2) && swordStacks.CurrentBaits.Count == 0 && cones.CurrentBaits.Count == 0,
            "M11 axe brings one party stack on a healer");
        f.EventCast(axe, (uint)M11.AID.AssaultEvolved_AxeAOE);
        Update();
        active = AOEs(f, aoe);
        Check(active.Length == 1 && active[0].Shape is AOEShapeDonut && active[0].Origin == scythe.Position, "M11 scythe is the last weapon");
        Check(cones.CurrentBaits.Count == 8 && axeStack.Stacks.Count == 0, "M11 scythe brings a cone on every player");
        f.EventCast(scythe, (uint)M11.AID.AssaultEvolved_ScytheDonut);
        Update();
        Check(AOEs(f, aoe).Length == 0 && cones.CurrentBaits.Count == 0, "M11 the last weapon hit clears the sequence");
    }

    // BMR's own weapon spots, checked against the mechanics they are meant to solve.
    private static void CheckM11WeaponPositions()
    {
        using var f = SavageFixture("M11STheTyrant");
        var weapons = f.Activate(M11N + "AssaultWeapons");
        var aoe = (GenericAOEs)f.Activate(M11N + "AssaultWeaponAOE");
        var axeStack = (GenericStackSpread)f.Activate(M11N + "AssaultAxeStack");
        var swordStacks = (GenericBaitAway)f.Activate(M11N + "AssaultSwordStacks");
        var cones = (GenericBaitAway)f.Activate(M11N + "AssaultScytheCones");
        var (sword, axe, scythe) = AddTrophyWeapons(f);
        WPos[] Spots() => [.. Everyone.Select(slot => (WPos)Call(weapons, "Spot", (PartyRolesConfig.Assignment)slot)!)];

        Place(f, Spots());
        aoe.Update();
        swordStacks.Update();
        CheckSlots(HitBy(f, AOEs(f, aoe)[0]), [], "M11 sword spots are outside the cross");
        foreach (var bait in swordStacks.CurrentBaits)
        {
            var healer = bait.Target == Player(f, 2) ? 0 : 1;
            CheckSlots(HitBy(f, bait), [.. Everyone.Where(s => s % 2 == healer)], $"M11 sword line on {SlotNames[2 + healer]} holds exactly its light party");
        }

        f.EventCast(sword, (uint)M11.AID.AssaultEvolved_SwordCross);
        Place(f, Spots());
        aoe.Update();
        axeStack.Update();
        CheckSlots(HitBy(f, AOEs(f, aoe)[0]), [], "M11 axe spots are outside the circle");
        var stack = axeStack.Stacks[0];
        CheckSlots(SlotsWhere(f, p => p.InCircle(stack.Target.Position, stack.Radius)), Everyone, "M11 axe spots stack the whole party");

        f.EventCast(axe, (uint)M11.AID.AssaultEvolved_AxeAOE);
        Place(f, Spots());
        aoe.Update();
        cones.Update();
        CheckSlots(HitBy(f, AOEs(f, aoe)[0]), [], "M11 scythe spots are inside the donut hole");
        foreach (var bait in cones.CurrentBaits)
        {
            var target = Everyone.Single(s => Player(f, s) == bait.Target);
            CheckSlots(HitBy(f, bait), [target], $"M11 scythe cone on {SlotNames[target]} hits nobody else");
        }
    }

    private static void CheckM11UltimateOrder()
    {
        using var f = SavageFixture("M11STheTyrant");
        var weapons = f.Activate(M11N + "AssaultWeapons");
        var aoe = (GenericAOEs)f.Activate(M11N + "AssaultWeaponAOE");
        f.StartCast(f.Boss, (uint)M11.AID.UltimateTrophyWeapons, 3);
        var scythe = Helper(f, 0x720, new(85, 100));
        var sword = Helper(f, 0x700, new(115, 100));
        Timeline(f, scythe, 0x11D3);
        Timeline(f, sword, 0x11D1);
        weapons.Update();
        aoe.Update();
        var active = AOEs(f, aoe);
        Check(active.Length == 2 && active[0].Origin == scythe.Position && active[1].Origin == sword.Position,
            "M11 ultimate weapons resolve in the order they appear");
        CheckSeconds(f, active[0].Activation, 8.6, "M11 first ultimate weapon deadline");
    }

    private static void CheckM11Tornadoes()
    {
        using var f = SavageFixture("M11STheTyrant");
        WPos[] tornadoes = [new(100, 87), new(113, 100), new(100, 113), new(87, 100)];
        for (var i = 0; i < tornadoes.Length; ++i)
            Helper(f, (ulong)(0x500 + i), tornadoes[i], (uint)M11.OID.Maelstrom);
        var voidzones = (GenericAOEs)f.Activate(M11N + "MaelstromVoidZones");
        var gust = (GenericBaitAway)f.Activate(M11N + "PowerfulGust");
        var spots = f.Activate(M11N + "MaelstromBaitSafeSpots");
        Place(f, [.. Everyone.Select(slot => (WPos)Call(spots, "Spot", (PartyRolesConfig.Assignment)slot)!)]);

        foreach (var zone in AOEs(f, voidzones))
            CheckSlots(HitBy(f, zone), [], $"M11 nobody stands in the tornado at ({zone.Origin.X:f0}, {zone.Origin.Z:f0})");
        gust.Update();
        Check(gust.CurrentBaits.Count == 8, "M11 each tornado aims two cones");
        int[][] pairs = [[0, 6], [3, 7], [1, 5], [2, 4]]; // north, east, south, west
        for (var i = 0; i < tornadoes.Length; ++i)
        {
            var baits = gust.CurrentBaits.Where(b => b.Source.Position.AlmostEqual(tornadoes[i], 0.1f)).ToArray();
            CheckSlots([.. Everyone.Where(s => baits.Any(b => b.Target == Player(f, s)))], pairs[i], $"M11 tornado {i} is baited by its pair");
            foreach (var bait in baits)
            {
                var target = Everyone.Single(s => Player(f, s) == bait.Target);
                CheckSlots(HitBy(f, bait), [target], $"M11 tornado cone on {SlotNames[target]} hits nobody else");
            }
        }
        f.EventCast(Helper(f, 0x510, new(100, 87)), (uint)M11.AID.PowerfulGust);
        gust.Update();
        Check(gust.CurrentBaits.Count == 0, "M11 the gust clears the baits");
    }

    private static void CheckM11GreatWall()
    {
        using var f = SavageFixture("M11STheTyrant");
        BossTargets(f, Player(f, 0));
        var wall = (GenericWildCharge)f.Activate(M11N + "GreatWallOfFire");
        f.StartCast(f.Boss, (uint)M11.AID.GreatWallOfFire, 5);
        wall.Update();
        CheckSeconds(f, wall.Activation, 5.6, "M11 first line buster deadline");
        Check(wall.PlayerRoles[0] == GenericWildCharge.PlayerRole.Target && wall.PlayerRoles[1] == GenericWildCharge.PlayerRole.Share
            && NonTankSlots.All(s => wall.PlayerRoles[s] == GenericWildCharge.PlayerRole.Avoid), "M11 line buster: target, tank shares, others avoid");
        f.EventCast(f.Boss, (uint)M11.AID.GreatWallOfFire1);
        CheckSeconds(f, wall.Activation, 3.2, "M11 second line buster deadline");
        f.Status(Player(f, 0), 0, new((uint)M11.SID.FireResistanceDownII, 0, f.Now.AddSeconds(20), 0));
        wall.Update();
        Check(wall.PlayerRoles[0] == GenericWildCharge.PlayerRole.TargetNotFirst && wall.PlayerRoles[1] == GenericWildCharge.PlayerRole.Share,
            "M11 a tank with the fire debuff must not take the second hit first");
        f.EventCast(f.Boss, (uint)M11.AID.GreatWallOfFire1);
        Check(wall.Source == null, "M11 second line buster ends the mechanic");
    }

    private static void CheckM11Fireball()
    {
        foreach (var first in new[] { true, false })
        {
            using var f = SavageFixture("M11STheTyrant");
            f.Activate(M11N + "MeteorainComets");
            var line = (GenericWildCharge)f.Activate(M11N + (first ? "FearsomeFireballFirst" : "FearsomeFireballRest"));
            Icon(f, Player(f, 4), (uint)M11.IconID.CosmicKissIcon);
            Icon(f, Player(f, 5), (uint)M11.IconID.CosmicKissIcon);
            Icon(f, f.Boss, (uint)M11.IconID.FearsomeFireballIcon, Player(f, 2));
            var target = first ? GenericWildCharge.PlayerRole.TargetNotFirst : GenericWildCharge.PlayerRole.Target;
            var tank = first ? GenericWildCharge.PlayerRole.Share : GenericWildCharge.PlayerRole.Avoid;
            var other = first ? GenericWildCharge.PlayerRole.ShareNotFirst : GenericWildCharge.PlayerRole.Share;
            var name = first ? "first" : "later";
            Check(line.PlayerRoles[2] == target, $"M11 {name} line stack marks its target");
            Check(line.PlayerRoles[0] == tank && line.PlayerRoles[1] == tank, $"M11 {name} line stack handles tanks");
            Check(line.PlayerRoles[4] == GenericWildCharge.PlayerRole.Avoid && line.PlayerRoles[5] == GenericWildCharge.PlayerRole.Avoid,
                $"M11 {name} line stack keeps meteor carriers out");
            Check(line.PlayerRoles[3] == other && line.PlayerRoles[6] == other && line.PlayerRoles[7] == other, $"M11 {name} line stack is shared by the rest");
            f.EventCast(f.Boss, (uint)M11.AID.FearsomeFireball1);
            Check(line.Source == null, $"M11 {name} line stack clears on its hit");
        }
    }

    private static void CheckM11LineOfSight()
    {
        using var f = SavageFixture("M11STheTyrant");
        var comets = f.Activate(M11N + "MeteorainComets");
        var sight = f.Activate(M11N + "TripleTyrannhilation");
        // two comets in a row to the southwest and a single one to the northeast
        foreach (var (id, position) in new (ulong, WPos)[] { (0x600, new(92, 108)), (0x601, new(86, 114)), (0x602, new(110, 90)) })
            f.EventCast(Helper(f, id, position, (uint)M11.OID.Comet), (uint)M11.AID.CosmicKiss);
        f.StartCast(f.Boss, (uint)M11.AID.TripleTyrannhilation2, 7);
        comets.Update();
        sight.Update();
        var best = (WPos?)sight.GetType().GetProperty("Best")!.GetValue(sight);
        Check(best != null, "M11 line of sight picks a hiding place");
        CheckAt(best!.Value, new(83.53f, 116.47f), "M11 line of sight hides behind the back comet of the longest row");
        for (var i = 0; i < 3; ++i)
            f.EventCast(f.Boss, (uint)M11.AID.Shockwave);
        Check(sight.GetType().GetProperty("Best")!.GetValue(sight) == null, "M11 third shockwave ends line of sight");
    }

    private static void CheckM11SplitArena()
    {
        using var f = SavageFixture("M11STheTyrant");
        f.Activate(M11N + "ArenaChanges");
        bool InArena(float x) => f.Module.Arena.InBounds(new WPos(x, 100));
        Check(InArena(100) && InArena(84) && InArena(116), "M11 arena starts whole");
        f.EventCast(Helper(f, 0x600, new(100, 100)), (uint)M11.AID.Flatliner1);
        Check(!InArena(100) && InArena(84) && InArena(116), "M11 flatliner removes the middle");
        f.EventCast(f.Boss, (uint)M11.AID.ArcadionAvalanche_Pick1);
        Check(InArena(116) && !InArena(84), "M11 avalanche pick 1 leaves the east platform");
        f.EventCast(f.Boss, (uint)M11.AID.ArcadionAvalanche_Pick3);
        Check(InArena(84) && !InArena(116), "M11 avalanche pick 3 leaves the west platform");
        f.EventCast(f.Boss, (uint)M11.AID.CrownOfArcadia);
        Check(InArena(100) && InArena(84) && InArena(116), "M11 crown of arcadia restores the arena");
    }

    private static void CheckM11SplitTowers()
    {
        // the portal line can cover any of four strips; the default spot has to leave it
        (byte index, bool west, float lineX)[] lines = [(0x16, true, 79), (0x17, true, 89), (0x18, false, 111), (0x19, false, 121)];
        foreach (var (index, west, lineX) in lines)
        {
            using var f = SavageFixture("M11STheTyrant");
            var line = (GenericAOEs)f.Activate(M11N + "MajesticMeteorain");
            var hints = f.Activate(M11N + "SplitArenaHints");
            f.World.Execute(new WorldState.OpMapEffect(index, 0x00200010));
            var aoe = AOEs(f, line).Single();
            Check(MathF.Abs(aoe.Origin.X - lineX) < 0.1f, $"M11 portal effect {index:X} puts a line at x={lineX}");
            var spot = (WPos)Call(hints, "BreathSpot", west, true, 12f)!;
            var platform = west ? 84f : 116f;
            Check(!aoe.Check(spot) && MathF.Abs(spot.X - platform) <= 10, $"M11 bait spot dodges the line at x={lineX} and stays on its platform");
        }

        using var fight = SavageFixture("M11STheTyrant");
        fight.Activate(M11N + "ArenaChanges");
        fight.EventCast(Helper(fight, 0x600, new(100, 100)), (uint)M11.AID.Flatliner1);
        Place(fight, [.. Everyone.Select(s => new WPos(s % 2 == 0 ? 84 : 116, 100))]);
        var towers = (GenericTowers)fight.Activate(M11N + "ExplosionTowers");
        var splitHints = fight.Activate(M11N + "SplitArenaHints");
        WPos[] positions = [new(84, 90), new(84, 110), new(116, 90), new(116, 110)];
        for (var i = 0; i < positions.Length; ++i)
            fight.StartCast(Helper(fight, (ulong)(0x610 + i), positions[i]), (uint)M11.AID.ExplosionTower, 10);
        Check(towers.Towers.Count == 4 && towers.Towers.All(t => t.MinSoakers == 2 && t.MaxSoakers == 2), "M11 four two-player towers");
        foreach (var tower in towers.Towers)
        {
            var west = tower.Position.X < 100;
            var forbidden = tower.ForbiddenSoakers;
            CheckSlots([.. Everyone.Where(s => !forbidden[s])], [.. Everyone.Where(s => (s % 2 == 0) == west)],
                $"M11 tower ({tower.Position.X:f0}, {tower.Position.Z:f0}) is only for players on its platform");
        }
        splitHints.Update();
        foreach (var slot in Everyone)
        foreach (var north in new[] { true, false })
        {
            var spot = (WPos?)Call(splitHints, "TowerSpot", slot, Player(fight, slot), north);
            Check(spot != null, $"M11 {SlotNames[slot]} is given a {(north ? "north" : "south")} tower spot");
            var tower = towers.Towers.Single(t => (t.Position.X < 100) == (slot % 2 == 0) && (t.Position.Z < 100) == north);
            Check(spot!.Value.InCircle(tower.Position, 4), $"M11 {SlotNames[slot]} tower spot is inside its tower");
            var landing = tower.Position + (23 + (spot.Value - tower.Position).Length()) * (spot.Value - tower.Position).Normalized();
            Check(fight.Module.Arena.InBounds(landing), $"M11 {SlotNames[slot]} {(north ? "north" : "south")} tower knockback lands on the arena");
        }
    }

    private static void CheckM11StampedeTowers()
    {
        using var f = SavageFixture("M11STheTyrant");
        f.Activate(M11N + "AtomicImpact");
        var tankTowers = (GenericTowers)f.Activate(M11N + "CosmicKissTowers");
        var pairTowers = (GenericTowers)f.Activate(M11N + "WeightyImpactTowers");
        Icon(f, Player(f, 3), (uint)M11.IconID.AtomicImpactIcon);
        Icon(f, Player(f, 6), (uint)M11.IconID.AtomicImpactIcon);
        f.StartCast(Helper(f, 0x600, new(100, 88)), (uint)M11.AID.CosmicKissTower, 5);
        f.StartCast(Helper(f, 0x601, new(112, 100)), (uint)M11.AID.WeightyImpactTower, 5);
        var tank = tankTowers.Towers.Single();
        var pair = pairTowers.Towers.Single();
        var tankForbidden = tank.ForbiddenSoakers;
        var pairForbidden = pair.ForbiddenSoakers;
        Check(tank.MinSoakers == 1 && pair.MinSoakers == 2, "M11 tank towers take one player and pair towers two");
        CheckSlots([.. Everyone.Where(s => !tankForbidden[s])], TankSlots, "M11 cosmic kiss towers are for tanks");
        CheckSlots([.. Everyone.Where(s => !pairForbidden[s])], [2, 4, 5, 7], "M11 pair towers exclude tanks and atomic impact targets");
    }

    private static void CheckM11HeartbreakKick()
    {
        using var f = SavageFixture("M11STheTyrant");
        var kick = (GenericTowers)f.Activate(M11N + "HeartbreakKick");
        f.StartCast(f.Boss, (uint)M11.AID.HeartbreakKickTower, 5);
        var tower = kick.Towers.Single();
        Check(tower.MinSoakers == 8 && tower.Position.AlmostEqual(new(100, 100), 0.1f), "M11 heartbreak kick is an eight-player tower in the middle");
        CheckSeconds(f, tower.Activation, 6.5, "M11 heartbreak kick first hit deadline");
        for (var i = 0; i < 4; ++i)
            f.EventCast(f.Boss, (uint)M11.AID.HeartbreakKickDamage);
        Check(kick.Towers.Count == 1, "M11 the tower stays through the fourth hit");
        f.EventCast(f.Boss, (uint)M11.AID.HeartbreakKickDamage);
        Check(kick.Towers.Count == 0, "M11 the fifth hit ends the tower");
    }

    private static void CheckM11Wtfdig()
    {
        var config = Service.Config.Get<M11.M11STheTyrantConfig>();
        var saved = (config.UseWTFDIG, config.WTFDIGStrategy);
        config.UseWTFDIG = true;
        config.WTFDIGStrategy = M11.M11STheTyrantConfig.WTFDIGStrat.Hector;
        try
        {
            RunGroup("M11 WTFDIG off", CheckM11WtfdigOptOut);
            RunGroup("M11 WTFDIG axe", CheckM11WtfdigAxe);
            RunGroup("M11 WTFDIG scythe", CheckM11WtfdigScythe);
            RunGroup("M11 WTFDIG great wall", CheckM11WtfdigWall);
            RunGroup("M11 WTFDIG puddles", CheckM11WtfdigPuddles);
            RunGroup("M11 WTFDIG pair stacks", CheckM11WtfdigDance);
            RunGroup("M11 WTFDIG flatliner", CheckM11WtfdigFlatliner);
        }
        finally
        {
            (config.UseWTFDIG, config.WTFDIGStrategy) = saved;
        }
    }

    private static void CheckM11WtfdigOptOut()
    {
        using var f = SavageFixture("M11STheTyrant");
        var positions = f.Activate(M11N + "WTFDIGPositions");
        f.Activate(M11N + "RawSteelTrophyAxe");
        f.StartCast(f.Boss, (uint)M11.AID.RawSteelTrophyAxe, 2);
        Check(f.Hints(positions, 0).GoalZones.Count == 1, "M11 enabled position hints reach the AI");
        var config = Service.Config.Get<M11.M11STheTyrantConfig>();
        config.UseWTFDIG = false;
        var disabled = f.Hints(positions, 0).GoalZones.Count;
        config.UseWTFDIG = true;
        Check(disabled == 0, "M11 disabled position hints stay silent");
    }

    private static void CheckM11WtfdigAxe()
    {
        using var f = SavageFixture("M11STheTyrant");
        var axe = (GenericStackSpread)f.Activate(M11N + "RawSteelTrophyAxe");
        var positions = f.Activate(M11N + "WTFDIGPositions");
        f.StartCast(f.Boss, (uint)M11.AID.RawSteelTrophyAxe, 2);
        Place(f, WtfdigPartySpots(f, positions, "M11 axe"));
        var stack = axe.Stacks.Single();
        CheckSlots(SlotsWhere(f, p => p.InCircle(stack.Target.Position, stack.Radius)), TankSlots, "M11 axe spots stack only the tanks");
        foreach (var spread in axe.Spreads)
        {
            var target = Everyone.Single(s => Player(f, s) == spread.Target);
            CheckSlots(SlotsWhere(f, p => p.InCircle(spread.Target.Position, spread.Radius)), [target], $"M11 axe spread on {SlotNames[target]} hits nobody else");
        }
    }

    private static void CheckM11WtfdigScythe()
    {
        using var f = SavageFixture("M11STheTyrant");
        var tanks = (GenericBaitAway)f.Activate(M11N + "RawSteelTrophyScythe");
        var party = (GenericBaitStack)f.Activate(M11N + "RawSteelTrophyScytheStack");
        var positions = f.Activate(M11N + "WTFDIGPositions");
        f.StartCast(f.Boss, (uint)M11.AID.RawSteelTrophyScythe, 2);
        Place(f, WtfdigPartySpots(f, positions, "M11 scythe"));
        foreach (var bait in tanks.CurrentBaits)
        {
            var target = Everyone.Single(s => Player(f, s) == bait.Target);
            CheckSlots(HitBy(f, bait), [target], $"M11 scythe tank cone on {SlotNames[target]} hits nobody else");
        }
        CheckSlots(HitBy(f, party.CurrentBaits.Single()), NonTankSlots, "M11 scythe party cone holds every non-tank and no tank");
    }

    private static void CheckM11WtfdigWall()
    {
        using var f = SavageFixture("M11STheTyrant");
        BossTargets(f, Player(f, 0));
        var wall = f.Activate(M11N + "GreatWallOfFire");
        var positions = f.Activate(M11N + "WTFDIGPositions");
        f.StartCast(f.Boss, (uint)M11.AID.GreatWallOfFire, 5);
        var line = new AOEShapeRect(60, 3);
        WPos[] first = WtfdigPartySpots(f, positions, "M11 first line buster");
        Place(f, first);
        var firstRotation = Angle.FromDirection(first[0] - f.Boss.Position);
        CheckSlots(SlotsWhere(f, p => line.Check(p, f.Boss.Position, firstRotation)), TankSlots, "M11 first line buster hits only the tanks");
        Check((first[0] - f.Boss.Position).Length() < (first[1] - f.Boss.Position).Length(), "M11 main tank takes the first hit in front");

        f.EventCast(f.Boss, (uint)M11.AID.GreatWallOfFire1);
        WPos[] second = WtfdigPartySpots(f, positions, "M11 second line buster");
        Place(f, second);
        var secondRotation = Angle.FromDirection(second[1] - f.Boss.Position);
        CheckSlots(SlotsWhere(f, p => line.Check(p, f.Boss.Position, secondRotation)), TankSlots, "M11 second line buster hits only the tanks");
        Check((second[1] - f.Boss.Position).Length() < (second[0] - f.Boss.Position).Length(), "M11 off tank takes the second hit in front");
        CheckSlots(SlotsWhere(f, p => line.Check(p, f.Boss.Position, firstRotation)), [], "M11 second spots leave the first line");
    }

    private static void CheckM11WtfdigPuddles()
    {
        using var f = SavageFixture("M11STheTyrant");
        f.Activate(M11N + "Cometite");
        var positions = f.Activate(M11N + "WTFDIGPositions");
        List<WPos> dropped = [];
        for (var wave = 0; wave < 4; ++wave)
        {
            var spots = WtfdigPartySpots(f, positions, $"M11 puddle wave {wave}");
            Check(spots.All(s => s.AlmostEqual(spots[0], 0.1f)), $"M11 puddle wave {wave} keeps the party together");
            Check(dropped.All(p => !spots[0].InCircle(p, 6)), $"M11 puddle wave {wave} spot is clear of earlier puddles");
            if (wave < 3)
            {
                f.StartCast(Helper(f, (ulong)(0x600 + wave), spots[0]), (uint)M11.AID.Cometite, 3);
                dropped.Add(spots[0]);
                f.Advance(2);
            }
        }
    }

    private static void CheckM11WtfdigDance()
    {
        using var f = SavageFixture("M11STheTyrant");
        f.Activate(M11N + "EyeOfTheHurricane");
        var lines = (GenericAOEs)f.Activate(M11N + "Explosion");
        var positions = f.Activate(M11N + "WTFDIGPositions");
        f.StartCast(Helper(f, 0x601, new(100, 100)), (uint)M11.AID.EyeOfTheHurricane, 5, Player(f, 2).InstanceID);
        // a north-south line through the first pair spot forces the formation to rotate
        f.StartCast(Helper(f, 0x600, new(91.5f, 80)), (uint)M11.AID.Explosion1, 5);
        var spots = WtfdigPartySpots(f, positions, "M11 pair stacks");
        Place(f, spots);
        foreach (var aoe in AOEs(f, lines))
            CheckSlots(HitBy(f, aoe), [], "M11 pair stack spots are outside the lines");
        foreach (var (a, b) in new[] { (0, 4), (1, 5), (2, 6), (3, 7) })
            CheckSlots(SlotsWhere(f, p => p.InCircle(spots[a], 6)), [a, b], $"M11 {SlotNames[a]} and {SlotNames[b]} stack alone");
    }

    private static void CheckM11WtfdigFlatliner()
    {
        using var f = SavageFixture("M11STheTyrant");
        f.Activate(M11N + "ArenaChanges");
        f.Activate(M11N + "FlatlinerKB");
        var positions = f.Activate(M11N + "WTFDIGPositions");
        var helper = Helper(f, 0x600, new(100, 100));
        f.StartCast(helper, (uint)M11.AID.Flatliner1, 6);
        var spots = WtfdigPartySpots(f, positions, "M11 flatliner");
        f.EventCast(helper, (uint)M11.AID.Flatliner1);
        foreach (var slot in Everyone)
        {
            var landing = spots[slot] + 15 * (spots[slot] - helper.Position).Normalized();
            Check(f.Module.Arena.InBounds(landing) && (landing.X < 100) == (slot % 2 == 0),
                $"M11 {SlotNames[slot]} flatliner knockback lands on its own platform");
        }
    }
}
