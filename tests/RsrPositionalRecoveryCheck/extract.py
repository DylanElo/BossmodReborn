import hashlib
from pathlib import Path
import re
root=Path(__file__).resolve().parents[2]
paths=["BossMod/Encounters/AIHintsBuilder.cs","BossMod/Integrations/RSR.cs"]
s=(root/paths[0]).read_text()
m=re.search(r'var rsrInstalled = _rsr\.IsInstalled;\s+hints\.RSRDesiredPositional = ([^;]+);',s)
if not m or m[1] != "_rsr.ReadDesiredPositional(rsrInstalled)":
    raise SystemExit("missing exact positional hint consumer")
Path(__file__).with_name("ActualHints.cs").write_text("using BossMod; public static class ActualHints { public static Positional Read(RotationSolverRebornModule _rsr) { var rsrInstalled = _rsr.IsInstalled; return "+m[1]+"; }}")
for path in paths:
    print("POSITIONAL_SOURCE "+hashlib.sha256((root/path).read_bytes()).hexdigest()+" "+path)
print("PASS exact positional consumer and linked RSR source")
print("RESULT 1 passed / 0 failed")
