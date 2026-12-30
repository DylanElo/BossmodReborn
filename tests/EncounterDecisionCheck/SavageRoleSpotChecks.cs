using System.Reflection;
using BossMod;
using BossMod.Components;
using P12 = BossMod.Dawntrail.Savage.M12SLindwurm;

// JP role spots that used to put a player in the wrong place. Party slots are MT, OT, H1, H2, M1, M2, R1, R2.
internal static partial class EncounterChecks
{
    private const string M1N = "BossMod.Dawntrail.Savage.M01SBlackCat.";
    private const string M4N = "BossMod.Dawntrail.Savage.M04SWickedThunder.";
    private const string M10N = "BossMod.Dawntrail.Savage.M10STheXtremes.";

    static partial void CheckSavageRoleSpots()
    {
        RunGroup("M1 quadruple crossing and nails", CheckM1RoleSpots);
        RunGroup("M4 sword quiver and midnight sabbath", CheckM4RoleSpots);
        RunGroup("M10 deep varial fire side", CheckM10FireSide);
        RunGroup("M12 act 3 platform corners", CheckM12PlatformCorners);
        RunGroup("M12 mortal slayer light party order", CheckM12MortalOrder);
    }

    private static object? Private(BossComponent component, string method, params object?[] args)
        => component.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, args);

    private static void CheckM1RoleSpots()
    {
        using var f = SavageFixture("M01SBlackCat");
        var strat = f.Activate(M1N + "Game8Strategy");
        f.Activate(M1N + "QuadrupleCrossingProtean");
        WPos? Spot(int slot) => (WPos?)Private(strat, "Destination", Player(f, slot), (PartyRolesConfig.Assignment)slot);

        // boss faces south, so its left is east
        f.StartCast(f.Boss, (uint)BossMod.Dawntrail.Savage.M01SBlackCat.AID.QuadrupleCrossingFirst, 5, location: new(100, 100));
        CheckAt(Spot(2)!.Value, new(103, 100), "M1 H1 baits on the boss's left");
        CheckAt(Spot(3)!.Value, new(97, 100), "M1 H2 baits on the boss's right");
        CheckAt(Spot(4)!.Value, new(107.07f, 92.93f), "M1 D1 waits 45 degrees round from the left");
        CheckAt(Spot(7)!.Value, new(92.93f, 107.07f), "M1 D4 waits 45 degrees round from the right");
        f.FinishCast(f.Boss);

        var jumps = f.Activate(M1N + "ElevateAndEviscerate");
        SetFlag(jumps, "CurrentTarget", Player(f, 6));
        f.StartCast(f.Boss, (uint)BossMod.Dawntrail.Savage.M01SBlackCat.AID.SplinteringNails, 5);
        f.Module.Components.RemoveAll(c => c.GetType().Name == "QuadrupleCrossingProtean");
        Check(Spot(6) == null, "M1 the jump target is not sent to the nails spot");
        Check(Everyone.Where(s => s != 6).All(s => Spot(s) != null), "M1 everyone else keeps a nails spot");
    }

    private static void CheckM4RoleSpots()
    {
        var center = new WPos(100, 165);
        foreach (var variant in new[] { BossMod.Dawntrail.Savage.M04SWickedThunder.AID.SwordQuiverN, BossMod.Dawntrail.Savage.M04SWickedThunder.AID.SwordQuiverC, BossMod.Dawntrail.Savage.M04SWickedThunder.AID.SwordQuiverS })
        {
            using var f = SavageFixture("M04SWickedThunder");
            f.Module.Arena.Center = center;
            var strat = f.Activate(M4N + "Game8Strategy");
            var quiver = (GenericAOEs)f.Activate(M4N + "SwordQuiverBurst");
            f.StartCast(f.Boss, (uint)variant, 5);
            var spots = Everyone.Select(s => ((WPos?)Private(strat, "Destination", s, Player(f, s), (PartyRolesConfig.Assignment)s))!.Value).ToArray();
            foreach (var s in Everyone)
            {
                Check(!AOEs(f, quiver).Any(a => a.Check(spots[s])), $"M4 {variant} {SlotNames[s]} spot is outside every cut");
                Check(Math.Abs(spots[s].X - center.X) < 19 && Math.Abs(spots[s].Z - center.Z) < 14.5f, $"M4 {variant} {SlotNames[s]} spot is on the floor");
            }
            Check(spots.Distinct().Count() == 4 && spots[0] == spots[4] && spots[1] == spots[5] && spots[2] == spots[6] && spots[3] == spots[7],
                $"M4 {variant} each pair has its own pocket");
        }

        foreach (var cannonsOnCardinals in new[] { true, false })
        {
            using var f = SavageFixture("M04SWickedThunder");
            f.Module.Arena.Center = center;
            var strat = f.Activate(M4N + "Game8Strategy");
            var sabbath = (GenericAOEs)f.Activate(M4N + "MidnightSabbath");
            var burst = f.Activate(M4N + "ConcentratedScatteredBurst");
            for (var i = 0; i < 4; ++i)
            {
                var from = (90 * i + (cannonsOnCardinals ? 0 : 45)).Degrees();
                var clone = Helper(f, (ulong)(0x700 + i), center + 15 * from.ToDirection(), (uint)BossMod.Dawntrail.Savage.M04SWickedThunder.OID.WickedReplica);
                Move(f, clone, clone.Position, from.Deg + 180);
                Timeline(f, clone, 0x11D1);
            }
            f.StartCast(f.Boss, (uint)BossMod.Dawntrail.Savage.M04SWickedThunder.AID.ScatteredBurst, 7);
            Check(AOEs(f, sabbath).Length == 4 && ((GenericStackSpread)burst).Spreads.Count == 8, "M4 sabbath cannons and spreads are up");
            Check(Everyone.All(s => Private(strat, "Destination", s, Player(f, s), (PartyRolesConfig.Assignment)s) == null),
                "M4 no spread spot is drawn inside a cannon line");
        }
    }

    private static void CheckM10FireSide()
    {
        using var f = SavageFixture("M10STheXtremes");
        var tracker = f.Activate(M10N + "DebuffTracker");
        var oop = f.Activate(M10N + "AlleyOopInferno");
        foreach (var slot in new[] { 0, 2, 4, 6 })
            GiveStatus(f, Player(f, slot), (uint)BossMod.Dawntrail.Savage.M10STheXtremes.SID.Firesnaking, 60);
        var state = oop.GetType().GetField("CurrentState")!;
        state.SetValue(oop, Enum.Parse(state.FieldType, "DeepVarial"));
        var config = Service.Config.Get<BossMod.Dawntrail.Savage.M10STheXtremes.M10STheXtremesConfig>();
        var saved = config.HintOption;
        WithConfig(() => config.HintOption = BossMod.Dawntrail.Savage.M10STheXtremes.Strategy.game8, () => config.HintOption = saved, () =>
        {
            foreach (var (origin, rotation, wall) in new[] { (new WPos(100, 80), 0f, 81f), (new WPos(100, 120), 180f, 119f) })
            {
                foreach (var (slot, x) in new[] { (0, 102.5f), (4, 108f), (2, 113.5f), (6, 119f) })
                {
                    var spot = (((WPos position, float radius)?)Private(oop, "PlayerPosition", slot, (WPos?)origin, (Angle?)rotation.Degrees()))!.Value.position;
                    CheckAt(spot, new(x, wall), $"M10 fire {SlotNames[slot]} stays east at z={wall}");
                }
            }
        });
        Check(tracker != null, "M10 debuff tracker active");
    }

    private static void CheckM12PlatformCorners()
    {
        using var f = SavageFixture("M12SLindwurm");
        f.Activate(P1N + "BringDownTheHouse");
        var preview = f.Activate(P1N + "MetamitosisPreview");
        var method = preview.GetType().GetMethod("PlatformSpot")!;
        var pattern = Enum.Parse(method.GetParameters()[0].ParameterType, "Cardinals");
        WPos Spot(WDir direction, bool support) => (WPos)method.Invoke(null, [pattern, direction, support])!;
        // the tower flies away from the platform's side of the arena
        CheckAt(Spot(new(0, 1), false), new(95.7f, 85.8f), "M12 north platform DPS stands north-west");
        CheckAt(Spot(new(0, 1), true), new(104.3f, 94.2f), "M12 north platform support stands south-east");
        CheckAt(Spot(new(0, -1), false), new(95.7f, 105.8f), "M12 south platform DPS stands north-west");
        CheckAt(Spot(new(0, -1), true), new(104.3f, 114.2f), "M12 south platform support stands south-east");
        CheckAt(Spot(new(1, 0), false), new(89.3f, 95.8f), "M12 west platform DPS stands north-east");
        CheckAt(Spot(new(-1, 0), false), new(119.3f, 95.8f), "M12 east platform DPS stands north-east");
    }

    private static void CheckM12MortalOrder()
    {
        foreach (var purpleWest in new[] { true, false })
        {
            using var f = SavageFixture("M12SLindwurm");
            var slayer = f.Activate(P1N + "MortalSlayer");
            var hints = f.Activate(P1N + "MortalSlayerRoleHints");
            var purple = purpleWest ? 92f : 108f;
            var green = 200f - purple;
            var id = 0x500ul;
            foreach (var (x, tank, z) in new[] { (purple, true, 90f), (green, false, 90f), (purple, true, 95f), (green, false, 95f),
                (purple, false, 100f), (green, false, 100f), (purple, false, 105f), (green, false, 105f) })
                Helper(f, id++, new(x, z), (uint)(tank ? P12.OID.RedOrb : P12.OID.GreenOrb));
            string Order(int slot)
            {
                var text = new BossComponent.TextHints();
                hints.AddHints(slot, Player(f, slot), text);
                return text.Select(h => h.Item1).FirstOrDefault(t => t.StartsWith("Order: ", StringComparison.Ordinal)) ?? "";
            }
            var expected = purpleWest
                ? new[] { "MT > OT", "MT > OT", "H1 > M1", "H2 > M2 > R2 > R1", "H1 > M1", "H2 > M2 > R2 > R1", "H2 > M2 > R2 > R1", "H2 > M2 > R2 > R1" }
                : ["OT > MT", "OT > MT", "H1 > M1 > R1 > R2", "H2 > M2", "H1 > M1 > R1 > R2", "H2 > M2", "H1 > M1 > R1 > R2", "H1 > M1 > R1 > R2"];
            foreach (var s in Everyone)
                Check(Order(s) == "Order: " + expected[s], $"M12 purple {(purpleWest ? "west" : "east")}: {SlotNames[s]} sees '{Order(s)}', expected '{expected[s]}'");
        }
    }
}
