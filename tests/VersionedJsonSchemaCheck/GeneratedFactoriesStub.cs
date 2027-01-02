namespace BossMod;

// The tests link the real JSON I/O. Game type lookup is never exercised.
internal static class GeneratedFactories
{
    public static Type? FindType(string name) => throw new NotSupportedException(name);
}

// Staging cleanup is logged in production; test output has no game logging service.
internal static class Service
{
    public static void Log(string message) => Console.WriteLine(message);
}
