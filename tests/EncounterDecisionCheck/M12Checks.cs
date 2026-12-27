using BossMod;
using M12 = BossMod.Dawntrail.Savage.M12SLindwurm;

internal static partial class EncounterChecks
{
    // Adapted to upstream WTFDIG M12SP1 API (pre-merge custom M12 overlay & saved-plan ID tests live at 252a1d92f).
    static partial void CheckM12()
    {
        using var f = new Fixture("M12SLindwurm");
        AssignNavigationParty(f);
        f.EnterState(0, 0);
        Check(f.Module.Info!.PlanLevel == 100, "M12 level 100 planning enabled");
        Check(f.States().Any(), "M12 upstream state machine populated");
        var wtfd = f.Activate("BossMod.Dawntrail.Savage.M12SLindwurm.WTFDIGPositions");
        var reach = f.Activate("BossMod.Dawntrail.Savage.M12SLindwurm.RavenousReach");
        var spread = f.Activate("BossMod.Dawntrail.Savage.M12SLindwurm.CurtainCallSpread");
        var burst = f.Activate("BossMod.Dawntrail.Savage.M12SLindwurm.Burst");
        Check(wtfd != null && reach != null && spread != null && burst != null, "M12 upstream WTFDIG and CurtainCall components activate");
        Check(f.ModuleHints(0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count >= 0, "M12 upstream hints evaluate without error");
        f.Module.StateMachine.Reset();
        Check(f.Module.StateMachine.ActiveState == null, "M12 reset stops state machine cleanly");
    }
}
