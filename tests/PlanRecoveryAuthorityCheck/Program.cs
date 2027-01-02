using BossMod;
using BossMod.Autorotation;
int pass=0,fail=0;
void Check(bool ok,string name){Console.WriteLine((ok?"PASS ":"FAIL ")+name);if(ok)++pass;else++fail;}
void Try(string name,Func<bool> assertion){try{Check(assertion(),name);}catch(Exception e){Check(false,name+" ("+e.GetBaseException().Message+")");}}
var world=new WorldState();
var actor=new Actor();
world.Party.Player=actor;
world.Actors.ById.Add(actor.InstanceID,actor);
var modules=new BossModuleManager(world);
modules.LoadedModules=[modules.ActiveModule!];
world.Actors.ById.Add(modules.ActiveModule!.PrimaryActor.InstanceID,modules.ActiveModule.PrimaryActor);
var db=new PlanDatabase();
var hints=new AIHints();
using var manager=new PlanManager(db,modules,hints,rotationSolverActive:()=>false);
var selected=new Plan();
for(int i=0;i<2;i++)selected.Modules.Add(new(typeof(ClassMCHUtility),new(),(host,_)=>new((PlanManager)host)));
var list=db.GetPlans(typeof(BossModule),Class.MCH);
list.Plans.Add(selected);list.SelectedIndex=0;
var ipc=new IPCProvider(manager);
T Read<T>(string name)=>( (Func<T>)ipc.Endpoints[name])();
T Read1<T1,T>(string name,T1 arg)=>( (Func<T1,T>)ipc.Endpoints[name])(arg);
PlanOccurrenceObservationV1.Snapshot Observe()=>manager.ObservePlanOccurrences(Guid.NewGuid(),30);
manager.Update(0,false,false);
Check(StrategyModule.Executed==2 && hints.PlanActions==2 && ReferenceEquals(hints.ForcedTarget,modules.ActiveModule.PrimaryActor),"healthy owner update generates expected plan target and module outputs");
Check(Read<bool>("Plan.IsExecutedByBossMod")&&Read<int>("Plan.MchWeaveHandoffVersion")==2&&Read<string?>("Plan.GetActive")!=null&&Read1<float,string?>("Plan.GetUpcomingActions",30)?.Contains("Tactician")==true,"healthy owner and reads preserved");
Check(Observe().Availability=="ActiveState","healthy typed occurrence available");
Check(ipc.HasPlanDerivedTimeline(manager),"healthy plan-derived timeline state preserved");
Check(Read1<bool,bool>("Plan.SetSuspended",true)&&Read<bool>("Plan.IsSuspended")&&Read1<bool,bool>("Plan.SetSuspended",false)&&!Read<bool>("Plan.IsSuspended"),"healthy manual suspend/resume unchanged");
manager.Update(0,false,false);
var events=ipc.ChangeEvents;
var executed=StrategyModule.Executed;
var disposed=StrategyModule.Disposed;
var actions=hints.PlanActions;
db.RecoveryRequired=true; // storage recovery after preceding frame, before next manager update
Check(Read<bool>("Plan.IsSuspended")&&Read<string>("Plan.GetSuspendReason").Contains("recovery",StringComparison.OrdinalIgnoreCase),"recovery status immediate without next planner frame");
Check(!Read<bool>("Plan.IsExecutedByBossMod")&&Read<int>("Plan.MchWeaveHandoffVersion")==0,"cached plan owner authority disappears immediately");
Check(Read<string?>("Plan.GetActive")==null&&Read1<float,string?>("Plan.GetUpcomingActions",30)==null,"cached plan active read absent and legacy upcoming unknown, not empty");
var recovery=Observe();
Check(recovery.Coverage=="Unavailable"&&recovery.Availability=="NoSelectedPlan"&&recovery.Plan==null&&recovery.Entries.Length==0,"typed v1 evidence unavailable without old plan identity or entries");
Check(!ipc.HasPlanDerivedTimeline(manager),"plan-derived timeline state withheld immediately during recovery");
Check(!Read1<bool,bool>("Plan.SetSuspended",false),"explicit IPC resume refused");
manager.PlanSuspended=false;
actor.InCombat=false;world.Actors.InCombatChanged.Fire(actor);
world.Client.CountdownChanged.Fire(new(null));
Check(manager.PlanSuspended,"setter and automatic resume cannot bypass recovery");
Check(ipc.ChangeEvents==events,"read-only recovery checks do not emit or mutate event queue");
manager.Update(0,false,false);
Check(manager.Planner==null&&StrategyModule.Disposed==disposed+2&&StrategyModule.Executed==executed&&hints.PlanActions==actions,"recovery transition discards cached modules without emitting new actions");
Check(hints.ForcedTarget==null,"recovery clears prior plan-owned forced target");
Check(ipc.ChangeEvents==events+1,"owner Update attempts existing no-payload change event once");
manager.Update(0,false,false);
Check(ipc.ChangeEvents==events+1&&StrategyModule.Executed==executed,"repeated blocked frames no event repetition or module execution");
Check(list.SelectedIndex==0&&ReferenceEquals(list.Plans[0],selected),"selected plan retained solely as recovery evidence");
db.RecoveryRequired=false; // even an unsupported late flag clear is not automatic reconciliation
manager.PlanSuspended=false;manager.Update(0,false,false);
Check(manager.PlanSuspended&&manager.Planner==null&&StrategyModule.Executed==executed&&ipc.ChangeEvents==events+1,"latched manager cannot resume automatically even after flag unexpectedly clears");
// A healthy empty bucket and invalid selected index should not mutate or throw in selection.
var world2=new WorldState();world2.Party.Player=new Actor();
var bmm2=new BossModuleManager(world2);var db2=new PlanDatabase();var hints2=new AIHints();
using var manager2=new PlanManager(db2,bmm2,hints2);
Try("healthy missing bucket read is nonmutating",()=>{manager2.Update(0,false,false); return db2.CreatingLookups==0;});
var list2=db2.GetPlans(typeof(BossModule),Class.MCH);list2.SelectedIndex=4;
Try("invalid healthy selected index safely unavailable",()=>{manager2.Update(0,false,false);return manager2.Planner?.Plan==null;});
// Recovery transition during first planned module: guard prevents any subsequent module.
var world3=new WorldState();world3.Party.Player=new Actor();var bmm3=new BossModuleManager(world3);var db3=new PlanDatabase();var hints3=new AIHints();
using var manager3=new PlanManager(db3,bmm3,hints3);
var list3=db3.GetPlans(typeof(BossModule),Class.MCH);list3.Plans.Add(selected);list3.SelectedIndex=0;
var ipc3=new IPCProvider(manager3);
var before3=StrategyModule.Executed;
StrategyModule.OnExecute=()=>db3.RecoveryRequired=true;
Try("recovery reentrant during module prevents remaining plan modules",()=>{manager3.Update(0,false,false);return StrategyModule.Executed==before3+1&&manager3.PlanSuspended&&manager3.Planner==null;});
StrategyModule.OnExecute=null;
// Existing encounter forced target is never cleared by recovery.
var world4=new WorldState();world4.Party.Player=new Actor();var bmm4=new BossModuleManager(world4);var db4=new PlanDatabase();var hints4=new AIHints();
var list4=db4.GetPlans(typeof(BossModule),Class.MCH);list4.Plans.Add(selected);list4.SelectedIndex=0;
using var manager4=new PlanManager(db4,bmm4,hints4);
var encounterTarget=new Actor{InstanceID=999};hints4.SetForcedTarget(encounterTarget,HintSource.Encounter);
manager4.Update(0,false,false);
db4.RecoveryRequired=true;manager4.Update(0,false,false);
Check(ReferenceEquals(hints4.ForcedTarget,encounterTarget)&&hints4.ForcedTargetSource==HintSource.Encounter,"encounter-owned target survives plan recovery");
// Recovery cleanup is the only new fanout path: all observers get at most
// one attempt even when disposal and logging fail.
var world5=new WorldState();world5.Party.Player=new Actor();var bmm5=new BossModuleManager(world5);var db5=new PlanDatabase();var hints5=new AIHints();
var list5=db5.GetPlans(typeof(BossModule),Class.MCH);list5.Plans.Add(selected);list5.SelectedIndex=0;
using var manager5=new PlanManager(db5,bmm5,hints5);
manager5.Update(0,false,false);
int firstAttempts=0;
manager5.PlannedActionsChanged+=()=>{++firstAttempts;throw new IOException("subscriber fault");};
var ipc5=new IPCProvider(manager5);
var disposals5=StrategyModule.Disposed;
db5.RecoveryRequired=true;StrategyModule.OnDispose=()=>throw new IOException("dispose fault");Service.Logger.Throw=true;
Try("recovery disposal and notification faults do not block sibling cleanup/fanout",()=>{manager5.Update(0,false,false);manager5.Update(0,false,false);return StrategyModule.Disposed==disposals5+2&&firstAttempts==1&&ipc5.ChangeEvents==1&&manager5.Planner==null;});
Service.Logger.Throw=false;StrategyModule.OnDispose=null;
// Model a lock arriving within an already-started read (no native threading claim).
var world6=new WorldState();world6.Party.Player=new Actor();world6.Actors.ById.Add(123,world6.Party.Player);var bmm6=new BossModuleManager(world6);var db6=new PlanDatabase();var hints6=new AIHints();
var list6=db6.GetPlans(typeof(BossModule),Class.MCH);list6.Plans.Add(selected);list6.SelectedIndex=0;
using var manager6=new PlanManager(db6,bmm6,hints6);var ipc6=new IPCProvider(manager6);
manager6.Update(0,false,false);
PlanExecution.OnUpcomingRead=()=>db6.RecoveryRequired=true;
var upcoming6=((Func<float,string?>)ipc6.Endpoints["Plan.GetUpcomingActions"])(30);
Check(upcoming6==null,"legacy upcoming reply becomes unknown if recovery enters during read");
PlanExecution.OnUpcomingRead=null;db6.RecoveryRequired=false;
PlanExecution.OnObservationRead=()=>db6.RecoveryRequired=true;
var occurrence6=manager6.ObservePlanOccurrences(Guid.NewGuid(),30);
Check(occurrence6.Availability=="NoSelectedPlan"&&occurrence6.Plan==null&&occurrence6.Entries.Length==0,"typed occurrence revoked if recovery enters inside capture");
PlanExecution.OnObservationRead=null;
Console.WriteLine($"RESULT {pass} passed / {fail} failed");Environment.ExitCode=fail==0?0:1;
