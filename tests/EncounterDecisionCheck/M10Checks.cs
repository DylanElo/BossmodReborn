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
