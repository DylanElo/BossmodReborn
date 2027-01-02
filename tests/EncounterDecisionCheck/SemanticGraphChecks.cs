using BossMod;
using System.IO;
using System.Security.Cryptography;
using System.Text;

internal static partial class EncounterChecks
{
    // Semantic *metadata* coverage: never execute an arbitrary callback to fingerprint
    // it, never renumber old plans, and never infer an observed encounter from a graph.
    private sealed record GraphFinding(string Kind, int Phase, uint? State, string Detail);
    private sealed record GraphNode(int Phase, StateMachine.State State);
    private sealed record GraphInventory(int Phases, int States, int Edges, string? Fingerprint, List<GraphFinding> Findings);
    private readonly record struct GraphVisit(StateMachine.State? State, int Phase, bool Exit);

    private static GraphInventory InspectSemanticGraph(StateMachine sm)
    {
        List<GraphFinding> findings = [];
        List<GraphNode> nodes = [];
        Dictionary<StateMachine.State, int> roots = new(ReferenceEqualityComparer.Instance);
        Dictionary<StateMachine.State, int> owners = new(ReferenceEqualityComparer.Instance);
        Dictionary<uint, StateMachine.State> effectiveIDs = [];
        HashSet<StateMachine.State> visiting = new(ReferenceEqualityComparer.Instance);
        int edges = 0;

        // Phase roots are part of the authored boundary. Never silently walk into
        // another phase's root or double count a shared subgraph.
        for (var phase = 0; phase < sm.Phases.Count; ++phase)
        {
            var p = sm.Phases[phase];
            if (p.InitialState == null)
                findings.Add(new("MissingPhaseRoot", phase, null, "no initial state"));
            else if (!roots.TryAdd(p.InitialState, phase))
                findings.Add(new("CrossPhaseState", phase, p.InitialState.ID, "phase root reused"));
            if (!float.IsFinite(p.ExpectedDuration))
                findings.Add(new("InvalidPhaseDuration", phase, null, "nonfinite expected duration"));
        }

        // Iterative DFS: cycles/shared references/duplicate effective IDs must
        // produce evidence rather than truncate, hang or recurse indefinitely.
        for (var phase = 0; phase < sm.Phases.Count; ++phase)
        {
            Stack<GraphVisit> pending = [];
            pending.Push(new(sm.Phases[phase].InitialState, phase, false));
            while (pending.TryPop(out var visit))
            {
                var s = visit.State;
                if (s == null)
                {
                    findings.Add(new("NullState", visit.Phase, null, "null graph edge"));
                    continue;
                }
                if (visit.Exit)
                {
                    visiting.Remove(s);
                    continue;
                }
                if (roots.TryGetValue(s, out var rootPhase) && rootPhase != visit.Phase)
                {
                    findings.Add(new("CrossPhaseState", visit.Phase, s.ID, "edge enters another phase root"));
                    continue;
                }
                if (owners.TryGetValue(s, out var owner))
                {
                    var kind = owner != visit.Phase ? "CrossPhaseState" : visiting.Contains(s) ? "Cycle" : "SharedState";
                    findings.Add(new(kind, visit.Phase, s.ID, "node already visited by another path"));
                    continue;
                }

                owners.Add(s, visit.Phase);
                visiting.Add(s);
                nodes.Add(new(visit.Phase, s));
                if (!effectiveIDs.TryAdd(s.ID, s))
                    findings.Add(new("DuplicateEffectiveID", visit.Phase, s.ID, "distinct state objects have the same ID"));
                if (!float.IsFinite(s.Duration) || s.Duration < 0)
                    findings.Add(new("InvalidDuration", visit.Phase, s.ID, "state duration must be finite, nonnegative"));
                if (s.TargetabilityHint is { } t && (!Enum.IsDefined(t.Subject) || !float.IsFinite(t.CheckDelay)))
                    findings.Add(new("InvalidTargetabilityMetadata", visit.Phase, s.ID, "invalid subject or nonfinite check delay"));

                pending.Push(new(s, visit.Phase, true));
                if (s.NextStates is { } next)
                {
                    edges += next.Length;
                    for (var i = next.Length - 1; i >= 0; --i)
                        pending.Push(new(next[i], visit.Phase, false));
                }
            }
        }

        if (sm.Phases.Count == 0)
            findings.Add(new("MissingPhases", -1, null, "empty phase inventory"));
        return new(sm.Phases.Count, nodes.Count, edges,
            findings.Count == 0 ? SemanticMetadataFingerprint(sm, nodes) : null, findings);
    }

    // Canonical binary fields; float bits, ordered phases/successors, UTF8
    // length-prefixed strings. Callback presence is evidence of a declared hook,
    // not callback semantics. Hashing managed delegate identity would be misleading.
    private static string SemanticMetadataFingerprint(StateMachine sm, List<GraphNode> nodes)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write("bmr-semantic-graph-metadata-v1");
        writer.Write(sm.Phases.Count);
        foreach (var p in sm.Phases)
        {
            writer.Write(p.Name);
            writer.Write(p.InitialState.ID);
            writer.Write(BitConverter.SingleToInt32Bits(p.ExpectedDuration));
            writer.Write((int)p.Hint);
            writer.Write(p.Enter != null);
            writer.Write(p.Exit != null);
            writer.Write(p.Update != null);
        }
        writer.Write(nodes.Count);
        foreach (var (phase, s) in nodes.OrderBy(n => n.Phase).ThenBy(n => n.State.ID))
        {
            writer.Write(phase);
            writer.Write(s.ID);
            writer.Write(s.Name);
            writer.Write(s.Comment);
            writer.Write(BitConverter.SingleToInt32Bits(s.Duration));
            writer.Write((int)s.EndHint);
            writer.Write(s.Enter != null);
            writer.Write(s.Exit != null);
            writer.Write(s.Update != null);
            writer.Write(s.TargetabilityHint.HasValue);
            if (s.TargetabilityHint is { } t)
            {
                writer.Write((int)t.Subject);
                writer.Write(t.ExpectedTargetable);
                writer.Write(BitConverter.SingleToInt32Bits(t.CheckDelay));
            }
            // Null and empty successor arrays mean the same terminal graph node.
            writer.Write(s.NextStates?.Length ?? 0);
            foreach (var successor in s.NextStates ?? [])
                writer.Write(successor.ID);
        }
        writer.Flush();
        return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
    }

    internal static void CheckSemanticGraphMutationControls()
    {
        StateMachine NewGraph()
        {
            var one = new StateMachine.State { ID = 1, Name = "first", Comment = "condition", Duration = 2, Update = _ => 0,
                TargetabilityHint = new(StateMachine.TargetabilitySubject.PrimaryActor, true, 0.5f) };
            var left = new StateMachine.State { ID = 2, Name = "left", Duration = 1 };
            var right = new StateMachine.State { ID = 3, Name = "right", Duration = 1 };
            var next = new StateMachine.State { ID = 0x01000000, Name = "phase two", Duration = 4 };
            one.NextStates = [left, right];
            return new([new(one, "phase one"), new(next, "phase two", 5) { Hint = StateMachine.PhaseHint.StartWithDowntime }]);
        }
        var initial = InspectSemanticGraph(NewGraph());
        Check(initial.Findings.Count == 0 && initial.Phases == 2 && initial.States == 4 && initial.Edges == 2 && initial.Fingerprint != null,
            "semantic graph valid independent phases and unique states/edges inventoried");
        Check(InspectSemanticGraph(NewGraph()).Fingerprint == initial.Fingerprint,
            "semantic metadata fingerprint stable across independently constructed equivalent graphs");

        void Changed(string label, Action<StateMachine> mutate)
        {
            var g = NewGraph();
            mutate(g);
            var result = InspectSemanticGraph(g);
            Check(result.Findings.Count == 0 && result.Fingerprint != null && result.Fingerprint != initial.Fingerprint,
                $"semantic metadata fingerprint detects {label}");
        }
        Changed("phase label", g => g.Phases[0].Name = "another phase");
        Changed("phase expected duration", g => g.Phases[0].ExpectedDuration = 7);
        Changed("phase downtime hint", g => g.Phases[0].Hint = StateMachine.PhaseHint.StartWithDowntime);
        Changed("phase predicate presence", g => g.Phases[0].Update = () => false);
        Changed("phase enter hook presence", g => g.Phases[0].Enter = () => { });
        Changed("phase exit hook presence", g => g.Phases[0].Exit = () => { });
        Changed("state label", g => g.Phases[0].InitialState.Name = "changed");
        Changed("state transition description", g => g.Phases[0].InitialState.Comment = "Cast start: wrong AID");
        Changed("state duration", g => g.Phases[0].InitialState.Duration = 3);
        Changed("state end hint", g => g.Phases[0].InitialState.EndHint = StateMachine.StateHint.DowntimeEnd);
        Changed("state predicate presence", g => g.Phases[0].InitialState.Update = null);
        Changed("state enter hook presence", g => g.Phases[0].InitialState.Enter = () => { });
        Changed("state exit hook presence", g => g.Phases[0].InitialState.Exit = () => { });
        Changed("targetability subject", g => g.Phases[0].InitialState.TargetabilityHint = new(StateMachine.TargetabilitySubject.DynamicActor, true, 0.5f));
        Changed("targetability expected value", g => g.Phases[0].InitialState.TargetabilityHint = new(StateMachine.TargetabilitySubject.PrimaryActor, false, 0.5f));
        Changed("targetability check delay", g => g.Phases[0].InitialState.TargetabilityHint = new(StateMachine.TargetabilitySubject.PrimaryActor, true, 1));
        Changed("targetability metadata removed", g => g.Phases[0].InitialState.TargetabilityHint = null);
        Changed("ordered branch successor index", g => Array.Reverse(g.Phases[0].InitialState.NextStates!));
        Changed("effective state ID", g => g.Phases[0].InitialState.NextStates![0].ID = 4);

        // This deliberately demonstrates the limit, not equivalence:
        // a different opaque predicate body with the same declared metadata
        // cannot be discovered from a graph fingerprint.
        var opaque = NewGraph();
        opaque.Phases[0].InitialState.Update = _ => -1;
        Check(InspectSemanticGraph(opaque).Fingerprint == initial.Fingerprint,
            "semantic graph explicitly does not infer opaque callback behavior from metadata");

        void Invalid(string kind, Action<StateMachine> mutate)
        {
            var g = NewGraph();
            mutate(g);
            var result = InspectSemanticGraph(g);
            Check(result.Fingerprint == null && result.Findings.Any(f => f.Kind == kind),
                $"semantic graph rejects {kind} instead of emitting a trusted fingerprint");
        }
        Invalid("DuplicateEffectiveID", g => g.Phases[0].InitialState.NextStates![0].ID = 3);
        Invalid("Cycle", g => g.Phases[0].InitialState.NextStates![0].NextStates = [g.Phases[0].InitialState]);
        Invalid("SharedState", g =>
        {
            var root = g.Phases[0].InitialState;
            var shared = new StateMachine.State { ID = 4, Duration = 1 };
            root.NextStates![0].NextStates = [shared];
            root.NextStates[1].NextStates = [shared];
        });
        Invalid("CrossPhaseState", g => g.Phases[0].InitialState.NextStates![0].NextStates = [g.Phases[1].InitialState]);
        Invalid("NullState", g => g.Phases[0].InitialState.NextStates = [null!]);
        Invalid("InvalidDuration", g => g.Phases[0].InitialState.Duration = float.NaN);
        Invalid("InvalidPhaseDuration", g => g.Phases[0].ExpectedDuration = float.PositiveInfinity);
        Invalid("InvalidTargetabilityMetadata", g => g.Phases[0].InitialState.TargetabilityHint = new(StateMachine.TargetabilitySubject.PrimaryActor, true, float.NaN));
        Invalid("MissingPhases", g => g.Phases.Clear());
    }

    private static void CheckSemanticGraphInventory()
    {
        RunGroup("semantic graph metadata mutation controls", CheckSemanticGraphMutationControls);
        // Capture first native inventory for FRU and merged DSR as well as the six
        // existing structure-hash modules. No guessed expected hash or authored ID
        // renumbering. A new collision or unsupported topology is a deliberate red.
        foreach (var name in new[] { "M09SVampFatale", "M10STheXtremes", "M11STheTyrant",
            "M12SLindwurm", "M12S2TheLindwurm", "DMU", "FRU", "DSR" })
        {
            RunGroup(name + " semantic graph inventory", () =>
            {
                var info = BossModuleRegistry.RegisteredModules.Values.SingleOrDefault(x => x.ModuleType.Name == name);
                Check(info != null, $"semantic graph registered {name}");
                var previousLog = Service.LogHandlerDebug;
                List<string> diagnostics = [];
                Service.LogHandlerDebug = diagnostics.Add;
                try
                {
                    using var module = BossModuleRegistry.CreateModuleForTimeline(info!.PrimaryActorOID);
                    Check(module != null && module.GetType() == info.ModuleType, $"semantic graph constructs exact {name} module");
                    var g = InspectSemanticGraph(module!.StateMachine);
                    Console.WriteLine($"SEMANTIC_GRAPH {name} phases={g.Phases} states={g.States} edges={g.Edges} fingerprint={g.Fingerprint ?? "INVALID"}");
                    foreach (var finding in g.Findings)
                        Console.WriteLine($"SEMANTIC_GRAPH_FINDING {name} {finding.Kind} phase={finding.Phase} state={finding.State:X8} {finding.Detail}");
                    var duplicates = diagnostics.Where(x => x.Contains("Duplicate state id", StringComparison.Ordinal)).ToArray();
                    foreach (var duplicate in duplicates)
                        Console.WriteLine($"SEMANTIC_GRAPH_AUTO_INCREMENT {name} {duplicate}");
                    Check(g.Findings.Count == 0 && g.Fingerprint != null,
                        $"semantic graph {name} has unique effective IDs, valid metadata and independent acyclic tree paths");
                    // Preserve only the already documented auto-increments from the
                    // existing six-module gate. FRU/DSR have no guessed allowance:
                    // if a native run discovers a collision, review before updating.
                    string[] allowed = name switch
                    {
                        "M09SVampFatale" => ["B0010", "D0010", "F0010", "F0020", "F0030", "F0031", "F0040", "F0080", "F0081"],
                        "M10STheXtremes" => ["10051", "400A1"],
                        _ => []
                    };
                    Check(duplicates.SequenceEqual(allowed.Select(id => $"Duplicate state id {id}, incrementing by 1")),
                        $"semantic graph {name} has no undocumented automatic state-ID adjustment");
                }
                finally { Service.LogHandlerDebug = previousLog; }
            });
        }
    }
}
