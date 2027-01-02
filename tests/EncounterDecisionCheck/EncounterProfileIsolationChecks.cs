using BossMod;
using BossMod.Dawntrail.Ultimate.DMU;

internal static partial class EncounterChecks
{
    private static void CheckEncounterProfileIsolation()
    {
        // Nested scopes must restore the caller's intermediate profile, not constructor defaults.
        // RunGroup separately guarantees this scope is disposed even when a group's assertion fails.
        var cfg = Service.Config.Get<DMUConfig>();
        var roles = Service.Config.Get<PartyRolesConfig>();
        var map = roles.Assignments;
        using (new EncounterProfileScope())
        {
            cfg.UseNAUR = true;
            cfg.NAURArrowsStrategy = DMUConfig.NAURArrows.Filipino;
            cfg.NAURForsakenStrategy = DMUConfig.NAURForsaken.SouthAdjust;
            cfg.YarnPirenStrategy = true;
            cfg.YarnPirenSouthAdjust = true;
            cfg.P1TeleTrouncing = DMUConfig.P1TeleTrouncingStrategy.Static_Freaky;
            cfg.P2Forsaken = DMUConfig.P2ForsakenStrategy.South_Adjust;
            cfg.P2Trine = DMUConfig.P2TrineStrategy.OldTrines;
            map.Clear();
            map.Add(1, PartyRolesConfig.Assignment.R1);
            try
            {
                using var inner = new EncounterProfileScope();
                EncounterProfileScope.UseIndividualDmuStrategy();
                Check(cfg.TeleTrouncingStrategy() == DMUConfig.P1TeleTrouncingStrategy.Static_Freaky,
                    "individual DMU strategy explicitly defeats both inherited overrides");
                cfg.P1TeleTrouncing = DMUConfig.P1TeleTrouncingStrategy.TeleTrouncingNone;
                cfg.P2Forsaken = DMUConfig.P2ForsakenStrategy.ForsakenNone;
                cfg.P2Trine = DMUConfig.P2TrineStrategy.TrineNone;
                cfg.NAURArrowsStrategy = DMUConfig.NAURArrows.MerryGoRound;
                cfg.NAURForsakenStrategy = DMUConfig.NAURForsaken.KroxyRinon;
                roles.Assignments = new() { [2] = PartyRolesConfig.Assignment.H2 };
                throw new ProfileScopeSentinel();
            }
            catch (ProfileScopeSentinel) { }
            Check(cfg.UseNAUR && cfg.YarnPirenStrategy && cfg.YarnPirenSouthAdjust &&
                cfg.NAURArrowsStrategy == DMUConfig.NAURArrows.Filipino &&
                cfg.NAURForsakenStrategy == DMUConfig.NAURForsaken.SouthAdjust &&
                cfg.P1TeleTrouncing == DMUConfig.P1TeleTrouncingStrategy.Static_Freaky &&
                cfg.P2Forsaken == DMUConfig.P2ForsakenStrategy.South_Adjust && cfg.P2Trine == DMUConfig.P2TrineStrategy.OldTrines,
                "nested encounter profile survives exception with exact caller state");
            Check(ReferenceEquals(map, roles.Assignments) && map.Count == 1 && map[1] == PartyRolesConfig.Assignment.R1,
                "nested encounter role-map identity and contents survive exception");
            Check(ReferenceEquals(cfg, Service.Config.Get<DMUConfig>()) && ReferenceEquals(roles, Service.Config.Get<PartyRolesConfig>()),
                "captured configuration node identities preserved");
        }
    }

    private sealed class ProfileScopeSentinel : Exception { }
}
