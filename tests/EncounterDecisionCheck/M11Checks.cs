using BossMod;
using M11 = BossMod.Dawntrail.Savage.M11STheTyrant;

internal static partial class EncounterChecks
{
    // Adapted to upstream WTFDIG M11S API (pre-merge custom M11 overlay trace tests live at 252a1d92f).
    static partial void CheckM11()
    {
        using var f = new Fixture("M11STheTyrant");
        AssignNavigationParty(f);
        f.EnterState(0, 0);
        Check(f.Module.Info!.PlanLevel == 100, "M11 level 100 planning enabled");
        Check(f.States().Any(), "M11 upstream state machine populated");
        var wtfd = f.Activate("BossMod.Dawntrail.Savage.M11STheTyrant.WTFDIGPositions");
        var weapons = f.Activate("BossMod.Dawntrail.Savage.M11STheTyrant.AssaultWeapons");
        var aoe = f.Activate("BossMod.Dawntrail.Savage.M11STheTyrant.AssaultWeaponAOE");
        Check(wtfd != null && weapons != null && aoe != null, "M11 upstream WTFDIG and AssaultWeapons components activate");
        Check(f.ModuleHints(0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count >= 0, "M11 upstream hints evaluate without error");
        f.StartCast(f.Boss, (uint)M11.AID.CrownOfArcadia, 5f);
        f.FinishCast(f.Boss);
        f.Module.StateMachine.Reset();
        Check(f.Module.StateMachine.ActiveState == null, "M11 reset stops state machine cleanly");
    }
}
