from pathlib import Path
import re, hashlib
root=Path(__file__).resolve().parents[2]
def read(path): return (root/path).read_text(encoding='utf-8-sig')
def method(src, start):
 i=src.index(start); b=src.index('{',i); d=0
 for k in range(b,len(src)):
  if src[k]=='{': d+=1
  elif src[k]=='}':
   d-=1
   if d==0:return src[i:k+1]
 raise ValueError(start)
fru='BossMod/Modules/Dawntrail/Ultimate/FRU/'
dmu='BossMod/Modules/Dawntrail/Ultimate/DMU/'
m=read('BossMod/Encounters/BossModule.cs')
b=read('BossMod/Encounters/StateMachineBuilder.cs')
f=read(fru+'FRU.cs')
d=read(dmu+'DMU.cs')
fs=read(fru+'FRUStates.cs')
def actor_members(src):
 return '\n'.join(re.findall(r'^    private Actor\? \w+;$|^    public Actor\? \w+\(\) => [^;]+;',src,re.M))
def oid(src):
 # exact OID first enum, namespace replaced by test type
 return method(src,'public enum OID : uint')
def body_methods(src, names): return '\n'.join(method(src,n) for n in names)
predicates=re.findall(r'\.Raw\.Update = (.+?);',fs)
assert len(predicates)==4,predicates
g=Path(__file__).parent/'Generated';g.mkdir(exist_ok=True)
code='''namespace BossMod;
partial class BossModule {
'''+method(m,'public void Update()')+'\n'+method(m,'internal Actor? GetActor(uint enemy)')+'\n}\n'
code+='class FRUSim:BossModule {\n'+oid(read(fru+'FRUEnums.cs'))+'\n'+actor_members(f)+'\n'+method(f,'protected override void UpdateModule()')+'\n'+re.search(r'private static bool IsActorDead\([^\n]+',fs).group(0)+'''
public FRUSim(WorldState ws,Actor primary):base(ws,primary) {
var _module=this; var Module=this;
StateMachine=new StateMachine([
'''+',\n'.join('new StateMachine.Phase(new StateMachine.State{ID='+str(i)+',Duration=100},"P'+str(i+1)+'"){Update='+s+'}' for i,s in enumerate(predicates))+''']);
}
}\n'''
code+='class DMUSim:BossModule {\n'+oid(read(dmu+'DMUEnums.cs'))+'\n'+actor_members(d)+'\n'+method(d,'protected override void UpdateModule()')+'''
public DMUSim(WorldState ws,Actor primary):base(ws,primary){}
public void BindPhase(int phase) {StateMachine.ActivePhaseIndex=phase;UpdateModule();}
}\n'''
code+='class Builder(BossModule module) {\nprotected BossModule Module=module;\n'+body_methods(b,['public State Timeout(', 'public State Condition(', 'public State ComponentCondition<T>(', 'public State ActorCastStart<TAID>(', 'public State ActorCastEnd('])+'''
public sealed class State(StateMachine.State raw){public StateMachine.State Raw=>raw;
public State SetHint(StateMachine.StateHint h,bool condition=true){if(condition) Raw.EndHint|=h;return this;}}
public State SimpleState(uint id,float duration,string name)=>new(new StateMachine.State{ID=id,Duration=duration,Name=name});
}\n'''
(g/'SourceBindings.cs').write_text(code)
for p in ('BossMod/Encounters/BossModule.cs','BossMod/Encounters/StateMachineBuilder.cs','BossMod/Encounters/StateMachine.cs','BossMod/Integrations/TimelineObservationV1.cs',fru+'FRU.cs',fru+'FRUStates.cs',dmu+'DMU.cs',dmu+'DMUEnums.cs'):
 print("SOURCE-SHA256",hashlib.sha256((root/p).read_bytes()).hexdigest(),p)
print("SOURCE-SHA256",hashlib.sha256((g/'SourceBindings.cs').read_bytes()).hexdigest(),"tests/PhaseTransitionEvidenceCheck/Generated/SourceBindings.cs")
print("PHASE_SOURCE_GENERATION 8 source files; 1 generated binding")
