using System.Text.Json;
using System.Text.Json.Serialization;

namespace HabitTrainer;

/// <summary>One part of a habit's screen. Which fields count depends on the type; the page that draws them is ui/parts.js.</summary>
public sealed class ScreenPart
{
    public static readonly string[] Types = ["text", "short", "number", "long", "scale", "checklist", "timer", "holds"];

    public string Type { get; set; } = "text";
    /// <summary>The question above it. For text: the text itself.</summary>
    public string Label { get; set; } = "";
    /// <summary>Name in habits.json. Set once and then kept, so a new label doesn't cut off the history.</summary>
    public string Key { get; set; } = "";
    /// <summary>Both columns instead of one.</summary>
    public bool Wide { get; set; }
    /// <summary>Done waits for it.</summary>
    public bool Required { get; set; }

    /// <summary>short, number: start with last time's answer.</summary>
    public bool Fill { get; set; }
    public string Unit { get; set; } = "";
    /// <summary>scale: what 0 and 10 mean.</summary>
    public string Low { get; set; } = "";
    public string High { get; set; } = "";
    /// <summary>scale: above this, or above last time, it says to go lighter. 0 = never.</summary>
    public int Warn { get; set; }
    public List<string> Items { get; set; } = [];

    /// <summary>timer: counts down from here. 0 = counts up until stopped.</summary>
    public int Minutes { get; set; }

    // holds
    public int Rounds { get; set; } = 5;
    public int HoldSeconds { get; set; } = 30;
    public int RestSeconds { get; set; } = 30;
    /// <summary>Every hold once with the right hand, then once with the left.</summary>
    public bool BothHands { get; set; }
    /// <summary>Pause between right and left.</summary>
    public int SwitchSeconds { get; set; } = 10;

    public void Clean()
    {
        Label = (Label ?? "").Trim(); Key ??= ""; Unit ??= ""; Low ??= ""; High ??= "";
        Items = (Items ?? []).Select(i => i.Trim()).Where(i => i != "").Distinct().ToList();
        (Minutes, Warn) = (Math.Clamp(Minutes, 0, 240), Math.Clamp(Warn, 0, 10));
        (Rounds, HoldSeconds) = (Math.Clamp(Rounds, 1, 60), Math.Clamp(HoldSeconds, 1, 300));
        (RestSeconds, SwitchSeconds) = (Math.Clamp(RestSeconds, 1, 600), Math.Clamp(SwitchSeconds, 1, 600));
    }
}

/// <summary>Something to do at set times. Its screen is built from parts; without any, it's just a Done button.</summary>
public sealed class HabitRule
{
    public string Name { get; set; } = "";
    public bool On { get; set; } = true;
    public List<string> Times { get; set; } = ["18:00"];
    /// <summary>0 = Sunday to 6 = Saturday. Empty = every day.</summary>
    public List<int> Days { get; set; } = [];
    /// <summary>How long a session can still be done after its time. After that it counts as missed.</summary>
    public int LastsHours { get; set; } = 4;
    /// <summary>Shortest pause between two finished sessions.</summary>
    public int HoursBetween { get; set; } = 6;

    /// <summary>When it was added. Sessions from before that don't count.</summary>
    public DateTime Since { get; set; }

    /// <summary>In reading order: left to right, top to bottom. Null = settings from before 1.1, see Convert.</summary>
    public List<ScreenPart>? Screen { get; set; }
    /// <summary>Done waits for at least one answer, whichever it is.</summary>
    public bool NeedAnswer { get; set; }
    /// <summary>An "It hurts, stop" button on the screen.</summary>
    public bool? Pain { get; set; }

    /// <summary>Reminder texts in order; the last one repeats.</summary>
    public List<string> Reminders { get; set; } = [];
    /// <summary>Lock the screen after this many reminders. 0 = only remind.</summary>
    public int LockAfter { get; set; } = 4;

    [JsonIgnore] public bool HasTimer => Screen?.Any(p => p.Type is "timer" or "holds") ?? false;
    public bool OnDay(DateTime day) => Days.Count == 0 || Days.Contains((int)day.DayOfWeek);

    public void Clean()
    {
        if (Screen == null) Convert();
        Pain ??= false;
        Screen = Screen!.Where(p => ScreenPart.Types.Contains(p.Type)).ToList();
        foreach (var p in Screen) p.Clean();
        var taken = new HashSet<string>();
        foreach (var p in Screen.Where(p => p.Key != "")) if (!taken.Add(p.Key)) p.Key = "";
        foreach (var p in Screen.Where(p => p.Type != "text" && p.Key == ""))
        {
            var name = p.Label != "" ? p.Label : p.Type;
            p.Key = name;
            for (var n = 2; !taken.Add(p.Key); n++) p.Key = $"{name} {n}";
        }
    }

    // ---------- settings from before 1.1: three fixed kinds of screen ----------

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Kind { get; set; } // done | reps | holds
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Minutes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Holds { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? HoldSeconds { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? RestSeconds { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? BothHands { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? SwitchSeconds { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Measure { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Exercises { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Note { get; set; }

    /// <summary>The same screen as before, now made of parts. The keys are the names the old version used in habits.json.</summary>
    void Convert()
    {
        Screen = [];
        Pain ??= Kind is "holds" or "reps";
        if (!string.IsNullOrWhiteSpace(Note)) Screen.Add(new() { Type = "text", Label = Note, Wide = true });
        if (Kind == "holds")
        {
            if (!string.IsNullOrWhiteSpace(Measure)) Screen.Add(new() { Type = "number", Label = Measure, Key = Measure, Fill = true, Wide = true });
            Screen.Add(new() { Type = "holds", Label = "Holds", Key = "holds", Wide = true, Required = true, Rounds = Holds ?? 10, HoldSeconds = HoldSeconds ?? 10, RestSeconds = RestSeconds ?? 50, BothHands = BothHands ?? false, SwitchSeconds = SwitchSeconds ?? 10 });
            if (Pain == true) Screen.Add(new() { Type = "scale", Label = "How much did it hurt?", Key = "pain", Low = "no pain", High = "worst pain", Warn = 3, Wide = true, Required = true });
        }
        else if (Kind == "reps")
        {
            NeedAnswer = true;
            foreach (var x in Exercises is { Count: > 0 } some ? some : [Name]) Screen.Add(new() { Type = "number", Label = x, Key = x, Unit = "reps" });
        }
        else if (Minutes > 0) Screen.Add(new() { Type = "timer", Label = "Timer", Wide = true, Required = true, Minutes = Minutes.Value });
        Kind = Measure = Note = null; Minutes = Holds = HoldSeconds = RestSeconds = SwitchSeconds = null; BothHands = null; Exercises = null;
    }
}

public sealed class HabitEntry
{
    public string Habit { get; set; } = "";
    public DateTime At { get; set; }
    public string Result { get; set; } = ""; // done | hurts | skipped | missed
    /// <summary>Numbers by part key. Timers: minutes. Holds: finished rounds.</summary>
    public Dictionary<string, double> Values { get; set; } = [];
    /// <summary>Written answers by part key. Ticked items are separated by line breaks.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, string>? Texts { get; set; }
}

/// <summary>drafts.json: what is typed on a habit's screen but not finished yet, so a lock that opens never loses it.</summary>
public static class HabitDrafts
{
    public static string PathOnDisk => Path.Combine(Settings.Dir, "drafts.json");

    static Dictionary<string, HabitEntry> Load() =>
        File.Exists(PathOnDisk) ? JsonSerializer.Deserialize<Dictionary<string, HabitEntry>>(File.ReadAllText(PathOnDisk), Settings.Json) ?? [] : [];

    public static HabitEntry? Get(string habit) => Load().GetValueOrDefault(habit);

    /// <param name="draft">null = finished, forget it.</param>
    public static void Set(string habit, HabitEntry? draft)
    {
        var all = Load();
        if (draft == null) { if (!all.Remove(habit)) return; }
        else all[habit] = draft;
        Settings.WriteSafely(PathOnDisk, JsonSerializer.Serialize(all, Settings.Json));
    }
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
        .Where(t => rule.OnDay(t) && t >= rule.Since && t <= now && now < t.AddHours(rule.LastsHours)).Select(t => (DateTime?)t).DefaultIfEmpty().Max();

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
        .SelectMany(t => Enumerable.Range(-1, 10).Select(d => now.Date.AddDays(d) + TimeOnly.Parse(t).ToTimeSpan()))
        .Where(t => rule.OnDay(t) && t >= rule.Since && t > lastEnd)
        .Select(t => (start: lastDone.AddHours(rule.HoursBetween) is var free && free > t ? free : t, end: t.AddHours(rule.LastsHours)))
        .Where(x => x.start < x.end && now < x.end).Select(x => (DateTime?)x.start).DefaultIfEmpty().Min();

    /// <summary>Finished sessions per day, oldest first, today last.</summary>
    public int[] LastDays(int n, DateTime now) =>
        Enumerable.Range(0, n).Select(i => now.Date.AddDays(i - n + 1)).Select(d => done.Count(t => t.Date == d)).ToArray();
}
