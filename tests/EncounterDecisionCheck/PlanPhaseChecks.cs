using BossMod;
using BossMod.Autorotation;

internal static partial class EncounterChecks
{
    static partial void CheckPlanPhases()
    {
        using var f = new Fixture("DMU");
        var phases = f.Module.StateMachine.Phases;
        var first = phases[0].InitialState.ID;
        var second = phases[1].InitialState.ID;

        // ClassMCHUtility.Definition() needs game data, so describe just the tracks this check reads.
        var definition = new RotationModuleDefinition("test", "test", "test", "test", RotationModuleQuality.Ok, new BitMask(~0ul), 100);
        StrategyConfigTrack Track(string name, params ActionID[] actions)
        {
            var track = new StrategyConfigTrack(typeof(GenericUtility.SimpleOption), name, name, 0);
            track.Options.Add(new("None", ""));
            track.Options.Add(new("Use", ""));
            track.AssociatedActions.AddRange(actions);
            return track;
        }
        definition.Configs.Add(Track("Tactician", ActionID.MakeSpell(BossMod.MCH.AID.Tactician)));
        definition.Configs.Add(Track("Burst"));

        static Plan.Entry At(uint state, float offset, float length)
            => new(new StrategyValueTrack { Option = 1 }) { StateID = state, TimeSinceActivation = offset, WindowLength = length };
        var plan = new Plan("phases", f.Module.GetType()) { Class = Class.MCH };
        plan.Modules.Add(new(typeof(ClassMCHUtility), definition, null!,
            [[At(first, 0, 3), At(second, 0, 3)], [At(second, 0, 20)]],
            [new StrategyValueTrack(), new StrategyValueTrack()]));
        var execution = new PlanExecution(f.Module, plan);
        var tree = new StateMachineTree(f.Module.StateMachine);
        tree.ApplyTimings(null);
        var secondStart = tree.Phases[1].StartTime;

        List<PlanExecution.PlannedAction> Upcoming(float lookAhead = 1000) => execution.GetUpcomingPlannedActions(f.World, 0, lookAhead);

        f.EnterState(0, first);
        var early = Upcoming();
        var later = early.Where(a => a.TrackName == "Tactician" && a.ActivationIn > 1).ToArray();
        Check(later.Length == 1 && Math.Abs(later[0].ActivationIn - (secondStart - 30)) < 0.1f,
            "next phase's planned Tactician is listed from the previous phase, 30s on the early side");
        Check(later.Length == 1 && Math.Abs(later[0].WindowEndIn - later[0].ActivationIn - 3) < 0.01f, "a later window keeps its length");
        Check(early.Any(a => a.TrackName == "Tactician" && Math.Abs(a.ActivationIn) < 0.1f), "the current phase's window is reported as before");
        var burst = early.Where(a => a.TrackName == "Burst").ToArray();
        Check(burst.Length == 1 && Math.Abs(burst[0].ActivationIn - secondStart) < 0.1f, "next phase's burst window is listed at its planned time");
        Check(!Upcoming(secondStart - 40).Any(a => a.ActivationIn > 1), "a later window beyond the look-ahead is left out");

        // the last state of phase 1, held past its planned end: the next phase has still not started
        var last = phases[0].InitialState;
        while (last.NextStates is { Length: > 0 } next) last = next[0];
        f.EnterState(0, last.ID);
        f.Advance(0);
        f.World.Frame.Timestamp = f.World.Frame.Timestamp.AddSeconds(600);
        var overdue = Upcoming().Where(a => a.TrackName == "Tactician").ToArray();
        Check(overdue.Length == 1 && overdue[0].ActivationIn == 5, "a phase that has not started is never reported as open or about to open");

        Check(Upcoming().Any(a => a.TrackName == "Burst" && a.ActivationIn == 15), "a later burst window never looks about to open");

        f.EnterState(1, second);
        var entered = Upcoming();
        Check(entered.Count(a => a.TrackName == "Tactician") == 1 && entered.Any(a => a.TrackName == "Tactician" && a.ActivationIn == 0),
            "once the phase starts its window opens, and earlier phases are gone");
    }
}
