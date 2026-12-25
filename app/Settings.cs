using System.Text.Json;

namespace HabitTrainer;

/// <summary>Which field of a note type to read aloud, and where to keep the recording (empty = only play it here).</summary>
public sealed class ReadRule
{
    public string From { get; set; } = "";
    public string SaveTo { get; set; } = "";
}

/// <summary>One deck's share of every break: this many cards, of which at most this many new.</summary>
public sealed class DeckRule
{
    public string Name { get; set; } = "";
    public int Cards { get; set; } = 10;
    public int New { get; set; } = 5;
}

/// <summary>settings.json in the data folder. The setup screen writes it; it can also be edited by hand.</summary>
public sealed class Settings
{
    // What to study
    /// <summary>Studied in this order in every break.</summary>
    public List<DeckRule> Decks { get; set; } = [];
    /// <summary>When a deck has too little for half its share, take cards that are due soon as well.</summary>
    public bool StudyAhead { get; set; }
    /// <summary>Play a card's sounds by themselves. Off: only on a click or R.</summary>
    public bool PlaySounds { get; set; } = true;
    /// <summary>Percent. The text also grows with the window.</summary>
    public int TextSize { get; set; } = 100;
    public bool FourButtons { get; set; }
    /// <summary>After a pause of two months or more, one right answer sends a card at most this far away. 0 = leave it to Anki.</summary>
    public int ComebackDays { get; set; } = 21;
    /// <summary>No card goes further away than this. 0 = leave it to Anki.</summary>
    public int MaxGapDays { get; set; }

    // When
    public string Trigger { get; set; } = "jar"; // jar | interval | times
    public int JarMinutes { get; set; } = 60;
    /// <summary>Watching a video counts as using the PC, also without touching anything.</summary>
    public bool CountVideo { get; set; } = true;
    public int IntervalMinutes { get; set; } = 90;
    public List<string> Times { get; set; } = ["09:00", "13:00", "19:00"];

    /// <summary>Other things to do at set times, next to the cards.</summary>
    public List<HabitRule> Habits { get; set; } = [];

    // How strict
    public string Strictness { get; set; } = "normal"; // gentle | normal | strict
    /// <summary>Extra programs that count as games. Steam games and fullscreen apps are noticed anyway.</summary>
    public List<string> Games { get; set; } = [];
    public bool PauseMedia { get; set; } = true;
    public bool TaskbarWidget { get; set; } = true;

    // Anki
    /// <summary>Start Anki in the background ahead of time, so a break opens at once.</summary>
    public bool KeepAnkiReady { get; set; } = true;
    public string AnkiPath { get; set; } = "";
    /// <summary>webBindPort in the AnkiConnect add-on's settings.</summary>
    public int AnkiConnectPort { get; set; } = 8765;
    public string AnkiProfile { get; set; } = "";
    /// <summary>Extra start arguments for Anki, e.g. -b "D:\other\folder".</summary>
    public string AnkiArgs { get; set; } = "";

    // Reading aloud
    public string Voice { get; set; } = "off"; // off | windows | voicevox
    public string VoiceLanguage { get; set; } = "ja-JP";
    public int VoicevoxSpeaker { get; set; }
    public string VoicevoxCredit { get; set; } = "";
    /// <summary>run.exe of the VOICEVOX engine, started when needed. Empty: VOICEVOX has to be open.</summary>
    public string VoicevoxPath { get; set; } = "";
    public Dictionary<string, ReadRule> ReadAloud { get; set; } = [];

    /// <summary>Data folder: settings, log, browser data. --data changes it (for tests or a portable copy).</summary>
    public static string Dir { get; set; } = DefaultDir;
    public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HabitTrainer");
    public static string PathOnDisk => Path.Combine(Dir, "settings.json");

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    public static Settings Load() =>
        File.Exists(PathOnDisk) ? (JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathOnDisk), Json) ?? new Settings()).Clean() : new Settings();

    public void Save() => WriteSafely(PathOnDisk, JsonSerializer.Serialize(Clean(), Json));

    /// <summary>Keep every number in a range that can't make the program unusable (a break every minute, 5,000 cards).</summary>
    public Settings Clean()
    {
        Decks = (Decks ?? []).Where(d => d.Name != "").DistinctBy(d => d.Name).ToList();
        foreach (var d in Decks) (d.Cards, d.New) = (Math.Clamp(d.Cards, 1, 100), Math.Clamp(d.New, 0, 100));
        TextSize = Math.Clamp(TextSize, 50, 200);
        JarMinutes = Math.Clamp(JarMinutes, 5, 600);
        IntervalMinutes = Math.Clamp(IntervalMinutes, 5, 1440);
        ComebackDays = Math.Clamp(ComebackDays, 0, 3650);
        MaxGapDays = Math.Clamp(MaxGapDays, 0, 36500);
        if (Trigger is not ("jar" or "interval" or "times")) Trigger = "jar";
        if (Strictness is not ("gentle" or "normal" or "strict")) Strictness = "normal";
        if (Voice is not ("off" or "windows" or "voicevox")) Voice = "off";
        Times = Tidy(Times);
        Habits = (Habits ?? []).Where(h => h.Name != "").DistinctBy(h => h.Name).ToList();
        foreach (var h in Habits)
        {
            if (h.Kind is not ("holds" or "reps")) h.Kind = "reps";
            h.Times = Tidy(h.Times); h.Exercises ??= []; h.Reminders ??= []; h.Measure ??= "";
            (h.LastsHours, h.HoursBetween, h.LockAfter) = (Math.Clamp(h.LastsHours, 1, 23), Math.Clamp(h.HoursBetween, 0, 23), Math.Clamp(h.LockAfter, 0, 50));
            h.SwitchSeconds = Math.Clamp(h.SwitchSeconds, 1, 600);
            (h.Holds, h.HoldSeconds, h.RestSeconds) = (Math.Clamp(h.Holds, 1, 60), Math.Clamp(h.HoldSeconds, 1, 300), Math.Clamp(h.RestSeconds, 1, 600));
        }
        Games ??= []; ReadAloud ??= [];
        return this;
    }

    static List<string> Tidy(List<string>? times) =>
        (times ?? []).Where(t => TimeOnly.TryParse(t, out _)).Select(t => TimeOnly.Parse(t).ToString("HH:mm")).Distinct().Order().ToList();

    /// <summary>Write next to the file, then swap: a crash halfway never leaves a broken file.</summary>
    public static void WriteSafely(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".new", text);
        File.Move(path + ".new", path, true);
    }
}
