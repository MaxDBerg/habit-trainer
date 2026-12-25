namespace HabitTrainer;

public static class Log
{
    static readonly object Gate = new();
    public static string PathOnDisk => System.IO.Path.Combine(Settings.Dir, "habit-trainer.log");

    public static void Info(string msg)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}";
        lock (Gate)
        {
            try
            {
                var fi = new FileInfo(PathOnDisk);
                if (fi.Exists && fi.Length > 1_000_000) File.Move(PathOnDisk, PathOnDisk + ".old", true);
                File.AppendAllText(PathOnDisk, line + Environment.NewLine);
            }
            catch
            {
                // logging must never break the app
            }
        }
    }
}
