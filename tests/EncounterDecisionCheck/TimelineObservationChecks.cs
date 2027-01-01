using System.Text.Json;
using BossMod;

internal static partial class EncounterChecks
{
    internal static void CheckTimelineObservation()
    {
        using var f = new Fixture("DMU");
        var player = f.AddPlayer(0);
        var other = f.AddActor(0x200, 0x4C37, ActorType.Enemy, Class.None, new(105, 100));
        var provider = Guid.NewGuid();
        f.World.Frame.Index = 42;
        f.World.Frame.QPC = 1234567;
        f.World.CurrentZone = 1234;
        f.World.CurrentCFCID = 5678;
        f.World.Execute(new ActorState.OpTarget(player.InstanceID, other.InstanceID));
        f.StartCast(other, 12345, 8, player.InstanceID);
        other.CastInfo!.ElapsedTime = 2.5f;
        other.CastInfo.Interruptible = true;

        // Use the real builder and a real WorldState, but replace only this isolated module's phase
        // list. These deliberately synthetic states do not claim any encounter timing.
        var builder = new StateMachineBuilder(f.Module);
        StateMachine.State first = null!, second = null!, third = null!;
        var resolverCalls = 0;
        builder.SimplePhase(0, id =>
        {
            first = builder.Targetable(id, false, 2, "primary disappears", .5f).Raw;
            second = builder.ActorTargetable(id + 1, () => { ++resolverCalls; return other; }, true, 3, "dynamic return", 1).Raw;
            third = builder.SimpleState(id + 2, 4, "ending").Raw;
        }, "test").Raw.Update = () => false;
        builder.SimplePhase(1, id => builder.SimpleState(id, 5, "next phase not forecast"), "future phase");
        var sm = f.Module.StateMachine;
        sm.Phases.Clear();
        sm.Phases.AddRange(builder.Build().Phases);
        sm.Start(f.Now);
        TimelineObservationV1.Snapshot Capture(ulong id = 0, float horizon = 10)
            => TimelineObservationV1.Capture(provider, f.World, f.Module, id, horizon);

        var s = Capture();
        Check(s.SchemaVersion == 1 && s.ProviderSession == provider && s.ObservationTick == 42 && s.FrameQpc == 1234567
            && s.QpcFrequency == f.World.QPF && s.WorldFrameTimestampTicks == f.Now.Ticks, "observation version and source clock");
        Check(s.TerritoryID == 1234 && s.ContentID == 5678 && s.Availability == "ActiveState", "observation active territory/content");
        Check(s.Module is { StateFrameAligned: true, PhaseIndex: 0, PhaseName: "test", PhaseConditionMayInterrupt: true }
            && s.Module.StateID == first.ID && s.Module.StateMachineIdentity == sm.ObservationIdentity, "module phase-state identity and contingent phase");
        Check(s.RequestedActorInstanceID == other.InstanceID && s.PlayerTargetInstanceID == other.InstanceID
            && s.RequestedActor?.InstanceID == other.InstanceID && s.ObservedPrimaryActor?.InstanceID == f.Boss.InstanceID, "requested actor separate from primary");
        Check(s.RequestedActor?.ObservedCast is { ActionID: 12345, ReportedElapsedSeconds: 2.5f, ReportedRemainingSeconds: 5.5f, Interruptible: true, EventHappened: false },
            "current cast reported duration is distinct from nominal state ETA");
        Check(s.RequestedActor!.ObservedCast!.TargetInstanceID == player.InstanceID, "cast target identity");
        Check(Capture(0x999).RequestedActor == null && Capture(0x999).RequestedActorInstanceID == 0x999,
            "unknown explicit actor never falls back to module boss or player target");
        Check(s.NominalForecast is { CurrentNominalRemainingSeconds: 2, CurrentStateOverdue: false, StopReason: "EndOfStateChain" }
            && s.NominalForecast.States.Length == 3, "nominal future chain bounded in current phase");
        third.NextStates = [sm.Phases[1].InitialState];
        Check(Capture().NominalForecast is { StopReason: "PhaseBoundary", States.Length: 3 }, "direct link to future phase is still cut");
        third.NextStates = null;
        var states = s.NominalForecast!.States;
        Check(states[0] is { EstimatedStartsIn: null, EstimatedEndsIn: 2, Timing: "AuthoredEstimate", TargetabilityCheck: { Subject: "PrimaryActor", ExpectedTargetable: false, MinimumCheckDelaySeconds: .5f } }
            && states[0].EndHints.Contains("DowntimeStart"), "primary hint is an authored predicate, not a deadline");
        Check(states[1] is { EstimatedStartsIn: 2, EstimatedEndsIn: 5, TargetabilityCheck: { Subject: "DynamicActor", ExpectedTargetable: true, MinimumCheckDelaySeconds: 1 } }
            && !states[1].EndHints.Contains("DowntimeEnd") && resolverCalls == 0, "dynamic actor hint never invokes future accessor or claims global downtime");
        Check(Capture(horizon: 1).NominalForecast is { StopReason: "LookAhead", States.Length: 1 }, "horizon truncates future starts");
        Check(Capture(horizon: float.NaN).NominalForecast?.LookAheadSeconds == 0 && Capture(horizon: 900).NominalForecast?.LookAheadSeconds == TimelineObservationV1.MaxLookAheadSeconds,
            "invalid and excessive requests bounded");

        // Snapshotting a not-yet-resolved branch does not select it or project beyond it.
        first.NextStates = [second, third];
        var branch = Capture().NominalForecast!;
        Check(branch is { StopReason: "UnresolvedBranch", States.Length: 1 } && branch.States[0].SuccessorIDs.SequenceEqual(new[] { second.ID, third.ID }),
            "unresolved branch cuts nominal ETA chain");
        first.NextStates = [second];
        second.NextStates = [first];
        Check(Capture().NominalForecast is { StopReason: "Cycle", States.Length: 2 }, "cycle does not produce invented future states");
        second.NextStates = [third];
        third.Duration = float.NaN;
        Check(Capture().NominalForecast is { StopReason: "InvalidTiming" } bad && bad.States[^1] is { Timing: "Unknown", EstimatedEndsIn: null },
            "invalid authored duration cannot become an ETA");
        third.Duration = 4;
        var chain = Enumerable.Range(0, 65).Select(i => new StateMachine.State { ID = (uint)(100 + i), Duration = .01f }).ToArray();
        for (var i = 0; i < chain.Length - 1; ++i)
            chain[i].NextStates = [chain[i + 1]];
        first.NextStates = [chain[0]];
        Check(Capture().NominalForecast is { StopReason: "StateLimit", States.Length: 64 }, "finite state list bound independent of horizon");
        first.NextStates = chain;
        Check(Capture().NominalForecast is { StopReason: "UnresolvedBranch" } wide
            && wide.States[0].SuccessorCount == 65 && wide.States[0].SuccessorIDs.Length == 16, "large branch count disclosed with bounded successor IDs");
        first.NextStates = [second];

        f.World.Frame.Timestamp = f.Now.AddSeconds(1);
        Check(Capture().NominalForecast is { StopReason: "StateNotUpdatedAtObservation", States.Length: 1 }
            && Capture().NominalForecast!.States[0].EstimatedEndsIn == null && Capture().Module?.StateFrameAligned == false, "stale state never gets a current ETA");
        sm.Update(f.Now);
        var halfway = Capture();
        Check(halfway.NominalForecast?.States[0].EstimatedEndsIn == 1 && halfway.Module?.TransitionSequence == s.Module!.TransitionSequence,
            "same activation has updated observation and unchanged transition generation");

        f.World.Frame.Timestamp = f.Now.AddSeconds(2);
        sm.Update(f.Now); // primary is still targetable; nominal timeout is not a transition condition
        var late = Capture();
        Check(late.NominalForecast is { StopReason: "CurrentStateOverdue", CurrentStateOverdue: true, CurrentNominalRemainingSeconds: -1, States.Length: 1 }
            && late.NominalForecast.States[0] is { EstimatedEndsIn: null, Timing: "Unknown" }, "overdue observed state never maps to now or cascades future deadlines");
        Check(late.ObservedPrimaryActor?.Targetable == true && late.Module?.StateID == first.ID, "metadata did not change targetability transition");
        f.Targetable(f.Boss, false);
        sm.Update(f.Now);
        var transitioned = Capture();
        Check(transitioned.Module?.StateID == second.ID && transitioned.Module.TransitionSequence > late.Module!.TransitionSequence
            && transitioned.Module.ActivationSequence == late.Module.ActivationSequence && transitioned.ObservationTick == late.ObservationTick
            && transitioned.NominalForecast?.States[0].EstimatedEndsIn == 3 && transitioned.ObservedPrimaryActor?.Targetable == false,
            "actual observed transition restores estimate and advances epoch even at same tick");
        Check(resolverCalls == 0, "targetability check delay still blocks resolver before min check time");

        f.Targetable(other, false);
        f.World.Execute(new ActorState.OpDead(other.InstanceID, true));
        other.CastInfo!.EventHappened = true;
        var unavailable = Capture();
        Check(unavailable.RequestedActor is { Targetable: false, Dead: true, ObservedCast.EventHappened: true }, "targetability, death and cast event are separate observations");
        Check(s.RequestedActor is { Targetable: true, Dead: false, ObservedCast.EventHappened: false }, "previous record is a detached immutable observation");
        f.World.Execute(new ActorState.OpDestroy(other.InstanceID));
        Check(Capture(other.InstanceID).RequestedActor == null, "object-table removal revokes actor observation");
        f.World.Execute(new ActorState.OpDestroy(f.Boss.InstanceID));
        Check(Capture().ObservedPrimaryActor == null, "cached primary actor is not proof of current presence");

        // Same state ID after reset must not validate stale consumer evidence.
        sm.Reset();
        Check(Capture().Availability == "InactiveStateMachine" && Capture().NominalForecast == null, "reset revokes active evidence");
        sm.Start(f.Now);
        var restarted = Capture();
        Check(restarted.Module?.StateID == first.ID && restarted.Module.ActivationSequence > s.Module!.ActivationSequence
            && restarted.Module.StateMachineIdentity == s.Module.StateMachineIdentity, "same state after restart has a new activation");
        using var replacement = new Fixture("DMU");
        Check(replacement.Module.StateMachine.ObservationIdentity != sm.ObservationIdentity, "new state machine identity despite reused actor ID");
        var absent = TimelineObservationV1.Capture(provider, f.World, null, 0, 10);
        Check(absent.Availability == "NoActiveModule" && absent.Module == null && absent.NominalForecast == null,
            "absence is explicit revocation rather than stale last success");
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(late, Serialization.BuildSerializationOptions()));
        Check(json.RootElement.GetProperty("SchemaVersion").GetInt32() == 1
            && json.RootElement.GetProperty("NominalForecast").GetProperty("States")[0].GetProperty("EstimatedEndsIn").ValueKind == JsonValueKind.Null,
            "JSON schema and unknown ETA are explicit, not float sentinel");
    }
}
