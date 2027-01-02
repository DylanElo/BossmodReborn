using BossMod;
if (args.Length>1 || (args.Length==1 && args[0]!="--unresolved-diagnostics")) {
 Console.Error.WriteLine("Usage: PhaseTransitionEvidenceCheck [--unresolved-diagnostics]");
 return 2;
}
var diagnostic=args.Length==1;
var pass=0;var fail=0;var unresolved=0;var changedDiagnostics=0;
void Check(string text,bool result){Console.WriteLine((result?"PASS ":"FAIL ")+text);if(result)++pass;else ++fail;}
void Red(string text,bool reproduced){if(!diagnostic)return;Console.WriteLine((reproduced?"EXPECTED-RED ":"CHANGED-DIAGNOSTIC ")+text);if(reproduced)++unresolved;else ++changedDiagnostics;}
Actor A(ulong id,uint oid,bool dead=false,bool destroyed=false)=>new(){InstanceID=id,OID=oid,IsDead=dead,IsDestroyed=destroyed};
(FRUSim m,WorldState w,Actor primary,Actor p2) SetupFRU(){
 var w=new WorldState();var primary=A(1,0x459B);var p2=A(2,0x459F);w.Actors.Actors.AddRange([primary,p2]);
 var m=new FRUSim(w,primary);m.Update(); primary.IsDead=true;w.CurrentTime=w.CurrentTime.AddSeconds(1);m.Update();return(m,w,primary,p2);
}
void Step(BossModule m,WorldState w){w.CurrentTime=w.CurrentTime.AddSeconds(1);m.Update();}
{
 var(m,w,primary,p2)=SetupFRU();
 Check("phase 1->2 binds the observed P2 actor after update",m.StateMachine.ActivePhaseIndex==1&&ReferenceEquals(m.BossP2(),p2));
 p2.IsDestroyed=true;Step(m,w);
 Check("P2 destruction enters Phase34 without skipping to P5 or inactive before actor binding",m.StateMachine.ActivePhaseIndex==2&&m.StateMachine.ActiveState!=null);
}
{
 var(m,w,primary,p2)=SetupFRU();
 // Enter via IceVeil to leave P2 actor retained and delay destruction by one frame.
 var veil=A(3,0x45A5); w.Actors.Actors.Add(veil);Step(m,w);veil.IsDead=true;Step(m,w);
 Check("IceVeil death enters Phase34; absent P3/P4 still in phase",m.StateMachine.ActivePhaseIndex==2);
 var p3=A(4,0x45A7);w.Actors.Actors.Add(p3);Step(m,w);
 Check("delayed P3 spawn binds its real identity",ReferenceEquals(p3,m.BossP3()));
 p2.IsDestroyed=true;p3.IsDestroyed=true;
 var p4a=A(5,0x45AB,dead:true);w.Actors.Actors.Add(p4a);Step(m,w);
 Check("one observed terminal P4 actor cannot imply the absent counterpart is dead",m.StateMachine.ActivePhaseIndex==2);
 var p4b=A(6,0x45A9);w.Actors.Actors.Add(p4b);Step(m,w);
 Check("other P4 actor delayed spawn is observed before phase completion",m.StateMachine.ActivePhaseIndex==2&&ReferenceEquals(m.BossP4Usurper(),p4b));
 p4b.HPMP=(1,100);Step(m,w);
 Check("confirmed P4 pair terminal (HP 1 included) enters P5, not inactive",m.StateMachine.ActivePhaseIndex==3);
 var p5=A(7,0x45AF);w.Actors.Actors.Add(p5);Step(m,w);
 Check("delayed P5 spawn is bound without ending the encounter",m.StateMachine.ActivePhaseIndex==3&&ReferenceEquals(m.BossP5(),p5));
 var beforeP5Death=m.StateMachine.ActivePhaseIndex==3&&m.StateMachine.ActiveState!=null&&ReferenceEquals(m.BossP5(),p5);
 var beforeSequence=m.StateMachine.TransitionSequence;
 p5.IsDead=true;Step(m,w);
 Check("observed dead P5 completes the phase machine",beforeP5Death&&m.StateMachine.ActiveState==null&&m.StateMachine.TransitionSequence>beforeSequence);
}
{
 var(m,w,primary,p2)=SetupFRU();primary.IsDead=false;Step(m,w);
 Check("prior primary resurrection/reset path is preserved",m.StateMachine.ActiveState==null);
 var fresh=A(101,0x459B);var m2=new FRUSim(new WorldState(),fresh);m2.Update();
 Check("fresh module generation has empty phase cache",m2.BossP2()==null&&m2.StateMachine.ActivationSequence==1&&m2.StateMachine.ObservationIdentity!=m.StateMachine.ObservationIdentity);
}
{
 var w=new WorldState();var primary=A(1,0x4C30); var prior=A(2,0x482B);var p4=A(3,0x482B);w.Actors.Actors.AddRange([primary,prior,p4]);
 var m=new DMUSim(w,primary);m.BindPhase(3);
 if(diagnostic){
  bool first=ReferenceEquals(m.KefkaP4(),prior);w.Actors.Actors.Remove(prior);prior.IsDestroyed=true;m.BindPhase(3);
  Red("same OID P3/P4 actors coexist; first bind pins old actor even after removal and new actor survives",first&&ReferenceEquals(m.KefkaP4(),prior)&&!p4.IsDeadOrDestroyed);
 }
 var w2=new WorldState();var m2=new DMUSim(w2,primary);m2.BindPhase(3);Check("unambiguous missing P4 actor stays unbound",m2.KefkaP4()==null);
 w2.Actors.Actors.Add(p4);m2.BindPhase(3);Check("unambiguous delayed P4 spawn binds next module update",ReferenceEquals(m2.KefkaP4(),p4));
}
(BossModule module,TimelineObservationV1.Snapshot snap,StateMachine.State state) Transition(string mode){
 var ws=new WorldState();var actor=A(100,0x459B);ws.Actors.Actors.Add(actor);var module=new BossModule(ws,actor);var b=new Builder(module);
 var s=mode switch{
 "condition"=>b.Condition(100,2,()=>true,maxOverdue:1).Raw,
 "overdue"=>b.Condition(100,2,()=>false,maxOverdue:1).Raw,
 "missing"=>b.ComponentCondition<MarkerComponent>(100,2,c=>true).Raw,
 "timeout"=>b.Timeout(100,3).Raw,
 "unexpected"=>b.ActorCastStart(100,()=>actor,DummyAid.Expected,2).Raw,
 "expected"=>b.ActorCastStart(100,()=>actor,DummyAid.Expected,2).Raw,
 _=>b.ActorCastEnd(100,()=>null,3).Raw,
 };
 if(mode is "expected" or "unexpected")actor.CastInfo=new(){Action=((uint)(mode=="expected"?DummyAid.Expected:DummyAid.Wrong),"Spell",1)};
 var next=new StateMachine.State{ID=101,Duration=10,Name="next",EndHint=StateMachine.StateHint.DowntimeStart};
 s.NextStates=[next];module.StateMachine=new StateMachine([new(s,"p")]);module.StateMachine.Start(ws.CurrentTime);ws.CurrentTime=ws.CurrentTime.AddSeconds(3);module.StateMachine.Update(ws.CurrentTime);
 return(module,TimelineObservationV1.Capture(Guid.NewGuid(),ws,module,actor.InstanceID,20),next);
}
var good=Transition("condition");
Check("expected condition transitions to fresh state with authored forecast",good.module.Errors.Count==0&&good.snap.Module?.StateID==101&&good.snap.NominalForecast?.States[0].EstimatedEndsIn==10);
if(diagnostic)foreach(var mode in new[]{"overdue","missing","unexpected","timeout","absent-cast-end"}){
 var t=Transition(mode);
 var s=t.snap;
 bool same=s.Module?.StateID==101&&s.Module?.StateFrameAligned==true&&s.Module?.TransitionSequence==good.snap.Module?.TransitionSequence&&s.NominalForecast?.States[0].Timing=="AuthoredEstimate"&&s.NominalForecast.States[0].EstimatedEndsIn==10&&s.NominalForecast.StopReason==good.snap.NominalForecast?.StopReason;
 Red(mode+" obtains same fresh nominal anchor without observed transition-confidence field",same);
 Console.WriteLine($"  {mode}: errors={t.module.Errors.Count}, state={s.Module?.StateID}, forecast={s.NominalForecast?.StopReason} next={s.NominalForecast?.States[0].EstimatedEndsIn}");
}
var exp=Transition("expected");Check("matching cast transition remains healthy",exp.module.Errors.Count==0&&exp.snap.Module?.StateID==101&&exp.snap.NominalForecast?.States[0].EstimatedEndsIn==10);
Console.WriteLine($"PHASE_SOURCE_CONTROLS {pass}/15 passed; {fail} failed; source-fixture only");
if(diagnostic){
 Console.WriteLine($"UNRESOLVED_DIAGNOSTICS {unresolved}/6 reproduced; {changedDiagnostics} changed; not repaired or release evidence");
 return fail==0&&pass==15&&unresolved==6&&changedDiagnostics==0?1:2;
}
return pass==15&&fail==0?0:1;
enum DummyAid:uint{Expected=1,Wrong=2}
