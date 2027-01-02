namespace BossMod.Autorotation;

// to execute a concrete plan for a concrete encounter, we build a "timeline" - for each state we assign a time/duration (which depend both on state machine definition and plan's phase timings)
// for each action defined by a plan, we define start/end times on that timeline (plus a range of branches in which it might be executed)
public sealed partial class PlanExecution
{
    // Identifies this compiled plan execution, not its name or persistent plan GUID.
    public Guid ObservationIdentity { get; } = Guid.NewGuid();

    public record struct StateFlag(bool Active, float TransitionIn);

    public record class StateData
    {
        public float EnterTime;
        public float Duration;
        public int BranchID;
        public int NumBranches;
        public StateFlag Downtime = new(false, float.MaxValue);
        public StateFlag Positioning = new(false, float.MaxValue);
        public StateFlag Vulnerable = new(false, float.MaxValue);
    }

    public record class EntryData(float WindowStart, float WindowEnd, int BranchID, int NumBranches, StrategyValue Value, StrategyCondition ConditionType, int ConditionParam)
    {
        internal AuthoredEntrySource Source { get; init; }
        public bool IntersectBranchRange(int branchID, int numBranches) => BranchID < branchID + numBranches && branchID < BranchID + NumBranches;
        public bool IsActive(float t, StateData s) => t >= WindowStart && t <= WindowEnd && IntersectBranchRange(s.BranchID, s.NumBranches);
    }

    public readonly record struct ModuleData(Type Type, RotationModuleDefinition Definition, List<List<EntryData>> Tracks, List<StrategyValue> Defaults)
    {
        public readonly StrategyValue[] ResolvedValues = new StrategyValue[Definition.Configs.Count];
    }

    private static readonly PartyRolesConfig _partyRoles = Service.Config.Get<PartyRolesConfig>();

    public readonly BossModule Module;
    public readonly Plan? Plan;
    private readonly StateData Pull;
    private readonly Dictionary<uint, StateData> States = [];
    private readonly List<ModuleData> Strategies = [];
    private readonly List<EntryData> ForcedTargets = [];

    // every phase has its own range of branch ids, so these tell which phase a state or an entry belongs to
    private readonly (int EndBranch, float StartTime)[] Phases;

    // a later phase has not started, so its entries are never reported as open or about to open
    private const float LaterPhaseMinDelay = 5f;
    // a phase killed early brings the next one forward; report its utility this much sooner so it is not spent just before
    private const float LaterPhaseUtilityLead = 30f;
    // a later burst window must not look close enough to pot, bank or fire for while the current phase is still up
    private const float LaterPhaseBurstMinDelay = 15f;

    public PlanExecution(BossModule module, Plan? plan)
    {
        Module = module;
        Plan = plan;
        Pull = new() { EnterTime = -30, Duration = 30, NumBranches = 1 };

        var tree = new StateMachineTree(module.StateMachine);
        tree.ApplyTimings(plan?.PhaseDurations);

        Phases = new (int, float)[tree.Phases.Count];
        for (var i = 0; i < Phases.Length; ++i)
        {
            var phase = tree.Phases[i];
            Phases[i] = (phase.StartingNode.BranchID + phase.StartingNode.NumBranches, phase.StartTime);
        }

        StateData? nextPhaseStart = null;
        for (var i = tree.Phases.Count - 1; i >= 0; --i)
        {
            nextPhaseStart = ProcessState(tree, tree.Phases[i].StartingNode, null, nextPhaseStart);
        }

        UpdateTransitions(Pull, nextPhaseStart);

        if (plan != null)
        {
            Strategies = new(plan.Modules.Count);
            foreach (var m in plan.Modules)
            {
                var tracks = new List<List<EntryData>>(m.Tracks.Count);
                foreach (var t in m.Tracks)
                {
                    tracks.Add(BuildEntries(t));
                }
                Strategies.Add(new(m.Type, m.Definition, tracks, m.Defaults));
            }
            ForcedTargets = BuildEntries(plan.Targeting);
        }
    }

    public StateData FindCurrentStateData() => Module.StateMachine.ActiveState != null ? States[Module.StateMachine.ActiveState.ID] : Pull;

    // get current virtual time on the timeline corresponding to current state
    // it could be different if fight proceeds differently from what was planned (eg different phase durations)
    public float GetVirtualTime(StateData currentState) => currentState != Pull
        ? currentState.EnterTime + Math.Min(Module.StateMachine.TimeSinceTransition, currentState.Duration)
        : -Math.Max(Module.WorldState.Client.CountdownRemaining ?? 10000, 0.001f);

    // all such functions return whether flag is currently active + estimated time to transition
    public (bool, float) EstimateTimeToNextDowntime()
    {
        var s = FindCurrentStateData();
        return (s.Downtime.Active, s.Downtime.TransitionIn - Math.Min(Module.StateMachine.TimeSinceTransition, s.Duration));
    }

    public (bool, float) EstimateTimeToNextPositioning()
    {
        var s = FindCurrentStateData();
        return (s.Positioning.Active, s.Positioning.TransitionIn - Math.Min(Module.StateMachine.TimeSinceTransition, s.Duration));
    }

    public (bool, float) EstimateTimeToNextVulnerable()
    {
        var s = FindCurrentStateData();
        return (s.Vulnerable.Active, s.Vulnerable.TransitionIn - Math.Min(Module.StateMachine.TimeSinceTransition, s.Duration));
    }

    public StrategyValues ActiveStrategyOverrides(int moduleIndex, WorldState ws, int playerSlot)
    {
        var s = FindCurrentStateData();
        var t = GetVirtualTime(s);
        var data = Strategies[moduleIndex];
        var resolved = data.ResolvedValues;
        for (var i = 0; i < data.Tracks.Count; ++i)
        {
            resolved[i] = data.Defaults[i];
            var entry = GetEntryAt(data.Tracks[i], ws, playerSlot, t, s);
            if (entry != null)
            {
                resolved[i] = entry.Value with { ExpireIn = entry.WindowEnd - t };
            }
        }
        return new(data.Definition.Configs, resolved);
    }

    public int FindModule(Type type)
    {
        var count = Strategies.Count;
        for (var i = 0; i < count; ++i)
        {
            if (Strategies[i].Type == type)
            {
                return i;
            }
        }
        return -1;
    }

    public StrategyValue? ActiveEntryValue(int moduleIndex, int track, WorldState ws, int playerSlot)
    {
        var s = FindCurrentStateData();
        var t = GetVirtualTime(s);
        var entry = GetEntryAt(Strategies[moduleIndex].Tracks[track], ws, playerSlot, t, s);
        return entry != null ? entry.Value with { ExpireIn = entry.WindowEnd - t } : null;
    }

    public StrategyValue DefaultValue(int moduleIndex, int track) => Strategies[moduleIndex].Defaults[track];

    public StrategyValueTrack? ActiveForcedTarget(WorldState ws, int playerSlot)
    {
        var s = FindCurrentStateData();
        var t = GetVirtualTime(s);
        return GetEntryAt(ForcedTargets, ws, playerSlot, t, s)?.Value as StrategyValueTrack;
    }

    // a single planned entry resolved (when possible) to a concrete game action, alongside the raw track/option data it came from
    // ActionType/ActionId are 0 if the entry couldn't be resolved to an unambiguous action (in which case consumers should fall back to ModuleType/TrackName/OptionName)
    public readonly record struct PlannedAction(
        string ModuleType,
        string TrackName,
        string OptionName,
        uint ActionType,
        uint ActionId,
        float ActivationIn,
        float WindowEndIn,
        int Target,
        int TargetParam);

    // returns planned entries within [now, now + lookAheadSeconds), resolved along the currently active branch of the plan
    // entries of later phases are listed too (all their branches): utility estimated on the early side, burst markers as planned
    // only tracks whose non-default options all resolve to a single associated action (1:1, or one action shared by every option) are exported; others are skipped
    public List<PlannedAction> GetUpcomingPlannedActions(WorldState ws, int playerSlot, float lookAheadSeconds = 60)
    {
        var result = new List<PlannedAction>();
        if (Plan == null)
        {
            return result;
        }

        var s = FindCurrentStateData();
        var t = GetVirtualTime(s);
        var currentPhaseEndBranch = 0;
        foreach (var phase in Phases)
        {
            currentPhaseEndBranch = phase.EndBranch;
            if (s.BranchID < phase.EndBranch)
            {
                break;
            }
        }

        for (var mi = 0; mi < Strategies.Count; ++mi)
        {
            var module = Strategies[mi];
            for (var ti = 0; ti < module.Tracks.Count; ++ti)
            {
                if (module.Definition.Configs[ti] is not StrategyConfigTrack config)
                {
                    continue;
                }
                var marker = (module.Type == typeof(ClassMCHUtility) || module.Type == typeof(ClassBRDUtility)) && config.InternalName == "Burst";
                if (!marker && !PlanFactory.IsReadableByRotationSolver(config))
                {
                    continue;
                }

                var entries = module.Tracks[ti];
                for (var ei = 0; ei < entries.Count; ++ei)
                {
                    var e = entries[ei];
                    var later = e.BranchID >= currentPhaseEndBranch;
                    float activationIn, windowEndIn;
                    if (!later)
                    {
                        if (e.WindowEnd < t || !e.IntersectBranchRange(s.BranchID, s.NumBranches))
                        {
                            continue;
                        }

                        activationIn = e.WindowStart - t;
                        windowEndIn = e.WindowEnd - t;
                    }
                    else
                    {
                        activationIn = marker
                            ? Math.Max(e.WindowStart - t, LaterPhaseBurstMinDelay)
                            : Math.Max(Math.Max(e.WindowStart - t - LaterPhaseUtilityLead, e.WindowStart - PhaseStart(e.BranchID)), LaterPhaseMinDelay);
                        windowEndIn = activationIn + (e.WindowEnd - e.WindowStart);
                    }

                    if (activationIn > lookAheadSeconds || !FilterEntry(e, ws, playerSlot))
                    {
                        continue;
                    }

                    if (e.Value is not StrategyValueTrack stv || stv.Option <= 0 || stv.Option >= config.Options.Count)
                    {
                        continue;
                    }

                    var action = marker ? default : PlanFactory.OptionAction(config, stv.Option);
                    if (!marker && action == default)
                    {
                        continue;
                    }

                    result.Add(new(
                        module.Type.FullName ?? module.Type.Name,
                        config.InternalName,
                        config.Options[stv.Option].InternalName,
                        (uint)action.Type,
                        action.ID,
                        activationIn,
                        windowEndIn,
                        (int)stv.Target,
                        stv.TargetParam));
                }
            }
        }

        result.Sort((a, b) => a.ActivationIn.CompareTo(b.ActivationIn));
        return result;
    }

    private float PhaseStart(int branchID)
    {
        foreach (var phase in Phases)
        {
            if (branchID < phase.EndBranch)
            {
                return phase.StartTime;
            }
        }
        return Phases[^1].StartTime;
    }

    private StateData ProcessState(StateMachineTree tree, StateMachineTree.Node curState, StateData? prev, StateData? nextPhaseStart)
    {
        var curPhase = tree.Phases[curState.PhaseID];

        // phaseLeft < 0 if cur state exit is after expected phase exit
        var phaseLeft = curPhase.Duration - curState.Time;

        var s = States[curState.State.ID] = new();
        s.EnterTime = prev != null ? prev.EnterTime + prev.Duration : curPhase.StartTime;
        s.Duration = Math.Clamp(curState.State.Duration + phaseLeft, 0, curState.State.Duration);
        s.BranchID = curState.BranchID;
        s.NumBranches = curState.NumBranches;
        s.Downtime.Active = curState.IsDowntime;
        s.Positioning.Active = curState.IsPositioning;
        s.Vulnerable.Active = curState.IsVulnerable;

        // process successor states of the same phase
        // note that we might not expect to reach them due to phase timings, but they still might be reached in practice (if we're going slower than intended)
        // in such case all successors will have identical enter-time (equal to enter-time of initial state of next phase) and identical duration (zero)
        if (curState.Successors.Count == 0)
        {
            UpdateTransitions(s, nextPhaseStart);
        }
        else
        {
            foreach (var succ in curState.Successors)
            {
                var succState = ProcessState(tree, succ, s, nextPhaseStart);
                UpdateTransitions(s, succState);
            }
        }

        return s;
    }

    private void UpdateTransitions(StateData s, StateData? next)
    {
        UpdateFlagTransition(ref s.Downtime, next?.Downtime ?? new(true, 10000), s.Duration);
        UpdateFlagTransition(ref s.Positioning, next?.Positioning ?? new(false, 10000), s.Duration);
        UpdateFlagTransition(ref s.Vulnerable, next?.Vulnerable ?? new(false, 10000), s.Duration);
    }

    private void UpdateFlagTransition(ref StateFlag curFlag, StateFlag nextFlag, float curDuration)
    {
        var transition = (curFlag.Active == nextFlag.Active ? nextFlag.TransitionIn : 0) + curDuration;
        curFlag.TransitionIn = Math.Min(curFlag.TransitionIn, transition); // in case state has multiple successors, take minimal time to transition (TODO: is that right?..)
    }

    private List<EntryData> BuildEntries(List<Plan.Entry> entries)
    {
        List<EntryData> res = [];
        for (var ordinal = 0; ordinal < entries.Count; ++ordinal)
        {
            var entry = entries[ordinal];
            if (!entry.Disabled)
            {
                var s = States.GetValueOrDefault(entry.StateID);
                if (s != null)
                {
                    var windowStart = s.EnterTime + Math.Min(s.Duration, entry.TimeSinceActivation);
                    res.Add(new(windowStart, windowStart + entry.WindowLength, s.BranchID, s.NumBranches, entry.Value, entry.ConditionType, entry.ConditionParam)
                    {
                        Source = new(ordinal, entry.StateID, entry.TimeSinceActivation, entry.WindowLength)
                    });
                }
                else
                {
                    Service.Log($"Failed to find state {entry.StateID:X} for plan {Plan?.Guid}");
                }
            }
        }
        return res;
    }

    // TODO: this should be replay-scoped, but we need to add roles config to replays for that
    private static bool FilterEntry(EntryData data, WorldState world, int playerSlot)
    {
        switch (data.ConditionType)
        {
            case StrategyCondition.None:
                return true;
            case StrategyCondition.AssignedRole:
                if ((uint)data.ConditionParam > (uint)PartyRolesConfig.Assignment.Unassigned)
                    return false;
                var role = (PartyRolesConfig.Assignment)data.ConditionParam;
                var member = world.Party.Members.BoundSafeAt(playerSlot);
                return member.ContentId != 0 && _partyRoles[member.ContentId] == role;
            default:
                return false;
        }
    }

    // if there are several intersecting entries, select one with biggest windowstart
    private static EntryData? GetEntryAt(List<EntryData> entries, WorldState world, int playerSlot, float t, StateData s)
    {
        var span = CollectionsMarshal.AsSpan(entries);
        EntryData? best = null;
        var bestStart = float.NegativeInfinity;
        for (var i = 0; i < span.Length; ++i)
        {
            var e = span[i];
            if (e.IsActive(t, s) && FilterEntry(e, world, playerSlot) && (best == null || e.WindowStart > bestStart))
            {
                best = e;
                bestStart = e.WindowStart;
            }
        }
        return best;
    }
}
