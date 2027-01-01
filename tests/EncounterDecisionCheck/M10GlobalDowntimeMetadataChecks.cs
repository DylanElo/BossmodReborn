using BossMod;
using BossMod.Autorotation;
using System.Security.Cryptography;
using System.Text;

internal static partial class EncounterChecks
{
    // Four anonymized local M10S observed transitions had Deep Blue targetable and
    // taking damage before and after Red's return. The following both-boss absence
    // remained real. Test the nominal graph/IPC inputs, not rotation dispatch.
    internal static void CheckM10GlobalDowntimeMetadata(BossModule module)
    {
        var sm = module.StateMachine;
        var now = new DateTime(2027, 1, 2, 1, 0, 0, DateTimeKind.Utc);
        var states = new List<StateMachine.State>();
        for (var s = sm.Phases[0].InitialState; s != null; s = s.NextStates is { Length: 1 } next ? next[0] : null)
            states.Add(s);
        StateMachine.State State(uint id) => states.Single(s => s.ID == id);

        var red = State(0x00020000u);
        var blueReturn = State(0x00010020u);
        var bothGone = State(0x00020010u);
        var bothReturn = State(0x00030000u);

        Check((red.EndHint & StateMachine.StateHint.DowntimeEnd) == 0,
            "M10 Red return does not repeat global DowntimeEnd while Blue is damageable");
        Check(red.TargetabilityHint == new StateMachine.TargetabilityTransition(StateMachine.TargetabilitySubject.PrimaryActor, true, 0),
            "M10 Red return preserves primary actor targetability metadata");
        var oldTargetable = module.PrimaryActor.IsTargetable;
        try
        {
            module.PrimaryActor.IsTargetable = false;
            Check(red.Update != null && red.Update(0) == -1, "M10 Red return waits for Red's own targetability");
            module.PrimaryActor.IsTargetable = true;
            Check(red.Update != null && red.Update(0) == 0, "M10 Red return retains Red's own transition");
        }
        finally { module.PrimaryActor.IsTargetable = oldTargetable; }

        // Precisely the old full graph when the intended bit is restored in the hash
        // expression only. This catches changed IDs, durations, successors, or unrelated hints.
        var all = new HashSet<StateMachine.State>();
        var pending = new Stack<StateMachine.State>(sm.Phases.Select(p => p.InitialState));
        while (pending.TryPop(out var s))
            if (all.Add(s))
                foreach (var n in s.NextStates ?? []) pending.Push(n);
        var normalized = string.Join("\n", all.OrderBy(s => s.ID).Select(s =>
            $"{s.ID:X8}:{s.Duration:R}:{s.EndHint | (s.ID == red.ID ? StateMachine.StateHint.DowntimeEnd : StateMachine.StateHint.None)}:{string.Join(',', (s.NextStates ?? []).Select(n => n.ID.ToString("X8")))}"));
        Check(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))) ==
            "FC7D589DE1159D5F55D1FDDCBE9040B16CD507755A52C5ABD4C3C2DB328880AB",
            "M10 full previous timeline structure preserved except redundant Red return flag");

        Check((blueReturn.EndHint & StateMachine.StateHint.DowntimeEnd) != 0 &&
            (bothGone.EndHint & StateMachine.StateHint.DowntimeStart) != 0 &&
            (bothReturn.EndHint & StateMachine.StateHint.DowntimeEnd) != 0,
            "M10 Blue return, both-boss absence and both-boss return remain globally annotated");

        // The older paired-window check skipped unmatched DowntimeEnd bits when uptime
        // was active, which allowed the legacy independent next-start/end timers to disagree.
        bool down = false;
        foreach (var s in states)
        {
            if ((s.EndHint & StateMachine.StateHint.DowntimeStart) != 0)
            {
                Check(!down, $"M10 no duplicate global downtime start at {s.ID:X8}");
                down = true;
            }
            if ((s.EndHint & StateMachine.StateHint.DowntimeEnd) != 0)
            {
                Check(down, $"M10 no unmatched global downtime end at {s.ID:X8}");
                down = false;
            }
        }
        Check(!down, "M10 global downtime hints remain balanced");

        var plan = new PlanExecution(module, null);
        sm.Start(now);
        try
        {
            // Set active state directly for nominal forecast checks; executing mechanic
            // callbacks without a complete replay would be a false lifecycle test.
            float In(StateMachine.StateHint flag)
            {
                var t = sm.NextTransitionWithFlag(flag);
                return t == DateTime.MaxValue ? float.MaxValue : (float)(t - now).TotalSeconds;
            }
            var cones = State(0x00010030u);
            sm.ActiveState = cones;
            var start = In(StateMachine.StateHint.DowntimeStart);
            var end = In(StateMachine.StateHint.DowntimeEnd);
            Check(!plan.FindCurrentStateData().Downtime.Active && Math.Abs(start - 44.3f) < .1f && Math.Abs(end - 60f) < .1f && start < end,
                "M10 Cones nominal timers correctly announce future both-boss downtime, not currently active downtime");

            foreach (var s in states.SkipWhile(s => s != cones).TakeWhile(s => s != bothGone))
            {
                sm.ActiveState = s;
                Check(!plan.FindCurrentStateData().Downtime.Active && In(StateMachine.StateHint.DowntimeStart) < In(StateMachine.StateHint.DowntimeEnd),
                    $"M10 global next-start/end ordering remains uptime at {s.ID:X8}");
            }
            sm.ActiveState = states[states.IndexOf(bothGone) + 1];
            Check(plan.FindCurrentStateData().Downtime.Active && In(StateMachine.StateHint.DowntimeEnd) < In(StateMachine.StateHint.DowntimeStart),
                "M10 both-boss untargetable interval still recognized as authored global downtime");
        }
        finally { sm.Reset(); }
    }
}
