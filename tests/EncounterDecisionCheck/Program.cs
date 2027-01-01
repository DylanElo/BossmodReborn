using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

internal static class Program
{
    private static int Main(string[] args)
    {
        var dependencies = Environment.GetEnvironmentVariable("BMR_DEPENDENCIES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "addon", "Hooks", "dev");
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            var path = Path.Combine(dependencies, name.Name + ".dll");
            return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
        };
        try { return Run(args); }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string[] args)
    {
        if (args.Length == 6 && args[0] == "--capture-forsaken")
            return HistoricalForsaken.Capture(args[1], args[2], args[3], args[4], args[5]);
        if (args.Length == 2 && args[0] == "--check-historical-forsaken")
        {
            BossMod.Service.Config.Initialize();
            HistoricalForsaken.CheckFile(args[1]);
            return 0;
        }
        if (args.Length == 1 && args[0] == "--check-timeline-observation")
        {
            BossMod.Service.Config.Initialize();
            BossMod.Service.LogHandlerDebug = _ => { };
            EncounterChecks.CheckTimelineObservation();
            return 0;
        }
        if (args.Length == 1 && args[0] == "--check-plan-occurrence-observation")
        {
            BossMod.Service.Config.Initialize();
            BossMod.Service.LogHandlerDebug = _ => { };
            EncounterChecks.CheckPlanOccurrenceObservation();
            return 0;
        }
        if (args.Length != 0) throw new ArgumentException("Unknown EncounterDecisionCheck arguments");
        return EncounterChecks.Run();
    }
}
