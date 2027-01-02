using System.Text.Json;
using BossMod;
using BossMod.Autorotation;

static class Program
{
    static int pass,fail;
    static void Check(bool ok,string label){Console.WriteLine((ok?"PASS ":"FAIL ")+label);if(ok)++pass;else++fail;}
    static string Encounter=>typeof(EncounterStub).FullName!;
    static uint Job= (uint)Class.MCH;
    static Dictionary<string,string> Snapshot(string store)
    {
        var result = Directory.EnumerateFiles(store).ToDictionary(p=>Path.GetFileName(p),p=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p))));
        result["<manifest>"]=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(store+".manifest.json")));
        return result;
    }
    static void Run(string mode,Action<PlanDatabase,IPCProvider,string> test)
    {
        var dir=Directory.CreateTempSubdirectory("plan-admission-");
        try
        {
            var store=Path.Combine(dir.FullName,"plans");Directory.CreateDirectory(store);
            var path=Path.Combine(store,"plan.json");
            PlanConverter.Schema.Save(new(path),w=>JsonSerializer.Serialize(w,new Plan{Name="old",Guid="plan"},Serialization.BuildSerializationOptions()));
            File.WriteAllText(store+".manifest.json",JsonSerializer.Serialize(new{version=0,payload=new Dictionary<string,object>{[Encounter]=new Dictionary<string,object>{["MCH"]=new{SelectedIndex=0,Plans=new[]{"plan"}}}}}));
            if(mode=="startup")
                File.WriteAllText(path+".edit-journal","partial marker");
            var db=new PlanDatabase(store,(staged,primary,rollback)=>{
                File.Move(primary,rollback);File.WriteAllText(primary,"foreign");throw new IOException("uncertain publication");
            });
            if(mode=="live")
            {
                var old=db.GetPlans(typeof(EncounterStub),Class.MCH).Plans[0];
                Check(db.UpdatePlan(old,new Plan{Guid="plan",Name="edit"})==PlanDatabase.PlanEditResult.Uncertain && db.RecoveryRequired,"live fixture reached recovery lock after edit");
            }
            test(db,new IPCProvider(new PlanManager(db)),store);
        }
        catch(Exception ex){Check(false,mode+" unexpected "+ex.GetBaseException());}
        finally{dir.Delete(true);}
    }
    static void Main()
    {
        Run("normal",(db,ipc,store)=>{
            Check(ipc.Has("Plan.RecoveryRequired")&&Equals(ipc.Invoke("Plan.RecoveryRequired"),false),"normal status explicit false");
            Check(ipc.Has("Plan.GetRecoveryReason")&&Equals(ipc.Invoke("Plan.GetRecoveryReason"),""),"normal recovery reason is empty");
            Check(((string?)ipc.Invoke("Plan.GetAll",Encounter,Job))?.Contains("old")==true&&Equals(ipc.Invoke("Plan.Get","plan"),"old"),"normal read endpoints unchanged");
            Check(Equals(ipc.Invoke("Plan.Select",Encounter,Job,null),true)&&db.GetPlans(typeof(EncounterStub),Class.MCH).SelectedIndex==-1,"normal deselection unchanged");
            Check(Equals(ipc.Invoke("Plan.Import","new-guid",true),"new-guid"),"normal import unchanged");
            Check(Equals(ipc.Invoke("Plan.Delete","new-guid"),true),"normal delete unchanged");
        });
        foreach(var mode in new[]{"startup","live"})
            Run(mode,(db,ipc,store)=>{
                var before=Snapshot(store);
                var beforeBuckets=db.Plans.Count;
                var beforeIndex=mode=="live"?db.GetPlans(typeof(EncounterStub),Class.MCH).SelectedIndex:-1;
                int decodes=PlanShare.Decodes;
                Check(db.RecoveryRequired,mode+" database recovery lock established");
                Check(ipc.Has("Plan.RecoveryRequired")&&Equals(ipc.Invoke("Plan.RecoveryRequired"),true),mode+" explicit IPC recovery status true");
                Check(ipc.Has("Plan.GetRecoveryReason")&&ipc.Invoke("Plan.GetRecoveryReason") is string reason&&reason.Contains("recovery",StringComparison.OrdinalIgnoreCase),mode+" explicit nonempty recovery reason");
                Check(Equals(ipc.Invoke("Plan.GetAll",Encounter,Job),"[]"),mode+" no plan list advertised");
                Check(ipc.Invoke("Plan.Get","plan")==null,mode+" no cached plan payload advertised");
                Check(Equals(ipc.Invoke("Plan.Select",Encounter,Job,"plan"),false),mode+" select refused");
                Check(Equals(ipc.Invoke("Plan.Select",Encounter,Job,null),false),mode+" deselect refused (selection/manifest untouched)");
                Check(ipc.Invoke("Plan.Import","new-guid",true)==null&&PlanShare.Decodes==decodes,mode+" import refused before decode");
                Check(Equals(ipc.Invoke("Plan.Delete","plan"),false),mode+" delete refused");
                Check(db.Plans.Count==beforeBuckets&&(mode=="startup"||db.GetPlans(typeof(EncounterStub),Class.MCH).SelectedIndex==beforeIndex),mode+" no memory bucket or selection mutations");
                var after=Snapshot(store);
                Check(before.Count==after.Count&&before.All(kv=>after.TryGetValue(kv.Key,out var h)&&h==kv.Value),mode+" manifest and all evidence byte-identical");
            });
        Console.WriteLine($"RESULT {pass} passed / {fail} failed");
        Environment.ExitCode=fail==0?0:1;
    }
}
