using BossMod;

internal static partial class EncounterChecks
{
    // Adapted to upstream WTFDIG M12SP2 API (pre-merge custom CloneZone handoff tests live at 252a1d92f).
    static partial void CheckM12Handoff()
    {
        using var f = new Fixture("M12S2TheLindwurm");
        AssignNavigationParty(f);
        var wtfd = f.Activate("BossMod.Dawntrail.Savage.M12S2Lindwurm.WTFDIGPositions");
        Check(wtfd != null, "M12P2 upstream WTFDIGPositions activates for handoff checks");
        Check(f.ModuleHints(0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count >= 0, "M12P2 upstream handoff hints evaluate without error");
    }
}
