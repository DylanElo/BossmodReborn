using BossMod;
using BossMod.Autorotation;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;

const uint StateID = 0x50130, NextID = StateID + 1, LaterID = 0x60000;
const uint Dismantle = 2887;
var checks = 0;
void Check(string name, bool pass)
{
    if (!pass)
        throw new Exception(name);
    ++checks;
    Console.WriteLine("OCCURRENCE_CASE " + name);
}
static bool Close(float? actual, float expected) => actual.HasValue && Math.Abs(actual.Value - expected) < .001f;

var epoch = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
var session = new Guid("01000000-0000-0000-0000-000000000001");
var module = new BossModule();
var player = new Actor { InstanceID = 3, SpawnIndex = 8, Class = Class.MCH };
module.WorldState.Actors.ById[module.PrimaryActor.InstanceID] = module.PrimaryActor;
module.WorldState.Actors.ById[player.InstanceID] = player;
var builder = new StateMachineBuilder(module);
builder.SimplePhase(0, _ =>
{
    builder.CastStartMulti(StateID, new[] { Aid.TwoWayFireballStart, Aid.FourWayFireballStart }, 7f);
    builder.SimpleState(NextID, 2.6f, "Tethers");
}, "M11S public anchor");
builder.SimplePhase(1, _ => builder.SimpleState(LaterID, 55, "Later"), "Later phase");
module.StateMachine = builder.Build();
module.StateMachine.Start(epoch);
var world = module.WorldState;
var plan = new Plan("synthetic", typeof(BossModule)) { Class = Class.MCH, Level = 100, Executor = PlanExecutor.Automatic };
RotationModuleDefinition def = new()
{
    Configs = [
        new StrategyConfigTrack("Dismantle", [new("Default"), new("Use")], [new(ActionType.Spell, Dismantle)]),
        new StrategyConfigTrack("Burst", [new("Default"), new("Use")], [])
    ]
};
Plan.Entry At(uint state, float offset, float window, int option = 1, StrategyTarget target = StrategyTarget.Automatic, int targetParam = 0)
    => new(new StrategyValueTrack(option, target, targetParam)) { StateID = state, TimeSinceActivation = offset, WindowLength = window };
var disabled = At(StateID, 2, 2);
disabled.Disabled = true;
var condition = At(StateID, 5.4f, 2);
condition.ConditionType = StrategyCondition.AssignedRole;
condition.ConditionParam = 1;
plan.Modules.Add(new(typeof(ClassMCHUtility), def,
    [[disabled, At(StateID, 4.5f, 3), At(StateID, 5, 2.5f, target: StrategyTarget.Explicit, targetParam: 3),
        condition, At(LaterID, 20, 3)], [At(LaterID, 35, 20)]],
    [new StrategyValueTrack(0, StrategyTarget.Automatic, 0), new StrategyValueTrack(0, StrategyTarget.Automatic, 0)]));
var execution = new PlanExecution(module, plan);
PlanOccurrenceObservationV1.OwnerPolicySample Policy(PlanExecution exec, bool suspended = false)
    => new(exec.ObservationIdentity, world.Frame.Index, world.Frame.QPC, world.CurrentTime.Ticks,
        module.StateMachine.ObservationIdentity, module.StateMachine.ActivationSequence, module.StateMachine.TransitionSequence,
        0, player.InstanceID, player.SpawnIndex, (uint)player.Class, plan.Executor, suspended, false, false, true);
var policy = Policy(execution);
void Tick(double t)
{
    world.CurrentTime = epoch.AddSeconds(t);
    ++world.Frame.Index;
    world.Frame.QPC = (ulong)(t * world.QPF);
    module.StateMachine.Update(world.CurrentTime);
    policy = Policy(execution);
}
PlanOccurrenceObservationV1.Snapshot Capture(float horizon = 150, bool suspended = false)
    => PlanOccurrenceObservationV1.Capture(session, world, module, execution, suspended, 0, player, policy, horizon);
PlanOccurrenceObservationV1.EntryObservation Entry(PlanOccurrenceObservationV1.Snapshot s, int ordinal)
    => s.Entries.Single(r => r.Key.TrackOrdinal == 0 && r.Key.AuthoredEntryOrdinal == ordinal);
(string, Guid, Guid, ulong, int, ulong, int, uint, PlanOccurrenceObservationV1.EntryKey) Key(
    PlanOccurrenceObservationV1.Snapshot s, PlanOccurrenceObservationV1.EntryObservation e)
    => (s.ProviderSession.ToString(), s.Plan!.ExecutionIdentity, s.State!.StateMachineIdentity, s.State.ActivationSequence,
        s.Player!.Slot, s.Player.InstanceID, s.Player.SpawnIndex, s.Player.ClassJob, e.Key);

var options = new JsonSerializerOptions { IncludeFields = true, WriteIndented = false,
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, Converters = { new JsonStringEnumConverter() } };
string Wire(PlanOccurrenceObservationV1.Snapshot s) => JsonSerializer.Serialize(s, options);
var fixtures = new Dictionary<string, string>();
void Save(string name, PlanOccurrenceObservationV1.Snapshot s) => fixtures[name] = Wire(s);

Tick(4);
var forecast = Capture();
Check("schema, session, timestamps and clock", forecast.SchemaVersion == 1 && forecast.ProviderSession == session
    && forecast.ObservationTick == world.Frame.Index && forecast.FrameQpc == world.Frame.QPC
    && forecast.QpcFrequency == world.QPF && forecast.WorldFrameTimestampTicks == world.CurrentTime.Ticks);
Check("current actor identity and module actor evidence separated", forecast.Player is { Slot: 0, InstanceID: 3, SpawnIndex: 8 }
    && forecast.State is { ModulePrimaryActorInstanceID: 1, PrimaryActorPresentInWorld: true });
Check("policy sampled, nonauthoritative", forecast.Plan is { OwnerAuthority: "Unnegotiated", OwnerPolicyStatus: "CurrentPlannerPolicySample",
    ObservedRoutingPolicy: { GenericBossModPolicy: false, NativeRangedPolicy: true } });
Check("valid scope and source ordinal (disabled former row does not compact ordinal)", forecast.Availability == "ActiveState"
    && forecast.Coverage == "ReadableEntriesWithinHorizon" && forecast.Entries.All(e => e.Key.AuthoredEntryOrdinal != 0 || e.Key.TrackOrdinal == 1));
var one = Entry(forecast,1);
var two = Entry(forecast,2);
Check("distinct overlapping same action id, source anchor preserved", one.Key != two.Key && one.ActionID == two.ActionID
    && one.SourceStateID == StateID && Close(one.SourceOffsetSeconds,4.5f) && Close(one.SourceWindowSeconds,3)
    && one.Stage == "NominalForecast" && two.Stage == "NominalForecast");
Check("authored target explicitly unknown resolution even when actor exists", two.AuthoredTarget == 1 && two.AuthoredTargetParam == 3
    && two.TargetProvenance == "AuthoredStrategyOnly" && two.TargetAvailability == "Unknown");
Check("nominal vs later-phase legacy heuristic separate", Entry(forecast,4) is { LaterPhaseEstimate:true, Stage:"LaterPhaseForecast" } future
    && future.LegacyForecastActivationIn < future.NominalActivationIn && future.ActionID == Dismantle);
var marker = forecast.Entries.Single(e=>e.MarkerOnly);
Check("burst marker is clearly not an action", marker.ActionID == 0 && marker.ActionType == 0 && marker.Stage == "LaterPhaseForecast");
Check("same frame repeat byte-identical wire", Wire(forecast) == Wire(Capture()));
var keyOne = Key(forecast,one);
var keyTwo = Key(forecast,two);
Save("01-forecast.json",forecast);

// Legacy producer's exact enumerable remains untouched and all exposed readable/matching rows carry its forecast values.
var legacy = execution.GetUpcomingPlannedActions(world,0,150);
Check("legacy owned provider shape and timing retained", legacy.Count == forecast.Entries.Count(e=>e.ConditionMatchesAtObservation)
    && legacy.All(l => forecast.Entries.Any(e=>e.ConditionMatchesAtObservation && e.ActionID == l.ActionId
        && e.TrackName == l.TrackName && e.OptionName == l.OptionName
        && Close(e.LegacyForecastActivationIn,l.ActivationIn) && Close(e.LegacyForecastWindowEndIn,l.WindowEndIn)
        && e.AuthoredTarget == l.Target && e.AuthoredTargetParam == l.TargetParam)));
var legacyJson = JsonSerializer.Serialize(legacy,options);
using (var doc=JsonDocument.Parse(legacyJson))
{
    var names=doc.RootElement[0].EnumerateObject().Select(p=>p.Name).ToArray();
    Check("old nine-field wire shape unchanged", names.SequenceEqual(new[]
        { "ModuleType","TrackName","OptionName","ActionType","ActionId","ActivationIn","WindowEndIn","Target","TargetParam" }));
}
fixtures["00-legacy.json"] = legacyJson;

Tick(5.5);
var active = Capture();
Check("actual latest-window-wins selection, overlap and condition not active",
    Entry(active,1).Stage == "CurrentWindowNotSelected" && Entry(active,2).Stage == "SelectedActive"
    && Entry(active,3).Stage == "CurrentWindowConditionNotMet" && !Entry(active,3).ConditionMatchesAtObservation);
Check("observer selected row is native planner selected value", execution.ActiveEntryValue(0,0,world,0) is StrategyValueTrack
    { Target: StrategyTarget.Explicit, TargetParam: 3 });
Check("forecast and active share same occurrence", Key(active,Entry(active,1)) == keyOne && Key(active,Entry(active,2)) == keyTwo);
Save("02-active.json",active);

Tick(7);
var at = Capture();
var transition = at.State!.TransitionSequence;
Check("nominal clock clamped but currently selected active row remains", at.Plan!.PlanClockClamped == true
    && at.State.CurrentStateOverdue == true && Entry(at,2).Stage == "SelectedActive" && Close(Entry(at,2).NominalWindowEndIn,.5f));
Tick(22);
var overdue = Capture();
Check("actual cast-start overrun preserves occurrence and exposes measured 22s, not renewed actual deadline",
    overdue.State is { ObservedElapsedSeconds:22, CurrentStateOverdue:true } && overdue.State.TransitionSequence == transition
    && Key(overdue,Entry(overdue,2)) == keyTwo && Close(overdue.Plan!.VirtualTimeSeconds,7)
    && Close(Entry(overdue,2).NominalWindowEndIn,.5f));
Check("V1 timeline forecast remains unknown while native plan selection active", TimelineObservationV1.Capture(session,world,module,0,60).NominalForecast
    is { CurrentStateOverdue:true, StopReason:"CurrentStateOverdue" } && Entry(overdue,2).Stage == "SelectedActive");
Save("03-overdue.json",overdue);

module.PrimaryActor.CastInfo = new() { Action = new(ActionType.Spell,(uint)Aid.TwoWayFireballStart) };
Tick(22.1);
var late = Capture();
Check("real late observed transition isn't a new occurrence", late.State!.StateID == NextID && late.State.TransitionSequence == transition+1
    && Entry(late,2).Stage == "SelectedActive" && Key(late,Entry(late,2)) == keyTwo
    && Close(Entry(late,2).NominalWindowEndIn,.5f));
Save("04-late-transition.json",late);
Tick(22.7);
var expired = Capture();
Check("legitimate virtual expiration after actual transition", expired.Entries.All(e=>e.Key.TrackOrdinal!=0||e.Key.AuthoredEntryOrdinal>=4)
    && execution.ActiveEntryValue(0,0,world,0)==null);
Check("lookahead bounded, hidden/future row not mistaken for absent plan", Capture(float.NaN) is { LookAheadSeconds:0, Availability:"ActiveState", Entries.Length:0 }
    && Capture(9999).LookAheadSeconds==PlanOccurrenceObservationV1.MaxLookAheadSeconds);
var suspended = Capture(suspended:true);
Check("suspension explicit, not empty valid plan; preserves generation", suspended.Availability=="Suspended"
    && suspended.Entries.Length==0 && suspended.Coverage=="Unavailable" && suspended.Plan!.ExecutionIdentity==expired.Plan!.ExecutionIdentity
    && suspended.Plan.ObservedRoutingPolicy==null);
Check("resume same plan and pull is not a new occurrence", Capture().Plan!.ExecutionIdentity==expired.Plan!.ExecutionIdentity);
Save("05-suspended.json",suspended);
var noPlan = PlanOccurrenceObservationV1.Capture(session,world,module,null,false,0,player,null,60);
var noModule = PlanOccurrenceObservationV1.Capture(session,world,null,execution,false,0,player,policy,60);
Check("no plan / no module are disjoint typed availability", noPlan.Availability=="NoSelectedPlan" && noModule.Availability=="NoActiveModule"
    && noPlan.Plan==null && noModule.Entries.Length==0);
Save("06-no-plan.json",noPlan);
var wrong = new BossModule { StateMachine=module.StateMachine };
Check("stale plan module mismatch fails closed",PlanOccurrenceObservationV1.Capture(session,world,wrong,execution,false,0,player,policy,60).Availability=="PlanModuleMismatch");
world.CurrentTime=world.CurrentTime.AddSeconds(.1);
var stale = Capture();
Check("unaligned frame drops current selection, old routing sample not fresh", stale.Availability=="StateTimingUnavailable"
    && stale.Entries.Length==0 && stale.Plan!.ObservedRoutingPolicy==null);
Save("07-stale.json",stale);
Tick(22.9);
var playerAbsent=PlanOccurrenceObservationV1.Capture(session,world,module,execution,false,0,null,policy,60);
Check("missing observed player is not authentic actor context",playerAbsent.Availability=="NoObservedPlayer");
player.Class=Class.BRD;
Check("plan/player mismatch is explicit",Capture().Availability=="PlanPlayerClassMismatch");
player.Class=Class.MCH;
var oldPolicy=policy;
player.SpawnIndex++;
Check("same actor id but different spawn does not reuse policy",Capture().Plan!.ObservedRoutingPolicy==null);
player.SpawnIndex--;
plan.Executor=PlanExecutor.RotationSolver;
Check("configured owner changed after actual sample invalidates prior policy",Capture().Plan!.ObservedRoutingPolicy==null);
plan.Executor=PlanExecutor.Automatic;
policy=Policy(execution,true);
Check("resume from a suspended policy sample cannot claim current active policy",Capture().Plan!.ObservedRoutingPolicy==null);
policy=oldPolicy;
policy=policy with { DutyRecorder=true };
Check("recorded duty playback policy remains explicitly not execution authority",Capture().Plan is { OwnerAuthority:"Unnegotiated",ObservedRoutingPolicy.DutyRecorder:true });
policy=oldPolicy;
var frequency=world.QPF; world.QPF=0;
Check("missing source clock cannot claim current plan timing or policy",Capture() is { Availability:"ClockUnavailable",Entries.Length:0,Plan.ObservedRoutingPolicy:null });
world.QPF=frequency;

var originalId=execution.ObservationIdentity;
module.StateMachine.Reset();
module.PrimaryActor.CastInfo=null;
module.StateMachine.Start(epoch.AddSeconds(30));
Tick(35.5);
var newPull=Capture();
Check("actual new activation changes scope despite same authored key",newPull.State!.ActivationSequence!=overdue.State!.ActivationSequence
    && newPull.Plan!.ExecutionIdentity==originalId && Entry(newPull,2).Key==two.Key && Key(newPull,Entry(newPull,2))!=keyTwo);
var newExecution=new PlanExecution(module,plan);
var replaced=PlanOccurrenceObservationV1.Capture(session,world,module,newExecution,false,0,player,policy,60);
Check("replacement execution same plan data gets distinct generation, previous policy not reusable",
    replaced.Plan!.ExecutionIdentity!=originalId && Entry(replaced,2).Key==two.Key && replaced.Plan!.ObservedRoutingPolicy==null);
Check("provider reload distinguishes scope even same execution",PlanOccurrenceObservationV1.Capture(Guid.NewGuid(),world,module,execution,false,0,player,policy,60).ProviderSession!=session);

// Unknown state ID cannot assert current selection even if StateMachine frame is aligned.
var actualState=module.StateMachine.ActiveState;
module.StateMachine.ActiveState=new StateMachine.State { ID=999, Duration=1 };
Tick(35.6);
Check("unrecognized real state returns typed plan timing unavailable instead of throwing",Capture().Availability=="PlanTimingUnavailable");
module.StateMachine.ActiveState=actualState;

// Prepulled entry is explicitly distinct from observed active state.
var prePlan=new Plan("prepull",typeof(BossModule)){Class=Class.MCH,Level=100};
prePlan.Modules.Add(new(typeof(ClassMCHUtility),def,
    [[At(StateID,-4,3)],[]],[new StrategyValueTrack(0,StrategyTarget.Automatic,0),new StrategyValueTrack(0,StrategyTarget.Automatic,0)]));
module.StateMachine.Reset(); world.Client.CountdownRemaining=2;
var preExec=new PlanExecution(module,prePlan);
var pre=PlanOccurrenceObservationV1.Capture(session,world,module,preExec,false,0,player,null,60);
Check("valid countdown uses distinct prepull stage, no active state claim",pre.Availability=="Prepull"
    && pre.Entries.Single().Stage=="SelectedPrepull" && pre.State!.StateID==null);
Save("08-prepull.json",pre);
world.Client.CountdownRemaining=null;
Check("no active state and no countdown distinct",PlanOccurrenceObservationV1.Capture(session,world,module,preExec,false,0,player,null,60).Availability=="InactiveStateMachine");

// Bounded snapshot, invalid timings explicit and JSON has no named nonfinite numeric fields.
module.StateMachine.Start(epoch.AddSeconds(40)); Tick(40);
var malformed=new Plan("malformed timings",typeof(BossModule)){Class=Class.MCH};
malformed.Modules.Add(new(typeof(ClassMCHUtility),def,
    [[At(StateID,float.NaN,3)],[]],[new StrategyValueTrack(0,StrategyTarget.Automatic,0),new StrategyValueTrack(0,StrategyTarget.Automatic,0)]));
var malformedExec=new PlanExecution(module,malformed);
var unknown=PlanOccurrenceObservationV1.Capture(session,world,module,malformedExec,false,0,player,null,60);
Check("unknown timing explicit, no NaN/Infinity fields",unknown.Entries.Single() is { Stage:"UnknownTiming", NominalActivationIn:null,
    NominalWindowEndIn:null, SourceOffsetSeconds:null } && !Wire(unknown).Contains("NaN"));
var manyPlan=new Plan("large",typeof(BossModule)){Class=Class.MCH};
manyPlan.Modules.Add(new(typeof(ClassMCHUtility),def,
    [Enumerable.Range(0,PlanOccurrenceObservationV1.MaxEntries+1).Select(_=>At(StateID,0,3)).ToList(),[]],
    [new StrategyValueTrack(0,StrategyTarget.Automatic,0),new StrategyValueTrack(0,StrategyTarget.Automatic,0)]));
var manyExec=new PlanExecution(module,manyPlan);
var many=PlanOccurrenceObservationV1.Capture(session,world,module,manyExec,false,0,player,null,60);
Check("truncation explicit; no silent complete-coverage claim",many.Truncated && many.Entries.Length==PlanOccurrenceObservationV1.MaxEntries && many.Coverage=="Truncated");

// Existing wire examples and checks remain unchanged. These direct PlanExecution
// controls prove explicit Unassigned is a valid authored role, not an unconditional
// fallback when slot/content identity or condition input is invalid.
var roles = Service.Config.Get<PartyRolesConfig>();
world.Party.Members.Clear();
world.Party.Members.Add(new(){ContentId=42});
world.Party.Members.Add(new(){ContentId=0});
void RoleCase(string name, StrategyCondition type,int param,int slot,bool expect)
{
    var conditioned=new Plan("role boundary",typeof(BossModule)){Class=Class.MCH,Level=100};
    var row=At(StateID,0,3);
    row.ConditionType=type; row.ConditionParam=param;
    conditioned.Modules.Add(new(typeof(ClassMCHUtility),def,[[row],[]],
        [new StrategyValueTrack(0,StrategyTarget.Automatic,0),new StrategyValueTrack(0,StrategyTarget.Automatic,0)]));
    var exec=new PlanExecution(module,conditioned);
    var obs=PlanOccurrenceObservationV1.Capture(session,world,module,exec,false,slot,player,null,60);
    var entry=obs.Entries.Single();
    Check(name, (exec.ActiveEntryValue(0,0,world,slot)!=null)==expect
        && (exec.GetUpcomingPlannedActions(world,slot,60).Count==1)==expect
        && entry.ConditionMatchesAtObservation==expect
        && entry.Stage==(expect?"SelectedActive":"CurrentWindowConditionNotMet"));
}
Check("exact role ABI", Enum.GetNames<PartyRolesConfig.Assignment>().SequenceEqual(
    new[]{"MT","OT","H1","H2","M1","M2","R1","R2","Unassigned"}) && (int)PartyRolesConfig.Assignment.Unassigned==8);
RoleCase("explicit Unassigned with real member missing assignment",StrategyCondition.AssignedRole,8,0,true);
RoleCase("explicit Unassigned with zero content ID",StrategyCondition.AssignedRole,8,1,false);
RoleCase("explicit Unassigned with negative slot",StrategyCondition.AssignedRole,8,-1,false);
RoleCase("explicit Unassigned with missing slot",StrategyCondition.AssignedRole,8,2,false);
roles.Assignments[42]=PartyRolesConfig.Assignment.R2;
RoleCase("explicit Unassigned does not match assigned role",StrategyCondition.AssignedRole,8,0,false);
RoleCase("valid R2 selects",StrategyCondition.AssignedRole,7,0,true);
RoleCase("valid nonmatching MT excludes",StrategyCondition.AssignedRole,0,0,false);
RoleCase("negative role excludes",StrategyCondition.AssignedRole,-1,0,false);
RoleCase("role above Unassigned excludes",StrategyCondition.AssignedRole,9,0,false);
RoleCase("unsupported condition excludes",(StrategyCondition)99,0,0,false);
RoleCase("unconditioned remains valid",StrategyCondition.None,0,0,true);
roles.Assignments[42]=PartyRolesConfig.Assignment.Unassigned;
RoleCase("explicitly unassigned real member selects",StrategyCondition.AssignedRole,8,0,true);

// Test fixture payloads are exact linked producer JSON; random identity is intentionally not rewritten.
foreach (var (name,json) in fixtures.Where(x=>x.Key!="00-legacy.json"))
{
    var decoded=JsonSerializer.Deserialize<PlanOccurrenceObservationV1.Snapshot>(json,options)!;
    Check("wire round trip "+name,Wire(decoded)==json);
}
if (args.Length==2 && args[0]=="--write-wire")
{
    Directory.CreateDirectory(args[1]);
    foreach (var (name,json) in fixtures)
        File.WriteAllText(Path.Combine(args[1],name),json);
}
if (args.Length==2 && args[0]=="--check-wire")
{
    var names=Directory.GetFiles(args[1],"*.json").Select(Path.GetFileName).Order().ToArray();
    Check("versioned fixture file coverage", names.SequenceEqual(fixtures.Keys.Order()));
    foreach (var (name,json) in fixtures)
    {
        var expected=JsonNode.Parse(File.ReadAllText(Path.Combine(args[1],name)))!;
        var actual=JsonNode.Parse(json)!;
        // Random producer execution/state-machine GUIDs differ between runs. These two
        // identity fields alone are normalized; context relationships are tested above.
        NormalizeIdentity(expected);
        NormalizeIdentity(actual);
        Check("frozen exact wire "+name,JsonNode.DeepEquals(expected,actual));
    }
}
Console.WriteLine($"PASS {checks} plan occurrence source and exact wire assertions");

static void NormalizeIdentity(JsonNode node)
{
    if (node is JsonObject obj)
    {
        foreach (var (key,value) in obj.ToArray())
        {
            if (key is "ExecutionIdentity" or "StateMachineIdentity")
                obj[key]="00000000-0000-0000-0000-000000000001";
            else if (value!=null)
                NormalizeIdentity(value);
        }
    }
    else if (node is JsonArray arr)
    {
        foreach (var value in arr)
            if (value!=null)
                NormalizeIdentity(value);
    }
}

enum Aid : uint { TwoWayFireballStart=47037, FourWayFireballStart=46170 }
