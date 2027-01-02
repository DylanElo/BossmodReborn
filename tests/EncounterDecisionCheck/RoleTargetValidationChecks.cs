using BossMod;
using BossMod.Autorotation;

internal static partial class EncounterChecks
{
    private static void CheckMalformedRoleTargets()
    {
        using var fixture = new Fixture("FRU");
        using var manager = new BossModuleManager(fixture.World);
        var resolver = new TargetResolver(fixture.World, new AIHints(), manager, () => 0);
        var roles = Service.Config.Get<PartyRolesConfig>();
        var previous = new Dictionary<ulong, PartyRolesConfig.Assignment>(roles.Assignments);
        try
        {
            roles.Assignments.Clear();
            var players = new Actor[PartyState.MaxPartySize];
            for (var slot = 0; slot < players.Length; ++slot)
            {
                players[slot] = fixture.AddPlayer(slot);
                // Intentionally reverse slots: a role is not the player's party index.
                roles.Assignments[(ulong)slot + 1] = (PartyRolesConfig.Assignment)(players.Length - 1 - slot);
            }
            for (var role = 0; role < players.Length; ++role)
            {
                Check(resolver.ResolveTargetOverride(StrategyTarget.PartyByAssignment, role) == players[players.Length - 1 - role],
                    $"valid planned assignment {role} resolves its assigned player");
                Check(roles.AssignmentsPerSlot(fixture.World.Party)[players.Length - 1 - role] == (PartyRolesConfig.Assignment)role,
                    $"valid role mapping {role} survives inversion");
            }
            foreach (var parameter in new[] { int.MinValue, -1, players.Length, int.MaxValue })
            {
                Check(resolver.ResolveTargetOverride(StrategyTarget.PartyByAssignment, parameter) == null,
                    $"invalid planned assignment {parameter} resolves no actor");
                Check(!resolver.ResolvePartyMembers(StrategyTarget.PartyByAssignment, parameter).Any(),
                    $"invalid planned assignment {parameter} resolves no party member");
            }
            foreach (var parameter in new[] { int.MinValue, -1, players.Length + 1, int.MaxValue })
            {
                roles.Assignments[1] = (PartyRolesConfig.Assignment)parameter;
                Check(roles.AssignmentsPerSlot(fixture.World.Party).Length == 0,
                    $"malformed stored role {parameter} invalidates slot mapping");
                Check(roles.SlotsPerAssignment(fixture.World.Party).Length == 0,
                    $"malformed stored role {parameter} invalidates role mapping");
                Check(resolver.ResolveTargetOverride(StrategyTarget.PartyByAssignment, 0) == null,
                    $"malformed stored role {parameter} does not resolve another party member");
            }
            roles.Assignments[1] = PartyRolesConfig.Assignment.Unassigned;
            Check(roles.SlotsPerAssignment(fixture.World.Party).Length == 0, "unassigned role remains invalid");
            Check(resolver.ResolveTargetOverride(StrategyTarget.PartyByAssignment, -1) == null, "incomplete assignments reject negative plan parameter");
            Check(resolver.ResolveTargetOverride(StrategyTarget.PartyByAssignment, 0) == null, "incomplete assignments do not resolve a target");
            roles.Assignments[1] = PartyRolesConfig.Assignment.MT;
            Check(roles.SlotsPerAssignment(fixture.World.Party).Length == 0, "duplicated role remains invalid");
            Check(resolver.ResolveTargetOverride(StrategyTarget.PartyByAssignment, 0) == null, "duplicate assignments do not resolve a target");
            Check(resolver.ResolveTargetOverride(StrategyTarget.Self, -1) == players[0], "unrelated self selection remains unchanged");
        }
        finally
        {
            roles.Assignments.Clear();
            foreach (var (contentId, role) in previous)
                roles.Assignments.Add(contentId, role);
        }
    }
}
