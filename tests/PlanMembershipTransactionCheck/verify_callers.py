from pathlib import Path
root=Path(__file__).resolve().parents[2]
src=root/'BossMod'
planner=src/'Automation/Planner/PlanDatabase.cs'
files=[p for p in src.rglob('*.cs') if p!=planner]
legacy=[str(p.relative_to(root)) for p in files if any(x in p.read_text(encoding='utf-8-sig') for x in ['.ModifyPlan(','.ModifyManifest('])]
assert not legacy,legacy
print('PASS no internal UI, replay or IPC caller uses legacy modify entrypoints')
ipc=(src/'Integrations/IPCProvider.Plans.cs').read_text(encoding='utf-8-sig')
assert 'return plans.TrySelectPlan(module!, (Class)classJob, index) == PlanDatabase.PlanEditResult.Committed;' in ipc
assert 'return plans.TryAddPlan(plan, select) == PlanDatabase.PlanEditResult.Committed ? plan.Guid : null;' in ipc
assert 'return plans.TryDeletePlan(plan) == PlanDatabase.PlanEditResult.Committed;' in ipc
print('PASS IPC success responses depend on committed add/select/delete receipts')
editor=(src/'UI/Planner/PlanEditorWindow.cs').read_text(encoding='utf-8-sig')
assert 'if (_db.TryAddPlan(newPlan, select: false) != PlanDatabase.PlanEditResult.Committed)' in editor
assert 'if (_db.TryDeletePlan(_original) != PlanDatabase.PlanEditResult.Committed)' in editor
print('PASS editor only closes or clears dirty state after committed receipt')
settings=(src/'UI/Settings/PlansPage.cs').read_text(encoding='utf-8-sig')
assert settings.count('if (!AddPlan(plan))')==2
assert 'db.TryAddPlan(plan, select: list.SelectedIndex < 0)' in settings
print('PASS settings create/import combine add and selection, exit on noncommit')
plan=(src/'Automation/Planner/PlanWindow.cs').read_text(encoding='utf-8-sig')
assert '_mgr.Plans.TryAddPlan(plan, select: true)' in plan
assert 'if (plans.SelectedIndex >= 0 && plans.SelectedIndex < plans.Plans.Count)' in plan
print('PASS planner no negative-index editor launch after rejected create')
