"""Source-wiring checks only (not native GUI, dispatch, or event proof)."""
from pathlib import Path
root=Path(__file__).resolve().parents[2]
def read(p): return (root/p).read_text(encoding="utf-8-sig")
db=read("BossMod/Automation/Planner/PlanDatabase.cs")
win=read("BossMod/Automation/Planner/PlanWindow.cs")
plans=read("BossMod/UI/Settings/PlansPage.cs")
editor=read("BossMod/UI/Planner/PlanEditorWindow.cs")
column=read("BossMod/Replay/Visualization/ColumnPlayerDetails.cs")
allcols=read("BossMod/Replay/Visualization/ColumnPlayersDetails.cs")
detail=read("BossMod/Replay/Visualization/ReplayDetailsWindow.cs")
checks={
 "combined bool dispatches both latches": "RecoveryRequired => _editRecoveryRequired || MembershipRecoveryRequired" in db,
 "both startup witness probes before creation/load": db.index("if (!Absent(MembershipJournalPath))") < db.index("EnumerateFileSystemInfos") < db.index("if (RecoveryRequired)") < db.index("_planStore.Create()") < db.index("foreach (var f in _planStore.EnumerateFiles"),
 "all membership admission includes combined recovery": "NoMembershipWrites => RecoveryRequired || _uncertainPlanWrites.Count != 0" in db,
 "read-only selected plan accessor uses bounds and both locks": "GetSelectedPlan(Type module, Class cls)\n        => !RecoveryRequired && Plans.TryGetValue" in db and "list.Plans.BoundSafeAt(list.SelectedIndex)" in db,
 "live UI rechecks lock after select and add": win.index("TrySelectPlan") < win.index("if (_mgr.Plans.RecoveryRequired)",win.index("TrySelectPlan")) < win.index('UIMisc.M3Button(plans.SelectedIndex') < win.index("TryAddPlan") < win.index("if (_mgr.Plans.RecoveryRequired)",win.index("TryAddPlan")) < win.index("StartPlanEditor"),
 "settings returns after lock raised by row/create": "var changed = DrawPlanRow(info, job, list, i);\n                if (db.RecoveryRequired)" in plans and "DrawCreateRow(info);\n        if (db.RecoveryRequired)" in plans,
 "editor stops controls after save trips lock": "Save();\n            if (_db.RecoveryRequired)\n                return;" in editor and "DrawActions();\n        if (_db.RecoveryRequired)" in editor,
 "replay local draft preserved on same-frame failure": column.index("var selection = DrawPlanSelector") < column.index("if (_planDatabase.RecoveryRequired)",column.index("var selection = DrawPlanSelector")) < column.index("UpdateSelectedPlan(plans, selection)"),
 "replay save-all stops if first write locks": "if (_planDB.RecoveryRequired)\n                return;\n            c?.SaveChanges();" in allcols,
 "replay detail rechecks lock after both receipts": detail.index("TrySelectPlan") < detail.index("if (_plans.RecoveryRequired)",detail.index("TrySelectPlan")) < detail.index("TryAddPlan",detail.index("TrySelectPlan")) < detail.index("if (_plans.RecoveryRequired)",detail.index("TryAddPlan")) < detail.index("plans.SelectedIndex < plans.Plans.Count",detail.index("TryAddPlan")),
}
for label,passed in checks.items():print(("PASS " if passed else "FAIL ")+label)
print(f"RESULT {sum(checks.values())} passed / {len(checks)-sum(checks.values())} failed")
raise SystemExit(0 if all(checks.values()) else 1)
