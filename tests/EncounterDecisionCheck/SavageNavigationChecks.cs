using BossMod;
using BossMod.Components;
using M9 = BossMod.Dawntrail.Savage.M09SVampFatale;
using M10 = BossMod.Dawntrail.Savage.M10STheXtremes;
using M11 = BossMod.Dawntrail.Savage.M11STheTyrant;
using M12 = BossMod.Dawntrail.Savage.M12SLindwurm;
using S2 = BossMod.Dawntrail.Savage.M12SLindwurm;

internal static partial class EncounterChecks
{
    // Position hints (WTFDIG) are opt-in. M11S and M12S phase 1 hint positions are checked beside their mechanics.
    // Note: AssignNavigationParty helper is retained here because DMU*Checks.cs call it.
    private static void AssignNavigationParty(Fixture f)
    {
        var roles = Service.Config.Get<PartyRolesConfig>();
        roles.Assignments.Clear();
        var jobs = new[] { Class.PLD, Class.WAR, Class.WHM, Class.SCH, Class.MNK, Class.DRG, Class.MCH, Class.BLM };
        for (var i = 0; i < 8; ++i)
        {
            f.AddPlayer(i, jobs[i]);
            roles.Assignments[f.World.Party.Members[i].ContentId] = (PartyRolesConfig.Assignment)i;
        }
    }

    // With the option off nobody is sent anywhere; with it on, returns the spots each player is given.
    private static WPos[][] OptInSpots(Fixture f, BossComponent hints, Action<bool> set)
    {
        set(false);
        Check(Everyone.All(slot => WtfdigSpots(f, hints, slot).Length == 0), $"{f.Module.GetType().Name} gives no positions while the option is off");
        set(true);
        try
        {
            return [.. Everyone.Select(slot => WtfdigSpots(f, hints, slot))];
        }
        finally
        {
            set(false);
        }
    }

    static partial void CheckSavageNavigation()
    {
        RunGroup("Savage position hints are off until opted in", () =>
        {
            Check(!new M9.M09SVampFataleConfig().UseWTFDIG, "M9S position hints default off");
            Check(!new M10.M10STheXtremesConfig().UseWTFDIG, "M10S position hints default off");
            Check(!new M11.M11STheTyrantConfig().UseWTFDIG, "M11S position hints default off");
            Check(!new M12.M12SLindwurmConfig().UseWTFDIG, "M12S position hints default off");
            Check(!new S2.M12SLindwurmConfig().UseP2WTFDIG, "M12S phase 2 position hints default off");
        });

        RunGroup("Savage navigation (M9S Ultrasonic cells)", () =>
        {
            using var f = SavageFixture("M09SVampFatale");
            var hints = f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.WTFDIGPositions");
            // Cells at north, north-east, east and south-east leave one wide gap centred west-south-west.
            for (var i = 0; i < 4; ++i)
                f.StartCast(Helper(f, 0x500u + (ulong)i, new(100, 100)), (uint)M9.AID.BloodyBondage, 3, location: LegacyCellPos(180 - 45 * i));
            var amp = (GenericBaitStack)f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.UltrasonicAmp");
            f.StartCast(f.Boss, (uint)M9.AID.UltrasonicAmpCast, 5);
            Check(amp.CurrentBaits.Count > 0, "M9S Ultrasonic Amp bait is up");
            var config = Service.Config.Get<M9.M09SVampFataleConfig>();
            var spots = OptInSpots(f, hints, on => config.UseWTFDIG = on);
            CheckSlots([.. Everyone.Where(s => spots[s].Length == 1)], [1, 3, 5, 7], "M9S players without a cell are given a spot");
            var gap = new WPos(100, 100) + 6 * (-67.5f).Degrees().ToDirection();
            foreach (var slot in new[] { 1, 3, 5, 7 })
                CheckAt(spots[slot].FirstOrDefault(), gap, $"M9S {SlotNames[slot]} stacks in the wide gap");
        });

        RunGroup("Savage navigation (M10S Deep Aerial tower)", () =>
        {
            using var f = SavageFixture("M10STheXtremes");
            Helper(f, 0x500, new(110, 100), (uint)M10.OID.DeepBlue);
            var hints = f.Activate("BossMod.Dawntrail.Savage.M10STheXtremes.WTFDIGPositions");
            var tower = (GenericTowers)f.Activate("BossMod.Dawntrail.Savage.M10STheXtremes.DeepAerial");
            // The module only finds the second boss while its state machine runs.
            f.EnterState(0, 0);
            f.Tick();
            f.StartCast(Helper(f, 0x501, new(100, 100)), (uint)M10.AID.DeepAerial, 6);
            Check(tower.Towers.Count == 1, "M10S Deep Aerial tower is up");
            var config = Service.Config.Get<M10.M10STheXtremesConfig>();
            var spots = OptInSpots(f, hints, on => config.UseWTFDIG = on);
            CheckSlots([.. Everyone.Where(s => spots[s].Length == 1)], [2, 3], "M10S only healers are sent to the tower");
            CheckAt(spots[2].FirstOrDefault(), new(100, 100), "M10S H1 tower spot");
            config.UseWTFDIG = true;
            try
            {
                hints.Update();
                CheckSlots([.. Everyone.Where(s => !tower.Towers[0].ForbiddenSoakers[s])], [2, 3], "M10S everyone but healers is told to stay out of the tower");
            }
            finally
            {
                config.UseWTFDIG = false;
            }
        });

        RunGroup("Savage navigation (M12S phase 2 clone tethers)", () =>
        {
            using var f = LindwurmFixture();
            var hints = f.Activate("BossMod.Dawntrail.Savage.M12SLindwurm.P2WTFDIGPositions");
            var (_, _, clones) = SpawnReplication2(f, Rep2Holders);
            var config = Service.Config.Get<S2.M12SLindwurmConfig>();
            var spots = OptInSpots(f, hints, on => config.UseP2WTFDIG = on);
            // Each player is sent to their own clone, 1.5y inside it: cone NE, stack E, defamation SE and SW, stack W, cone NW.
            (int slot, int clone)[] expected = [(1, 0), (2, 1), (3, 2), (5, 3), (6, 4), (7, 5)];
            foreach (var (slot, clone) in expected)
            {
                var inward = clones[clone].Position - 1.5f * (clones[clone].Position - new WPos(100, 100)).Normalized();
                Check(spots[slot].Length == 1, $"M12S phase 2 {SlotNames[slot]} is given one spot (got {spots[slot].Length})");
                CheckAt(spots[slot].FirstOrDefault(), inward, $"M12S phase 2 {SlotNames[slot]} tether spot");
            }
            Check(spots[4].Length == 0, "M12S phase 2 the player with no tether is not sent to a clone");
        });
    }
}
