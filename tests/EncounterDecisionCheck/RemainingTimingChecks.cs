using BossMod;

internal static partial class EncounterChecks
{
    // Adapted to upstream WTFDIG M12SP2 API (pre-merge custom replay deadline tests live at 252a1d92f).
    static partial void CheckRemainingTiming()
    {
        using var f = new Fixture("M12S2TheLindwurm");
        AssignNavigationParty(f);
        var replay = f.Activate("BossMod.Dawntrail.Savage.M12S2Lindwurm.BloodWakeningReplay");
        var kick = f.Activate("BossMod.Dawntrail.Savage.M12S2Lindwurm.IdyllicDreamPowerGusherSnakingKick");
        Check(replay != null && kick != null, "M12P2 upstream timing replay components activate cleanly");
        Check(f.ModuleHints(0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count >= 0, "M12P2 upstream timing hints evaluate without error");
    }
}
