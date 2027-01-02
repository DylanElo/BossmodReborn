using BossMod.Dawntrail.Ultimate.DMU;
using static BossMod.Dawntrail.Ultimate.DMU.OID;

int passed=0, failed=0;
HashSet<string> labels=[];
void Check(bool condition,string name)
{
    if (!labels.Add(name) || !condition) { Console.WriteLine("FAIL "+name); failed++; }
    else { Console.WriteLine("PASS "+name); passed++; }
}
WPos WP(Vector2 v)=>new(v.X,v.Y);
Vector2 V(WPos p)=>new(p.X,p.Z);
Vector2 center=new(100,100);
ActorCastInfo Cast(AID action)=>new(new((uint)action));
ActorCastEvent Effect(AID action)=>new(new((uint)action));
BossComponent.TextHints Hints(YarnWindReturnGuide g,int role)
{
    BossComponent.TextHints hints=[];
    g.AddHints(role,g.Module.Raid[role]!,hints);
    return hints;
}
(BossModule,YarnWindReturnGuide,Actor,Actor) Setup(float radius,float angle,bool explicitPositions=false)
{
    Service.Config.Get<DMUConfig>().YarnPirenStrategy=true;
    var roles=Service.Config.Get<PartyRolesConfig>(); roles.Valid=true;roles.Slots=Enumerable.Range(0,8).ToArray();
    var m=new BossModule();
    var rad=angle*MathF.PI/180;
    Vector2 dir=new(MathF.Cos(rad),MathF.Sin(rad));
    var source=center+dir*radius;
    var chaos=center+dir*MathF.Min(radius+1f,16.5f);
    var cluster=source-dir*5;
    for(int role=0;role<8;role++)
    {
        var pos=cluster+(role<4 ? new Vector2((role%2-.5f)*.6f,(role/2-.5f)*.6f) : Vector2.Zero);
        if(role==6) pos=center-dir*19;
        m.Raid.Players[role]=new((ulong)(100+role),0,WP(pos));
        m.Raid[role]!.Statuses[(uint)(role%2==0?SID.Headwind:SID.Tailwind)]=new(m.WorldState.CurrentTime.AddSeconds(30));
    }
    if(explicitPositions)
    {
        source=new(93.34f,94.68f);chaos=new(92.70f,93.03f);
        Vector2[] recordedSupports=[new(97.95f,97.43f),new(96.60f,97.09f),new(97.09f,97.64f),new(97.83f,97.76f)];
        for (int i=0;i<4;i++)m.Raid[i]!.Position=WP(recordedSupports[i]);
        m.Raid[6]!.Position=new(113.09f,113.77f);
    }
    var w=new Actor(1,(uint)WindP3,WP(center+dir*14.142f));
    m.Crystals.crystals.Add((w,0));
    return(m,new(m),new(2,(uint)Chaos,WP(chaos)),new(3,(uint)Exdeath,WP(source)));
}
void Start(YarnWindReturnGuide g,Actor a,AID action)
{
    a.CastInfo=Cast(action);
    g.OnCastStarted(a,a.CastInfo);
}
void Matrix(float radius,float angle)
{
    var (m,g,chaos,source)=Setup(radius,angle);
    string label=$"r{radius:F2}-a{angle}";
    Check(!g.TryStackReference(out _) && Hints(g,6).Count==0,label+" no prelock guidance");
    Start(g,chaos,AID.UmbraSmash);
    Check(!g.TryStackReference(out _) && Hints(g,6).Any(h=>h.Item1.Contains("NOW")),label+" locked urgent text with no Vacuum origin");
    Start(g,source,AID.VacuumWave);
    var expected=(V(m.Raid[0]!.Position)+V(m.Raid[1]!.Position)+V(m.Raid[2]!.Position)+V(m.Raid[3]!.Position))/4;
    Check(g.TryStackReference(out var reference) && (V(reference)-expected).Length()<.001f,label+" observed support centroid");
    for(int role=0;role<8;role++)
    {
        m.Arena.Circles.Clear();g.DrawArenaForeground(role,m.Raid[role]!);
        Check(m.Arena.Circles is [{color:Colors.PlayerInteresting}] && V(m.Arena.Circles[0].position)==V(reference), label+$" role{role} same nongreen marker");
        var hints=Hints(g,role);
        Check(hints.Any(h=>h.Item1.Contains(role%2==0?"AWAY":"TOWARD")) && hints.Any(h=>h.Item1.Contains("reference only")),label+$" role{role} face and provenance");
    }
    g.OnEventCast(chaos,Effect(AID.UmbraSmash));
    Check(g.TryStackReference(out _) && !Hints(g,6).Any(h=>h.Item1.Contains("NOW")),label+" no premature release, text after Umbra");
    g.OnEventCast(source,Effect(AID.VacuumWave));
    Check(!g.TryStackReference(out _) && Hints(g,6).Count==0,label+" Vacuum event releases guide");
    Start(g,source,AID.VacuumWave);
    Check(!g.TryStackReference(out _),label+" duplicate cast does not resurrect");
}
foreach(float radius in new[]{8.52f,9.99f,10f,10.01f,12f})
foreach(float angle in new[]{45f,135f,225f,315f}) Matrix(radius,angle);
// Exact source and positions from the 00:02:55.513 ACT event. The wind/R1
// source position is used only as modeled evidence, not a captured overlay.
{
    var (m,g,c,e)=Setup(8.52f,225,true);
    Start(g,c,AID.UmbraSmash);Start(g,e,AID.VacuumWave);
    Check(g.TryStackReference(out var p) && (V(p)-new Vector2(97.3675f,97.48f)).Length()<.002f,"recorded support positions: no 10y suppression");
    Check(Hints(g,6).Any(h=>h.Item1.Contains("AWAY")),"recorded D3 Headwind orientation");
}
// Epoch / missing and disagreeing observations.
{
    var(m,g,c,e)=Setup(8.52f,225);
    Start(g,e,AID.VacuumWave);
    Check(!g.TryStackReference(out _)&&Hints(g,6).Count==0,"Vacuum before Umbra: do not move");
    m.Raid[6]!.Position=new(100,100);Start(g,c,AID.UmbraSmash);
    Check(!g.TryStackReference(out _)&&Hints(g,6).Any(h=>h.Item1.Contains("No confirmed")),"late lock observation withheld");
    g.OnEventCast(c,Effect(AID.UmbraSmash));
    Check(g.TryStackReference(out _),"Umbra event permits cluster even without earlier bait observation");
    e.Position=new(e.Position.X+2,e.Position.Z);
    Check(!g.TryStackReference(out _),"moving source invalidates reference");
}
{
    var(m,g,c,e)=Setup(10.01f,225);Start(g,c,AID.UmbraSmash);Start(g,e,AID.VacuumWave);
    Check(g.TryStackReference(out _),"valid complete observation control");
    m.Raid[0]!.IsDeadOrDestroyed=true;
    Check(!g.TryStackReference(out _),"dead support withheld");
    m.Raid[0]!.IsDeadOrDestroyed=false; Service.Config.Get<PartyRolesConfig>().Valid=false;
    Check(!g.TryStackReference(out _),"ambiguous role mapping withheld");
    Service.Config.Get<PartyRolesConfig>().Valid=true;
    m.Raid[3]!.Position=new(117,100);
    Check(!g.TryStackReference(out _),"scattered support withheld");
    e.CastInfo=null;
    Check(!g.TryStackReference(out _),"cast interrupted withheld");
}
{
    var(m,g,c,e)=Setup(12,225);Start(g,c,AID.UmbraSmash);Start(g,e,AID.VacuumWave);
    m.WorldState.CurrentTime=m.WorldState.CurrentTime.AddSeconds(9);
    Check(!g.TryStackReference(out _)&&Hints(g,6).Count==0,"elapsed cast deadline does not leave stale guide");
}
{
    var(m,g,c,e)=Setup(8.52f,225);Service.Config.Get<DMUConfig>().YarnPirenStrategy=false;
    Start(g,c,AID.UmbraSmash);Start(g,e,AID.VacuumWave);
    Check(!g.TryStackReference(out _)&&Hints(g,6).Count==0,"legacy profile unchanged");
    Check(typeof(YarnWindReturnGuide).GetMethod(nameof(BossComponent.AddAIHints))!.DeclaringType==typeof(BossComponent),"no live movement override");
}
// Activation can replay cast records after the action effect arrived.
{
    var(m,g,c,e)=Setup(8.52f,225);
    m.Raid[6]!.Position=new(100,100); // the prior bait snapshot is gone
    c.CastInfo=new(new((uint)AID.UmbraSmash),EventHappened:true);g.OnCastStarted(c,c.CastInfo);
    Start(g,e,AID.VacuumWave);
    Check(g.TryStackReference(out _) && !Hints(g,6).Any(h=>h.Item1.Contains("NOW")),"hydrated completed Umbra permits only post-impact advice");
}
{
    var(m,g,c,e)=Setup(8.52f,225);Start(g,c,AID.UmbraSmash);
    e.CastInfo=new(new((uint)AID.VacuumWave),EventHappened:true);g.OnCastStarted(e,e.CastInfo);
    Check(!g.TryStackReference(out _) && Hints(g,6).Count==0,"hydrated completed Vacuum prevents stale return");
    Start(g,e,AID.VacuumWave);
    Check(!g.TryStackReference(out _),"hydration followed by duplicate Vacuum remains ended");
}
bool Geo(Vector2 source,Vector2 point,Vector2? bait=null)=>YarnWindReturnGeometry.TryReference(center,20,source,[point,point,point,point],bait,out _);
Check(!Geo(new(100,100),new(102,100)),"center source invalid");
Check(!Geo(new(94,94),new(91,91)),"outward stack invalid");
Check(!Geo(new(94,94),new(94,94)),"zero-distance facing invalid");
Check(!Geo(new(94,94),new(100,100)),"far-from-Exdeath cluster withheld");
Check(!Geo(new(94,94),new(97,97),new(104,104)),"likely Umbra overlap withheld");
Check(!Geo(new(float.NaN,94),new(97,97)),"nonfinite source withheld");
Check(!Geo(new(94,94),new(float.NaN,97)),"nonfinite support withheld");
Console.WriteLine($"YARN_RETURN_SOURCE {passed}/{passed+failed} passed; {failed} failed; modeled observations");
return failed==0&&passed==464?0:1;
