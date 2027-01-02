// Exact production method extracted by extract_timeline.py.
using BossMod.Autorotation;
namespace BossMod;
sealed partial class IPCProvider
{
    private PlanExecution.StateData? CurrentStateData(PlanManager planner)
        => _bossmod.ActiveModule is { StateMachine.ActiveState: not null } module && planner.AuthorityPlanner is { } execution && execution.Module == module ? execution.FindCurrentStateData() : null;
}
