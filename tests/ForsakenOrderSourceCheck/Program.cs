using System.Text.Json;
using BossMod;
using static ForsakenShapes;

static (BossModule Module,ForsakenShapes Shapes,PathOfLight Towers) New(bool south=false)
{
    var cfg=Service.Config.Get<DMUConfig>();cfg.YarnPirenStrategy=true;cfg.YarnPirenSouthAdjust=south;
    var m=new BossModule();var s=new ForsakenShapes(m);m.Add(s);var t=new PathOfLight(m);m.Add(t);return(m,s,t);
}
static void Map(PathOfLight t, int index)=>t.OnMapEffect((byte)index,0x00020001);
static void Icon(BossModule m,ForsakenShapes s,int slot,Shape shape)=>s.OnEventIcon(m.Raid[slot]!, (uint)(shape==Shape.Stack?IconID.TowerStackIcon:shape==Shape.Cone?IconID.TowerConeIcon:IconID.TowerSpreadIcon),0);
static void Resolve(ForsakenShapes s,PathOfLight t,WPos pos,uint sequence=0,ulong actor=500)
{
    var a=new Actor(actor,Job.DPS,pos);
    var cast=new ActorCastEvent(new((uint)AID.ThePathOfLight),sequence);
    // Production activation order is Shapes, then PathOfLight.
    s.OnEventCast(a,cast);t.OnEventCast(a,cast);
}
static void Frame(ForsakenShapes s,PathOfLight t){s.Update();t.Update();}
static WPos Position(int i)=>new WPos(100,100)+(180f-(i-1)*45f).Degrees().ToDirection()*8;
static void SetInitial(BossModule m,ForsakenShapes s)
{
    for(int i=0;i<8;i++)Icon(m,s,i,i is 0 or 4?Shape.Stack:i<4?Shape.Cone:Shape.Spread);
}
if(args.SequenceEqual(new[]{"--held-out-late-observed"})) return LateObservation.Check();
if(args.SequenceEqual(new[]{"--unresolved-diagnostics"}))
{
    int found=0;
    void Observe(bool reproduced,string name){if(reproduced)found++;Console.WriteLine($"{(reproduced?"EXPECTED-RED":"CHANGED-DIAGNOSTIC")} {name}");}
    var (m,s,t)=New();SetInitial(m,s);Map(t,3);Map(t,5);Frame(s,t);Resolve(s,t,Position(3));Resolve(s,t,Position(3));
    Observe(s.currentTowerSet==2 && t.Towers.Count==1,"zero-sequence duplicate effect cannot be identified");
    (m,s,t)=New();Map(t,3);Map(t,5);m.WorldState.CurrentTime=m.WorldState.CurrentTime.AddSeconds(0.1);Map(t,3);
    Observe(t.Towers.Count==3,"delayed identical map effect has no generation identity");
    (m,s,t)=New();SetInitial(m,s);Map(t,3);Map(t,5);Frame(s,t);Resolve(s,t,Position(3),1);Resolve(s,t,Position(5),2);
    Map(t,2);Map(t,4);Frame(s,t);
    Observe(s.shapes[0]==Shape.Stack,"next-wave map can precede sparse changed icon packet; retained previous icon is not proof of freshness");
    (m,s,t)=New();Map(t,3);Map(t,5);Resolve(s,t,Position(3),19);var old=t.SpellsAt;
    m.WorldState.CurrentTime=m.WorldState.CurrentTime.AddSeconds(0.1);Resolve(s,t,Position(3),19);
    Observe(t.SpellsAt>old,"known repeated effect still changes PathOfLight spell timing; snapshot-target identity unavailable");
    Console.WriteLine($"ORDER_UNRESOLVED {found}/4 reproduced; not release evidence");return found==4?1:2;
}
if(args.Length!=0)return 2;
var checks=0;var fails=0;
void Verify(bool ok,string name){checks++;if(!ok)fails++;Console.WriteLine($"{(ok?"ORDER_PASS":"ORDER_FAIL")} {name}");}
var corpusPath=Path.Combine(AppContext.BaseDirectory,"historical-forsaken-v1.json");
var corpusHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(corpusPath))).ToLowerInvariant();
using(var doc=JsonDocument.Parse(File.ReadAllText(corpusPath))){
    int pulls=0,frames=0;
    foreach(var pull in doc.RootElement.GetProperty("Pulls").EnumerateArray()){
        var id=pull.GetProperty("Id").GetString();pulls++;
        var (m,s,t)=New();var start=m.WorldState.CurrentTime;int frameNo=0;
        foreach(var f in pull.GetProperty("Frames").EnumerateArray()){
            m.WorldState.CurrentTime=start.AddTicks(f.GetProperty("Ticks").GetInt64());
            foreach(var ev in f.GetProperty("Events").EnumerateArray()){
                switch(ev.GetProperty("Kind").GetString()){
                    case "icon":s.OnEventIcon(m.Raid[ev.GetProperty("Role").GetInt32()]!,ev.GetProperty("Icon").GetUInt32(),0);break;
                    case "tower":Map(t,ev.GetProperty("Map").GetInt32());break;
                    case "resolve":Resolve(s,t,new(ev.GetProperty("X").GetSingle(),ev.GetProperty("Z").GetSingle()));break;
                    default:return 2;
                }
            }
            Frame(s,t);frames++;frameNo++;
            var snapshot=HistoricalSnapshot.Snapshot(s,t,m.Raid);
            if(snapshot!=f.GetProperty("Expected").GetString())Console.WriteLine($"DETAIL {id}-{frameNo} expected {f.GetProperty("Expected").GetString()} got {snapshot}");
            Verify(snapshot==f.GetProperty("Expected").GetString(),$"history-{id}-{frameNo}");
        }
    }
    Verify(pulls==7&&frames==72,"historical_inventory");
}
foreach(var south in new[]{false,true}){
    var prefix=south?"south":"priority";
    var (m,s,t)=New(south);
    for(int i=7;i>=1;i--)Icon(m,s,i,i==4?Shape.Stack:i<4?Shape.Cone:Shape.Spread);
    Icon(m,s,7,Shape.Spread);Frame(s,t);
    Verify(!s.pairsLocked&&s.swSoakers.None()&&s.seSoakers.None(),prefix+"-partial-icons");
    Icon(m,s,0,Shape.Stack);Frame(s,t);
    Verify(s.pairsLocked&&(s.swSoakers|s.seSoakers).NumSetBits()==4,prefix+"-initial-complete-out-of-order");
    Map(t,5);Map(t,3);Map(t,5);Frame(s,t);
    Verify(t.Towers.Count==2,prefix+"-duplicate-same-map-frame");
    (m,s,t)=New(south);SetInitial(m,s);Map(t,5);Map(t,3);Frame(s,t);
    Verify(t.CurrentSW!=t.CurrentSE&&t.Towers[t.CurrentSW].Position.AlmostEqual(Position(5),0.01f),prefix+"-map-arrival-order-side");
    Map(t,2);Map(t,4);Frame(s,t);
    Verify(t.Towers.Count==4,prefix+"-next-towers-overlap-previous");
    Resolve(s,t,Position(3),123);Frame(s,t);
    Verify(s.currentTowerSet==1&&t.Towers.Count==3,prefix+"-one-resolution-holds-wave");
    m.WorldState.CurrentTime=m.WorldState.CurrentTime.AddSeconds(0.1);
    Resolve(s,t,Position(3),123);Frame(s,t);
    Verify(s.currentTowerSet==1&&t.Towers.Count==3,prefix+"-duplicate-nonzero-receipt-holds");
    (m,s,t)=New(south);SetInitial(m,s);Map(t,5);Map(t,3);Frame(s,t);Map(t,2);Map(t,4);Frame(s,t);
    Resolve(s,t,Position(3),123);Resolve(s,t,Position(5),124);Frame(s,t);
    Verify(s.currentTowerSet==2&&t.Towers.Count==2,prefix+"-unique-second-resolve-rollover");
    Resolve(s,t,Position(2),125);Frame(s,t);
    Verify(s.currentTowerSet==2&&t.Towers.Count==1,prefix+"-reused-caster-fresh-sequence");
    Resolve(s,t,Position(4),126);Frame(s,t);
    Verify(s.currentTowerSet==3&&t.Towers.Count==0,prefix+"-fresh-next-wave-completes");
    Resolve(s,t,Position(4),126);Frame(s,t);
    Resolve(s,t,Position(7),127);Frame(s,t);
    Verify(s.currentTowerSet==3&&t.Towers.Count==0,prefix+"-late-known-duplicate-not-next-wave");
    (m,s,t)=New(south);SetInitial(m,s);Map(t,3);Map(t,5);Frame(s,t);
    Resolve(s,t,Position(3),129);Resolve(s,t,Position(5),130);Frame(s,t);
    // Distinct observations can arrive even if map packets were missing. Preserve old behavior;
    // this is not proof the progression is correct in a missing-data live encounter.
    Resolve(s,t,Position(7),127);Resolve(s,t,Position(1),128);Frame(s,t);
    Verify(s.currentTowerSet==3,prefix+"-distinct-effects-without-map-legacy");
    (m,s,t)=New(south);SetInitial(m,s);Map(t,3);Map(t,5);Frame(s,t);
    Resolve(s,t,Position(3),123);Resolve(s,t,Position(5),124);Frame(s,t);
    Verify(s.currentTowerSet==2&&t.Towers.Count==0,prefix+"-fresh-module-reuses-receipts");
}
Console.WriteLine($"ORDER_RUNTIME_BINDING {SourceReceipt.Hashes}");
Console.WriteLine($"ORDER_CORPUS_SHA256 {corpusHash}");
Console.WriteLine($"ORDER_SOURCE_CONTROLS {checks-fails}/{checks} passed; {fails} failed; source-fixture only");
return fails==0?0:1;
