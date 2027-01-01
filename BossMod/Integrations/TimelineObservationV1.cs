namespace BossMod;

/// <summary>A timestamped, read-only observation. Nominal state-chain times are estimates, not actor deadlines.</summary>
public static class TimelineObservationV1
{
    public const int SchemaVersion = 1;
    public const float MaxLookAheadSeconds = 120;
    private const int MaxStates = 64;
    private const int MaxSuccessors = 16;

    public sealed record class Snapshot(int SchemaVersion, Guid ProviderSession, uint ObservationTick, ulong FrameQpc, ulong QpcFrequency,
        long WorldFrameTimestampTicks, ushort TerritoryID, ushort ContentID, string Availability, ulong PlayerTargetInstanceID,
        ulong RequestedActorInstanceID, ActorEvidence? RequestedActor, ActorEvidence? ObservedPrimaryActor,
        ModuleEvidence? Module, Forecast? NominalForecast);

    public sealed record class ModuleEvidence(string ModuleType, ulong PrimaryActorInstanceID, uint PrimaryActorOID, Guid StateMachineIdentity,
        ulong ActivationSequence, ulong TransitionSequence, long StateMachineUpdatedAtTicks, long StateEnteredAtTicks,
        bool StateFrameAligned, int PhaseIndex, string? PhaseName, uint? StateID, string? StateName, float? ElapsedSeconds,
        bool PhaseConditionMayInterrupt);

    public sealed record class ActorEvidence(ulong InstanceID, uint OID, int SpawnIndex, string ActorType, bool Targetable,
        bool Dead, bool Destroyed, bool Ally, uint CurrentHP, uint MaxHP, CastEvidence? ObservedCast);

    // This is the cast record seen at the frame, not a prediction that its effect will land at Remaining.
    public sealed record class CastEvidence(uint ActionID, string ActionType, uint RawActionID, ulong TargetInstanceID,
        float? ReportedElapsedSeconds, float? ReportedTotalSeconds, float? ReportedRemainingSeconds, bool Interruptible, bool EventHappened);

    public sealed record class TargetabilityDeclaration(string Subject, bool ExpectedTargetable, float? MinimumCheckDelaySeconds);
    public sealed record class StateEstimate(uint StateID, string Name, string[] EndHints, float? AuthoredDurationSeconds,
        float? EstimatedStartsIn, float? EstimatedEndsIn, string Timing, int SuccessorCount, uint[] SuccessorIDs,
        TargetabilityDeclaration? TargetabilityCheck);

    public sealed record class Forecast(float LookAheadSeconds, float? CurrentNominalRemainingSeconds, bool CurrentStateOverdue,
        string StopReason, StateEstimate[] States);

    public static Snapshot Capture(Guid providerSession, WorldState world, BossModule? module, ulong actorInstanceID, float lookAheadSeconds)
    {
        var playerTarget = NormalID(world.Party.Player()?.TargetID ?? 0);
        var requested = actorInstanceID == 0 ? playerTarget : NormalID(actorInstanceID);
        ActorEvidence? primary = null;
        ModuleEvidence? moduleEvidence = null;
        Forecast? forecast = null;
        if (module != null)
        {
            var sm = module.StateMachine;
            var state = sm.ActiveState;
            var aligned = sm.LastUpdatedAt != default && sm.LastUpdatedAt == world.CurrentTime;
            // A cached module actor can survive object-table removal. Do not present a stale actor as observed.
            var actor = world.Actors.Find(module.PrimaryActor.InstanceID);
            primary = ReferenceEquals(actor, module.PrimaryActor) ? ObserveActor(actor) : null;
            moduleEvidence = new(module.GetType().FullName ?? module.GetType().Name, module.PrimaryActor.InstanceID, module.PrimaryActor.OID,
                sm.ObservationIdentity, sm.ActivationSequence, sm.TransitionSequence, sm.LastUpdatedAt.Ticks, sm.LastTransitionAt.Ticks,
                aligned, sm.ActivePhaseIndex, sm.ActivePhase?.Name, state?.ID, state?.Name,
                state == null ? null : Finite(sm.TimeSinceTransition), sm.ActivePhase?.Update != null);
            if (state != null)
                forecast = Estimate(sm, aligned, lookAheadSeconds);
        }

        return new(SchemaVersion, providerSession, world.Frame.Index, world.Frame.QPC, world.QPF, world.CurrentTime.Ticks,
            world.CurrentZone, world.CurrentCFCID, module == null ? "NoActiveModule" : module.StateMachine.ActiveState == null ? "InactiveStateMachine" : "ActiveState",
            playerTarget, requested, ObserveActor(world.Actors.Find(requested)), primary, moduleEvidence, forecast);
    }

    private static ulong NormalID(ulong id) => id == 0xE0000000 ? 0 : id;
    private static float? Finite(float f) => float.IsFinite(f) ? f : null;

    private static ActorEvidence? ObserveActor(Actor? actor)
    {
        if (actor == null)
            return null;
        var c = actor.CastInfo;
        CastEvidence? cast = c == null ? null : new(c.Action.ID, c.Action.Type.ToString(), c.Action.Raw, c.TargetID,
            Finite(c.ElapsedTime), Finite(c.TotalTime), Finite(c.RemainingTime), c.Interruptible, c.EventHappened);
        return new(actor.InstanceID, actor.OID, actor.SpawnIndex, actor.Type.ToString(), actor.IsTargetable, actor.IsDead,
            actor.IsDestroyed, actor.IsAlly, actor.HPMP.CurHP, actor.HPMP.MaxHP, cast);
    }

    private static StateEstimate Describe(StateMachine.State state, float? starts, float? ends, string timing)
    {
        List<string> hints = [];
        foreach (var hint in Enum.GetValues<StateMachine.StateHint>())
            if (hint != StateMachine.StateHint.None && (state.EndHint & hint) != 0)
                hints.Add(hint.ToString());
        var count = state.NextStates?.Length ?? 0;
        var successorIDs = new uint[Math.Min(count, MaxSuccessors)];
        for (var i = 0; i < successorIDs.Length; ++i)
            successorIDs[i] = state.NextStates![i].ID;
        TargetabilityDeclaration? targetable = state.TargetabilityHint is { } t
            ? new(t.Subject.ToString(), t.ExpectedTargetable, Finite(t.CheckDelay)) : null;
        return new(state.ID, state.Name, [.. hints], Finite(state.Duration), starts, ends, timing, count, successorIDs, targetable);
    }

    private static Forecast Estimate(StateMachine sm, bool aligned, float lookAheadSeconds)
    {
        var horizon = float.IsFinite(lookAheadSeconds) ? Math.Clamp(lookAheadSeconds, 0, MaxLookAheadSeconds) : 0;
        var active = sm.ActiveState!;
        var elapsed = sm.TimeSinceTransition;
        var durationValid = float.IsFinite(active.Duration) && active.Duration >= 0;
        var elapsedValid = float.IsFinite(elapsed) && elapsed >= 0;
        float? remaining = durationValid && elapsedValid ? Finite(active.Duration - elapsed) : null;
        var overdue = remaining is <= 0;
        var entries = new List<StateEstimate>();
        Forecast Result(string reason) => new(horizon, remaining, overdue, reason, [.. entries]);
        if (!aligned || remaining == null || overdue)
        {
            entries.Add(Describe(active, null, null, "Unknown"));
            // Do not move an overdue deadline to now or infer later deadlines from it.
            return Result(!aligned ? "StateNotUpdatedAtObservation" : remaining == null ? "InvalidTiming" : "CurrentStateOverdue");
        }

        var seen = new HashSet<StateMachine.State>();
        var next = active;
        float start = -elapsed;
        for (var i = 0; i < MaxStates; ++i)
        {
            if (i > 0 && start > horizon)
                return Result("LookAhead");
            if (!seen.Add(next))
                return Result("Cycle");
            var end = start + next.Duration;
            if (!float.IsFinite(end) || !float.IsFinite(next.Duration) || next.Duration < 0)
            {
                entries.Add(Describe(next, null, null, "Unknown"));
                return Result("InvalidTiming");
            }
            entries.Add(Describe(next, i == 0 ? null : start, end, "AuthoredEstimate"));
            if (next.NextStates is not { Length: > 0 } successors)
                return Result("EndOfStateChain");
            if (successors.Length != 1)
                return Result("UnresolvedBranch");
            start = end;
            next = successors[0];
            // A phase normally owns an independent state chain; never follow even an explicitly
            // linked successor into another phase's initial state.
            for (var phase = 0; phase < sm.Phases.Count; ++phase)
                if (phase != sm.ActivePhaseIndex && ReferenceEquals(next, sm.Phases[phase].InitialState))
                    return Result("PhaseBoundary");
        }
        return Result("StateLimit");
    }
}
