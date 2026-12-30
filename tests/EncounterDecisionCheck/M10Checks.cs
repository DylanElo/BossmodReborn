using BossMod;
using BossMod.Components;
using M10 = BossMod.Dawntrail.Savage.M10STheXtremes;

internal static partial class EncounterChecks
{
    // Red is the primary actor, so only its (un)targetability hinted downtime; Blue fights alone twice while Red is away.
    static partial void CheckM10()
    {
        RunGroup("M10 downtime", CheckM10Downtime);
        RunGroup("M10 Deep Aerial tower (Game8, no WTFDIG)", CheckM10Tower);
        RunGroup("M10 Watersnaking cone spots (Game8)", CheckM10SnakingCones);
    }

    private static void CheckM10Tower()
    {
        using var f = SavageFixture("M10STheXtremes");
        var config = Service.Config.Get<M10.M10STheXtremesConfig>();
        var (hint, wtfdig) = (config.HintOption, config.UseWTFDIG);
        WithConfig(() => (config.HintOption, config.UseWTFDIG) = (M10.Strategy.game8, false), () => (config.HintOption, config.UseWTFDIG) = (hint, wtfdig), () =>
        {
            var tower = (GenericTowers)f.Activate("BossMod.Dawntrail.Savage.M10STheXtremes.DeepAerial");
            f.StartCast(Helper(f, 0x501, new(100, 100)), (uint)M10.AID.DeepAerial, 6);
            foreach (var slot in Everyone)
                f.Hints(tower, slot, (PartyRolesConfig.Assignment)slot);
            tower.Update();
            CheckSlots([.. Everyone.Where(s => !tower.Towers[0].ForbiddenSoakers[s])], [2, 3], "M10 Game8 only the healers soak the tower");
            foreach (var slot in Everyone)
            {
                var hints = f.Hints(tower, slot, (PartyRolesConfig.Assignment)slot);
                var inside = hints.ForbiddenZones.All(z => z.shapeDistance.Distance(new(100, 100)) > 0);
                Check(hints.ForbiddenZones.Count > 0 && inside == slot is 2 or 3,
                    $"M10 Game8 {SlotNames[slot]} is moved {(slot is 2 or 3 ? "into" : "out of")} the tower");
            }

            config.HintOption = M10.Strategy.Hector;
            tower.Towers.Ref(0).ForbiddenSoakers = default;
            tower.Update();
            Check(tower.Towers[0].ForbiddenSoakers.None(), "M10 the healer restriction stays with the Game8 setting");
        });
    }

    // game8.jp/ff14/755672 and kitten-erp-guides snaking_2a: the healer baits alone on the side facing the middle;
    // on the corner side the ranged stands nearest the wall, then the melee, then the tank.
    private static void CheckM10SnakingCones()
    {
        var config = Service.Config.Get<M10.M10STheXtremesConfig>();
        var hint = config.HintOption;
        WithConfig(() => config.HintOption = M10.Strategy.game8, () => config.HintOption = hint, () =>
        {
            // bearings from the boss in degrees (south 0, east 90) for MT, OT, H1, H2, M1, M2, R1, R2
            (string corner, float z, float[] bearing)[] jumps =
            [
                ("south-west", 111, [40, 40, 180, 180, 20, 20, 0, 0]),
                ("north-west", 89, [140, 140, 0, 0, 160, 160, 180, 180])
            ];
            foreach (var (corner, z, bearing) in jumps)
            {
                using var f = SavageFixture("M10STheXtremes");
                f.Activate("BossMod.Dawntrail.Savage.M10STheXtremes.DebuffTracker");
                var cones = f.Activate("BossMod.Dawntrail.Savage.M10STheXtremes.AlleyOopWater");
                var state = cones.GetType().GetField("CurrentState")!;
                state.SetValue(cones, Enum.Parse(state.FieldType, "Snaking"));
                var position = cones.GetType().GetMethod("PlayerPosition", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                var boss = Helper(f, 0x700, new(80, z), (uint)M10.OID.DeepBlue);
                foreach (var slot in Everyone)
                {
                    var spot = ((WPos position, float radius))position.Invoke(cones, [slot])!;
                    // the module nudges every spot 1y east, off the arena edge
                    var got = (spot.position - new WDir(1, 0) - boss.Position).ToAngle();
                    Check((got - bearing[slot].Degrees()).Normalized().Abs().Deg < 1,
                        $"M10 {corner} jump: {SlotNames[slot]} baits at bearing {bearing[slot]} (got {got.Deg:f0})");
                }
            }
        });
    }

    private static void CheckM10Downtime()
    {
        using var f = new Fixture("M10STheXtremes");
        List<(uint From, uint To)> downtime = [];
        uint from = 0;
        var down = false;
        for (var s = f.Module.StateMachine.Phases[0].InitialState; s != null; s = s.NextStates is { Length: > 0 } next ? next[0] : null)
        {
            if (down && (s.EndHint & StateMachine.StateHint.DowntimeEnd) != 0)
            {
                downtime.Add((from, s.ID));
                down = false;
            }
            else if (!down && (s.EndHint & StateMachine.StateHint.DowntimeStart) != 0)
            {
                from = s.ID;
                down = true;
            }
        }
        // each pair is the state that ends with the last target leaving and the state that ends with one coming back
        (uint, uint)[] expected = [(0x00000060, 0x00010000), (0x00010010, 0x00010020), (0x00020010, 0x00030000)];
        Check(!down && downtime.SequenceEqual(expected),
            $"M10 downtime is only while neither boss can be hit: {string.Join(", ", downtime.Select(d => $"{d.From:X}-{d.To:X}"))}");
    }
}
