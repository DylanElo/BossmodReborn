#!/usr/bin/env python3
"""Exact mechanism source bindings; modeled registry / world / actor boundary."""
import pathlib, hashlib, re
here=pathlib.Path(__file__).resolve().parent
root=here.parents[1]
paths=[root/p for p in (
'BossMod/Modules/Dawntrail/Ultimate/DMU/Phase2.cs',
'BossMod/Modules/Dawntrail/Ultimate/DMU/DMUEnums.cs',
'BossMod/Util/BitMask.cs','BossMod/Util/WPosDir.cs','BossMod/Util/Angle.cs',
'tests/EncounterDecisionCheck/HistoricalForsaken.cs',
'tests/EncounterDecisionCheck/historical-forsaken-v1.json')]
src=paths[0].read_text(encoding='utf-8-sig')
enum=paths[1].read_text(encoding='utf-8-sig')
hist=paths[5].read_text(encoding='utf-8-sig')
def block(src,signature):
    start=src.index(signature)
    opening=src.index('{',start)
    depth=1
    end=opening+1
    while depth:
        depth+=(src[end]=='{')-(src[end]=='}')
        end+=1
    return src[start:end]
def line(src,signature):
    start=src.index(signature)
    return src[start:src.index(';',start)+1]
cls=src.split('sealed class ForsakenShapes(BossModule module) : BossComponent(module)',1)[1]
fields=cls.split('public override void OnEventCast',1)[0].strip().removeprefix('{')
methods=["public override void OnEventCast","public override void OnEventIcon","public override void Update()", "private bool HasPreviousSides", "private void ApplySouthAdjust", "private void RememberTowerPositions", "private void UpdatePirenAssignments", "private bool OneConeOneSpread", "private void UpdatePirenSouthAdjustAssignments", "private void SetupPairs", "public void DrawPirenSafeSpot"]
def selected_enum(name, keys):
    vals=[]
    for k in keys:
        m=re.search(r'(?m)^\s*'+k+r'\s*=\s*([^,\n]+)',enum)
        if not m: raise RuntimeError(k)
        vals.append(k+'='+m.group(1))
    return 'enum '+name+' : uint { '+','.join(vals)+' }'
out=here/'Generated/SourceBindings.cs'
out.parent.mkdir(exist_ok=True)
digests=[(hashlib.sha256(p.read_bytes()).hexdigest(),p.relative_to(root).as_posix()) for p in paths]
out.write_text('using BossMod;\nusing BossMod.Components;\nusing Components=BossMod.Components;\nusing System.Reflection;\n'+selected_enum('AID', ['ThePathOfLight','Spellscatter','Spelldriver','Spellwave'])+'\n'+selected_enum('IconID',['TowerStackIcon','TowerSpreadIcon','TowerConeIcon'])+'\n'
    +block(src,'sealed class PathOfLight(BossModule module)')+'\n'
    +'sealed class ForsakenShapes(BossModule module) : BossComponent(module)\n{\n'+fields+'\n'+'\n'.join(block(cls,n) for n in methods)+'\n}\n'
    +'static class HistoricalSnapshot {\n'+line(hist,'private static T Field<T>')+'\n'+line(hist,'private static string Spot')+'\n'
    +block(hist,'private static string Snapshot').replace('private static string Snapshot','internal static string Snapshot',1)+'\n}\n'
    +'static class SourceReceipt { internal const string Hashes = "'+' '.join(h for h,p in digests)+'"; }\n',encoding='utf-8')
for p in (*paths,out):
    print('ORDER_SOURCE_SHA256',hashlib.sha256(p.read_bytes()).hexdigest(),p.relative_to(root).as_posix())
print(f'ORDER_SOURCE_GENERATION {len(paths)} source/fixture files; 1 generated binding')
