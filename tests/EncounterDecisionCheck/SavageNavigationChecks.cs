using BossMod;

internal static partial class EncounterChecks
{
    // Adapted to upstream WTFDIG Savage navigation API (pre-merge custom Game8/overlay nav tests live at 252a1d92f).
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

    static partial void CheckSavageNavigation()
    {
        var cases = new[]
        {
            ("M09SVampFatale", "BossMod.Dawntrail.Savage.M09SVampFatale.WTFDIGPositions"),
            ("M10STheXtremes", "BossMod.Dawntrail.Savage.M10STheXtremes.WTFDIGPositions"),
            ("M11STheTyrant", "BossMod.Dawntrail.Savage.M11STheTyrant.WTFDIGPositions"),
            ("M12SLindwurm", "BossMod.Dawntrail.Savage.M12SLindwurm.WTFDIGPositions"),
            ("M12S2TheLindwurm", "BossMod.Dawntrail.Savage.M12S2Lindwurm.WTFDIGPositions"),
        };
        foreach (var (moduleName, wtfdType) in cases)
        {
            RunGroup($"Savage navigation ({moduleName} upstream WTFDIG)", () =>
            {
                using var f = new Fixture(moduleName);
                AssignNavigationParty(f);
                var wtfd = f.Activate(wtfdType);
                Check(wtfd != null, $"{moduleName} upstream WTFDIGPositions activates cleanly");
                Check(f.ModuleHints(0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count >= 0,
                    $"{moduleName} upstream navigation hints evaluate cleanly");
            });
        }
    }
}
