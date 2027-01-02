using System.Text.Json;
using BossMod;
using BossMod.Autorotation;

static class Program
{
    static int pass,fail;
    static void Check(bool ok,string label){Console.WriteLine((ok?"PASS ":"FAIL ")+label);if(ok)++pass;else++fail;}
    static string Encounter=>typeof(EncounterStub).FullName!;
    static uint Job=(uint)Class.MCH;
    static Plan New(string guid="new-guid",string name="New")=>new(){Guid=guid,Name=name};
    static Dictionary<string,string> Snapshot(string parent)
    {
        return Directory.EnumerateFileSystemEntries(parent,"*",SearchOption.AllDirectories).ToDictionary(
            p=>Path.GetRelativePath(parent,p), p=>Directory.Exists(p)?"<directory>":Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p))));
    }
    static bool Same(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(kv=>b.TryGetValue(kv.Key,out var v)&&v==kv.Value);
    static void Locked(PlanDatabase db,string mode,string parent,Plan? prior)
    {
        var before=Snapshot(parent);
        var beforeBuckets=db.Plans.Count;
        var beforeIndex=prior!=null?db.GetPlans(typeof(EncounterStub),Class.MCH).SelectedIndex:-1;
        var ipc=new IPCProvider(new PlanManager(db));
        int decodes=PlanShare.Decodes;
        var p=prior??New("plan","old");
        Check(db.RecoveryRequired&&db.GetSelectedPlan(typeof(EncounterStub),Class.MCH)==null,mode+" selected unavailable");
        Check(!db.CanModifyStoredPlan(p),mode+" no stored-plan modification admission");
        Check(db.UpdatePlan(p,New("plan","edit"))==PlanDatabase.PlanEditResult.Uncertain,mode+" edit blocked");
        Check(db.TryAddPlan(New(),true)==PlanDatabase.PlanEditResult.Uncertain,mode+" add blocked");
        Check(db.TryDeletePlan(p)==PlanDatabase.PlanEditResult.Uncertain,mode+" delete blocked");
        Check(db.TrySelectPlan(typeof(EncounterStub),Class.MCH,-1)==PlanDatabase.PlanEditResult.Uncertain,mode+" selection blocked");
        db.ModifyManifest(typeof(EncounterStub),Class.MCH);
        db.ModifyPlan(null,New("legacy"));
        db.ModifyPlan(p,null);
        db.ModifyPlan(p,New("plan","legacy edit"));
        Check(Equals(ipc.Invoke("Plan.RecoveryRequired"),true)&&ipc.Invoke("Plan.GetRecoveryReason") is string reason&&reason.Length>0,mode+" combined IPC reason");
        Check(Equals(ipc.Invoke("Plan.GetAll",Encounter,Job),"[]")&&ipc.Invoke("Plan.Get","plan")==null,mode+" no cached storage payload");
        Check(Equals(ipc.Invoke("Plan.Select",Encounter,Job,null),false)&&Equals(ipc.Invoke("Plan.Select",Encounter,Job,"plan"),false),mode+" IPC select/deselect false");
        Check(ipc.Invoke("Plan.Import","new-guid",true)==null&&PlanShare.Decodes==decodes,mode+" IPC import refuses before decode");
        Check(Equals(ipc.Invoke("Plan.Delete","plan"),false),mode+" IPC delete false");
        Check(db.Plans.Count==beforeBuckets&&(prior==null||db.GetPlans(typeof(EncounterStub),Class.MCH).SelectedIndex==beforeIndex),mode+" buckets/old selected index unchanged");
        Check(Same(before,Snapshot(parent)),mode+" all files, witnesses and manifest unchanged");
    }
    static void Run(string mode)
    {
        var dir=Directory.CreateTempSubdirectory("combined-recovery-");
        try
        {
            var store=Path.Combine(dir.FullName,"plans");
            var manifest=store+".manifest.json";
            var mpath=manifest+".membership-journal";
            var path=Path.Combine(store,"plan.json");
            if(mode!="sibling-missing-store")
            {
                Directory.CreateDirectory(store);
                PlanConverter.Schema.Save(new(path),w=>JsonSerializer.Serialize(w,New("plan","old"),Serialization.BuildSerializationOptions()));
                File.WriteAllText(manifest,JsonSerializer.Serialize(new{version=0,payload=new Dictionary<string,object>{[Encounter]=new Dictionary<string,object>{["MCH"]=new{SelectedIndex=0,Plans=new[]{"plan"}}}}}));
            }
            if(mode is "edit-startup" or "both")
                File.WriteAllText(path+".edit-journal","partial edit marker");
            if(mode=="edit-dir")
                Directory.CreateDirectory(path+".edit-journal");
            if(mode=="edit-uppercase")
                File.WriteAllText(path+".EDIT-JOURNAL","uppercase partial marker");
            if(mode is "membership-startup" or "both" or "sibling-missing-store")
                File.WriteAllText(mpath,"partial membership marker");
            if(mode=="membership-dir")
                Directory.CreateDirectory(mpath);
            var beforeOpen=Snapshot(dir.FullName);
            var db=new PlanDatabase(store,
                (staged,primary,rollback)=>{
                    File.Move(primary,rollback);File.WriteAllText(primary,"foreign");throw new IOException("uncertain edit publication");
                },
                (staged,primary,rollback)=>{
                    File.Replace(staged,primary,rollback);throw new IOException("uncertain membership publication");
                });
            if(mode.StartsWith("live",StringComparison.Ordinal))
            {
                var selected=db.GetSelectedPlan(typeof(EncounterStub),Class.MCH)!;
                Check(selected!=null,mode+" selected initially available");
                var outcome=mode=="live-edit"?db.UpdatePlan(selected!,New("plan","edit")):db.TrySelectPlan(typeof(EncounterStub),Class.MCH,-1);
                Check(outcome==PlanDatabase.PlanEditResult.Uncertain,mode+" reached uncertain publication");
                Locked(db,mode,dir.FullName,selected);
                var beforeReload=Snapshot(dir.FullName);
                var reopened=new PlanDatabase(store);
                Check(Same(beforeReload,Snapshot(dir.FullName))&&reopened.Plans.Count==0,mode+" reopen no load/write");
                Locked(reopened,mode+" restart",dir.FullName,null);
            }
            else
            {
                Check(Same(beforeOpen,Snapshot(dir.FullName))&&db.Plans.Count==0,mode+" startup neither creates nor modifies store");
                Locked(db,mode,dir.FullName,null);
            }
        }catch(Exception ex){Check(false,mode+" unexpected "+ex.GetBaseException());}
        finally{dir.Delete(true);}
    }
    static void Healthy()
    {
        var dir=Directory.CreateTempSubdirectory("combined-healthy-");
        try
        {
            var store=Path.Combine(dir.FullName,"plans");
            var db=new PlanDatabase(store);
            Check(!db.RecoveryRequired&&db.GetSelectedPlan(typeof(EncounterStub),Class.MCH)==null&&db.Plans.Count==0,"healthy missing selection nonmutating");
            var p=New("one");
            Check(db.TryAddPlan(p,true)==PlanDatabase.PlanEditResult.Committed&&ReferenceEquals(db.GetSelectedPlan(typeof(EncounterStub),Class.MCH),p),"healthy selected add");
            var list=db.GetPlans(typeof(EncounterStub),Class.MCH);
            list.SelectedIndex=42;
            Check(db.GetSelectedPlan(typeof(EncounterStub),Class.MCH)==null,"healthy invalid selection no exception");
            list.SelectedIndex=0;
            var modified=New("one","edit");
            Check(db.UpdatePlan(p,modified)==PlanDatabase.PlanEditResult.Committed&&ReferenceEquals(db.GetSelectedPlan(typeof(EncounterStub),Class.MCH),modified),"healthy edit updates selected identity");
            Check(db.TrySelectPlan(typeof(EncounterStub),Class.MCH,-1)==PlanDatabase.PlanEditResult.Committed&&db.GetSelectedPlan(typeof(EncounterStub),Class.MCH)==null,"healthy deselect");
            Check(db.TrySelectPlan(typeof(EncounterStub),Class.MCH,0)==PlanDatabase.PlanEditResult.Committed&&ReferenceEquals(db.GetSelectedPlan(typeof(EncounterStub),Class.MCH),modified),"healthy reselect");
            Check(db.TryDeletePlan(modified)==PlanDatabase.PlanEditResult.Committed&&db.GetSelectedPlan(typeof(EncounterStub),Class.MCH)==null,"healthy delete");
        }catch(Exception ex){Check(false,"healthy unexpected "+ex.GetBaseException());}
        finally{dir.Delete(true);}
    }
    static void Main()
    {
        Healthy();
        foreach(var mode in new[]{"edit-startup","edit-dir","edit-uppercase","membership-startup","membership-dir","both","sibling-missing-store","live-edit","live-membership"})
            Run(mode);
        Console.WriteLine($"RESULT {pass} passed / {fail} failed");
        Environment.ExitCode=fail==0?0:1;
    }
}
