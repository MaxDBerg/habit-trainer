using System.Diagnostics;
using Microsoft.Win32;

namespace HabitTrainer;

/// <summary>Installs for the current user, without admin rights: a copy of the exe, a Start menu entry and an entry in Settings > Apps.</summary>
static class Installer
{
    const string Name = "Habit Trainer", UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\HabitTrainer";

    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "HabitTrainer");
    static string Exe => Path.Combine(Folder, "HabitTrainer.exe");
    static string Old => Exe + ".old";
    static string Shortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk");
    static string Me => Environment.ProcessPath!;
    static bool IsInstalled => File.Exists(Exe);
    static bool IsInstalledCopy => string.Equals(Path.GetFullPath(Me), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase);

    /// <summary>The download is one file. A build from source has loose files next to it, and copying only the exe would break it.</summary>
#pragma warning disable IL3000 // an empty location is exactly what we look for
    static bool IsDownload => typeof(Installer).Assembly.Location == "";
#pragma warning restore IL3000

    static Version Version(string exe) => System.Version.TryParse(FileVersionInfo.GetVersionInfo(exe).FileVersion, out var v) ? v : new Version(0, 0);

    /// <summary>Install, update or uninstall if that's what this start is for. True: done, don't start the program.</summary>
    public static bool Handle(string[] args)
    {
        var quiet = args.Contains("--quiet");
        if (args.Contains("--uninstall")) { Uninstall(quiet); return true; }
        if (args.Contains("--install")) { Install(true, quiet); return true; }
        if (IsInstalledCopy) Tidy();
        if (args.Length > 0 || !IsDownload || IsInstalledCopy) return false;

        if (IsInstalled)
        {
            if (Version(Me) <= Version(Exe)) { Run(); return true; } // an old download was opened again
            var update = new TaskDialogButton("Update");
            if (Ask($"Update to version {Show(Me)}?", $"Version {Show(Exe)} is installed. Your settings and history stay as they are.", null, update) == update)
                Install(Startup.Enabled, quiet);
            return true;
        }
        if (File.Exists(Settings.PathOnDisk)) return false; // chose "Just run it" before

        TaskDialogButton install = new("Install"), run = new("Just run it");
        var startup = new TaskDialogVerificationCheckBox("Start with Windows", true);
        var answer = Ask("Install Habit Trainer?", "It is installed for you only, without admin rights. You can remove it under Settings > Apps.", startup, install, run);
        if (answer == run) return false;
        if (answer == install) Install(startup.Checked, quiet);
        return true;
    }

    static string Show(string exe) => Version(exe).ToString(3);

    static TaskDialogButton Ask(string heading, string text, TaskDialogVerificationCheckBox? box, params TaskDialogButton[] buttons)
    {
        var page = new TaskDialogPage { Caption = Name, Heading = heading, Text = text, Verification = box, AllowCancel = true, Icon = new TaskDialogIcon(Icon.ExtractAssociatedIcon(Me)!) };
        foreach (var b in buttons) page.Buttons.Add(b);
        page.Buttons.Add(TaskDialogButton.Cancel);
        page.DefaultButton = buttons[0];
        return TaskDialog.ShowDialog(page, TaskDialogStartupLocation.CenterScreen);
    }

    static void Run() => Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true });

    static void Install(bool startup, bool quiet)
    {
        try
        {
            if (!IsDownload) throw new InvalidOperationException("This is a build from source. Run build.ps1 and install release\\HabitTrainer.exe.");
            StopRunning();
            Directory.CreateDirectory(Folder);
            if (!IsInstalledCopy) Copy();
            MakeShortcut();
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", Name);
                k.SetValue("DisplayVersion", Show(Exe));
                k.SetValue("Publisher", "MaxDBerg");
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Folder);
                k.SetValue("UninstallString", $"\"{Exe}\" --uninstall");
                k.SetValue("QuietUninstallString", $"\"{Exe}\" --uninstall --quiet");
                k.SetValue("NoModify", 1);
                k.SetValue("NoRepair", 1);
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024));
            }
            Startup.Set(startup, Exe);
            if (!quiet) Run();
        }
        catch (Exception e)
        {
            if (quiet) { Environment.ExitCode = 1; Console.Error.WriteLine(e.Message); }
            else MessageBox.Show("Couldn't install:\n" + e.Message, Name);
        }
    }

    /// <summary>
    /// Windows can hold on to the old file for a while after the program closed: it can't be overwritten then, but it can be
    /// moved aside. The first start of the new version removes it.
    /// </summary>
    static void Copy()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (IsInstalled) File.Move(Exe, Old, true);
                try { File.Copy(Me, Exe, true); }
                catch { if (File.Exists(Old)) File.Move(Old, Exe, true); throw; } // never leave them without a program
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 40) { Thread.Sleep(250); }
        }
    }

    /// <summary>What an update moved aside. Still held: next time.</summary>
    static void Tidy()
    {
        try { File.Delete(Old); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void StopRunning()
    {
        if (!Signal.Send(Settings.DefaultDir, "quit")) return;
        for (var i = 0; i < 40 && Mutex.TryOpenExisting(Signal.Name(Settings.DefaultDir, "one"), out var m); i++) { m.Dispose(); Thread.Sleep(250); }
    }

    static void MakeShortcut()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var link = shell.CreateShortcut(Shortcut);
        link.TargetPath = Exe;
        link.WorkingDirectory = Folder;
        link.Description = Name;
        link.Save();
    }

    static void Uninstall(bool quiet)
    {
        var wipe = new TaskDialogVerificationCheckBox("Also delete my settings and history");
        var remove = new TaskDialogButton("Uninstall");
        if (!quiet && Ask("Uninstall Habit Trainer?", "Your Anki cards and reviews stay in Anki.", wipe, remove) != remove) return;
        StopRunning();
        Startup.Set(false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        File.Delete(Shortcut);
        if (!quiet && wipe.Checked) Delete(Settings.DefaultDir);
        if (!File.Exists(Exe)) return;
        if (!IsInstalledCopy) { Delete(Folder); return; }
        // A running exe can't delete itself: cmd does it a moment after we're gone. Only our own file, and the folder if it's empty then.
        Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c ping -n 4 127.0.0.1 >nul & del /q \"{Exe}\" \"{Old}\" & rmdir \"{Folder}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
    }

    static void Delete(string folder)
    {
        for (var attempt = 1; Directory.Exists(folder); attempt++)
        {
            try { Directory.Delete(folder, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == 20) { MessageBox.Show($"Couldn't delete {folder}. You can remove it yourself.", Name); return; }
                Thread.Sleep(250); // the browser part closes a little later
            }
        }
    }
}
