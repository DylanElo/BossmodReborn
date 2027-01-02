using System.Reflection;
using System.Text.Json;
using BossMod;
using BossMod.Autorotation;

static class ProbeHooks
{
    public static string Mode="";
    public static void Replace(string staged,string path,string? rollback)
    {
        var recovery=rollback??path+".fixture-old";
        switch(Mode)
        {
            case "exit-before-replace": Environment.Exit(91);return;
            case "exit-after-replace": File.Replace(staged,path,recovery);Environment.Exit(92);return;
            case "journal-tamper": File.Replace(staged,path,recovery);File.WriteAllText(path+".edit-journal","foreign marker");return;
            case "ordinary": throw new IOException("injected refusal");
            case "moved": File.Move(path,recovery);throw new IOException("injected partial moved");
            case "published": File.Replace(staged,path,recovery);throw new IOException("injected publish then throw");
            case "occupied": File.Move(path,recovery);File.WriteAllText(path,"foreign");throw new IOException("injected occupied primary");
            case "wrongbytes": File.Replace(staged,path,recovery);File.WriteAllText(path,"foreign");return;
            case "race-before-replace": File.WriteAllText(path,"foreign");File.Replace(staged,path,recovery);return;
            default: File.Replace(staged,path,rollback);return;
        }
    }
}
static class Program
{
    static int pass,fail;
    static void Check(bool ok,string label){Console.WriteLine((ok?"PASS ":"FAIL ")+label);if(ok)++pass;else++fail;}
    static PlanDatabase Open(string store)
    {
        var ctor=typeof(PlanDatabase).GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{typeof(string),typeof(Action<string,string,string>)},null);
        return ctor==null?new(store):(PlanDatabase)ctor.Invoke(new object[]{store,(Action<string,string,string>)ProbeHooks.Replace});
    }
    static string Update(PlanDatabase db,Plan old,Plan edit)
    {
        var method=typeof(PlanDatabase).GetMethod("UpdatePlan");
        if(method!=null) return method.Invoke(db,new object[]{old,edit})!.ToString()!;
        try { db.ModifyPlan(old,edit); return "legacy-void"; } catch(Exception) { return "legacy-throw"; }
    }
    static bool CanModify(PlanDatabase db, Plan plan)
    {
        var method=typeof(PlanDatabase).GetMethod("CanModifyStoredPlan");
        return method==null || (bool)method.Invoke(db,new object[]{plan})!;
    }
    static string Read(string path)=>File.Exists(path)?File.ReadAllText(path):"<missing>";
    static string Name(string path)=>JsonDocument.Parse(File.ReadAllBytes(path)).RootElement.GetProperty("payload").GetProperty("Name").GetString()!;
    static void Run(string mode,Action<PlanDatabase,Plan,PlanDatabase.PlanList,string,string,Func<int>,Func<int>> test)
    {
        var dir=Directory.CreateTempSubdirectory("plan-edit-check-");
        try
        {
            var store=Path.Combine(dir.FullName,"plans");Directory.CreateDirectory(store);
            var path=Path.Combine(store,"plan.json");
            PlanConverter.Schema.Save(new(path),w=>JsonSerializer.Serialize(w,new Plan{Name="old",Guid="plan"},Serialization.BuildSerializationOptions()));
            var manifest=store+".manifest.json";
            File.WriteAllText(manifest,JsonSerializer.Serialize(new{version=0,payload=new Dictionary<string,object>{[typeof(EncounterStub).FullName!]=new Dictionary<string,object>{["MCH"]=new{SelectedIndex=0,Plans=new[]{"plan"}}}}}));
            var manifestBefore=Read(manifest);
            ProbeHooks.Mode="";
            var db=Open(store);var list=db.GetPlans(typeof(EncounterStub),Class.MCH);var old=list.Plans[0];int modifications=0,listmod=0;
            db.PlanModified.Observer=(_,_)=>modifications++;db.ListModifed.Observer=(_,_)=>listmod++;
            ProbeHooks.Mode=mode;
            test(db,old,list,store,path,()=>modifications,()=>listmod);
            Check(Read(manifest)==manifestBefore&&list.SelectedIndex==0&&listmod==0,mode+" manifest bytes/index unaffected by edit");
        }catch(Exception e){Check(false,mode+" unexpected "+e.GetBaseException().GetType().Name+" "+e.GetBaseException().Message);}
        finally{ProbeHooks.Mode="";Service.ThrowLog=false;dir.Delete(true);}
    }
    static Plan Edit(string name="new")=>new(){Guid="plan",Name=name};
    static bool HasFile(string store,string contents)=>Directory.EnumerateFiles(store).Any(p=>Read(p).Contains(contents,StringComparison.Ordinal));
    static void Main(string[] args)
    {
        if(args.Length==2 && args[0].StartsWith("exit-",StringComparison.Ordinal))
        {
            var db=Open(args[1]);var original=db.GetPlans(typeof(EncounterStub),Class.MCH).Plans[0];
            ProbeHooks.Mode=args[0];
            Update(db,original,Edit());
            Environment.Exit(93);
        }
        Run("normal",(db,old,list,store,path,events,lists)=>{
            var edit=Edit();var result=Update(db,old,edit);
            Check((result=="Committed"||result=="legacy-void")&&ReferenceEquals(list.Plans[0],edit)&&Name(path)=="new"&&events()==1,"normal committed edit updates disk, same list object and event once");
            var reload=Open(store).GetPlans(typeof(EncounterStub),Class.MCH);
            Check(reload.SelectedIndex==0&&reload.Plans[0].Name=="new","normal reload reads updated plan and unchanged selection");
        });
        foreach(var mode in new[]{"ordinary","moved","published","occupied","wrongbytes","race-before-replace"})
            Run(mode,(db,old,list,store,path,events,lists)=>{
                var result=Update(db,old,Edit());
                Check(ReferenceEquals(list.Plans[0],old)&&events()==0,mode+" failed/uncertain edit never mutates in-memory object or emits event");
                if(mode is "ordinary" or "moved")
                {
                    Check(result=="Rejected"&&File.Exists(path)&&Name(path)=="old",mode+" definite rejection reports prior bytes restored");
                }
                else
                {
                    Check(result=="Uncertain",mode+" publication classified uncertain");
                    Check(!CanModify(db,old),mode+" caller admission explicitly rejects uncertain delete");
                    if(mode=="race-before-replace") Check(HasFile(store,"foreign"),mode+" retains displaced external bytes");
                    else Check(HasFile(store,"\"Name\":\"old\""),mode+" retains prior recovery bytes");
                    if(mode=="occupied")Check(Read(path)=="foreign"&&HasFile(store,"\"Name\":\"new\""),mode+" never overwrites foreign primary and retains candidate");
                    string before=Read(path);
                    ProbeHooks.Mode="";
                    Check(Update(db,old,Edit("retry"))=="Uncertain"&&Read(path)==before,mode+" retry blocked without touching uncertain primary");
                    bool deleteThrew=false;
                    try { db.ModifyPlan(old,null); } catch(Exception){ deleteThrew=true; }
                    Check(!deleteThrew&&Read(path)==before&&list.Plans.Count==1&&ReferenceEquals(list.Plans[0],old)&&events()==0,mode+" delete blocked until reload");
                }
            });
        Run("serialization",(db,old,list,store,path,events,lists)=>{
            var edit=Edit();edit.ThrowSerialize=true;
            Check(Update(db,old,edit)=="Rejected"&&Name(path)=="old"&&ReferenceEquals(list.Plans[0],old)&&events()==0,"serialization failure never masquerades as saved");
        });
        Run("missing",(db,old,list,store,path,events,lists)=>{
            File.Delete(path);
            Check(Update(db,old,Edit())=="Rejected"&&!File.Exists(path)&&ReferenceEquals(list.Plans[0],old)&&events()==0,"missing primary does not recreate it as a silent edit");
        });
        Run("stale",(db,old,list,store,path,events,lists)=>{
            Check(Update(db,Edit("fake-old"),Edit())=="Rejected"&&Name(path)=="old"&&ReferenceEquals(list.Plans[0],old)&&events()==0,"stale existing object refuses before disk mutation");
        });
        Run("incomplete",(db,old,list,store,path,events,lists)=>{
            old.IncompleteMigrationInput=true;
            Check(Update(db,old,Edit())=="Rejected"&&Name(path)=="old"&&ReferenceEquals(list.Plans[0],old)&&events()==0,"incomplete prior decode is not silently rewritten");
        });
        Run("subscriber-throws",(db,old,list,store,path,events,lists)=>{
            int fired=0; db.PlanModified.Observer=(_,_)=>{fired++;throw new IOException("fixture subscriber failure");};
            var edited=Edit();
            Check(Update(db,old,edited)=="Committed"&&ReferenceEquals(list.Plans[0],edited)&&Name(path)=="new"&&fired==1,"post-commit subscriber exception does not revoke committed receipt");
        });
        Run("logger-throws",(db,old,list,store,path,events,lists)=>{
            Service.ThrowLog=true;var edited=Edit();var result=Update(db,old,edited);Service.ThrowLog=false;
            Check(result=="Committed"&&ReferenceEquals(list.Plans[0],edited)&&Name(path)=="new"&&events()==1,"logger exception does not revoke committed receipt");
        });
        Run("logger-failure-path",(db,old,list,store,path,events,lists)=>{
            ProbeHooks.Mode="ordinary";Service.ThrowLog=true;var result=Update(db,old,Edit());Service.ThrowLog=false;
            Check(result=="Rejected"&&ReferenceEquals(list.Plans[0],old)&&Name(path)=="old"&&events()==0,"logger exception does not replace rejection receipt");
        });
        Run("duplicate-and-stale-delete",(db,old,list,store,path,events,lists)=>{
            var edited=Edit();Update(db,old,edited);var before=Read(path);
            db.ModifyPlan(null,Edit("duplicate"));
            Check(Read(path)==before&&list.Plans.Count==1&&ReferenceEquals(list.Plans[0],edited),"legacy add rejects a duplicate stored GUID without overwriting committed bytes");
            Check(!CanModify(db,old)&&CanModify(db,edited),"caller admission rejects stale delete reference, admits current");
            bool threw=false;try{db.ModifyPlan(old,null);}catch(Exception){threw=true;}
            Check(!threw&&Read(path)==before&&list.Plans.Count==1&&ReferenceEquals(list.Plans[0],edited),"legacy delete rejects stale instance before touching file");
        });
        foreach(var mode in new[]{"published","occupied","wrongbytes","race-before-replace"})
            Run(mode,(db,old,list,store,path,events,lists)=>{
                Check(Update(db,old,Edit())=="Uncertain",mode+" restart fixture reached uncertain publication");
                var manifest=store+".manifest.json";
                var before=Directory.EnumerateFiles(store).ToDictionary(p=>p,Read);
                var manifestBefore=Read(manifest);
                ProbeHooks.Mode="";
                var reopened=Open(store);
                var recovered=reopened.GetPlans(typeof(EncounterStub),Class.MCH);
                Check(recovered.Plans.Count==0&&recovered.SelectedIndex==-1,mode+" unresolved restart exposes no selected or executable plan");
                var added=new Plan{Guid="new-guid",Name="new unrelated plan"};
                reopened.ModifyPlan(null,added);
                reopened.ModifyManifest(typeof(EncounterStub),Class.MCH);
                Check(Directory.EnumerateFiles(store).Count()==before.Count&&before.All(kv=>Read(kv.Key)==kv.Value)&&Read(manifest)==manifestBefore,mode+" unresolved restart blocks store writes without deleting evidence");
            });
        Run("partial-marker",(db,old,list,store,path,events,lists)=>{
            File.WriteAllText(path+".edit-journal","partial");
            var reopened=Open(store);
            var recovered=reopened.GetPlans(typeof(EncounterStub),Class.MCH);
            Check(recovered.Plans.Count==0&&recovered.SelectedIndex==-1,"partial marker quarantines store before load");
            Check(Read(path+".edit-journal")=="partial","partial marker retained for manual recovery");
        });
        foreach(var mode in new[]{"exit-before-replace","exit-after-replace"})
            Run(mode,(db,old,list,store,path,events,lists)=>{
                var procInfo=new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false};
                if(Path.GetFileNameWithoutExtension(Environment.ProcessPath!)=="dotnet")
                    procInfo.ArgumentList.Add(typeof(Program).Assembly.Location);
                procInfo.ArgumentList.Add(mode);procInfo.ArgumentList.Add(store);
                using var child=System.Diagnostics.Process.Start(procInfo)!;
                if(!child.WaitForExit(15000)){child.Kill();throw new IOException("child deadline exceeded");}
                Check(child.ExitCode==(mode=="exit-before-replace"?91:92),mode+" child terminated without completing call");
                var before=Directory.EnumerateFiles(store).ToDictionary(p=>p,Read);
                Check(File.Exists(path+".edit-journal"),mode+" durable marker survives process exit");
                var recovered=Open(store).GetPlans(typeof(EncounterStub),Class.MCH);
                Check(recovered.Plans.Count==0&&recovered.SelectedIndex==-1,mode+" restart admits no plan");
                Check(before.All(kv=>Read(kv.Key)==kv.Value),mode+" startup retains prior/candidate/recovery witness");
            });
        Run("journal-tamper",(db,old,list,store,path,events,lists)=>{
            Check(Update(db,old,Edit())=="Uncertain"&&events()==0&&ReferenceEquals(list.Plans[0],old),"changed journal withholds commit and event");
            Check(Read(path+".edit-journal")=="foreign marker","changed journal not deleted");
            Check(Open(store).GetPlans(typeof(EncounterStub),Class.MCH).Plans.Count==0,"changed journal quarantined after reopen");
        });
        Console.WriteLine($"RESULT {pass} passed / {fail} failed"); Environment.ExitCode=fail==0?0:1;
    }
}
