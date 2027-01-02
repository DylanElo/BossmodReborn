using BossMod;
using Dalamud.Plugin;
using E=BossMod.Environment;
int n=0,failed=0;
void Check(string label,Func<bool> check){n++;try{if(check())Console.WriteLine("PASS "+label);else{failed++;Console.WriteLine("FAIL "+label);}}catch(Exception ex){failed++;Console.WriteLine("FAIL "+label+": "+ex.Message);}}
(FakePlugin p,RotationSolverRebornModule m) Setup(byte initial=0,bool available=true,bool sub=true,bool installed=true){E.TickCount64=0;var p=new FakePlugin();p.P.IsLoaded=installed;p.Pos.Available=available;p.Pos.Value=initial;p.Event.CanSubscribe=sub;return(p,new RotationSolverRebornModule(p));}
Check("initial live rear maps correctly",()=>{var(p,m)=Setup(1);using(m){return ActualHints.Read(m)==Positional.Rear;}});
Check("event flank maps immediately",()=>{var(p,m)=Setup(1);using(m){_=ActualHints.Read(m);E.TickCount64=10;p.Pos.Value=2;p.Event.InvokeAction(2);return ActualHints.Read(m)==Positional.Flank;}});
Check("missed event reconciles at bounded interval",()=>{var(p,m)=Setup(1);using(m){_=ActualHints.Read(m);E.TickCount64=10;p.Event.LostSubscription();p.Pos.Value=2;var a=ActualHints.Read(m);E.TickCount64=100;return a==Positional.Rear&&ActualHints.Read(m)==Positional.Flank;}});
Check("same frame repeated calls do not poll repeatedly",()=>{var(p,m)=Setup(1);using(m){_=ActualHints.Read(m);int n=p.Pos.Polls;for(int i=0;i<100;i++)_=ActualHints.Read(m);return p.Pos.Polls==n;}});
Check("late provider after constructor subscribe failure",()=>{var(p,m)=Setup(0,false,false,false);using(m){if(ActualHints.Read(m)!=Positional.Any)return false;E.TickCount64=1000;p.P.IsLoaded=true;p.Pos.Available=true;p.Pos.Value=1;return ActualHints.Read(m)==Positional.Rear;}});
Check("provider loss clears stale rear before next interval",()=>{var(p,m)=Setup(1);using(m){_=ActualHints.Read(m);E.TickCount64=5;p.Pos.Available=false;return ActualHints.Read(m)==Positional.Any;}});
Check("provider reappears with flank without event",()=>{var(p,m)=Setup(1);using(m){_=ActualHints.Read(m);E.TickCount64=5;p.Pos.Available=false;_=ActualHints.Read(m);E.TickCount64=10;p.Pos.Available=true;p.Pos.Value=2;return ActualHints.Read(m)==Positional.Flank;}});
Check("failed poll clears stale rear",()=>{var(p,m)=Setup(1);using(m){_=ActualHints.Read(m);E.TickCount64=100;p.Pos.Fault=true;return ActualHints.Read(m)==Positional.Any;}});
Check("real None clears guidance",()=>{var(p,m)=Setup(1);using(m){_=ActualHints.Read(m);E.TickCount64=100;p.Pos.Value=0;return ActualHints.Read(m)==Positional.Any;}});
Check("invalid enum is Any",()=>{var(p,m)=Setup(255);using(m){return ActualHints.Read(m)==Positional.Any;}});
Check("front mapping stable",()=>{var(p,m)=Setup(3);using(m){return ActualHints.Read(m)==Positional.Front;}});
Check("nonloaded plugin does not retain stale guidance",()=>{var(p,m)=Setup(1);using(m){_=ActualHints.Read(m);E.TickCount64=1000;p.P.IsLoaded=false;return ActualHints.Read(m)==Positional.Any;}});
Check("continuous frame reads are limited to ten polls per second",()=>{
 var(p,m)=Setup(1);using(m){_=ActualHints.Read(m);int start=p.Pos.Polls;
 for(int i=1;i<=1000;i++){E.TickCount64=i;_=ActualHints.Read(m);}
 return p.Pos.Polls-start==10;}
});
Check("old event cannot restore guidance while provider is unavailable",()=>{
 var(p,m)=Setup(1);using(m){_=ActualHints.Read(m);E.TickCount64=1;p.Pos.Available=false;p.Event.InvokeAction(2);return ActualHints.Read(m)==Positional.Any;}
});
Check("recover from transient poll exception without event",()=>{
 var(p,m)=Setup(1);using(m){_=ActualHints.Read(m);E.TickCount64=100;p.Pos.Fault=true;if(ActualHints.Read(m)!=Positional.Any)return false;E.TickCount64=200;p.Pos.Fault=false;p.Pos.Value=2;return ActualHints.Read(m)==Positional.Flank;}
});
Console.WriteLine($"RESULT {n-failed} passed / {failed} failed");return failed==0?0:1;
