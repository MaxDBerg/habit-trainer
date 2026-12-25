using System.Text.Json;

namespace HabitTrainer;

/// <summary>Something else to do at set times, away from Anki: timed holds, or exercises where you write down the reps.</summary>
public sealed class HabitRule
{
    public string Name { get; set; } = "";
    public bool On { get; set; } = true;
    public string Kind { get; set; } = "reps"; // holds | reps
    public List<string> Times { get; set; } = ["09:30", "19:00"];
    /// <summary>How long a session can still be done after its time. After that it counts as missed.</summary>
    public int LastsHours { get; set; } = 4;
    /// <summary>Shortest pause between two finished sessions.</summary>
    public int HoursBetween { get; set; } = 6;

    /// <summary>When it was added. Sessions from before that don't count.</summary>
    public DateTime Since { get; set; }

    // holds
    public int Holds { get; set; } = 10;
    public int HoldSeconds { get; set; } = 10;
    public int RestSeconds { get; set; } = 50;
    /// <summary>Every hold once with the right hand, then once with the left.</summary>
    public bool BothHands { get; set; }
    /// <summary>Pause between right and left.</summary>
    public int SwitchSeconds { get; set; } = 10;

    /// <summary>Asked before the first hold and shown the next time, e.g. "Weight (kg)" or "Effort (1-10)". Empty = don't ask.</summary>
    public string Measure { get; set; } = "Weight (kg)";

    /// <summary>reps: what to count, e.g. "Pull-ups", "Dips".</summary>
    public List<string> Exercises { get; set; } = [];
    /// <summary>Shown on the screen before starting.</summary>
    public string Note { get; set; } = "";
    /// <summary>Reminder texts in order; the last one repeats.</summary>
    public List<string> Reminders { get; set; } = [];
    /// <summary>Lock the screen after this many reminders. 0 = only remind.</summary>
    public int LockAfter { get; set; } = 4;
}

public sealed class HabitEntry
{
    public string Habit { get; set; } = "";
    public DateTime At { get; set; }
    public string Result { get; set; } = ""; // done | hurts | skipped | missed
    public Dictionary<string, double> Values { get; set; } = [];
}

/// <summary>habits.json in the data folder: everything done, skipped and missed.</summary>
public static class HabitLog
{
    public static string PathOnDisk => Path.Combine(Settings.Dir, "habits.json");

    public static List<HabitEntry> Load() =>
        File.Exists(PathOnDisk) ? JsonSerializer.Deserialize<List<HabitEntry>>(File.ReadAllText(PathOnDisk), Settings.Json) ?? [] : [];

    /// <summary>An unreadable file throws here, so it is never overwritten.</summary>
    public static void Add(HabitEntry e) => Settings.WriteSafely(PathOnDisk, JsonSerializer.Serialize<List<HabitEntry>>([.. Load(), e], Settings.Json));
}

/// <summary>When to remind, and when reminding is over. Pure logic, so it can be tested.</summary>
public sealed class HabitClock(HabitRule rule, IEnumerable<HabitEntry> past)
{
    static readonly int[] Waits = [10, 5, 5, 3]; // minutes until the next reminder: closer and closer
    static readonly double Minute = Environment.GetEnvironmentVariable("HABITTRAINER_TEST") == "1" ? 1 : 60; // automated tests don't have half an hour
    DateTime lastDone = Latest(past.Where(e => e.Habit == rule.Name && e.Result == "done"));
    DateTime lastEnd = Latest(past.Where(e => e.Habit == rule.Name && e.Result != "missed"));
    readonly List<DateTime> done = past.Where(e => e.Habit == rule.Name && e.Result == "done").Select(e => e.At).ToList();
    DateTime? slot;
    DateTime next;

    public HabitRule Rule => rule;
    public int Reminders { get; private set; }

    static DateTime Latest(IEnumerable<HabitEntry> e) => e.Select(x => x.At).DefaultIfEmpty().Max();

    /// <summary>Follow the time. Returns the session that just ran out without being done, if any.</summary>
    public DateTime? Tick(DateTime now)
    {
        var current = Slot(now);
        if (current == slot) return null;
        var missed = slot is { } old && lastEnd < old
            && old.AddHours(rule.LastsHours) - lastDone >= TimeSpan.FromHours(rule.HoursBetween) ? slot : null; // done a bit early is not missed
        (slot, Reminders, next) = (current, 0, default);
        return missed;
    }

    DateTime? Slot(DateTime now) => !rule.On ? null : rule.Times
        .SelectMany(t => new[] { now.Date.AddDays(-1), now.Date }.Select(d => d + TimeOnly.Parse(t).ToTimeSpan())) // yesterday's evening can run past midnight
        .Where(t => t >= rule.Since && t <= now && now < t.AddHours(rule.LastsHours)).Select(t => (DateTime?)t).DefaultIfEmpty().Max();

    public bool Open(DateTime now) => slot is { } s && lastEnd < s && now - lastDone >= TimeSpan.FromHours(rule.HoursBetween);

    public bool Due(DateTime now) => Open(now) && now >= next;

    public bool ShouldLock => rule.LockAfter > 0 && Reminders >= rule.LockAfter;

    /// <summary>The text for this reminder; also plans the next one.</summary>
    public string Remind(DateTime now)
    {
        var text = rule.Reminders.Count > 0 ? rule.Reminders[Math.Min(Reminders, rule.Reminders.Count - 1)] : $"Time for: {rule.Name}.";
        next = now.AddSeconds(Waits[Math.Min(Reminders, Waits.Length - 1)] * Minute);
        Reminders++;
        return text;
    }

    /// <summary>Something went wrong, or the window was closed halfway: ask again later.</summary>
    public void Later(DateTime until) => next = until;

    public void Ended(DateTime now, bool finished)
    {
        lastEnd = now;
        if (!finished) return;
        lastDone = now;
        done.Add(now);
    }

    /// <summary>When the next session can start. Not later than now = it's waiting.</summary>
    public DateTime? Next(DateTime now) => rule.Times
        .SelectMany(t => new[] { -1, 0, 1, 2 }.Select(d => now.Date.AddDays(d) + TimeOnly.Parse(t).ToTimeSpan()))
        .Where(t => t >= rule.Since && t > lastEnd)
        .Select(t => (start: lastDone.AddHours(rule.HoursBetween) is var free && free > t ? free : t, end: t.AddHours(rule.LastsHours)))
        .Where(x => x.start < x.end && now < x.end).Select(x => (DateTime?)x.start).DefaultIfEmpty().Min();

    /// <summary>Finished sessions per day, oldest first, today last.</summary>
    public int[] LastDays(int n, DateTime now) =>
        Enumerable.Range(0, n).Select(i => now.Date.AddDays(i - n + 1)).Select(d => done.Count(t => t.Date == d)).ToArray();
}
