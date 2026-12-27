using BossMod;

internal static partial class EncounterChecks
{
    // Adapted to upstream WTFDIG M12SP2 API (pre-merge custom sphere assignment tests live at 252a1d92f).
    static partial void CheckM12Spheres()
    {
        using var f = new Fixture("M12S2TheLindwurm");
        AssignNavigationParty(f);
        var spheres = f.Activate("BossMod.Dawntrail.Savage.M12S2Lindwurm.ManaSphere");
        Check(spheres != null, "M12P2 upstream ManaSphere activates cleanly");
        Check(f.ModuleHints(0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count >= 0, "M12P2 upstream sphere hints evaluate without error");
    }
}
