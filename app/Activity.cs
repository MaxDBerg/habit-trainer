using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace HabitTrainer;

/// <summary>Why now is a bad moment: Game = ask again every few minutes, Call = wait quietly.</summary>
public enum Moment { Fine, Game, Call }

/// <summary>
/// Idle time, running games, fullscreen apps and calls, through plain Win32 calls.
/// Never reads keystrokes, window titles or screen content: GetLastInputInfo only says WHEN the last input was.
/// </summary>
public sealed class Activity(Settings cfg)
{
    static readonly string[] NotGames = [@"\Steamworks Shared\", @"\wallpaper_engine\"]; // run all day
    readonly Dictionary<int, string?> pathCache = new();

    /// <summary>Automated tests: pretend someone is at the PC and nothing is in the way.</summary>
    static readonly bool Away = Environment.GetEnvironmentVariable("HABITTRAINER_TEST") == "away"; // nobody touches the PC
    static readonly bool Test = Away || Environment.GetEnvironmentVariable("HABITTRAINER_TEST") == "1";

    public Moment Now()
    {
        if (Test) return Moment.Fine;
        SHQueryUserNotificationState(out var state);
        if (state == 4 /*presentation*/ || MicrophoneInUse()) return Moment.Call;
        var game = state is 2 /*fullscreen app*/ or 3 /*fullscreen game*/ ? "a fullscreen program" : FindRunningGame();
        if (game != null) Log.Info("asking first, because of " + game);
        return game != null ? Moment.Game : Moment.Fine;
    }

    bool IsGame(string name, string? path)
    {
        if (cfg.Games.Any(g => g.Equals(name, StringComparison.OrdinalIgnoreCase))) return true;
        // Anything Steam launched lives under ...\steamapps\common\<Game>\. Steam itself does not.
        return path != null
               && path.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase)
               && !NotGames.Any(n => path.Contains(n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Name of a running game (in front or not), or null.</summary>
    string? FindRunningGame()
    {
        var alive = new HashSet<int>();
        string? found = null;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                alive.Add(p.Id);
                if (found != null) continue;
                string name;
                try { name = p.ProcessName; } catch { continue; }
                if (IsGame(name, ProcessPath(p.Id))) found = name;
            }
        }
        foreach (var dead in pathCache.Keys.Where(k => !alive.Contains(k)).ToList()) pathCache.Remove(dead);
        return found;
    }

    /// <summary>True while any app has the microphone open (= probably in a call).</summary>
    public static bool MicrophoneInUse()
    {
        const string root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(root);
            if (key == null) return false;
            return InUse(key) || (key.OpenSubKey("NonPackaged") is { } np && InUseChildren(np));

            static bool InUseChildren(RegistryKey k)
            {
                using (k) return k.GetSubKeyNames().Any(n => { using var c = k.OpenSubKey(n); return c != null && Stopped(c); });
            }
            static bool InUse(RegistryKey k) =>
                k.GetSubKeyNames().Where(n => n != "NonPackaged")
                    .Any(n => { using var c = k.OpenSubKey(n); return c != null && Stopped(c); });
            static bool Stopped(RegistryKey c) =>
                c.GetValue("LastUsedTimeStart") is long start && start > 0 &&
                c.GetValue("LastUsedTimeStop") is long stop && stop == 0;
        }
        catch
        {
            return false;
        }
    }

    // ---------- Win32 ----------

    string? ProcessPath(int pid)
    {
        if (pathCache.TryGetValue(pid, out var cached)) return cached;
        string? result = null;
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h != IntPtr.Zero)
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            if (QueryFullProcessImageName(h, 0, sb, ref size)) result = sb.ToString();
            CloseHandle(h);
        }
        pathCache[pid] = result;
        return result;
    }

    /// <summary>True while a video plays: browsers and players then ask Windows to keep the screen on. Paused video and music don't.</summary>
    public static bool Watching() => CallNtPowerInformation(16 /*SystemExecutionState*/, IntPtr.Zero, 0, out var state, 4) == 0 && (state & 2 /*ES_DISPLAY_REQUIRED*/) != 0;

    public static int IdleSeconds()
    {
        if (Test) return Away ? 9999 : 0;
        var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref lii)) return 0;
        return (int)(((uint)Environment.TickCount - lii.dwTime) / 1000);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level, IntPtr input, int inputSize, out uint output, int outputSize);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
}
