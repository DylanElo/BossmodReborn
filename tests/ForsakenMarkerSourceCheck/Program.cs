using BossMod;
using System.Security.Cryptography;
using System.Text;
using static ForsakenShapes;

static IEnumerable<int[]> Permute(int[] items)
{
    if (items.Length == 0) { yield return []; yield break; }
    foreach (var x in items)
        foreach (var tail in Permute(items.Where(y => y != x).ToArray()))
            yield return [x, ..tail];
}

var controls=0; var failures=0; var crossed=0; var acceptedCrossed=0;
var prefix=new StringBuilder();
void Check(bool ok,string label) { controls++; if(!ok) { failures++; if(failures <= 12) Console.WriteLine($"FAIL {label}"); } }
int[] MarkedRoles=[0,1,2,3];
Sign[] marks=[Sign.Bind1, Sign.Ignore1, Sign.Bind2, Sign.Ignore2];
var cfg=Service.Config.Get<DMUConfig>();
foreach(var south in new[]{false,true})
foreach(var supportPair in new[]{0,1})
foreach(var dpsPair in new[]{4,5})
foreach(var conePair in Enumerable.Range(0,4).SelectMany(i=>Enumerable.Range(i+1,3-i).Select(j=>new[]{i,j})))
foreach(var shift in Enumerable.Range(0,8))
{
    int startControls=controls, startFailures=failures, startCrossed=crossed, startAcceptedCrossed=acceptedCrossed;
    cfg.YarnPirenSouthAdjust=south;
    int[] slots=Enumerable.Range(0,8).Select(i=>(i+shift)%8).ToArray();
    var mod=new BossModule(slots); var f=new ForsakenShapes(mod);
    int[] takerRoles=[supportPair,supportPair+2,dpsPair,dpsPair+2];
    int[] takers=takerRoles.Select(r=>slots[r]).ToArray();
    int[] helpers=Enumerable.Range(0,8).Except(takers).ToArray();
    int[] cones=conePair.Select(i=>takers[i]).ToArray();
    int[] spreads=takers.Except(cones).ToArray();
    void Icon(int role,Shape shape) {
        uint icon=(uint)(shape==Shape.Cone?IconID.TowerConeIcon:shape==Shape.Stack?IconID.TowerStackIcon:IconID.TowerSpreadIcon);
        f.OnEventIcon(mod.Raid[slots[role]]!,icon,0);
    }
    void BothTowers() { var ev=new ActorCastEvent(new((uint)AID.ThePathOfLight)); f.OnEventCast(mod.Raid[0]!,ev); f.OnEventCast(mod.Raid[0]!,ev); }
    // Sequential synthetic prefix. Party-role mapping is not hardcoded to slot identity.
    for(int wave=1;wave<=7;wave++){
        var t=wave>=4?1-supportPair:supportPair;
        var d=wave>=4?9-dpsPair:dpsPair;
        for(int role=0;role<8;role++){
            var shape=role<4?Shape.Cone:Shape.Spread;
            if(wave%2==1 && (role==t || role==d)) shape=Shape.Stack;
            if(wave%2==0 && (role==t || role==d+2)) shape=Shape.Cone;
            if(wave%2==0 && (role==t+2 || role==d)) shape=Shape.Spread;
            Icon(role,shape);
        }
        f.Update();
        Check(f.currentTowerSet==wave && f.pairsLocked && (f.swSoakers|f.seSoakers).NumSetBits()==4 && (f.swSoakers&f.seSoakers).None(), "prefix");
        prefix.Append($"{south}:{supportPair}:{dpsPair}:{conePair[0]}:{conePair[1]}:{shift}:{wave}:{f.swSoakers.Raw}:{f.seSoakers.Raw}:{f.supportHelpers.Raw}:{f.dpsHelpers.Raw}:{string.Join(',',f.isFlexing)}\n");
        BothTowers();
    }
    Check(f.currentTowerSet==8,"arriveW8");
    for(int role=0;role<8;role++) Icon(role,cones.Contains(slots[role])?Shape.Cone:Shape.Spread);
    f.Update();
    Check(f.swSoakers.None() && f.seSoakers.None(),"clear absent");
    // Every permutation of four known takers: guide accepts only bind/cone and stop/spread.
    foreach(var p in Permute(takers)){
        for(int i=0;i<4;i++) mod.WorldState.Waymarks[marks[i]]=(ulong)(p[i]+100);
        f.Update();
        bool correct=cones.Contains(p[0])&&spreads.Contains(p[1])&&cones.Contains(p[2])&&spreads.Contains(p[3]);
        bool mixed=cones.Contains(p[0])!=cones.Contains(p[1])&&cones.Contains(p[2])!=cones.Contains(p[3]);
        if(mixed&&!correct){crossed++; if(f.swSoakers.Any()||f.seSoakers.Any()) acceptedCrossed++;}
        Check(correct ? f.swSoakers==BitMask.Build(p[0],p[1]) && f.seSoakers==BitMask.Build(p[2],p[3]) : f.swSoakers.None()&&f.seSoakers.None(),"permutation");
        Check((f.supportHelpers|f.dpsHelpers)==BitMask.Build(helpers),"helper ownership stable");
    }
    int[] valid=[cones[0],spreads[0],cones[1],spreads[1]];
    void Valid(){for(int i=0;i<4;i++) mod.WorldState.Waymarks[marks[i]]=(ulong)(valid[i]+100);f.Update();}
    Valid(); Check(f.swSoakers==BitMask.Build(valid[0],valid[1]),"valid re-mark");
    foreach(int i in MarkedRoles)
    foreach(ulong invalid in new[]{0ul,999ul,(ulong)(helpers[0]+100),(ulong)(valid[(i+1)%4]+100)})
    {
        Valid(); mod.WorldState.Waymarks[marks[i]]=invalid; f.Update();
        Check(f.swSoakers.None()&&f.seSoakers.None(),"cleared/unknown/helper/duplicate fail-closed");
    }
    Valid(); Check(f.seSoakers==BitMask.Build(valid[2],valid[3]),"recovered after invalid");
    var caseName=$"{(south?1:0)}-{supportPair}-{dpsPair}-{conePair[0]}-{conePair[1]}-{shift}";
    Console.WriteLine($"W8_CASE {caseName} {controls-startControls-(failures-startFailures)}/{controls-startControls} passed; {failures-startFailures} failed; crossed {acceptedCrossed-startAcceptedCrossed}/{crossed-startCrossed}");
}
Console.WriteLine($"W8_RUNTIME_BINDING {SourceBindingReceipt.AssignmentSha256} {SourceBindingReceipt.BitMaskSha256}");
Console.WriteLine($"W8_PREFIX_SHA256 {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(prefix.ToString()))).ToLowerInvariant()}");
Console.WriteLine($"W8_CROSSED accepted {acceptedCrossed}/{crossed}");
Console.WriteLine($"W8_SOURCE_CONTROLS {controls-failures}/{controls} passed; {failures} failed; source-fixture only");
return failures==0?0:1;
