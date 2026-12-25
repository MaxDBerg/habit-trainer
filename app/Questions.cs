using System.Text.Json;

namespace HabitTrainer;

/// <summary>Something asked while studying. The answer is filled in later by whoever answers: see questions.json in the data folder.</summary>
public sealed class Question
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public DateTime Asked { get; set; } = DateTime.Now;
    public string Text { get; set; } = "";
    /// <summary>Empty until answered.</summary>
    public string Answer { get; set; } = "";
    /// <summary>The answer has been shown at the end of a break.</summary>
    public bool Read { get; set; }
    public long Note { get; set; }
    public string Deck { get; set; } = "";
    /// <summary>What the card showed at that moment.</summary>
    public string Screen { get; set; } = "";
}

/// <summary>Read fresh every time, because answers are written into the file from outside.</summary>
public static class Questions
{
    public static string PathOnDisk => Path.Combine(Settings.Dir, "questions.json");

    public static List<Question> Load() =>
        File.Exists(PathOnDisk) ? JsonSerializer.Deserialize<List<Question>>(File.ReadAllText(PathOnDisk), Settings.Json) ?? [] : [];

    static void Save(List<Question> all) => Settings.WriteSafely(PathOnDisk, JsonSerializer.Serialize(all, Settings.Json));

    /// <summary>An unreadable file throws here, so it is never overwritten.</summary>
    public static void Add(Question q) => Save([.. Load(), q]);

    public static List<Question> About(long note) => Load().Where(q => q.Note == note).ToList();

    /// <summary>Answers nobody has seen yet; from now on they count as seen.</summary>
    public static List<Question> TakeNew()
    {
        var all = Load();
        var fresh = all.Where(q => q.Answer != "" && !q.Read).ToList();
        if (fresh.Count == 0) return fresh;
        foreach (var q in fresh) q.Read = true;
        Save(all);
        return fresh;
    }
}
