using BossMod.Autorotation;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using RebornMaterial;

namespace BossMod.Replays.Visualization;

// TODO: currently it assumes that there's only one instance that can edit db, it won't refresh if plan is edited and saved in a different instance...
public sealed class ColumnPlayerDetails : Timeline.ColumnGroup
{
    private readonly StateMachineTree _tree;
    private readonly List<int> _phaseBraches;
    private readonly Replay _replay;
    private readonly Replay.Encounter _enc;
    private readonly Replay.Participant _player;
    private readonly Class _playerClass;
    private readonly PlanDatabase _planDatabase;
    private readonly BossModuleRegistry.Info? _moduleInfo;

    private readonly ColumnPlayerActions _actions;
    private readonly ColumnActorStatuses _statuses;

    private readonly ColumnActorHP _hp;
    private readonly ColumnPlayerGauge? _gauge;
    private readonly ColumnSeparator _resourceSep;

    private int _selectedPlan = -1;
    private Plan? _sourcePlan;
    private CooldownPlannerColumns? _planner;
    private readonly List<Replay.Action> _plannerActions = [];

    public bool PlanModified => _planner?.Modified ?? false;

    public ColumnPlayerDetails(Timeline timeline, StateMachineTree tree, List<int> phaseBranches, Replay replay, Replay.Encounter enc, Replay.Participant player, Class playerClass, PlanDatabase planDB)
        : base(timeline)
    {
        _tree = tree;
        _phaseBraches = phaseBranches;
        _replay = replay;
        _enc = enc;
        _player = player;
        _playerClass = playerClass;
        _planDatabase = planDB;
        _moduleInfo = BossModuleRegistry.FindByOID(enc.OID);

        _actions = Add(new ColumnPlayerActions(timeline, tree, phaseBranches, replay, enc, player, playerClass));
        _actions.Name = player.NameHistory.Count > 0 ? player.NameHistory[0].Value.name : "";

        _statuses = Add(new ColumnActorStatuses(timeline, tree, phaseBranches, replay, enc, player));

        _hp = Add(new ColumnActorHP(timeline, tree, phaseBranches, replay, enc, player));
        _gauge = ColumnPlayerGauge.Create(timeline, tree, phaseBranches, replay, enc, player, playerClass);
        if (_gauge != null)
        {
            Add(_gauge);
        }

        _resourceSep = Add(new ColumnSeparator(timeline));

        if (_moduleInfo?.PlanLevel > 0 && !_planDatabase.RecoveryRequired)
        {
            var minTime = _enc.Time.Start.AddSeconds(Timeline.MinTime);
            for (var i = 0; i < _replay.Actions.Count; ++i)
            {
                var a = _replay.Actions[i];
                if (a.Timestamp < minTime)
                {
                    continue;
                }
                if (a.Timestamp > _enc.Time.End)
                {
                    break;
                }
                if (a.Source == _player)
                {
                    _plannerActions.Add(a);
                }
            }
            var plans = _planDatabase.GetPlans(_moduleInfo.ModuleType, _playerClass);
            UpdateSelectedPlan(plans, plans.SelectedIndex);
        }
    }

    public void DrawConfig(UITree tree)
    {
        DrawConfigPlanner(tree);
        foreach (var _1 in tree.Node("Actions"))
        {
            _actions.DrawConfig(tree);
        }

        foreach (var _1 in tree.Node("Statuses"))
        {
            _statuses.DrawConfig(tree);
        }

        foreach (var _1 in tree.Node("Resources"))
        {
            DrawResourceColumnToggle(_hp, "HP");
            if (_gauge != null)
            {
                DrawResourceColumnToggle(_gauge, "Gauge");
            }
        }
    }

    public void SaveChanges()
    {
        if (_planDatabase.RecoveryRequired)
        {
            M3Snackbar.Show(Loc.T(PlanDatabase.RecoveryWarning), severity: M3Severity.Error);
            return;
        }
        if (_moduleInfo != null && _planner != null && _planner.Modified)
        {
            if (_sourcePlan == null)
                return;
            var modified = _planner.Plan.MakeClone();
            if (_planDatabase.UpdatePlan(_sourcePlan, modified) == PlanDatabase.PlanEditResult.Committed)
            {
                _sourcePlan = modified;
                _planner.Modified = false;
            }
            else
            {
                M3Snackbar.Show(_planDatabase.RecoveryRequired ? Loc.T(PlanDatabase.RecoveryWarning) : Loc.T("Plan was not saved; reopen before editing"), severity: M3Severity.Error);
            }
        }
    }

    private void DrawConfigPlanner(UITree tree)
    {
        if (_planDatabase.RecoveryRequired)
        {
            tree.LeafNode(Loc.T(PlanDatabase.RecoveryWarning));
            return;
        }
        if (_moduleInfo == null || _moduleInfo.PlanLevel <= 0)
        {
            tree.LeafNode("Planner: not supported for this encounter");
            return;
        }

        foreach (var _1 in tree.Node("Planner"))
        {
            var plans = _planDatabase.GetPlans(_moduleInfo.ModuleType, _playerClass);
            var selection = DrawPlanSelector(_moduleInfo.ModuleType, plans, _selectedPlan);
            if (_planDatabase.RecoveryRequired)
            {
                tree.LeafNode(Loc.T(PlanDatabase.RecoveryWarning));
                return;
            }
            UpdateSelectedPlan(plans, selection);
            if (_planner != null)
            {
                ImGui.TextUnformatted($"Plan: {_planner.Plan.Name} ({_planner.Plan.Class})");
                _planner.DrawCommonControls();

                var haveDifferentPhaseTimes = false;
                for (var i = 0; i < _tree.Phases.Count; ++i)
                {
                    ref var duration = ref _planner.Plan.PhaseDurations.Ref(i);
                    _planner.Modified |= M3Widgets.Slider($"###phase-duration-{i}", ref duration, 0, _tree.Phases[i].MaxTime,
                        $"{duration:f1} (replay: {_tree.Phases[i].Duration:f1} / {_tree.Phases[i].MaxTime:f1})", ImGui.CalcItemWidth());
                    ImGui.SameLine();
                    ImGui.TextUnformatted(_tree.Phases[i].Name);
                    haveDifferentPhaseTimes |= _planner.Plan.PhaseDurations[i] != _tree.Phases[i].Duration;
                }

                using (ImRaii.Disabled(!haveDifferentPhaseTimes))
                {
                    if (UIMisc.M3Button("Sync phase durations to replay"))
                    {
                        for (var i = 0; i < _tree.Phases.Count; ++i)
                        {
                            _planner.Plan.PhaseDurations[i] = _tree.Phases[i].Duration;
                        }

                        _planner.Modified = true;
                    }
                }
            }
        }
    }

    private int DrawPlanSelector(Type moduleType, PlanDatabase.PlanList list, int selection)
    {
        using (ImRaii.Disabled(_planner?.Modified ?? false))
        {
            selection = UIPlanDatabaseEditor.DrawPlanCombo(list, selection, "###planner");
        }

        var isDefault = selection == list.SelectedIndex;
        ImGui.SameLine();
        if (UIMisc.Checkbox("Default", ref isDefault))
        {
            if (_planDatabase.TrySelectPlan(moduleType, _playerClass, isDefault ? selection : -1) != PlanDatabase.PlanEditResult.Committed)
                M3Snackbar.Show(Loc.T("Plan selection was not saved; recovery may be required"), severity: M3Severity.Error);
            if (_planDatabase.RecoveryRequired)
                return _selectedPlan;
        }
        ImGui.SameLine();
        if (UIMisc.Button("Save", _planner == null || !_planner.Modified, "Current plan was not modified"))
        {
            SaveChanges();
            if (_planDatabase.RecoveryRequired)
                return _selectedPlan;
        }

        ImGui.SameLine();
        if (UIMisc.Button("Copy", _planner == null, "No plan selected") && _planner != null && _moduleInfo != null)
        {
            var copy = _planner.Plan.MakeClone();
            copy.Guid = Guid.NewGuid().ToString();
            copy.Name += " Copy";
            var plans = _planDatabase.GetPlans(_moduleInfo.ModuleType, _playerClass);
            var copiedIndex = _planDatabase.TryAddPlan(copy, select: false) == PlanDatabase.PlanEditResult.Committed
                ? plans.Plans.FindIndex(p => ReferenceEquals(p, copy)) : -1;
            if (_planDatabase.RecoveryRequired)
                return _selectedPlan;
            if (copiedIndex >= 0)
            {
                selection = _selectedPlan = copiedIndex;
                _sourcePlan = copy;
                _planner.Plan.Guid = copy.Guid;
                _planner.Plan.Name = copy.Name;
                _planner.Modified = false;
            }
        }
        ImGui.SameLine();
        if (UIMisc.Button("Revert", _planner == null || !_planner.Modified, "Current plan was not modified") && _planner != null && _moduleInfo != null)
        {
            var plans = _planDatabase.GetPlans(_moduleInfo.ModuleType, _playerClass);
            var current = _sourcePlan == null ? -1 : plans.Plans.FindIndex(p => p.Guid == _sourcePlan.Guid);
            if (current >= 0 && _planDatabase.CanModifyStoredPlan(plans.Plans[current]))
            {
                selection = _selectedPlan = current;
                _sourcePlan = plans.Plans[current];
                _planner.Plan = _sourcePlan.MakeClone();
                _planner.SyncCreateImport();
                _planner.Modified = false;
            }
        }
        ImGui.SameLine();
        if (UIMisc.Button("New", _planner != null && _planner.Modified, "Current plan is modified, save or discard changes") && _moduleInfo != null)
        {
            var plans = _planDatabase.GetPlans(_moduleInfo.ModuleType, _playerClass);
            var plan = new Plan($"New {plans.Plans.Count + 1}", _moduleInfo.ModuleType) { Guid = Guid.NewGuid().ToString(), Class = _playerClass, Level = _moduleInfo.PlanLevel };
            if (_planDatabase.TryAddPlan(plan, select: false) == PlanDatabase.PlanEditResult.Committed)
                selection = plans.Plans.Count - 1;
            if (_planDatabase.RecoveryRequired)
                return _selectedPlan;
        }
        ImGui.SameLine();
        if (UIMisc.Button("Delete", 0, (!ImGui.GetIO().KeyShift, "Hold shift to delete"), (_planner == null, "No plan is selected")) && _moduleInfo != null && _selectedPlan >= 0)
        {
            if (_sourcePlan != null && _planDatabase.CanModifyStoredPlan(_sourcePlan))
            {
                if (_planDatabase.TryDeletePlan(_sourcePlan) == PlanDatabase.PlanEditResult.Committed)
                    selection = -1;
                else
                    M3Snackbar.Show(Loc.T("Plan was not deleted; recovery may be required"), severity: M3Severity.Error);
            }
            else
            {
                M3Snackbar.Show(Loc.T("Delete refused: plan is stale or its last write is uncertain"), severity: M3Severity.Error);
            }
        }

        return selection;
    }

    private void UpdateSelectedPlan(PlanDatabase.PlanList list, int newSelection)
    {
        if (_selectedPlan == newSelection)
        {
            return;
        }

        if (_planner != null)
        {
            Columns.Remove(_planner);
            _planner = null;
        }
        _selectedPlan = newSelection;
        _sourcePlan = null;
        if (_selectedPlan >= 0)
        {
            _sourcePlan = list.Plans[newSelection];
            _planner = AddBefore(new CooldownPlannerColumns(_sourcePlan.MakeClone(), Timeline, _tree, _phaseBraches, false, _plannerActions, _enc.Time.Start), _actions);
        }
    }

    private void DrawResourceColumnToggle(IToggleableColumn col, string name)
    {
        var visible = col.Visible;
        if (UIMisc.Checkbox(name, ref visible))
        {
            col.Visible = visible;
            _resourceSep.Width = _hp.Visible || (_gauge?.Visible ?? false) ? 1 : 0;
        }
    }
}
