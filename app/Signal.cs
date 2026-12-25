using System.Security.Cryptography;
using System.Text;

namespace HabitTrainer;

/// <summary>Lets a second start talk to the copy that is already running on the same data folder: "show" or "quit".</summary>
static class Signal
{
    public static string Name(string dir, string what) =>
        $@"Local\HabitTrainer-{Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(dir.ToLowerInvariant())))[..12]}-{what}";

    /// <summary>False when no copy is running there.</summary>
    public static bool Send(string dir, string what)
    {
        if (!EventWaitHandle.TryOpenExisting(Name(dir, what), out var e)) return false;
        using (e) return e.Set();
    }

    /// <summary>Call this on the window thread; the action runs there too.</summary>
    public static IDisposable On(string what, Action action)
    {
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        var e = new EventWaitHandle(false, EventResetMode.AutoReset, Name(Settings.Dir, what));
        ThreadPool.RegisterWaitForSingleObject(e, (_, _) => ui.Post(_ => action(), null), null, Timeout.Infinite, false);
        return e;
    }
}
