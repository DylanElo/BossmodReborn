#!/usr/bin/env python3
"""Bind exact production assignment methods to isolated synthetic boundary."""
import pathlib, hashlib
here = pathlib.Path(__file__).resolve().parent
path = here.parents[1] / "BossMod/Modules/Dawntrail/Ultimate/DMU/Phase2.cs"
raw=path.read_bytes()
mask=here.parents[1]/"BossMod/Util/BitMask.cs"
sourceHash=hashlib.sha256(raw).hexdigest()
maskHash=hashlib.sha256(mask.read_bytes()).hexdigest()
src=raw.decode("utf-8-sig")
cls=src.split("sealed class ForsakenShapes(BossModule module) : BossComponent(module)",1)[1]
fields=cls.split("public override void OnEventCast",1)[0].strip().removeprefix("{")
def method(signature):
    start=cls.index(signature)
    opening=cls.index("{",start)
    depth=1
    end=opening+1
    while depth:
        depth += (cls[end]=="{")-(cls[end]=="}")
        end += 1
    return cls[start:end]
names=["public override void OnEventCast","public override void OnEventIcon","public override void Update()", "private bool HasPreviousSides", "private void ApplySouthAdjust", "private void RememberTowerPositions", "private void UpdatePirenAssignments", "private bool OneConeOneSpread", "private void UpdatePirenSouthAdjustAssignments", "private void SetupPairs"]
gen=here/"Generated"
gen.mkdir(exist_ok=True)
out=gen/"ForsakenShapes.cs"
out.write_text("// SOURCE "+sourceHash+"\nusing BossMod;\nsealed class ForsakenShapes(BossModule module) : BossComponent(module)\n{\n"+fields+"\n"+"\n\n".join(method(n) for n in names)+"\n}\n"+
    'static class SourceBindingReceipt { public const string AssignmentSha256 = "'+sourceHash+'"; public const string BitMaskSha256 = "'+maskHash+'"; }\n', encoding="utf-8")
root=here.parents[1]
for bound in (path,mask,out):
    print("W8_SOURCE_SHA256",hashlib.sha256(bound.read_bytes()).hexdigest(),bound.relative_to(root).as_posix())
print("W8_SOURCE_GENERATION 2 production files; 1 generated binding")
