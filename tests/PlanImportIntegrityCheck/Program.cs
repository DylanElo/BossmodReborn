using BossMod;
using BossMod.Autorotation;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
const string entry = """{"StateID":"0x00010000","TimeSinceActivation":0,"WindowLength":3}""";
string valid = $$"""{"Name":"valid","Encounter":"{{typeof(Encounter).FullName}}","Class":"MCH","Level":100,"PhaseDurations":[100],"Modules":{},"Targeting":[{{entry}}]}""";
string module=typeof(ModuleFixture).FullName!;
int pass=0, fail=0;
void Check(string label, bool ok) { Console.WriteLine($"{(ok?"PASS":"FAIL")} {label}"); if(ok)++pass;else ++fail; }
string Zip(string s){using var m=new MemoryStream();using(var d=new DeflateStream(m,CompressionLevel.SmallestSize,true))d.Write(Encoding.UTF8.GetBytes(s));return PlanShare.Prefix+Convert.ToBase64String(m.ToArray());}
string Change(string input,string old,string next)=>input.Replace(old,next,StringComparison.Ordinal);
string AddEntry(string fields)=>Change(valid,entry,entry[..^1]+","+fields+"}");
string AddModule(string fields)=>Change(valid,"\"Modules\":{}","\"Modules\":{\""+module+"\":"+fields+"}");
(string Label,string Json)[] bad = [
("phase Infinity",Change(valid,"[100]","[1e999]")),
("phase negative",Change(valid,"[100]","[-1]")),
("start Infinity",Change(valid,"\"TimeSinceActivation\":0","\"TimeSinceActivation\":1e999")),
("window Infinity",Change(valid,"\"WindowLength\":3","\"WindowLength\":1e999")),
("window negative",Change(valid,"\"WindowLength\":3","\"WindowLength\":-1")),
("priority Infinity",AddEntry("\"PriorityOverride\":1e999")),
("offset1 Infinity",AddEntry("\"Offset1\":1e999")),
("offset2 Infinity",AddEntry("\"Offset2\":-1e999")),
("target wraps",AddEntry("\"Target\":\"4294967296\"")),
("target invalid",AddEntry("\"Target\":\"Count\"")),
("target combined",AddEntry("\"Target\":\"Automatic, Self\"")),
("target unknown",AddEntry("\"Target\":\"NotDefined\"")),
("waymark wraps",AddEntry("\"Target\":\"PointWaymark\",\"TargetParam\":256")),
("waymark sentinel",AddEntry("\"Target\":\"PointWaymark\",\"TargetParam\":8")),
("party assignment unassigned",AddEntry("\"Target\":\"PartyByAssignment\",\"TargetParam\":8")),
("party filter unknown",AddEntry("\"Target\":\"PartyByFilter\",\"TargetParam\":64")),
("enemy criteria unknown",AddEntry("\"Target\":\"EnemyWithHighestPriority\",\"TargetParam\":5")),
("role condition invalid",AddEntry("\"ConditionType\":\"AssignedRole\",\"ConditionParam\":9")),
("class wraps",Change(valid,"\"MCH\"","\"287\"")),
("class undefined",Change(valid,"\"MCH\"","\"255\"")),
("class noncombat",Change(valid,"\"MCH\"","\"CRP\"")),
("level zero",Change(valid,"\"Level\":100","\"Level\":0")),
("level negative",Change(valid,"\"Level\":100","\"Level\":-1")),
("default float Infinity",AddModule("""{"_defaults":{"Float":1e999}}""")),
("entry float Infinity",AddModule("{\"Float\":["+entry[..^1]+",\"Value\":1e999}]}")),
("module target wrap",AddModule("{\"Track\":["+entry[..^1]+",\"Option\":\"Force\",\"Target\":\"PointWaymark\",\"TargetParam\":256}]}")),
("unknown module","{"+valid[1..].Replace("\"Modules\":{}","\"Modules\":{\"Unknown.Module\":{}}")),
("unsupported envelope","{\"version\":999,\"payload\":"+valid+"}"),
];
(string Label,string Json)[] good = [
("valid",valid),
("negative pull-relative start",Change(valid,"\"TimeSinceActivation\":0","\"TimeSinceActivation\":-10")),
("zero phase and window",Change(Change(valid,"[100]","[0]"),"\"WindowLength\":3","\"WindowLength\":0")),
("waymark N4",AddEntry("\"Target\":\"PointWaymark\",\"TargetParam\":7")),
("assigned role R2",AddEntry("\"Target\":\"PartyByAssignment\",\"TargetParam\":7")),
("known filter bits",AddEntry("\"Target\":\"PartyByFilter\",\"TargetParam\":63")),
("highest max HP",AddEntry("\"Target\":\"EnemyWithHighestPriority\",\"TargetParam\":4")),
("high OID bit pattern",AddEntry("\"Target\":\"EnemyByOID\",\"TargetParam\":-1")),
("unassigned role condition",AddEntry("\"ConditionType\":\"AssignedRole\",\"ConditionParam\":8")),
("valid legacy numeric target",AddEntry("\"Target\":\"9\",\"TargetParam\":7")),
("valid legacy numeric job",Change(valid,"\"MCH\"","\"31\"")),
("default float finite",AddModule("""{"_defaults":{"Float":1.25}}""")),
("entry scalar finite",AddModule("{\"Float\":["+entry[..^1]+",\"Value\":1.25}]}")),
("opaque extension admission unchanged",AddEntry("\"FutureSemantic\":123")),
("opaque value on target entry unchanged",AddEntry("\"Value\":\"opaque\"")),
("opaque target on scalar entry unchanged",AddModule("{\"Float\":["+entry[..^1]+",\"Value\":1.25,\"Target\":\"future\"}]}")),
("assigned role MT",AddEntry("\"ConditionType\":\"AssignedRole\",\"ConditionParam\":0")),
("current wrapped","{\"version\":0,\"payload\":"+valid+"}"),
];
foreach(var compress in new[]{false,true}){
    string Input(string s)=>compress?Zip(s):s;
    foreach(var (label,json) in bad) Check($"{compress} rejects {label}",PlanShare.Decode(Input(json),out var error)==null && error.Length>0);
    foreach(var (label,json) in good){
        var plan=PlanShare.Decode(Input(json),out var error);
        Check($"{compress} accepts {label}",plan!=null && error.Length==0);
        if(plan!=null)
            Console.WriteLine($"COMPAT {compress} {label}: {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(PlanShare.EncodeJson(plan))))}");
    }
}
const int limit=16*1024*1024;
var exact=valid+new string(' ',limit-valid.Length);
Check("raw exact cap",PlanShare.Decode(exact,out _)!=null);
Check("raw over cap",PlanShare.Decode(exact+" ",out _)==null);
Check("compressed exact cap",PlanShare.Decode(Zip(exact),out _)!=null);
Check("compressed over cap",PlanShare.Decode(Zip(exact+" "),out _)==null);
Console.WriteLine($"RESULT {pass} passed / {fail} failed");
return fail==0?0:1;
