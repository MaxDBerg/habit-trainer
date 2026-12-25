using System.Text.Json;

namespace HabitTrainer;

/// <summary>What has to survive a restart.</summary>
public sealed class ClockState
{
    public double JarSeconds { get; set; }
    public DateTime? LastBreak { get; set; }
    /// <summary>Cards per day as Anki last reported them, so the widget can show them while Anki is closed.</summary>
    public Dictionary<string, int> Days { get; set; } = [];

    /// <summary>Cards per day, oldest first, today last. Anki's day starts at 04:00.</summary>
    public int[] LastDays(int count, DateTime now) => Enumerable.Range(0, count)
        .Select(i => Days.GetValueOrDefault(now.AddHours(-4).Date.AddDays(i - count + 1).ToString("yyyy-MM-dd"))).ToArray();
}

/// <summary>
/// Decides when a break is due. Pure logic (time and activity come in from outside), so it can be tested.
/// jar: fills while the PC is used. interval: N minutes after the last break. times: fixed times of day.
/// The timer kinds wait until someone is at the PC, and missed breaks never add up to more than one.
/// </summary>
public sealed class BreakClock(Settings cfg, ClockState state, DateTime started)
{
    public ClockState State => state;
    DateTime Last => state.LastBreak ?? started;

    public void Tick(double seconds, bool present)
    {
        if (cfg.Trigger == "jar" && present) state.JarSeconds = Math.Min(state.JarSeconds + seconds, cfg.JarMinutes * 60);
    }

    public bool Due(DateTime now, bool present) => present && Reached(now);

    bool Reached(DateTime now) => cfg.Trigger switch
    {
        "interval" => now - Last >= TimeSpan.FromMinutes(cfg.IntervalMinutes),
        "times" => cfg.Times.Select(t => now.Date + TimeOnly.Parse(t).ToTimeSpan()).Any(t => t <= now && t > Last),
        _ => state.JarSeconds >= cfg.JarMinutes * 60,
    };

    public void Done(DateTime now)
    {
        state.JarSeconds = 0;
        state.LastBreak = now;
    }

    /// <summary>0 to 1: how close the next break is.</summary>
    public double Fraction(DateTime now)
    {
        if (Reached(now)) return 1;
        if (cfg.Trigger == "jar") return state.JarSeconds / (cfg.JarMinutes * 60);
        if (cfg.Trigger == "interval") return Math.Clamp((now - Last).TotalMinutes / cfg.IntervalMinutes, 0, 1);
        return Next(now) is { } n ? Math.Clamp(1 - (n - now).TotalMinutes / 60, 0, 1) : 0; // the last hour before a fixed time
    }

    /// <summary>Short text for the taskbar: "42/60", "in 25 min", "13:00".</summary>
    public string Label(DateTime now)
    {
        if (cfg.Trigger == "jar") return $"{Math.Floor(state.JarSeconds / 60)}/{cfg.JarMinutes}";
        if (Reached(now)) return "now";
        if (cfg.Trigger == "interval") return $"in {Math.Max(1, Math.Ceiling(cfg.IntervalMinutes - (now - Last).TotalMinutes))} min";
        return Next(now)?.ToString("HH:mm") ?? "–";
    }

    DateTime? Next(DateTime now)
    {
        if (cfg.Times.Count == 0) return null;
        var today = cfg.Times.Select(t => now.Date + TimeOnly.Parse(t).ToTimeSpan()).Where(t => t > now).ToList();
        return today.Count > 0 ? today.Min() : now.Date.AddDays(1) + TimeOnly.Parse(cfg.Times.Min()!).ToTimeSpan();
    }

    static string PathOnDisk => Path.Combine(Settings.Dir, "state.json");

    public static ClockState LoadState()
    {
        try { return File.Exists(PathOnDisk) ? JsonSerializer.Deserialize<ClockState>(File.ReadAllText(PathOnDisk)) ?? new() : new(); }
        catch { return new(); } // a damaged state file only costs the current jar
    }

    public void Save()
    {
        try { Settings.WriteSafely(PathOnDisk, JsonSerializer.Serialize(state)); }
        catch (Exception e) { Log.Info("save state: " + e.Message); }
    }
}
