using BossMod;
using BossMod.Autorotation;

internal static partial class EncounterChecks
{
    static partial void CheckFRU()
    {
        CheckFRULightRampantTowers();
        CheckPlannedDismantleTarget();
    }

    // D3's tower only depends on how many melee hold a puddle (none SW, one N, two SE), which is also the rule
    // the JP Splatoon overlay draws; if this drifts the two will point D3 at different towers.
    private static void CheckFRULightRampantTowers()
    {
        const int d3 = (int)PartyRolesConfig.Assignment.R1;
        var roles = Service.Config.Get<PartyRolesConfig>().Assignments;
        Angle[] byMeleePuddles = [-60.Degrees(), 180.Degrees(), 60.Degrees()];
        try
        {
            for (var i = 0; i < PartyState.MaxPartySize; ++i)
                roles[(ulong)i + 1] = (PartyRolesConfig.Assignment)i;
            for (var first = 0; first < PartyState.MaxPartySize; ++first)
            for (var second = first + 1; second < PartyState.MaxPartySize; ++second)
            {
                if (first == d3 || second == d3)
                    continue;
                using var f = new Fixture("FRU");
                var players = Enumerable.Range(0, PartyState.MaxPartySize).Select(i => f.AddPlayer(i)).ToArray();
                var towers = (BossMod.Components.GenericTowers)f.Activate("BossMod.Dawntrail.Ultimate.FRU.P2BrightHunger1");
                foreach (var slot in new[] { first, second })
                    f.World.Execute(new ActorState.OpIcon(players[slot].InstanceID, 375, players[slot].InstanceID));
                var melee = new[] { first, second }.Count(s => (PartyRolesConfig.Assignment)s is PartyRolesConfig.Assignment.M1 or PartyRolesConfig.Assignment.M2);
                var expected = f.Module.Center + 16f * byMeleePuddles[melee].ToDirection();
                var mine = towers.Towers.Where(t => !t.ForbiddenSoakers[d3]).ToArray();
                Check(mine.Length == 1 && mine[0].Position.AlmostEqual(expected, 0.1f),
                    $"FRU Light Rampant: D3 tower with puddles on {(PartyRolesConfig.Assignment)first} and {(PartyRolesConfig.Assignment)second}");
            }
        }
        finally
        {
            roles.Clear();
        }
    }

    private static void CheckPlannedDismantleTarget()
    {
        const uint namedOID = 0x459B;
        using var f = new Fixture("FRU");
        var player = f.AddPlayer(0);
        var other = f.AddActor(0x200, 0x1234, ActorType.Enemy, Class.None, new(100, 90));
        var named = f.AddActor(0x201, namedOID, ActorType.Enemy, Class.None, new(100, 95));
        using var bossmods = new BossModuleManager(f.World);
        var host = new DismantleHost(f.World, bossmods, player);
        host.Hints.PotentialTargets.Add(new(other, 0, false));
        using var utility = new ClassMCHUtility(host, player);

        Actor? Dismantled(StrategyTarget target, uint oid)
        {
            var values = new StrategyValues(MCHUtilityTracks());
            values.Values[(int)ClassMCHUtility.Track.Dismantle] = new StrategyValueTrack { Option = 1, Target = target, TargetParam = (int)oid };
            host.Hints.ActionsToExecute.Clear();
            utility.Execute(values, other, 0, false);
            return host.Hints.ActionsToExecute.Entries.FirstOrDefault(e => e.Action == ActionID.MakeSpell(BossMod.MCH.AID.Dismantle)).Target;
        }

        Check(Dismantled(StrategyTarget.Automatic, 0) == other, "planned Dismantle without a named target uses the current target");
        Check(Dismantled(StrategyTarget.EnemyByOID, namedOID) == null, "planned Dismantle waits while its named target cannot be resolved");
        host.Hints.PotentialTargets.Add(new(named, 0, false));
        Check(Dismantled(StrategyTarget.EnemyByOID, namedOID) == named, "planned Dismantle goes to its named target once it can be resolved");
    }

    // ClassMCHUtility.Definition() needs game data, so build the same track layout by hand.
    private static List<StrategyConfig> MCHUtilityTracks()
    {
        List<StrategyConfig> tracks = [];
        for (var i = 0; i <= (int)ClassMCHUtility.Track.Burst; ++i)
        {
            var options = i == (int)RoleRangedUtility.SharedTrack.LB ? typeof(GenericUtility.LBOption)
                : i == (int)ClassMCHUtility.Track.Tactician ? typeof(ClassMCHUtility.TactOption)
                : typeof(GenericUtility.SimpleOption);
            var track = new StrategyConfigTrack(options, "test", "test", 0);
            track.Options.Add(new("None", ""));
            track.Options.Add(new("Use", ""));
            tracks.Add(track);
        }
        return tracks;
    }

    private sealed class DismantleHost(WorldState world, BossModuleManager bossmods, Actor player) : IRotationModuleHost
    {
        private TargetResolver? _targets;
        public WorldState WorldState => world;
        public BossModuleManager Bossmods => bossmods;
        public AIHints Hints { get; } = new();
        public int PlayerSlot => 0;
        public Actor? Player => player;
        public DateTime CombatStart => default;
        public LineOfSightFix? LoSFix => null;
        private TargetResolver Targets => _targets ??= new(world, Hints, bossmods, () => 0);
        public Actor? ResolveTargetOverride(StrategyTarget strategy, int param) => Targets.ResolveTargetOverride(strategy, param);
        public IEnumerable<Actor> ResolvePartyMembers(StrategyTarget strategy, int param) => Targets.ResolvePartyMembers(strategy, param);
        public WPos ResolveTargetLocation(StrategyTarget strategy, int param, float off1, float off2) => Targets.ResolveTargetLocation(strategy, param, off1, off2);
    }
}
