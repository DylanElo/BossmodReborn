namespace BossMod.Autorotation;

public static class PlanMigration
{
    public const string FormerDSRKnights = "BossMod.Endwalker.Ultimate.DSW1.DSW1";
    public const string FormerDSRThordan = "BossMod.Endwalker.Ultimate.DSW2.DSW2";
    private const int DSRKnightsPhases = 2;

    public static void Upgrade(Plan plan, string encounter)
    {
        if (!encounter.StartsWith(FormerDSRThordan, StringComparison.Ordinal))
        {
            return;
        }

        if (plan.PhaseDurations.Count > 0)
        {
            plan.PhaseDurations[0] += 3.8f;
            plan.PhaseDurations.InsertRange(0, [126.8f, 41.6f]);
        }

        foreach (var module in plan.Modules)
        {
            foreach (var track in module.Tracks)
            {
                ShiftDSRStates(track);
            }
        }
        ShiftDSRStates(plan.Targeting);
    }

    public static bool AreComplementaryDSR(string first, string second)
        => first == FormerDSRKnights && second == FormerDSRThordan || first == FormerDSRThordan && second == FormerDSRKnights;

    // A combined plan has a single level and a single set of module defaults across
    // both halves. Refuse to give an implicit meaning to incompatible legacy plans.
    public static bool CanCombine(Plan knights, Plan thordan)
    {
        if (knights.IncompleteMigrationInput || thordan.IncompleteMigrationInput
            || knights.Encounter != thordan.Encounter || knights.Class != thordan.Class || knights.Executor != thordan.Executor
            || knights.Level != thordan.Level || knights.PhaseDurations.Count < DSRKnightsPhases || thordan.PhaseDurations.Count <= DSRKnightsPhases
            || knights.Modules.Count != thordan.Modules.Count)
            return false;
        foreach (var k in knights.Modules)
        {
            var i = thordan.Modules.FindIndex(m => m.Type == k.Type);
            if (i < 0)
                return false;
            var t = thordan.Modules[i];
            if (k.Tracks.Count != t.Tracks.Count || k.Defaults.Count != t.Defaults.Count)
                return false;
            for (var track = 0; track < k.Defaults.Count; ++track)
                if (k.Defaults[track] != t.Defaults[track])
                    return false;
        }
        return true;
    }

    // Caller has identified the two distinct legacy origins; phase counts alone are not
    // reliable identifiers for shortened or incomplete plans.
    public static Plan Combine(Plan knights, Plan thordan)
    {
        if (!CanCombine(knights, thordan))
            throw new InvalidOperationException("Cannot combine incompatible plans");
        var res = thordan.MakeClone();
        res.Guid = Guid.NewGuid().ToString();
        res.Name = $"{knights.Name} + {thordan.Name}";
        res.Executor = thordan.Executor;

        var phases = Math.Min(DSRKnightsPhases, Math.Min(knights.PhaseDurations.Count, res.PhaseDurations.Count));
        for (var i = 0; i < phases; ++i)
        {
            res.PhaseDurations[i] = knights.PhaseDurations[i];
        }

        var copiedKnights = knights.MakeClone();
        foreach (var source in copiedKnights.Modules)
        {
            var index = res.Modules.FindIndex(m => m.Type == source.Type);
            var tracks = res.Modules[index].Tracks;
            for (var i = 0; i < tracks.Count; ++i)
            {
                tracks[i].InsertRange(0, source.Tracks[i]);
            }
        }
        res.Targeting.InsertRange(0, copiedKnights.Targeting);
        return res;
    }

    private static void ShiftDSRStates(List<Plan.Entry> entries)
    {
        foreach (ref var entry in entries.AsSpan())
        {
            entry.StateID += entry.StateID >> 24 == 1u ? 0x01010000u : 0x01000000u;
        }
    }
}
