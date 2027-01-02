"""Static caller-wiring assertions; compiled IPC fixture is separate, and native UI not proven."""
from pathlib import Path
import sys
root=Path(sys.argv[1]) if len(sys.argv)>1 else Path(__file__).resolve().parents[2]

def block_start(path, signature, next_token):
    s=(root/path).read_text(encoding='utf-8-sig')
    start=s.index(signature)
    end=s.index(next_token,start+len(signature))
    return s[start:end]

def early(path, signature, first_effect, receiver, warning=True):
    s=block_start(path,signature,first_effect)
    # Require explicit return before first mutation/normal success route, not mere guard string elsewhere.
    flag=f'{receiver}.RecoveryRequired'
    return flag in s and 'return' in s[s.index(flag):] and (not warning or 'RecoveryWarning' in s)

checks={
  "settings page explicit warning before list/detail": early("BossMod/UI/Settings/PlansPage.cs","public void Draw()", "var avail", "db"),
  "live plan window explicit warning before normal controls": early("BossMod/Automation/Planner/PlanWindow.cs","public override void Draw()", "DrawSuspendToggle(_mgr);", "_mgr.Plans"),
  "existing editor warning before normal controls": early("BossMod/UI/Planner/PlanEditorWindow.cs","protected override void DrawContents()", "if (ImGui.IsWindowFocused", "_db"),
  "editor Save refuses before calling storage": early("BossMod/UI/Planner/PlanEditorWindow.cs","private void Save()", "var newPlan", "_db"),
  "replay visual planner warning before selection": early("BossMod/Replay/Visualization/ColumnPlayerDetails.cs","private void DrawConfigPlanner(UITree tree)", "foreach (var _1 in tree.Node(\"Planner\"))", "_planDatabase"),
  "replay SaveChanges rejects before editing": early("BossMod/Replay/Visualization/ColumnPlayerDetails.cs","public void SaveChanges()", "var modified", "_planDatabase"),
  "replay details explicit warning before controls": early("BossMod/Replay/Visualization/ReplayDetailsWindow.cs","private bool DrawPlans()", "var suspended", "_plans"),
}
p=root/"BossMod/Replay/Visualization/ReplayTimelineWindow.cs"
timeline=p.read_text(encoding="utf-8-sig")
checks["replay timeline warning + save disabled under recovery"]=("_planDatabase.RecoveryRequired" in timeline and "RecoveryWarning" in timeline and "else if (UIMisc.M3Button($\"Save" in timeline)
party=(root/"BossMod/UI/Planner/PlanPartyWindow.cs").read_text(encoding="utf-8-sig")
checks["party comparison cached snapshot withheld with warning"]=("if (_planDatabase.RecoveryRequired)" in party and party.index("RecoveryWarning") < party.index('M3Text.Draw(Loc.F("Party plans for {0}"'))
column=(root/"BossMod/Replay/Visualization/ColumnPlayerDetails.cs").read_text(encoding="utf-8-sig")
checks["replay constructor avoids stale plan selection during recovery"]=("if (_moduleInfo?.PlanLevel > 0 && !_planDatabase.RecoveryRequired)" in column)
for k,v in checks.items(): print(("PASS " if v else "FAIL ")+k)
print(f"RESULT {sum(checks.values())} passed / {len(checks)-sum(checks.values())} failed")
raise SystemExit(0 if all(checks.values()) else 1)
