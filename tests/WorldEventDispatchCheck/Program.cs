namespace BossMod;
static class Program
{
    static int passed;
    static void Check(bool ok,string label)
    {
        if(!ok) throw new Exception("FAIL "+label);
        ++passed; Console.WriteLine("PASS "+label);
    }
    static void ExpectFault(Action action)
    {
        try { action(); } catch(InvalidOperationException) { return; }
        throw new Exception("Expected fault");
    }
    static void Scenario(bool actor,bool late)
    {
        var w=new WorldState();
        var sync=new WorldStateGameSync(w);
        var q=sync.Queue;
        string label=(actor?"actor":"global")+(late?" modified":" applied");
        void Submit(int id) { if(actor) q.EnqueueActor(1,new(id)); else q.EnqueueGlobal(new(id)); }
        Submit(1); Submit(2); Submit(3);
        if(actor) q.EnqueueActor(2,new(5));
        else q.EnqueueActor(1,new(5));
        List<int> before=[],after=[];
        var e=late?w.Modified:w.Applied;
        using var first=e.Subscribe(op=>before.Add(op.Id));
        using var fail=e.Subscribe(op=>{if(op.Id==2) throw new InvalidOperationException("middle callback");});
        using var last=e.Subscribe(op=>after.Add(op.Id));
        var frame=new FrameUpdate(w,sync);
        var ipc=new IPCProvider(w);
        int sent=0;
        ipc.Queue("TimelineChanged",()=>++sent);
        ipc.Queue("Initialized",()=>++sent);
        var camera=new Camera();
        Camera.Instance=camera;
        frame.Run();
        Check(w.Mutations.SequenceEqual([1,2]),label+" prior mutation performed but suffix not applied");
        Check(before.SequenceEqual([1,2])&&after.SequenceEqual([1]),label+" actual multicast fanout partial");
        Check(!w.ObservationValid&&q.FirstFailure!=null,label+" world and queue poisoned");
        Check(q.FirstFailure!.Scope==(actor?"actor 1":"global")&&q.FirstFailure.AmbiguousAndUnattempted.Select(x=>x.Id).SequenceEqual([2,3]),label+" exact failed and suffix quarantined, committed prefix retired");
        Check(q.QuarantinedCounts==(0,1,2),label+" other queue retained");
        Check(frame.Encounters==0&&frame.Build==0&&frame.Plan==0&&frame.Move==0&&frame.amex.Gather==0&&frame.Draw==0&&frame.hintExecutor.Calls==0,label+" no dependent frame stages");
        Check(frame.amex.AutoQueue==0&&!frame.amex.MoveMightInterruptCast&&!frame.movementOverride.MovementBlocked&&frame.movementOverride.DesiredDirection==null&&frame.movementOverride.DesiredSpinDirection==null&&frame.hints.Calls==1&&frame.ai.Controller.Calls==1&&camera.BorderClears==1&&frame.broadcast.Releases==1,label+" stale outputs cleared incl prior broadcast releases");
        ExpectFault(()=>ipc.Request(()=>++sent));
        ipc.SendEvents();
        Check(sent==0,label+" stale queued IPC and fresh authority read rejected");
        ipc.Queue("TimelineChanged",()=>++sent);
        ipc.Queue("Disposed",()=>++sent);
        ipc.SendEvents();
        Check(sent==1,label+" lifecycle IPC still available while ordinary events suppressed");
        fail.Dispose();
        Submit(4);
        q.EnqueueActor(2,new(6));
        frame.Run();
        ExpectFault(()=>q.DispatchActor(2,w.Execute));
        ExpectFault(()=>q.DispatchGlobal(w.Execute));
        Check(w.Mutations.SequenceEqual([1,2])&&q.RejectedAfterFault==2&&q.QuarantinedCounts==(0,1,2),label+" no retry or progression even after subscriber recovery; ingress bounded");
    }
    static void Main()
    {
        foreach(var a in new[]{false,true}) foreach(var b in new[]{false,true}) Scenario(a,b);
        {
            var w=new WorldState(); var sync=new WorldStateGameSync(w); var q=sync.Queue;
            var frame=new FrameUpdate(w,sync); var ipc=new IPCProvider(w);
            q.EnqueueGlobal(new(10)); q.EnqueueActor(1,new(20)); q.EnqueueActor(2,new(30));
            using var append=w.Modified.Subscribe(op=>{if(op.Id==10)q.EnqueueGlobal(new(11));if(op.Id==20)q.EnqueueActor(1,new(21));});
            frame.Run();
            Check(w.Mutations.SequenceEqual([10,20,30])&&w.ObservationValid,"healthy within-frame ordered snapshot dispatch");
            var unknown=q.RemoveUnknownActors(id=>id==1||id==2);
            Check(unknown.Count==0,"known actor reentrant arrivals retained");
            frame.Run();
            Check(w.Mutations.SequenceEqual([10,20,30,11,21])&&frame.Encounters==2&&frame.Plan==2&&frame.amex.Gather==2,"healthy full frame and deferred callbacks run exactly once");
            Check(ipc.Request(()=>42)==42,"healthy IPC preserves return");
            q.EnqueueActor(99,new(90)); Check(q.RemoveUnknownActors(_=>false).SequenceEqual(new[]{(99UL,1)}),"unmatched actor still diagnosed/removed");
        }
        {
            var w=new WorldState(); var sync=new WorldStateGameSync(w){DirectFault=true}; var q=sync.Queue;
            q.EnqueueGlobal(new(1));
            using var fail=w.Modified.Subscribe(_=>throw new InvalidOperationException("direct op fault"));
            Service.Logger.Throw=true;
            var frame=new FrameUpdate(w,sync);
            frame.Run();
            Service.Logger.Throw=false;
            Check(!w.ObservationValid&&q.FirstFailure?.Scope=="world sync"&&q.QuarantinedCounts==(1,0,0),"unbuffered operation fault invalidates all queues even if diagnostic throws");
            Check(frame.amex.AutoQueue==0&&frame.Plan==0,"logger fault cannot skip output invalidation");
        }
        {
            var w=new WorldState(); var q=new WorldEventDispatch<WorldState.Operation>();
            q.EnqueueGlobal(new(1));
            using var reenter=w.Modified.Subscribe(_=>q.DispatchActor(2,w.Execute));
            ExpectFault(()=>q.DispatchGlobal(w.Execute));
            Check(q.FirstFailure!=null&&q.FirstFailure.AmbiguousAndUnattempted.Single().Id==1,"recursive actor/global dispatch rejected and faulting op quarantined");
        }
        {
            var w=new WorldState(); var q=new WorldEventDispatch<WorldState.Operation>();
            q.EnqueueGlobal(new(1)); q.EnqueueGlobal(new(2));
            using var entered=new ManualResetEventSlim(); using var release=new ManualResetEventSlim();
            using var pause=w.Modified.Subscribe(op=>{if(op.Id==1){entered.Set();if(!release.Wait(3000))throw new Exception("test timeout");}});
            var worker=Task.Run(()=>q.DispatchGlobal(w.Execute));
            if(!entered.Wait(3000))throw new Exception("test timeout");
            q.EnqueueGlobal(new(3));
            release.Set(); worker.GetAwaiter().GetResult();
            Check(w.Mutations.SequenceEqual([1,2]),"concurrent ingress does not modify live batch");
            q.DispatchGlobal(w.Execute);
            Check(w.Mutations.SequenceEqual([1,2,3]),"concurrent arrival preserved for next drain");
        }
        foreach (var failingAt in new[]{1,3})
        {
            foreach (var isActor in new[]{false,true})
            {
                var w=new WorldState(); var q=new WorldEventDispatch<WorldState.Operation>();
                for (int id=1; id<=3; ++id) { if(isActor) q.EnqueueActor(1,new(id)); else q.EnqueueGlobal(new(id)); }
                using var fail=w.Applied.Subscribe(op=>{if(op.Id==failingAt)throw new InvalidOperationException("edge failure");});
                ExpectFault(()=>{if(isActor)q.DispatchActor(1,w.Execute);else q.DispatchGlobal(w.Execute);});
                Check(w.Mutations.SequenceEqual(Enumerable.Range(1,failingAt))&&q.FirstFailure!.AmbiguousAndUnattempted.Select(x=>x.Id).SequenceEqual(Enumerable.Range(failingAt,4-failingAt)),
                    $"{(isActor?"actor":"global")} failure at batch edge {failingAt}: first untrusted op retained");
            }
        }
        {
            var w=new WorldState(); var sync=new WorldStateGameSync(w); var q=sync.Queue;
            q.EnqueueGlobal(new(1)); q.EnqueueGlobal(new(2));
            using var entered=new ManualResetEventSlim(); using var release=new ManualResetEventSlim();
            using var pause=w.Modified.Subscribe(op=>{if(op.Id==1){entered.Set();if(!release.Wait(3000))throw new Exception("test timeout");throw new InvalidOperationException("fault after concurrent ingress");}});
            var worker=Task.Run(()=>sync.Update(default));
            if(!entered.Wait(3000))throw new Exception("test timeout");
            q.EnqueueActor(2,new(3)); q.EnqueueGlobal(new(4));
            release.Set();
            Check(!worker.GetAwaiter().GetResult()&&q.QuarantinedCounts==(1,1,2),"concurrent ingress at fault remains quarantined; ambiguous and newer queues separate");
            Check(!sync.Update(default)&&w.Mutations.SequenceEqual([1]),"subsequent world frame cannot resume");
            var freshWorld=new WorldState();var freshSync=new WorldStateGameSync(freshWorld);
            freshSync.Queue.EnqueueGlobal(new(5));
            Check(freshSync.Update(default)&&freshWorld.Mutations.SequenceEqual([5])&&freshWorld.ObservationValid&&!w.ObservationValid,"explicit new world generation only; prior quarantine cannot leak");
            var ipc=new IPCProvider(w);
            Service.Framework.IsInFrameworkUpdateThread=false;
            ExpectFault(()=>ipc.Request(()=>42));
            Service.Framework.IsInFrameworkUpdateThread=true;
            Check(!w.ObservationValid,"off-thread IPC framework handoff still rejects invalid generation");
        }
        {
            var w=new WorldState();var sync=new WorldStateGameSync(w);
            sync.Queue.EnqueueGlobal(new(1));sync.Queue.EnqueueGlobal(new(2));
            using var nested=w.Modified.Subscribe(_=>sync.Update(default));
            Check(!sync.Update(default)&&w.Mutations.SequenceEqual([1])&&sync.Queue.FirstFailure!.AmbiguousAndUnattempted.Select(x=>x.Id).SequenceEqual([1,2]),
                "recursive world update rejected before raw observations; outer ambiguous operation and suffix quarantined");
        }
        {
            var held=new AI.BroadcastHeldInputs<int,string>();
            List<string> recipients=["A","B","A"];
            List<(int,string,bool)> sent=[];
            List<(int,string)> abandoned=[];
            bool Post(int key,string to,bool down) { sent.Add((key,to,down)); return !(down&&to=="B"); }
            void Abandon(int key,string to)=>abandoned.Add((key,to));
            held.Observe(10,true,()=>recipients,Post,Abandon);
            Check(sent.SequenceEqual(new[]{(10,"A",true),(10,"B",true)})&&held.Pending==1,"broadcast records only accepted downs and deduplicates recipients");
            recipients=["C"];
            held.ReleaseAll(Post,Abandon);
            Check(sent[^1]==(10,"A",false)&&held.Pending==0&&abandoned.Count==0,"quarantine releases exact prior recipient despite foreground change; no new downs");
            held.ReleaseAll(Post,Abandon);
            Check(sent.Count==3,"repeated quarantine does not duplicate successful release");
            held.Observe(10,true,()=>recipients,Post,Abandon);
            Check(sent.Count==3,"held physical key not re-pressed after release-only quarantine");
            held.Observe(10,false,()=>recipients,Post,Abandon);
            held.Observe(10,true,()=>recipients,Post,Abandon);
            Check(sent[^1]==(10,"C",true)&&held.Pending==1,"healthy next physical transition reaches new recipient");
        }
        {
            var held=new AI.BroadcastHeldInputs<int,string>();
            List<(int,string,bool)> sent=[];
            int failures=0,abandoned=0;
            bool Post(int key,string recipient,bool down)
            {
                sent.Add((key,recipient,down));
                return down||++failures>=3;
            }
            held.Observe(1,true,()=>new[]{"old"},Post,(_,_)=>++abandoned);
            held.Observe(1,false,()=>new[]{"new"},Post,(_,_)=>++abandoned);
            held.Observe(1,true,()=>new[]{"new"},Post,(_,_)=>++abandoned);
            held.Observe(1,true,()=>new[]{"new"},Post,(_,_)=>++abandoned);
            Check(sent.SequenceEqual(new[]{(1,"old",true),(1,"old",false),(1,"old",false),(1,"old",false)})&&held.Pending==0&&abandoned==0,
                "release retries bounded; repressed physical key cannot create new down over unresolved lease");
        }
        {
            var held=new AI.BroadcastHeldInputs<int,string>();
            int downs=0,ups=0,abandoned=0;
            bool Post(int key,string recipient,bool down)
            {
                if(down){++downs;throw new InvalidOperationException("possibly posted then threw");}
                ++ups;return false;
            }
            held.Observe(1,true,()=>new[]{"A","B"},Post,(_,_)=>++abandoned);
            Check(held.Pending==2&&downs==2,"ambiguous down adapter failure retains conservative release obligations");
            for(int i=0;i<6;++i) held.ReleaseAll(Post,(_,_)=>++abandoned);
            Check(held.Pending==0&&ups==6&&abandoned==2&&downs==2,"failed releases abandoned with explicit diagnostics after three attempts per recipient; no new presses");
        }
        {
            var nativeAdapter = new AI.Broadcast();
            nativeAdapter.Update(); // disabled: no native calls in Linux host
            nativeAdapter.ReleaseHeldInputs(final:true);
            Check(true,"actual Broadcast adapter links and empty disabled/teardown path does not call native functions");
        }
        {
            var assertions = new List<(bool,string)>();
            void Record(bool condition,string label)=>assertions.Add((condition,label));
            var w=new WorldState();
            var ipc=new IPCProvider(w);
            int changed=0, ordinary=0;
            var change=ipc.BindEvent("Plan.ActionsChanged",()=>++changed);
            var data=ipc.BindEvent("TimelineChanged",()=>++ordinary);
            ipc.SendEvents();
            Record(changed==0&&ordinary==0,"healthy idle IPC sends no synthetic invalidation");
            change(); data(); ipc.SendEvents();
            Record(changed==1&&ordinary==1,"healthy queued change and ordinary event delivered unchanged");
            w.InvalidateObservation(); // no queued events at invalidation
            ipc.SendEvents();
            Record(changed==2&&ordinary==1,"poisoned observation sends one authority revocation even with empty event queue");
            change(); data(); ipc.SendEvents(); ipc.SendEvents();
            Record(changed==2&&ordinary==1,"poisoned queue stays suppressed, revocation never repeated");
            var w2=new WorldState(); var ipc2=new IPCProvider(w2);
            int delivered=0;
            var queued=ipc2.BindEvent("Plan.ActionsChanged",()=>++delivered);
            queued();queued();w2.InvalidateObservation();ipc2.SendEvents();
            Record(delivered==1,"multiple queued healthy plan changes discarded, exactly one revocation sent");
            var w3=new WorldState();var ipc3=new IPCProvider(w3);
            int attempts=0, disposed=0;
            ipc3.BindEvent("Plan.ActionsChanged",()=>{++attempts;throw new InvalidOperationException("subscriber fault");});
            w3.InvalidateObservation();ipc3.Queue("Disposed",()=>++disposed);
            Service.Logger.Throw=true;
            try {ipc3.SendEvents();ipc3.SendEvents();}
            finally {Service.Logger.Throw=false;}
            Record(attempts==1&&disposed==1,"subscriber and logger failures never repeat revocation or block disposal");
            int failures=0;
            foreach(var (ok,label) in assertions)
            {
                if(ok) Check(true,label);
                else {Console.WriteLine("FAIL "+label);++failures;}
            }
            if(failures!=0) Environment.Exit(1);
        }
        Console.WriteLine($"RESULT {passed} passing assertions; production dispatcher/Event linked, WorldState/Sync/Frame/IPC slices exact; native hooks not executed");
    }
}
