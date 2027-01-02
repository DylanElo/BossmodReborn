using Dalamud.Game.ClientState.Keys;

namespace BossMod.AI;

internal sealed partial class Broadcast
{
    private readonly AIConfig _config = Service.Config.Get<AIConfig>();
    private readonly List<VirtualKey> _broadcasts = [
        VirtualKey.F10, // target focus
        VirtualKey.T, // target target's target
        VirtualKey.G, // mount
        VirtualKey.SPACE, // jump
        VirtualKey.NUMPAD0, // interact
        VirtualKey.NUMPAD2, // menu navigation
        VirtualKey.NUMPAD4, // menu navigation
        VirtualKey.NUMPAD6, // menu navigation
        VirtualKey.NUMPAD8, // menu navigation
    ];
    private readonly record struct Recipient(IntPtr Window, uint ProcessId, uint ThreadId);
    private readonly BroadcastHeldInputs<VirtualKey, Recipient> _held = new();

    public void Update()
    {
        if (!_config.BroadcastToSlaves)
        {
            ReleaseHeldInputs();
            return;
        }

        List<Recipient>? slaves = null;
        foreach (var vk in _broadcasts)
        {
            var pressed = (GetKeyState((int)vk) & 0x8000) == 0x8000;
            _held.Observe(vk, pressed, GetRecipients, PostTracked, ReportAbandoned);
        }

        IReadOnlyList<Recipient> GetRecipients()
        {
            if (slaves == null)
            {
                slaves = [];
                foreach (var window in EnumerateSlaves())
                {
                    var thread = GetWindowThreadProcessId(window, out var process);
                    if (thread != 0 && process != 0)
                        slaves.Add(new(window, process, thread));
                }
            }
            return slaves;
        }
    }

    // Fault-only/disable/teardown path. No enumeration and no KEYDOWN.
    public void ReleaseHeldInputs(bool final = false)
    {
        int rounds = final ? BroadcastHeldInputs<VirtualKey, Recipient>.MaxReleaseAttempts : 1;
        for (int i = 0; i < rounds && _held.Pending != 0; ++i)
            _held.ReleaseAll(PostTracked, ReportAbandoned);
    }

    private static bool PostTracked(VirtualKey key, Recipient recipient, bool pressed)
    {
        // A destroyed/recycled window should never receive a key intended for
        // its previous owner. The original recipient is no longer addressable.
        var thread = GetWindowThreadProcessId(recipient.Window, out var process);
        if (thread != recipient.ThreadId || process != recipient.ProcessId)
        {
            if (!pressed) ReportAbandoned(key, recipient);
            return !pressed;
        }
        var queued = PostMessageW(recipient.Window, pressed ? 0x0100u : 0x0101u, (ulong)key, 0);
        try { Service.Log($"Broadcast: {key} {(pressed ? "down" : "up")} to {recipient.Window}, queued={queued}"); }
        catch (Exception) { }
        return queued;
    }

    private static void ReportAbandoned(VirtualKey key, Recipient recipient)
    {
        try { Service.Logger.Error($"[Broadcast] Could not confirm release of {key} to prior window {recipient.Window}; release manually if input remains held."); }
        catch (Exception) { }
    }

    public static void BroadcastKeypress(VirtualKey vk)
    {
        foreach (var w in EnumerateSlaves())
        {
            SendKeypress(w, vk);
        }
    }

    private static void SendKeypress(IntPtr hwnd, VirtualKey vk)
    {
        PostMessageW(hwnd, 0x0100, (ulong)vk, 0);
        PostMessageW(hwnd, 0x0101, (ulong)vk, 0);
    }

    private static List<IntPtr> EnumerateSlaves()
    {
        List<IntPtr> res = [];
        var active = GetActiveWindow();
        var activeName = WindowName(active);
        if (activeName.Length == 0)
        {
            return res;
        }

        _ = EnumWindows((hwnd, lparam) =>
        {
            if (hwnd != active && !IsIconic(hwnd) && WindowNameMatches(hwnd, activeName))
            {
                res.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);
        return res;
    }

    private static unsafe string WindowName(IntPtr hwnd)
    {
        var size = GetWindowTextLengthW(hwnd);
        if (size <= 0)
        {
            return "";
        }

        var buf = size < 256 ? stackalloc char[256] : new char[size + 1];
        fixed (char* pbuf = buf)
        {
            var len = GetWindowTextW(hwnd, pbuf, buf.Length);
            return len > 0 ? new(pbuf, 0, len) : "";
        }
    }

    private static unsafe bool WindowNameMatches(IntPtr hwnd, string target)
    {
        var size = GetWindowTextLengthW(hwnd);
        if (size != target.Length)
        {
            return false;
        }

        var buf = size < 256 ? stackalloc char[256] : new char[size + 1];
        fixed (char* pbuf = buf)
        {
            var len = GetWindowTextW(hwnd, pbuf, buf.Length);
            return len == target.Length && buf[..len].SequenceEqual(target);
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr hWnd);

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial int GetWindowTextW(IntPtr hWnd, char* strText, int maxCount);

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetWindowTextLengthW(IntPtr hWnd);

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr GetActiveWindow();

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(IntPtr hWnd, uint msg, ulong wparam, ulong lparam);

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial short GetKeyState(int keyCode);
}
