namespace BossMod.Autorotation;

public sealed partial class PlanExecution
{
    internal readonly record struct AuthoredEntrySource(int Ordinal, uint StateID, float Offset, float WindowLength);

    // Observation only. The native planner and legacy GetUpcomingPlannedActions retain their
    // current virtual-clock and activation behavior. These rows cannot grant execution authority.
    internal PlanOccurrenceObservationV1.EntryObservation[] ObserveOccurrences(WorldState world, int playerSlot, float horizon,
        bool prepull, out float? virtualTime, out bool? planClockClamped, out bool truncated)
    {
        virtualTime = null;
        planClockClamped = null;
        truncated = false;
        var activeState = Module.StateMachine.ActiveState;
        var current = activeState == null ? Pull : States.GetValueOrDefault(activeState.ID);
        if (current == null || Plan == null || !float.IsFinite(current.Duration) || current.Duration < 0 || !float.IsFinite(current.EnterTime))
            return [];

        var t = GetVirtualTime(current);
        if (!float.IsFinite(t))
            return [];

        virtualTime = t;
        if (!prepull)
            planClockClamped = Module.StateMachine.TimeSinceTransition >= current.Duration;

        var phaseEndBranch = 0;
        foreach (var phase in Phases)
        {
            phaseEndBranch = phase.EndBranch;
            if (current.BranchID < phase.EndBranch)
                break;
        }

        List<PlanOccurrenceObservationV1.EntryObservation> result = [];
        for (var mi = 0; mi < Strategies.Count; ++mi)
        {
            var module = Strategies[mi];
            var ranged = module.Type == typeof(ClassMCHUtility) || module.Type == typeof(ClassBRDUtility);
            for (var ti = 0; ti < module.Tracks.Count; ++ti)
            {
                if (module.Definition.Configs[ti] is not StrategyConfigTrack config)
                    continue;

                var marker = ranged && config.InternalName == "Burst";
                if (!marker && !PlanFactory.IsReadableByRotationSolver(config))
                    continue;

                var entries = module.Tracks[ti];
                // Use the planner's actual latest-window-wins and branch/condition selection,
                // not the fact that an upcoming row's relative time is zero or negative.
                var selected = GetEntryAt(entries, world, playerSlot, t, current);
                foreach (var e in entries)
                {
                    if (e.Value is not StrategyValueTrack value || value.Option <= 0 || value.Option >= config.Options.Count)
                        continue;
                    var action = marker ? default : PlanFactory.OptionAction(config, value.Option);
                    if (!marker && action == default)
                        continue;

                    var later = e.BranchID >= phaseEndBranch;
                    var timingValid = float.IsFinite(e.WindowStart) && float.IsFinite(e.WindowEnd)
                        && e.WindowEnd >= e.WindowStart && float.IsFinite(e.Source.Offset) && float.IsFinite(e.Source.WindowLength);
                    if (!later && (!e.IntersectBranchRange(current.BranchID, current.NumBranches) || (timingValid && e.WindowEnd < t)))
                        continue;

                    var nominalStart = e.WindowStart - t;
                    var nominalEnd = e.WindowEnd - t;
                    var legacyStart = nominalStart;
                    var legacyEnd = nominalEnd;
                    if (later)
                    {
                        legacyStart = marker
                            ? Math.Max(nominalStart, LaterPhaseBurstMinDelay)
                            : Math.Max(Math.Max(nominalStart - LaterPhaseUtilityLead, e.WindowStart - PhaseStart(e.BranchID)), LaterPhaseMinDelay);
                        legacyEnd = legacyStart + (e.WindowEnd - e.WindowStart);
                    }
                    timingValid &= float.IsFinite(nominalStart) && float.IsFinite(nominalEnd)
                        && float.IsFinite(legacyStart) && float.IsFinite(legacyEnd);
                    if (timingValid && legacyStart > horizon)
                        continue;

                    // This predicate is observed now; it is not proof it will hold in the future.
                    var conditionMatches = FilterEntry(e, world, playerSlot);
                    var stage = !timingValid ? "UnknownTiming"
                        : later ? "LaterPhaseForecast"
                        : ReferenceEquals(selected, e) ? prepull ? "SelectedPrepull" : "SelectedActive"
                        : e.IsActive(t, current) ? conditionMatches ? "CurrentWindowNotSelected" : "CurrentWindowConditionNotMet"
                        : "NominalForecast";

                    if (result.Count == PlanOccurrenceObservationV1.MaxEntries)
                    {
                        truncated = true;
                        return [.. result];
                    }

                    result.Add(new(new(mi, ti, e.Source.Ordinal), e.Source.StateID,
                        PlanOccurrenceObservationV1.Finite(e.Source.Offset), PlanOccurrenceObservationV1.Finite(e.Source.WindowLength),
                        module.Type.FullName ?? module.Type.Name, config.InternalName, config.Options[value.Option].InternalName,
                        (uint)action.Type, action.ID, marker, ranged, stage, e.ConditionType.ToString(), e.ConditionParam, conditionMatches,
                        timingValid ? nominalStart : null, timingValid ? nominalEnd : null,
                        timingValid ? legacyStart : null, timingValid ? legacyEnd : null, later,
                        (int)value.Target, value.TargetParam, PlanOccurrenceObservationV1.Finite(value.Offset1),
                        PlanOccurrenceObservationV1.Finite(value.Offset2), "AuthoredStrategyOnly", "Unknown"));
                }
            }
        }
        return [.. result];
    }
}
