namespace HabitTrainer;

static class Program
{
    /// <summary>
    /// HabitTrainer.exe [--data folder] [--overview | --study | --break | --setup]
    /// HabitTrainer.exe --install | --uninstall [--quiet]
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var i = Array.IndexOf(args, "--data");
        if (Installer.Handle(args)) return;
        if (i >= 0 && i + 1 < args.Length) Settings.Dir = Path.GetFullPath(args[i + 1]);
        Directory.CreateDirectory(Settings.Dir);

        // One copy per data folder. Starting it again opens the overview of the copy that is running.
        using var single = new Mutex(true, Signal.Name(Settings.Dir, "one"), out var first);
        if (!first) { Signal.Send(Settings.Dir, "show"); return; }

        var firstRun = !File.Exists(Settings.PathOnDisk);
        Settings cfg;
        try { cfg = Settings.Load(); }
        catch (Exception e)
        {
            MessageBox.Show($"Can't read {Settings.PathOnDisk}:\n{e.Message}", "Habit Trainer");
            return;
        }
        Application.ThreadException += (_, e) => Log.Info("error: " + e.Exception);
        var app = new App(cfg, firstRun || args.Contains("--setup"), args.Contains("--study") ? false : args.Contains("--break") ? true : null);
        if (args.Contains("--overview")) app.OpenHome();
        using var show = Signal.On("show", app.OpenHome);
        using var quit = Signal.On("quit", Application.Exit);
        Application.Run(app);
    }
}
