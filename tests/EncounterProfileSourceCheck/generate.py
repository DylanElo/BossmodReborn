#!/usr/bin/env python3
"""Extract the real test control and production profile fields. No native game fixture."""
import pathlib, re, hashlib
here=pathlib.Path(__file__).resolve().parent
root=here.parents[1]
paths=[
    root/'BossMod/Modules/Dawntrail/Ultimate/DMU/DMUConfig.cs',
    root/'BossMod/Config/PartyRolesConfig.cs',
    root/'tests/EncounterDecisionCheck/EncounterChecks.cs',
    root/'tests/EncounterDecisionCheck/DMUNavigationChecks.cs',
    root/'tests/EncounterDecisionCheck/EncounterProfileScope.cs'
]
def read(path): return path.read_text(encoding='utf-8-sig')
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
    end=src.index(';',start)+1
    return src[start:end]
cfg,roles,runner,nav=(read(p) for p in paths[:4])
decl=[]
for enum in ('NAURArrows','NAURForsaken','P1TeleTrouncingStrategy','P2ForsakenStrategy','P2TrineStrategy'):
    decl.append(re.sub(r'(?m)^\s*\[PropertyDisplay\([^\n]*\)\]\s*$', '',block(cfg,'public enum '+enum+'\n')))
for field in ('public bool UseNAUR','public bool YarnPirenStrategy','public bool YarnPirenSouthAdjust','public NAURArrows NAURArrowsStrategy','public NAURForsaken NAURForsakenStrategy','public P1TeleTrouncingStrategy P1TeleTrouncing =','public P2ForsakenStrategy P2Forsaken =','public P2TrineStrategy P2Trine =','public P1TeleTrouncingStrategy TeleTrouncingStrategy()','public P1TeleTrouncingStrategy TeleTrouncing =>','public P2ForsakenStrategy Forsaken =>','public P2TrineStrategy Trine =>'):
    decl.append(line(cfg,field))
roleDecl=block(roles,'public enum Assignment')+'\n'+line(roles,'public Dictionary<ulong, Assignment> Assignments')
runDecl=block(runner,'private static void RunGroup')
checkDecl=block(runner,'internal static void Check')
teleDecl=block(nav,'private static void CheckYarnTeleStrategy')
partyDecl=block(nav,'private static void DMUParty')
out=here/'Generated/SourceBindings.cs'
out.parent.mkdir(exist_ok=True)
digests=[(hashlib.sha256(p.read_bytes()).hexdigest(),p.relative_to(root).as_posix()) for p in paths if p.exists()]
out.write_text('using BossMod;\nusing BossMod.Dawntrail.Ultimate.DMU;\n'
            +'namespace BossMod.Dawntrail.Ultimate.DMU { public class DMUConfig {\n'+'\n'.join(decl)+'\n}}\n'
            +'namespace BossMod { public class PartyRolesConfig {\n'+roleDecl+'\n}}\n'
            +'internal static class EncounterChecks { private static int _passed; private static int _failedGroups;\n'
            +runDecl+'\n'+checkDecl+'\n'+teleDecl+'\n'+partyDecl+'\n'
            +'internal static void RunProbe(string n,Action a)=>RunGroup(n,a);\n'
            +'internal static void TeleProbe()=>CheckYarnTeleStrategy();\n'
            +'internal static void PartyProbe()=>DMUParty(new Fixture());\n'
            +'internal static int FailedGroups=>_failedGroups;\n}\n'
            +'internal static class SourceReceipt { internal const string Hashes = "'+' '.join(h for h,p in digests)+'"; }\n',encoding='utf-8')
for h,p in digests:
    print('PROFILE_SOURCE_SHA256',h,p)
print('PROFILE_SOURCE_SHA256',hashlib.sha256(out.read_bytes()).hexdigest(),out.relative_to(root).as_posix())
print(f'PROFILE_SOURCE_GENERATION {len(digests)} source files; 1 generated binding')
