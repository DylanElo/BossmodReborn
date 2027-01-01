using BossMod;
using BossMod.Components;
using M10 = BossMod.Dawntrail.Savage.M10STheXtremes;

internal static partial class EncounterChecks
{
    // Red is the primary actor, so only its (un)targetability hinted downtime; Blue fights alone twice while Red is away.
    static partial void CheckM10()
    {
        RunGroup("M10 downtime", CheckM10Downtime);
        RunGroup("M10 global downtime metadata", () =>
        {
            using var f = new Fixture("M10STheXtremes");
            CheckM10GlobalDowntimeMetadata(f.Module);
        });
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
    // Each cone is 15 degrees to either side, so a spot is only safe if nobody anywhere in another spot's circle is inside it.
    private static void CheckM10SnakingCones()
    {
        var config = Service.Config.Get<M10.M10STheXtremesConfig>();
        var hint = config.HintOption;
        WithConfig(() => config.HintOption = M10.Strategy.game8, () => config.HintOption = hint, () =>
        {
            // bearings from the boss in degrees (south 0, east 90) for MT, OT, H1, H2, M1, M2, R1, R2
            (string corner, bool north, float[] bearing)[] jumps =
            [
                ("south-west", false, [70, 70, 177, 177, 37, 37, 4, 4]),
                ("north-west", true, [110, 110, 3, 3, 143, 143, 176, 176])
            ];
            // where tank, healer, melee and ranged stood in three clean pulls of a Game8 party, as (bearing, yalms) on a south-west jump
            (float bearing, float distance)[][] party =
            [
                [(59, 5.2f), (68, 5.1f), (68, 5.8f)],
                [(177, 7.4f), (178, 9.3f), (177, 5.0f)],
                [(37, 4.3f), (34, 4.3f), (34, 6.3f)],
                [(5, 6.6f), (8, 5.3f), (6, 8.7f)]
            ];
            string[] roles = ["tank", "healer", "melee", "ranged"];
            var cone = new AOEShapeCone(60, 15.Degrees());
            foreach (var (corner, north, bearing) in jumps)
            {
                using var f = SavageFixture("M10STheXtremes");
                f.Activate("BossMod.Dawntrail.Savage.M10STheXtremes.DebuffTracker");
                var cones = f.Activate("BossMod.Dawntrail.Savage.M10STheXtremes.AlleyOopWater");
                var state = cones.GetType().GetField("CurrentState")!;
                state.SetValue(cones, Enum.Parse(state.FieldType, "Snaking"));
                var position = cones.GetType().GetMethod("PlayerPosition", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                var boss = Helper(f, 0x700, new(80, north ? 90 : 110), (uint)M10.OID.DeepBlue);
                f.World.Execute(new ActorState.OpSizeChange(boss.InstanceID, 4)); // Deep Blue's real hitbox

                var spots = Everyone.Select(slot => ((WPos position, float radius))position.Invoke(cones, [slot])!).ToArray();
                foreach (var slot in Everyone)
                {
                    var offset = spots[slot].position - boss.Position;
                    Check((offset.ToAngle() - bearing[slot].Degrees()).Normalized().Abs().Deg < 1,
                        $"M10 {corner} jump: {SlotNames[slot]} baits at bearing {bearing[slot]} (got {offset.ToAngle().Deg:f0})");
                    Check(Math.Abs(spots[slot].position.X - 100) <= 20 && Math.Abs(spots[slot].position.Z - 100) <= 20,
                        $"M10 {corner} jump: {SlotNames[slot]}'s spot is inside the arena");
                    if (slot is 0 or 1 or 4 or 5)
                        Check(offset.Length() + spots[slot].radius <= boss.HitboxRadius + 3.5f, $"M10 {corner} jump: {SlotNames[slot]} stays in melee range");
                }

                // the centre and the edge of the circle the AI is allowed to stand in
                WPos[] Within(int role) => [spots[role * 2].position, .. Enumerable.Range(0, 16).Select(i => spots[role * 2].position + (22.5f * i).Degrees().ToDirection() * spots[role * 2].radius)];
                bool Clips(WPos target, WPos other) => cone.Check(other, boss.Position, Angle.FromDirection(target - boss.Position));

                for (var role = 0; role < 4; ++role)
                {
                    for (var other = 0; other < 4; ++other)
                    {
                        if (other == role)
                            continue;
                        Check(!Within(role).Any(a => Within(other).Any(b => Clips(a, b))),
                            $"M10 {corner} jump: {roles[role]} and {roles[other]} can't clip each other from anywhere in their circles");
                        foreach (var (deg, distance) in party[other])
                        {
                            var stood = boss.Position + (north ? 180 - deg : deg).Degrees().ToDirection() * distance;
                            Check(!Within(role).Any(a => Clips(a, stood) || Clips(stood, a)),
                                $"M10 {corner} jump: {roles[role]}'s spot is clear of a {roles[other]} standing at bearing {deg}, {distance}y");
                        }
                    }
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
