using BossMod.Autorotation;

namespace BossMod;

/// <summary>Read-only planner evidence. Entries and nominal windows are not commands, native eligibility, or receipts.</summary>
public static class PlanOccurrenceObservationV1
{
    public const int SchemaVersion = 1;
    public const float MaxLookAheadSeconds = 150;
    public const int MaxEntries = 512;

    public sealed record class Snapshot(int SchemaVersion, Guid ProviderSession, uint ObservationTick, ulong FrameQpc, ulong QpcFrequency,
        long WorldFrameTimestampTicks, ushort TerritoryID, ushort ContentID, string Availability, float LookAheadSeconds,
        bool Truncated, string Coverage, PlayerEvidence? Player, StateEvidence? State, PlanEvidence? Plan,
        EntryObservation[] Entries);

    public sealed record class PlayerEvidence(int Slot, ulong InstanceID, int SpawnIndex, uint ClassJob);
    public sealed record class StateEvidence(string ModuleType, ulong ModulePrimaryActorInstanceID, bool PrimaryActorPresentInWorld, Guid StateMachineIdentity,
        ulong ActivationSequence, ulong TransitionSequence, long StateMachineUpdatedAtTicks, long StateEnteredAtTicks,
        bool StateFrameAligned, int PhaseIndex, uint? StateID, float? ObservedElapsedSeconds, float? AuthoredStateDurationSeconds,
        bool? CurrentStateOverdue);
    public sealed record class PlanEvidence(Guid ExecutionIdentity, uint ClassJob, int Level, string ConfiguredExecutor,
        string OwnerAuthority, string OwnerPolicyStatus, OwnerPolicySample? ObservedRoutingPolicy, float? VirtualTimeSeconds,
        bool? PlanClockClamped);

    // Only the already evaluated PlanManager routing policy is sampled. This does not certify
    // actual module availability, RSR capability, target resolution or mutual exclusion.
    public readonly record struct OwnerPolicySample(Guid ExecutionIdentity, uint ObservationTick, ulong FrameQpc,
        long WorldFrameTimestampTicks, Guid StateMachineIdentity, ulong ActivationSequence, ulong TransitionSequence,
        int PlayerSlot, ulong PlayerInstanceID, int PlayerSpawnIndex, uint PlayerClassJob,
        PlanExecutor ConfiguredExecutor, bool Suspended, bool DutyRecorder, bool GenericBossModPolicy, bool NativeRangedPolicy);

    // Composite occurrence identity = snapshot provider/session + plan execution + state-machine
    // activation + player slot/actor/job + this immutable authored index triple. TransitionSequence
    // is observed context, not part of the key; the same entry can stay active across transitions.
    public readonly record struct EntryKey(int ModuleOrdinal, int TrackOrdinal, int AuthoredEntryOrdinal);
    public sealed record class EntryObservation(EntryKey Key, uint SourceStateID, float? SourceOffsetSeconds,
        float? SourceWindowSeconds, string ModuleType, string TrackName, string OptionName, uint ActionType,
        uint ActionID, bool MarkerOnly, bool RangedUtilityModule, string Stage, string ConditionType, int AuthoredConditionParam,
        bool ConditionMatchesAtObservation, float? NominalActivationIn, float? NominalWindowEndIn,
        float? LegacyForecastActivationIn, float? LegacyForecastWindowEndIn, bool LaterPhaseEstimate,
        int AuthoredTarget, int AuthoredTargetParam, float? AuthoredTargetOffset1, float? AuthoredTargetOffset2,
        string TargetProvenance, string TargetAvailability);

    internal static float? Finite(float value) => float.IsFinite(value) ? value : null;

    public static Snapshot Capture(Guid providerSession, WorldState world, BossModule? activeModule,
        PlanExecution? execution, bool suspended, int playerSlot, Actor? player, OwnerPolicySample? policy,
        float lookAheadSeconds)
    {
        var horizon = float.IsFinite(lookAheadSeconds) ? Math.Clamp(lookAheadSeconds, 0, MaxLookAheadSeconds) : 0;
        PlayerEvidence? playerEvidence = player != null && ReferenceEquals(world.Actors.Find(player.InstanceID), player)
            ? new(playerSlot, player.InstanceID, player.SpawnIndex, (uint)player.Class) : null;
        StateEvidence? state = null;
        if (activeModule != null)
        {
            var sm = activeModule.StateMachine;
            var active = sm.ActiveState;
            var elapsed = active != null ? Finite(sm.TimeSinceTransition) : null;
            var duration = active != null ? Finite(active.Duration) : null;
            state = new(activeModule.GetType().FullName ?? activeModule.GetType().Name, activeModule.PrimaryActor.InstanceID,
                ReferenceEquals(world.Actors.Find(activeModule.PrimaryActor.InstanceID), activeModule.PrimaryActor), sm.ObservationIdentity, sm.ActivationSequence, sm.TransitionSequence, sm.LastUpdatedAt.Ticks,
                sm.LastTransitionAt.Ticks, sm.LastUpdatedAt != default && sm.LastUpdatedAt == world.CurrentTime,
                sm.ActivePhaseIndex, active?.ID, elapsed, duration,
                elapsed >= 0 && duration >= 0 ? elapsed >= duration : null);
        }

        PlanEvidence? planEvidence = null;
        if (execution?.Plan is { } plan)
        {
            var observed = !suspended && ReferenceEquals(execution.Module, activeModule)
                && MatchingPolicy(policy, execution, playerEvidence, state, world, plan.Executor) ? policy : null;
            planEvidence = new(execution.ObservationIdentity, (uint)plan.Class, plan.Level, plan.Executor.ToString(),
                "Unnegotiated", observed != null ? "CurrentPlannerPolicySample" : "NotObservedCurrentFrame",
                observed, null, null);
        }

        Snapshot Result(string availability, EntryObservation[]? entries = null, bool truncated = false)
            => new(SchemaVersion, providerSession, world.Frame.Index, world.Frame.QPC, world.QPF, world.CurrentTime.Ticks,
                world.CurrentZone, world.CurrentCFCID, availability, horizon, truncated,
                entries == null ? "Unavailable" : truncated ? "Truncated" : "ReadableEntriesWithinHorizon",
                playerEvidence, state, planEvidence, entries ?? []);

        if (activeModule == null)
            return Result("NoActiveModule");
        if (execution?.Plan == null)
            return Result("NoSelectedPlan");
        if (!ReferenceEquals(execution.Module, activeModule))
            return Result("PlanModuleMismatch");
        if (suspended)
            return Result("Suspended");
        if (playerEvidence == null)
            return Result("NoObservedPlayer");
        if ((uint)execution.Plan.Class != playerEvidence.ClassJob)
            return Result("PlanPlayerClassMismatch");

        if (world.QPF == 0 || world.CurrentTime == default)
            return Result("ClockUnavailable");

        var prepull = activeModule.StateMachine.ActiveState == null;
        if (prepull)
        {
            if (world.Client.CountdownRemaining is not float countdown || !float.IsFinite(countdown) || countdown <= 0)
                return Result("InactiveStateMachine");
        }
        else if (state is not { StateFrameAligned: true, ObservedElapsedSeconds: >= 0, AuthoredStateDurationSeconds: >= 0 })
        {
            return Result("StateTimingUnavailable");
        }

        var entries = execution.ObserveOccurrences(world, playerSlot, horizon, prepull,
            out var virtualTime, out var clamped, out var truncated);
        if (virtualTime == null)
            return Result("PlanTimingUnavailable");
        planEvidence = planEvidence! with { VirtualTimeSeconds = virtualTime, PlanClockClamped = clamped };
        return Result(prepull ? "Prepull" : "ActiveState", entries, truncated);

        static bool MatchingPolicy(OwnerPolicySample? sample, PlanExecution execution, PlayerEvidence? player, StateEvidence? state, WorldState world, PlanExecutor executor)
            => sample is { } s && player != null && s.ExecutionIdentity == execution.ObservationIdentity
                && state != null && s.StateMachineIdentity == state.StateMachineIdentity
                && s.ActivationSequence == state.ActivationSequence && s.TransitionSequence == state.TransitionSequence
                && s.PlayerSlot == player.Slot && s.PlayerInstanceID == player.InstanceID && s.PlayerSpawnIndex == player.SpawnIndex
                && s.PlayerClassJob == player.ClassJob && s.ConfiguredExecutor == executor && !s.Suspended
                && world.QPF > 0 && world.CurrentTime != default
                && s.ObservationTick == world.Frame.Index && s.FrameQpc == world.Frame.QPC
                && s.WorldFrameTimestampTicks == world.CurrentTime.Ticks;
    }
}
