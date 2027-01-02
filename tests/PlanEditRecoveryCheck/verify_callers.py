"""Static wiring checks only; not proof of native UI or IPC behavior."""
from pathlib import Path
root=Path(__file__).resolve().parents[2]
def read(name): return (root/name).read_text(encoding="utf-8-sig")
editor=read("BossMod/UI/Planner/PlanEditorWindow.cs")
replay=read("BossMod/Replay/Visualization/ColumnPlayerDetails.cs")
ipc=read("BossMod/Integrations/IPCProvider.Plans.cs")
settings=read("BossMod/UI/Settings/PlansPage.cs")
checks={
    "editor stale GUID checked before add fallback": editor.index("if (!stillStored && _db.ContainsPlanGuid") < editor.index("_db.TryAddPlan(newPlan, select: false)"),
    "editor existing update checks receipt": "result != PlanDatabase.PlanEditResult.Committed" in editor,
    "editor save-close retains modified": "Save();\n                if (!_planner.Modified)" in editor,
    "editor delete checks admission first": editor.index("if (!_db.CanModifyStoredPlan(_original))") < editor.index("_db.TryDeletePlan(_original)"),
    "replay save uses captured original": "_planDatabase.UpdatePlan(_sourcePlan, modified)" in replay and "_sourcePlan = list.Plans[newSelection];" in replay,
    "replay receipt sets captured source only on commit": replay.index("== PlanDatabase.PlanEditResult.Committed") < replay.index("_sourcePlan = modified;"),
    "replay delete admitted by captured reference": "if (_sourcePlan != null && _planDatabase.CanModifyStoredPlan(_sourcePlan))" in replay,
    "IPC delete refusal returns false": "if (!plans.CanModifyStoredPlan(plan))\n                return false;" in ipc,
    "settings delete refusal returns false before delete": settings.index("if (!db.CanModifyStoredPlan(plan))") < settings.index("db.TryDeletePlan(plan)")
}
for k,v in checks.items(): print(("PASS " if v else "FAIL ")+k)
assert all(checks.values())
