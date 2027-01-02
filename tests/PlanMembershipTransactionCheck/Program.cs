using System.Reflection;
using System.Text.Json;
using BossMod;
using BossMod.Autorotation;

static class Program
{
    static int passed,failed;
    static string Mode="";
    static void Check(bool ok,string label){Console.WriteLine((ok?"PASS ":"FAIL ")+label);if(ok)passed++;else failed++;}
    static void Publish(string staged,string path,string rollback)
    {
        if(Mode=="exit-before-manifest"){Environment.Exit(93);return;}
        if(Mode=="exit-after-manifest"){File.Replace(staged,path,rollback);Environment.Exit(94);return;}
        if(Mode=="journal-tamper"){File.Replace(staged,path,rollback);File.WriteAllText(path+".membership-journal","foreign marker");return;}
        if(Mode=="manifest-refusal")throw new IOException("injected manifest rejection");
        if(Mode=="manifest-moved"){File.Move(path,rollback);throw new IOException("injected prior-moved");}
        if(Mode=="manifest-committed-throw"){File.Replace(staged,path,rollback);throw new IOException("injected ambiguous publication");}
        if(Mode=="manifest-foreign"){File.Move(path,rollback);File.WriteAllText(path,"foreign");throw new IOException("injected foreign primary");}
        File.Replace(staged,path,rollback);
    }
    static void MovePlan(string source,string destination)
    {
        if(Mode=="exit-before-plan"){Environment.Exit(91);return;}
        File.Move(source,destination);
        if(Mode=="exit-after-plan"){Environment.Exit(92);return;}
    }
    static PlanDatabase Open(string store)
    {
        var durable=typeof(PlanDatabase).GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{typeof(string),typeof(Action<string,string,string>),typeof(Action<string,string,string>),typeof(Action<string,string>)},null);
        if(durable!=null)return (PlanDatabase)durable.Invoke(new object[]{store,(Action<string,string,string>)File.Replace,(Action<string,string,string>)Publish,(Action<string,string>)MovePlan});
        var c=typeof(PlanDatabase).GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{typeof(string),typeof(Action<string,string,string>),typeof(Action<string,string,string>)},null);
        return c==null?new(store):(PlanDatabase)c.Invoke(new object[]{store,(Action<string,string,string>)File.Replace,(Action<string,string,string>)Publish});
    }
    static string Add(PlanDatabase db,Plan p,bool select)
    {
        var m=typeof(PlanDatabase).GetMethod("TryAddPlan");
        if(m!=null)return m.Invoke(db,new object[]{p,select})!.ToString()!;
        db.ModifyPlan(null,p);
        if(select){db.GetPlans(p.Encounter,p.Class).SelectedIndex=db.GetPlans(p.Encounter,p.Class).Plans.IndexOf(p);db.ModifyManifest(p.Encounter,p.Class);}
        return "legacy";
    }
    static string Delete(PlanDatabase db,Plan p)
    {
        var m=typeof(PlanDatabase).GetMethod("TryDeletePlan");
        if(m!=null)return m.Invoke(db,new object[]{p})!.ToString()!;
        db.ModifyPlan(p,null);return "legacy";
    }
    static string Select(PlanDatabase db,int i)
    {
        var m=typeof(PlanDatabase).GetMethod("TrySelectPlan");
        if(m!=null)return m.Invoke(db,new object[]{typeof(EncounterStub),Class.MCH,i})!.ToString()!;
        db.GetPlans(typeof(EncounterStub),Class.MCH).SelectedIndex=i;db.ModifyManifest(typeof(EncounterStub),Class.MCH);return "legacy";
    }
    static Plan P(string guid,string name)=>new(){Guid=guid,Name=name};
    static string Read(string p)=>File.Exists(p)?File.ReadAllText(p):"<missing>";
    static void Save(string path,Plan p)=>PlanConverter.Schema.Save(new(path),w=>JsonSerializer.Serialize(w,p,Serialization.BuildSerializationOptions()));
    static bool EqualPlan(PlanDatabase.PlanList l,Plan original)=>l.Plans.Count==1&&ReferenceEquals(l.Plans[0],original)&&l.SelectedIndex==0;
    static bool MatchDisk(string store,string guid,int selected)
    {
        var db=new PlanDatabase(store);var l=db.GetPlans(typeof(EncounterStub),Class.MCH);
        return l.SelectedIndex==selected&&l.Plans.Exists(p=>p.Guid==guid);
    }
    static void Run(string name,Action<PlanDatabase,PlanDatabase.PlanList,Plan,string,string,Func<int>,Func<int>> test)
    {
        using var scope=new Scope();
        var store=Path.Combine(scope.Dir.FullName,"plans");Directory.CreateDirectory(store);
        var path=Path.Combine(store,"old.json");Save(path,P("old","original"));
        var manifest=store+".manifest.json";
        File.WriteAllText(manifest,JsonSerializer.Serialize(new{version=0,payload=new Dictionary<string,object>{[typeof(EncounterStub).FullName!]=new Dictionary<string,object>{["MCH"]=new{SelectedIndex=0,Plans=new[]{"old"}}}}}));
        Mode="";var db=Open(store);var l=db.GetPlans(typeof(EncounterStub),Class.MCH);var old=l.Plans[0];int pe=0,le=0;
        db.PlanModified.Observer=(_,_)=>pe++;db.ListModifed.Observer=(_,_)=>le++;
        try{test(db,l,old,store,manifest,()=>pe,()=>le);}catch(Exception e){Check(false,name+" unexpected "+e.GetBaseException().Message);}
        finally{Mode="";Service.ThrowLog=false;}
    }
    sealed class Scope:IDisposable{public DirectoryInfo Dir=Directory.CreateTempSubdirectory("membership-");public void Dispose()=>Dir.Delete(true);}
    static void BlockManifest(string manifest){File.Move(manifest,manifest+".saved");Directory.CreateDirectory(manifest);}
    static bool AbsentMarker(string manifest)=>!File.Exists(manifest+".membership-journal")&&!Directory.Exists(manifest+".membership-journal");
    static void Main(string[] args)
    {
        if(args.Length==4 && args[0]=="--child")
        {
            var store=args[3];var db=Open(store);
            var old=db.GetPlans(typeof(EncounterStub),Class.MCH).Plans[0];
            Mode=args[2];
            if(args[1]=="add")Add(db,P("new","child candidate"),true);
            else if(args[1]=="delete")Delete(db,old);
            else if(args[1]=="select")Select(db,-1);
            Environment.Exit(90);
        }
        Run("add normal",(db,l,old,store,manifest,pe,le)=>{
            var p=P("new","new");var result=Add(db,p,true);
            Check(result is "Committed" or "legacy"&&l.Plans.Count==2&&l.SelectedIndex==1&&File.Exists(Path.Combine(store,"new.json")),"healthy add selected preserves plan");
            Check(MatchDisk(store,"new",1),"healthy add survives restart");
            Check(pe()==1&&le()>=1,"healthy add notifies");
        });
        Run("add serialization",(db,l,old,store,manifest,pe,le)=>{
            string before=Read(manifest);var p=P("new","new");p.ThrowSerialize=true;
            Check(Add(db,p,false)=="Rejected"&&EqualPlan(l,old)&&!File.Exists(Path.Combine(store,"new.json")),"failed serialization rejects without phantom");
            Check(pe()==0&&le()==0&&Read(manifest)==before,"failed serialization no success events or manifest mutation");
        });
        Run("add occupied GUID",(db,l,old,store,manifest,pe,le)=>{
            var path=Path.Combine(store,"new.json");File.WriteAllText(path,"foreign bytes");var before=Read(manifest);
            Check(Add(db,P("new","new"),false)=="Rejected"&&Read(path)=="foreign bytes"&&EqualPlan(l,old),"unindexed existing file cannot be overwritten");
            Check(pe()==0&&le()==0&&Read(manifest)==before,"occupied GUID no event/manifest mutation");
        });
        Run("add manifest failure",(db,l,old,store,manifest,pe,le)=>{
            BlockManifest(manifest);var before=Read(manifest+".saved");
            Check(Add(db,P("new","new"),false)=="Rejected"&&EqualPlan(l,old),"manifest refusal rejects add without phantom");
            Check(!File.Exists(Path.Combine(store,"new.json"))&&pe()==0&&le()==0&&Read(manifest+".saved")==before,"manifest refusal removes live orphan; no event or old-file change");
        });
        Run("delete native failure",(db,l,old,store,manifest,pe,le)=>{
            var path=Path.Combine(store,"old.json");File.Move(path,path+".saved");Directory.CreateDirectory(path);var before=Read(manifest);
            Check(Delete(db,old)=="Rejected"&&EqualPlan(l,old),"delete inaccessible primary refuses and preserves list/selection");
            Check(pe()==0&&le()==0&&Read(manifest)==before&&Read(path+".saved").Contains("original"),"failed delete no event or prior-byte loss");
        });
        Run("delete manifest failure",(db,l,old,store,manifest,pe,le)=>{
            var path=Path.Combine(store,"old.json");var before=Read(path);BlockManifest(manifest);
            Check(Delete(db,old)=="Rejected"&&EqualPlan(l,old),"manifest refusal rejects delete without changing selection");
            Check(Read(path)==before&&pe()==0&&le()==0,"manifest refusal restores exact prior bytes; no events");
        });
        Run("delete normal",(db,l,old,store,manifest,pe,le)=>{
            var result=Delete(db,old);
            Check(result is "Committed" or "legacy"&&l.Plans.Count==0&&l.SelectedIndex==-1&&!File.Exists(Path.Combine(store,"old.json")),"successful delete clears selected plan");
            var reload=new PlanDatabase(store).GetPlans(typeof(EncounterStub),Class.MCH);
            Check(reload.Plans.Count==0&&reload.SelectedIndex==-1&&pe()==1&&le()==1,"successful delete consistent after restart");
        });
        Run("selection failure",(db,l,old,store,manifest,pe,le)=>{
            BlockManifest(manifest);Check(Select(db,-1)=="Rejected"&&EqualPlan(l,old),"selection write refusal retains prior index");
            Check(pe()==0&&le()==0,"selection refusal emits no success event");
        });
        Run("selection normal",(db,l,old,store,manifest,pe,le)=>{
            var result=Select(db,-1);Check(result is "Committed" or "legacy"&&l.SelectedIndex==-1&&le()==1&&pe()==0&&MatchDisk(store,"old",-1),"selection commit and notification agree with restart");
        });
        foreach(var mode in new[]{"manifest-refusal","manifest-moved","manifest-committed-throw","manifest-foreign"})
        {
            Run(mode+" add",(db,l,old,store,manifest,pe,le)=>{
                Mode=mode;var before=Read(manifest);var result=Add(db,P("new","new"),false);
                bool uncertain=mode is "manifest-committed-throw" or "manifest-foreign";
                Check(result==(uncertain?"Uncertain":"Rejected")&&EqualPlan(l,old)&&pe()==0&&le()==0,mode+" add has explicit noncommit receipt");
                if(uncertain)
                {
                    Check(File.Exists(Path.Combine(store,"new.json"))&&Directory.EnumerateFiles(Path.GetDirectoryName(manifest)!).Any(p=>p.Contains("membership-rollback")&&Read(p)==before),mode+" add preserves candidate and prior manifest");
                    Mode="";Check(Select(db,-1)=="Uncertain"&&EqualPlan(l,old),mode+" blocks follow-up mutations");
                }
                else Check(Read(manifest)==before&&!File.Exists(Path.Combine(store,"new.json")),mode+" add restores prior manifest and no live orphan");
            });
            Run(mode+" delete",(db,l,old,store,manifest,pe,le)=>{
                Mode=mode;var path=Path.Combine(store,"old.json");var before=Read(path);var mBefore=Read(manifest);var result=Delete(db,old);
                bool uncertain=mode is "manifest-committed-throw" or "manifest-foreign";
                Check(result==(uncertain?"Uncertain":"Rejected")&&EqualPlan(l,old)&&pe()==0&&le()==0,mode+" delete noncommit no publication in memory");
                if(uncertain)
                    Check(Directory.EnumerateFiles(store).Any(p=>Read(p)==before)&&Directory.EnumerateFiles(Path.GetDirectoryName(manifest)!).Any(p=>p.Contains("membership-rollback")&&Read(p)==mBefore),mode+" uncertain delete preserves original bytes and manifest rollback");
                else Check(Read(path)==before&&Read(manifest)==mBefore,mode+" definite refusal restores old bytes");
            });
        }
        Run("no selection add",(db,l,old,store,manifest,pe,le)=>{
            Check(Add(db,P("other","other"),false) is "Committed" or "legacy"&&l.SelectedIndex==0&&l.Plans.Count==2&&MatchDisk(store,"old",0),"unselected add preserves existing selection after restart");
        });
        Run("remove lower index",(db,l,old,store,manifest,pe,le)=>{
            var other=P("other","other");Add(db,other,true);
            Check(Delete(db,old) is "Committed" or "legacy"&&l.Plans.Count==1&&ReferenceEquals(l.Plans[0],other)&&l.SelectedIndex==0&&MatchDisk(store,"other",0),"deleting lower index preserves chosen object");
        });
        Run("failed observer",(db,l,old,store,manifest,pe,le)=>{
            int called=0;db.ListModifed.Observer=(_,_)=>throw new IOException("subscriber fixture");db.PlanModified.Observer=(_,_)=>called++;
            Check(Add(db,P("other","other"),true)=="Committed"&&called==1&&MatchDisk(store,"other",1),"post-commit subscriber failure does not revoke receipt or suppress second event");
        });
        Run("selection invalid",(db,l,old,store,manifest,pe,le)=>{
            var before=Read(manifest);
            Check(Select(db,5)=="Rejected"&&EqualPlan(l,old)&&le()==0&&pe()==0&&Read(manifest)==before,"invalid selection never enters prospective manifest");
        });
        foreach(var mode in new[]{"manifest-refusal","manifest-moved","manifest-committed-throw","manifest-foreign"})
            Run(mode+" selection",(db,l,old,store,manifest,pe,le)=>{
                Mode=mode;var before=Read(manifest);bool uncertain=mode is "manifest-committed-throw" or "manifest-foreign";
                Check(Select(db,-1)==(uncertain?"Uncertain":"Rejected")&&EqualPlan(l,old)&&le()==0&&pe()==0,mode+" selection noncommit leaves prior memory untouched");
                if(uncertain)Check(Directory.EnumerateFiles(Path.GetDirectoryName(manifest)!).Any(p=>p.Contains("membership-rollback")&&Read(p)==before),mode+" selection ambiguity preserves prior manifest");
                else Check(Read(manifest)==before,mode+" selection refusal preserves exact manifest");
            });
        static Dictionary<string,string> Inventory(string store)
            => Directory.EnumerateFiles(Path.GetDirectoryName(store)!, "*", SearchOption.AllDirectories)
                .ToDictionary(p=>p,p=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p))));
        foreach(var operation in new[]{"add","delete","select"})
        {
            var modes=operation=="select" ? new[]{"exit-before-manifest","exit-after-manifest"}
                : new[]{"exit-before-plan","exit-after-plan","exit-before-manifest","exit-after-manifest"};
            foreach(var mode in modes)
            Run(operation+" "+mode,(db,l,old,store,manifest,pe,le)=>{
                var procInfo=new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false};
                if(Path.GetFileNameWithoutExtension(Environment.ProcessPath!)=="dotnet")
                    procInfo.ArgumentList.Add(typeof(Program).Assembly.Location);
                procInfo.ArgumentList.Add("--child");procInfo.ArgumentList.Add(operation);procInfo.ArgumentList.Add(mode);procInfo.ArgumentList.Add(store);
                using var child=System.Diagnostics.Process.Start(procInfo)!;
                if(!child.WaitForExit(15000)){child.Kill();throw new IOException("child deadline exceeded");}
                var expected=mode switch{"exit-before-plan"=>91,"exit-after-plan"=>92,"exit-before-manifest"=>93,_=>94};
                Check(child.ExitCode==expected,operation+" "+mode+" child exited at exact publication boundary");
                var journal=manifest+".membership-journal";
                Check(File.Exists(journal),operation+" "+mode+" durable marker survives interruption");
                if(File.Exists(journal))
                {
                    using var doc=JsonDocument.Parse(File.ReadAllBytes(journal));var payload=doc.RootElement;
                    Check(payload.GetProperty("version").GetInt32()==1&&payload.GetProperty("operation").GetString()==operation&&payload.GetProperty("manifestCandidateSha256").GetString()?.Length==64,operation+" "+mode+" marker records operation and manifest candidate hash");
                    var manifestStage=Path.Combine(Path.GetDirectoryName(manifest)!,payload.GetProperty("manifestStage").GetString()!);
                    var rollback=Path.Combine(Path.GetDirectoryName(manifest)!,payload.GetProperty("manifestRollback").GetString()!);
                    bool published=mode=="exit-after-manifest";
                    Check(File.Exists(published?rollback:manifest)&&File.Exists(published?manifest:manifestStage),operation+" "+mode+" retains prior and prospective manifest bytes");
                    if(operation!="select")
                    {
                        var primary=Path.Combine(store,payload.GetProperty("planPrimary").GetString()!);
                        var recovery=Path.Combine(store,payload.GetProperty("planRecovery").GetString()!);
                        bool before=mode=="exit-before-plan";
                        var retained=operation=="add"?(before?recovery:primary):(before?primary:recovery);
                        var expectedHash=payload.GetProperty(operation=="add"?"planCandidateSha256":"planPriorSha256").GetString();
                        Check(File.Exists(retained)&&Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(retained)))==expectedHash,operation+" "+mode+" retains verified plan bytes");
                    }
                }
                // Keep missing-marker failures explicit on the previous candidate,
                // rather than skipping assertions because the new seam is unavailable.
                else
                {
                    Check(false,operation+" "+mode+" marker records operation and manifest candidate hash");
                    Check(false,operation+" "+mode+" retains prior and prospective manifest bytes");
                    if(operation!="select")Check(false,operation+" "+mode+" retains verified plan bytes");
                }
                var beforeReload=Inventory(store);var reopened=Open(store);var list=reopened.GetPlans(typeof(EncounterStub),Class.MCH);
                Check(list.Plans.Count==0&&list.SelectedIndex==-1,operation+" "+mode+" restart quarantines all plan authority");
                var result=Add(reopened,P("should-not-write","blocked"),false);
                Check(result=="Uncertain"&&Select(reopened,-1)=="Uncertain",operation+" "+mode+" restart refuses mutation");
                var after=Inventory(store);
                Check(beforeReload.Count==after.Count&&beforeReload.All(kv=>after.TryGetValue(kv.Key,out var hash)&&hash==kv.Value),operation+" "+mode+" reopening/mutation retained all recovery artifacts unchanged");
            });
        }
        Run("partial membership marker",(db,l,old,store,manifest,pe,le)=>{
            var path=manifest+".membership-journal";File.WriteAllText(path,"partial");
            var before=Inventory(store);var reopened=Open(store);
            Check(reopened.GetPlans(typeof(EncounterStub),Class.MCH).Plans.Count==0&&Add(reopened,P("untouched","blocked"),false)=="Uncertain","partial marker quarantines store and blocks writes");
            Check(before.Count==Inventory(store).Count&&Read(path)=="partial","partial marker retained");
        });
        Run("marker tamper",(db,l,old,store,manifest,pe,le)=>{
            Mode="journal-tamper";
            Check(Add(db,P("new","candidate"),true)=="Uncertain"&&EqualPlan(l,old)&&pe()==0&&le()==0,"journal tamper after publication withholds success and events");
            Check(Read(manifest+".membership-journal")=="foreign marker"&&File.Exists(Path.Combine(store,"new.json")),"foreign marker and candidate preserved");
            Mode="";
            Check(Open(store).GetPlans(typeof(EncounterStub),Class.MCH).Plans.Count==0,"tampered marker quarantines on restart");
        });
        Run("successful journal cleanup",(db,l,old,store,manifest,pe,le)=>{
            Check(Add(db,P("new","candidate"),true)=="Committed"&&AbsentMarker(manifest),"committed add removes exact journal");
            Check(Select(db,0)=="Committed"&&AbsentMarker(manifest),"committed select removes exact journal");
            Check(Delete(db,old)=="Committed"&&AbsentMarker(manifest),"committed delete removes exact journal");
        });
        Run("rejected journal cleanup",(db,l,old,store,manifest,pe,le)=>{
            Mode="manifest-refusal";
            Check(Add(db,P("new","candidate"),false)=="Rejected"&&AbsentMarker(manifest)&&EqualPlan(l,old),"verified rejected add clears journal after retirement");
            Check(Delete(db,old)=="Rejected"&&AbsentMarker(manifest)&&EqualPlan(l,old),"verified rejected delete clears journal after restoration");
            Check(Select(db,-1)=="Rejected"&&AbsentMarker(manifest)&&EqualPlan(l,old),"verified rejected selection clears journal");
        });
        Console.WriteLine($"RESULT {passed} passed / {failed} failed");Environment.ExitCode=failed==0?0:1;
    }
}
