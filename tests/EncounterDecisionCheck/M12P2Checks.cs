using BossMod;

internal static partial class EncounterChecks
{
    // Adapted to upstream WTFDIG M12SP2 API (pre-merge custom IdyllicDream/Replication1 tests live at 252a1d92f).
    static partial void CheckM12P2()
    {
        using var f = new Fixture("M12S2TheLindwurm");
        AssignNavigationParty(f);
        f.EnterState(0, 0);
        Check(f.Module.Info!.PlanLevel == 100, "M12P2 level 100 planning enabled");
        Check(f.States().Any(), "M12P2 upstream state machine populated");
        var wtfd = f.Activate("BossMod.Dawntrail.Savage.M12S2Lindwurm.WTFDIGPositions");
        var replay = f.Activate("BossMod.Dawntrail.Savage.M12S2Lindwurm.IdyllicDreamPowerGusherSnakingKick");
        Check(wtfd != null && replay != null, "M12P2 upstream WTFDIG and IdyllicDream components activate");
        Check(f.ModuleHints(0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count >= 0, "M12P2 upstream hints evaluate without error");
        f.Module.StateMachine.Reset();
        Check(f.Module.StateMachine.ActiveState == null, "M12P2 reset stops state machine cleanly");
    }
}
