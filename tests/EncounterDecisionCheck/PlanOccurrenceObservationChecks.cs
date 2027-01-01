using System.Text.Json;
using BossMod;
using BossMod.Autorotation;

internal static partial class EncounterChecks
{
    private enum OccurrenceCast : uint { TwoWayFireballStart = 47037, FourWayFireballStart = 46170 }

    // Full compiled-plugin counterpart to the lightweight linked-source check. The
    // encounter is an isolated public-state slice, not a live mechanic or target resolver.
    internal static void CheckPlanOccurrenceObservation()
    {
        using var f = new Fixture("M11STheTyrant");
        var player = f.AddPlayer(0, Class.MCH);
        const uint stateId = 0x50130, nextId = 0x50131;
        var builder = new StateMachineBuilder(f.Module);
        builder.SimplePhase(0, _ =>
        {
            builder.CastStartMulti(stateId, new[] { OccurrenceCast.TwoWayFireballStart, OccurrenceCast.FourWayFireballStart }, 7);
            builder.SimpleState(nextId, 2.6f, "Tethers");
        }, "public plan-clock fixture");
        var sm = f.Module.StateMachine;
        sm.Phases.Clear();
        sm.Phases.AddRange(builder.Build().Phases);
        sm.Start(f.Now);

        var definition = new RotationModuleDefinition("test", "test", "test", "test", RotationModuleQuality.Ok, new BitMask(~0ul), 100);
        var track = new StrategyConfigTrack(typeof(GenericUtility.SimpleOption), "Dismantle", "Dismantle", 0);
        track.Options.Add(new("None", ""));
        track.Options.Add(new("Use", ""));
        track.AssociatedActions.Add(ActionID.MakeSpell(BossMod.MCH.AID.Dismantle));
        definition.Configs.Add(track);

        var plan = new Plan("synthetic", f.Module.GetType()) { Class = Class.MCH, Level = 100 };
        var early = new Plan.Entry(new StrategyValueTrack { Option = 1 }) { StateID = stateId, TimeSinceActivation = 4.5f, WindowLength = 3 };
        var overlapping = new Plan.Entry(new StrategyValueTrack { Option = 1, Target = StrategyTarget.Self }) { StateID = stateId, TimeSinceActivation = 5, WindowLength = 2.5f };
        plan.Modules.Add(new(typeof(ClassMCHUtility), definition, null!, [[early, overlapping]], [new StrategyValueTrack()]));
        var execution = new PlanExecution(f.Module, plan);
        var session = Guid.NewGuid();
        PlanOccurrenceObservationV1.Snapshot Capture(bool suspended = false)
        {
            var policy = new PlanOccurrenceObservationV1.OwnerPolicySample(execution.ObservationIdentity,
                f.World.Frame.Index, f.World.Frame.QPC, f.Now.Ticks, sm.ObservationIdentity, sm.ActivationSequence, sm.TransitionSequence,
                0, player.InstanceID, player.SpawnIndex, (uint)player.Class, plan.Executor, suspended, false, false, true);
            return PlanOccurrenceObservationV1.Capture(session, f.World, f.Module, execution, suspended, 0, player, policy, 60);
        }

        f.Advance(4);
        var forecast = Capture();
        Check(forecast.Availability == "ActiveState" && forecast.Entries.Length == 2
            && forecast.Entries.All(e => e.Stage == "NominalForecast" && e.SourceStateID == stateId),
            "plan occurrence forecast has distinct authored sources");
        Check(forecast.Entries[0].Key != forecast.Entries[1].Key && forecast.Entries[0].ActionID == forecast.Entries[1].ActionID,
            "same action id overlapping entries not collapsed");
        var serializer = Serialization.BuildSerializationOptions();
        var legacyBefore = JsonSerializer.Serialize(execution.GetUpcomingPlannedActions(f.World, 0, 60), serializer);
        var wire = JsonSerializer.Serialize(forecast, serializer);
        var decoded = JsonSerializer.Deserialize<PlanOccurrenceObservationV1.Snapshot>(wire, serializer)!;
        Check(decoded.ProviderSession == session && decoded.Plan!.ExecutionIdentity == execution.ObservationIdentity
            && decoded.Player!.InstanceID == player.InstanceID && decoded.Entries[1].Key == forecast.Entries[1].Key,
            "compiled provider wire roundtrip preserves context and occurrence key");
        Check(wire == JsonSerializer.Serialize(Capture(), serializer), "same-frame read-only duplicate is identical");
        Check(legacyBefore == JsonSerializer.Serialize(execution.GetUpcomingPlannedActions(f.World, 0, 60), serializer),
            "new observer leaves legacy projection unchanged");

        f.Advance(1.5);
        var active = Capture();
        Check(active.Entries[0].Stage == "CurrentWindowNotSelected" && active.Entries[1].Stage == "SelectedActive"
            && active.Entries[1].Key == forecast.Entries[1].Key && active.Entries[1].TargetAvailability == "Unknown",
            "actual selected overlap differs from forecast, no target claim");
        Check(active.Plan is { OwnerAuthority: "Unnegotiated", OwnerPolicyStatus: "CurrentPlannerPolicySample" },
            "actual wire routing policy does not certify owner capability");

        f.Advance(16.5);
        var overdue = Capture();
        Check(overdue.State is { StateID: stateId, CurrentStateOverdue: true, ObservedElapsedSeconds: 22 }
            && overdue.Plan is { PlanClockClamped: true, VirtualTimeSeconds: 7 }
            && overdue.Entries[1].NominalWindowEndIn == .5f && overdue.Entries[1].Stage == "SelectedActive",
            "compiled real state machine overrun preserves plan nominal window without fake transition");

        f.StartCast(f.Boss, (uint)OccurrenceCast.TwoWayFireballStart, 7);
        f.Advance(.1);
        var late = Capture();
        Check(late.State!.StateID == nextId && late.State.TransitionSequence == overdue.State!.TransitionSequence + 1
            && late.State.ActivationSequence == overdue.State.ActivationSequence && late.Entries[1].Key == forecast.Entries[1].Key
            && late.Entries[1].Stage == "SelectedActive",
            "real late transition preserves existing occurrence and intended native mitigation window");
        f.Advance(.6);
        Check(Capture().Entries.Length == 0, "real subsequent virtual progress expires authored window");

        var suspended = Capture(true);
        Check(suspended.Availability == "Suspended" && suspended.Entries.Length == 0
            && suspended.Plan!.ExecutionIdentity == execution.ObservationIdentity,
            "suspended plan is distinct from absent plan and retains execution context");
        Check(PlanOccurrenceObservationV1.Capture(session, f.World, f.Module, null, false, 0, player, null, 60).Availability == "NoSelectedPlan",
            "no selected plan explicit");
        var replacement = new PlanExecution(f.Module, plan);
        Check(PlanOccurrenceObservationV1.Capture(session, f.World, f.Module, replacement, false, 0, player, null, 60).Plan!.ExecutionIdentity
            != execution.ObservationIdentity, "same authored plan recompilation new execution identity");
        var activation = sm.ActivationSequence;
        sm.Reset();
        f.FinishCast(f.Boss);
        sm.Start(f.Now);
        f.Advance(5.5);
        var fresh = Capture();
        Check(fresh.State!.ActivationSequence == activation + 1 && fresh.Entries[1].Key == forecast.Entries[1].Key,
            "genuine new activation changes occurrence scope, not entry ordinal");
        f.World.Frame.Timestamp = f.World.Frame.Timestamp.AddSeconds(.1);
        Check(Capture().Availability == "StateTimingUnavailable" && Capture().Entries.Length == 0,
            "unaligned observation cannot claim active entry");
    }
}
