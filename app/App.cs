using System.Text.Json.Nodes;
using System.Text.Json;
using Microsoft.Win32;

namespace HabitTrainer;

/// <summary>Start with Windows (current user only).</summary>
static class Startup
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool Enabled
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue("HabitTrainer") != null; }
        set { if (value != Enabled) Set(value, Application.ExecutablePath); }
    }

    public static void Set(bool on, string exe = "")
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        if (on) k.SetValue("HabitTrainer", $"\"{exe}\"" + (Settings.Dir == Settings.DefaultDir ? "" : $" --data \"{Settings.Dir}\""));
        else k.DeleteValue("HabitTrainer", false);
    }
}

/// <summary>Every 2 seconds: is someone at the PC, is a break due, is now a good moment?</summary>
public sealed class App : ApplicationContext
{
    const int AskAgainMinutes = 5, LaterMinutes = 15, SnoozeMinutes = 5, ProblemMinutes = 10;

    Settings cfg;
    Anki anki;
    Voice voice;
    Activity activity;
    BreakClock clock;
    readonly NotifyIcon tray;
    TaskbarWidget? widget;
    readonly System.Windows.Forms.Timer loop = new() { Interval = 2000 };

    LockWindow? window;
    List<HabitClock> habits = [];
    SetupWindow? setup;
    HomeWindow? home;
    Popup? popup;
    bool busy, pcLocked, snoozed;
    DateTime last = DateTime.Now, lastSave = DateTime.Now, quietUntil, pausedUntil, daysAt;
    DateTime warmAt = DateTime.Now.AddSeconds(15); // not in the middle of everything else that starts with Windows
    bool nearBreak;
    string iconKey = "";

    /// <param name="breakNow">Open a break right away: true = locked, false = ordinary window.</param>
    public App(Settings cfg, bool openSetup, bool? breakNow)
    {
        this.cfg = cfg;
        anki = new Anki(cfg);
        voice = new Voice(cfg);
        activity = new Activity(cfg);
        clock = new BreakClock(cfg, BreakClock.LoadState(), DateTime.Now);
        LoadHabits();
        tray = new NotifyIcon { Visible = true, Text = "Habit Trainer", Icon = JarIcon.Draw(0, false), ContextMenuStrip = Menu() };
        tray.DoubleClick += (_, _) => OpenHome();
        ShowWidget();
        SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason == SessionSwitchReason.SessionLock) pcLocked = true;
            if (e.Reason == SessionSwitchReason.SessionUnlock) pcLocked = false;
        };
        loop.Tick += async (_, _) => await Step();
        loop.Start();
        Log.Info($"start: trigger={cfg.Trigger} strictness={cfg.Strictness} decks={cfg.Decks.Count}");
        if (openSetup) OpenSetup();
        else if (breakNow is { } locked) _ = StartBreak(locked);
    }

    ContextMenuStrip Menu()
    {
        var m = new ContextMenuStrip();
        m.Items.Add("Overview", null, (_, _) => OpenHome());
        if (cfg.Decks.Count > 0)
        {
            m.Items.Add("Study now", null, (_, _) => StudyNow());
            m.Items.Add("Start a break", null, async (_, _) => await StartBreak(cfg.Strictness != "gentle"));
        }
        var now = new ToolStripMenuItem("Do now") { Visible = habits.Count > 0 };
        foreach (var h in habits) now.DropDownItems.Add(h.Rule.Name, null, (_, _) => OpenHabit(h, false));
        m.Items.Add(now);
        m.Items.Add("Pause for 1 hour", null, (_, _) => { ClosePopup(); quietUntil = pausedUntil = DateTime.Now.AddHours(1); Log.Info("paused 1 hour"); });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Setup…", null, (_, _) => OpenSetup());
        m.Items.Add("Open data folder", null, (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Settings.Dir) { UseShellExecute = true }));
        m.Items.Add("Quit", null, (_, _) => ExitThread());
        return m;
    }

    void ShowWidget()
    {
        if (cfg.TaskbarWidget && widget == null) widget = new TaskbarWidget(OpenHome, tray.ContextMenuStrip!);
        else if (!cfg.TaskbarWidget) { widget?.Dispose(); widget = null; }
    }

    async Task Step()
    {
        if (busy) return;
        busy = true;
        try
        {
            var now = DateTime.Now;
            var seconds = Math.Min(5, (now - last).TotalSeconds); // sleep and hibernation don't fill the jar
            last = now;
            var idle = Activity.IdleSeconds();
            var watching = cfg.CountVideo && idle >= 10 && Activity.Watching();
            var here = idle < 10 || watching;
            if (window == null && !pcLocked && cfg.Decks.Count > 0) clock.Tick(seconds, idle < 180 || watching);
            if (now - lastSave > TimeSpan.FromMinutes(1)) { lastSave = now; clock.Save(); }
            if (now - daysAt > TimeSpan.FromMinutes(5)) { daysAt = now; await LoadDays(); }
            WarmUp(now);
            Draw(now);
            foreach (var h in habits)
                if (h.Tick(now) is { } slot && window == null) Write(h, slot, "missed");
            if (window == null && setup == null && popup == null && !pcLocked && now >= pausedUntil && here
                && habits.FirstOrDefault(h => h.Due(now)) is { } habit && RemindHabit(habit, now)) return;
            if (window == null && setup == null && popup == null && !pcLocked && cfg.Decks.Count > 0 && now >= quietUntil && clock.Due(now, here))
                await Offer(now);
        }
        catch (Exception e) { Log.Info("step: " + e); }
        finally { busy = false; }
    }

    // ---------- overview ----------

    public void OpenHome()
    {
        if (home != null)
        {
            if (home.WindowState == FormWindowState.Minimized) home.WindowState = FormWindowState.Normal;
            home.Activate();
            _ = home.Reload();
            return;
        }
        ClosePopup();
        home = new HomeWindow(() => cfg, Status, async () =>
        {
            if (cfg.Decks.Count == 0) return [];
            await anki.Ready();
            return await anki.Overview(DateTime.Now);
        }, (what, name) =>
        {
            if (what == "study") StudyNow();
            else if (what == "setup") OpenSetup();
            else if (what == "habit" && habits.FirstOrDefault(h => h.Rule.Name == name) is { } h) OpenHabit(h, false);
        });
        home.FormClosed += (_, _) => home = null;
        home.Show();
    }

    JsonObject Status()
    {
        var now = DateTime.Now;
        List<HabitEntry> log = [];
        try { log = HabitLog.Load().Where(e => e.At > now.AddDays(-120) || e.Texts != null).OrderBy(e => e.At).ToList(); }
        catch (Exception e) { Log.Info("habit log: " + e.Message); }
        var due = clock.Fraction(now) >= 1;
        var tops = cfg.Decks.Select(d => d.Name.Split("::")[0]).Distinct().ToList();
        return new JsonObject
        {
            ["today"] = now.ToString("yyyy-MM-dd"),
            ["cards"] = cfg.Decks.Count == 0 ? null : new JsonObject
            {
                ["name"] = tops.Count == 1 ? tops[0] : "Anki cards", ["now"] = due, ["fraction"] = clock.Fraction(now),
                ["next"] = due ? "Time for a break" : cfg.Trigger == "jar" ? $"{clock.Label(now)} min" : clock.Label(now),
            },
            ["habits"] = new JsonArray(habits.Where(h => h.Rule.On).Select(h =>
            {
                var next = h.Next(now);
                return (JsonNode)new JsonObject
                {
                    ["name"] = h.Rule.Name, ["screen"] = JsonSerializer.SerializeToNode(h.Rule.Screen, Settings.Json), ["planned"] = h.Rule.OnDay(now) ? h.Rule.Times.Count : 0, ["times"] = h.Rule.Times.Count, ["now"] = next <= now,
                    ["next"] = next is not { } t ? "Nothing planned" : t <= now ? "Now" : t.Date == now.Date ? $"Today {t:HH:mm}" : t.Date == now.Date.AddDays(1) ? $"Tomorrow {t:HH:mm}" : t.ToString("ddd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                    ["sessions"] = JsonSerializer.SerializeToNode(log.Where(e => e.Habit == h.Rule.Name), Settings.Json),
                };
            }).ToArray()),
        };
    }

    // ---------- habits ----------

    void LoadHabits()
    {
        List<HabitEntry> past = [];
        try { past = HabitLog.Load(); }
        catch (Exception e) { Log.Info("habit log: " + e.Message); }
        habits = cfg.Habits.Select(r => new HabitClock(r, past)).ToList();
        foreach (var h in habits) h.Tick(DateTime.Now);
    }

    static void Write(HabitClock h, DateTime at, string result)
    {
        try { HabitLog.Add(new HabitEntry { Habit = h.Rule.Name, At = at, Result = result }); }
        catch (Exception e) { Log.Info("habit log: " + e.Message); }
        Log.Info($"habit {h.Rule.Name}: {result}");
    }

    /// <summary>Remind, more often each time, and lock in the end. During a game it only reminds; during a call it waits.</summary>
    bool RemindHabit(HabitClock h, DateTime now)
    {
        var moment = activity.Now();
        if (moment == Moment.Call) return false;
        var lockNow = h.ShouldLock && moment == Moment.Fine;
        var text = h.Remind(now);
        Log.Info($"habit {h.Rule.Name}: reminder {h.Reminders}{(lockNow ? ", then lock" : "")}");
        void Start() => OpenHabit(h, true);
        if (lockNow) Say(s => $"{text}\nThe screen locks in {s} seconds.", 30, Start, ("Start now", Start));
        else Say(text, 45, null, ("Start now", Start), ("Not yet", () => { }));
        return true;
    }

    async void OpenHabit(HabitClock h, bool locked)
    {
        if (window != null) { window.Activate(); return; }
        ClosePopup();
        List<string> paused = [];
        Log.Info($"habit {h.Rule.Name}: start, locked={locked}");
        window = new HabitWindow(cfg, h.Rule, locked, async () =>
        {
            // The timer is only a small box from here on: watch or listen to whatever you like.
            var playing = paused;
            paused = [];
            await Media.Resume(playing);
        }, async result =>
        {
            Log.Info($"habit {h.Rule.Name}: {result}");
            window = null;
            var now = DateTime.Now;
            if (result is not ("done" or "hurts" or "skipped")) h.Later(now.AddMinutes(result == "error" ? ProblemMinutes : SnoozeMinutes));
            else h.Ended(now, result == "done");
            _ = home?.Reload();
            if (quietUntil < now.AddMinutes(SnoozeMinutes)) quietUntil = now.AddMinutes(SnoozeMinutes); // no cards right on top of it
            await Task.Delay(800);
            await Media.Resume(paused);
        });
        window.Show();
        if (cfg.PauseMedia && h.Rule.HasTimer) paused = await Media.PauseAll();
    }

    /// <summary>Have Anki running before it's needed: shortly after the start, and again when a break gets close.</summary>
    async void WarmUp(DateTime now)
    {
        var near = clock.Fraction(now) >= 0.9;
        if (near && !nearBreak) warmAt = now;
        nearBreak = near;
        if (!cfg.KeepAnkiReady || cfg.Decks.Count == 0 || window != null || now < warmAt) return;
        warmAt = DateTime.MaxValue;
        try { await Web.KeepWarm(); }
        catch (Exception e) { Log.Info("browser not ready yet: " + e.Message); }
        try { await anki.Ready(); daysAt = default; }
        catch (Exception e) { Log.Info("Anki not ready yet: " + e.Message); }
    }

    /// <summary>A break is due. Pick the moment, check that there is something to study, then remind or lock.</summary>
    async Task Offer(DateTime now)
    {
        switch (activity.Now())
        {
            case Moment.Call: return; // presentation or microphone in use: wait, say nothing
            case Moment.Game:
                quietUntil = now.AddMinutes(AskAgainMinutes);
                Say("Time for a few cards. Ready to stop for a moment?", 30, null, ("Start now", () => _ = StartBreak(cfg.Strictness != "gentle")), ("Not yet", () => { }));
                return;
        }
        if (await Cards() is not { } cards) return;
        voice.Warm();
        if (cfg.Strictness == "gentle")
        {
            void Later() => quietUntil = DateTime.Now.AddMinutes(LaterMinutes);
            Say($"Time for {Count(cards)}.", 90, Later, ("Start", () => Open(cards, false)), ($"In {LaterMinutes} min", Later));
            return;
        }
        List<(string, Action)> buttons = [("Start now", () => Open(cards, true))];
        if (cfg.Strictness == "normal" && !snoozed)
            buttons.Add(($"In {SnoozeMinutes} min", () => { snoozed = true; quietUntil = DateTime.Now.AddMinutes(SnoozeMinutes); }));
        Say(s => $"Break in {s} seconds: {Count(cards)}.", cfg.Strictness == "strict" ? 30 : 60, () => Open(cards, true), [.. buttons]);
    }

    static string Count(List<Part> parts) => parts.Sum(p => p.Cards.Count) is var n && n == 1 ? "1 card" : $"{n} cards";

    /// <summary>Cards for a break, or null after telling the user why there are none. No cards or no Anki never locks.</summary>
    async Task<List<Part>?> Cards()
    {
        try
        {
            await anki.Ready();
            var cards = await anki.Pick();
            if (cards.Count > 0) return cards;
            clock.Done(DateTime.Now);
            clock.Save();
            Say("Nothing left to study in Anki right now. Enjoy your time.", 15, null, ("OK", () => { }));
        }
        catch (Exception e)
        {
            Log.Info("no break: " + e.Message);
            quietUntil = DateTime.Now.AddMinutes(ProblemMinutes);
            Say(e is AnkiException ? e.Message : "Can't get cards from Anki right now.", 30, null, ("OK", () => { }), ("Setup", OpenSetup));
        }
        return null;
    }

    async Task StartBreak(bool locked)
    {
        if (window != null) { window.Activate(); return; }
        if (cfg.Decks.Count == 0) { OpenSetup(); return; }
        if (!locked) Open(Pick(), false); // the window opens at once and says what it's waiting for
        else if (await Cards() is { } cards) Open(cards, true);

        async Task<List<Part>> Pick()
        {
            await anki.Ready();
            return await anki.Pick();
        }
    }

    async void StudyNow() => await StartBreak(false);

    void Open(List<Part> cards, bool locked) => Open(Task.FromResult(cards), locked);

    async void Open(Task<List<Part>> cards, bool locked)
    {
        if (window != null) return;
        ClosePopup();
        List<string> paused = [];
        Log.Info($"break: locked={locked}");
        window = new BreakWindow(anki, cfg, voice, cards, locked, async result =>
        {
            Log.Info("break ended: " + result);
            window = null;
            voice.Dispose();
            snoozed = false;
            if (result == "error") quietUntil = DateTime.Now.AddMinutes(ProblemMinutes);
            else if (result != "closed") clock.Done(DateTime.Now); // done, or the emergency exit: don't come straight back
            else quietUntil = DateTime.Now.AddMinutes(SnoozeMinutes); // a window closed halfway
            clock.Save();
            daysAt = default;
            _ = home?.Reload();
            await Task.Delay(800);
            await Media.Resume(paused);
        });
        window.Show();
        voice.Warm();
        if (cfg.PauseMedia) paused = await Media.PauseAll();
    }

    void OpenSetup()
    {
        if (setup != null) { setup.Activate(); return; }
        ClosePopup();
        setup = new SetupWindow(cfg, (s, startup) =>
        {
            cfg = s;
            Startup.Enabled = startup;
            voice.Dispose();
            (anki, voice, activity) = (new Anki(s), new Voice(s), new Activity(s));
            clock = new BreakClock(s, clock.State, DateTime.Now);
            quietUntil = pausedUntil = daysAt = default;
            LoadHabits();
            tray.ContextMenuStrip = Menu();
            widget?.Dispose(); widget = null; // it holds on to the old menu
            ShowWidget();
            _ = home?.Reload();
            Log.Info($"settings saved: trigger={s.Trigger} strictness={s.Strictness} decks={s.Decks.Count}");
        });
        setup.FormClosed += (_, _) => setup = null;
        setup.Show();
    }

    // ---------- small things ----------

    void Say(string text, int seconds, Action? onTimeout, params (string, Action)[] buttons) => Say(_ => text, seconds, onTimeout, buttons);

    void Say(Func<int, string> text, int seconds, Action? onTimeout, params (string, Action)[] buttons)
    {
        ClosePopup();
        var p = popup = new Popup(text, buttons, seconds, onTimeout);
        p.FormClosed += (_, _) => { if (popup == p) popup = null; };
        p.Show();
    }

    void ClosePopup() => popup?.Close();

    /// <summary>Day strip, only when Anki happens to be open: never start Anki just for this.</summary>
    async Task LoadDays()
    {
        if (cfg.Decks.Count == 0) return;
        if (System.Diagnostics.Process.GetProcessesByName("anki").Length == 0) return;
        try { clock.State.Days = await anki.Days(); }
        catch (Exception e) { Log.Info("day strip: " + e.Message); }
    }

    void Draw(DateTime now)
    {
        var cards = cfg.Decks.Count > 0;
        var f = cards ? clock.Fraction(now) : 0;
        var label = cards ? clock.Label(now) : habits.Any(h => h.Rule.On) ? "" : "setup"; // "" = no Anki part
        widget?.Set(f, label, cards ? clock.State.LastDays(10, now) : [], habits.Where(h => h.Rule.On).Select(h =>
        {
            var next = h.Next(now);
            return new HabitView(h.Rule.Name, next is not { } t ? "" : t <= now ? "now" : t.ToString(t.Date > now.Date.AddDays(1) ? "ddd" : "HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                next <= now ? h.ShouldLock ? 2 : 1 : 0, h.Rule.Times.Count, h.LastDays(10, now), h.Rule.OnDay(now));
        }).ToList());
        var key = $"{Math.Round(f * 20)}";
        if (key != iconKey)
        {
            iconKey = key;
            var old = tray.Icon;
            tray.Icon = JarIcon.Draw(f, false);
            old?.Dispose();
        }
        tray.Text = cards ? $"Habit Trainer · next break {label}{(cfg.Trigger == "jar" ? " min" : "")}" : "Habit Trainer";
    }

    protected override void ExitThreadCore()
    {
        loop.Stop();
        clock.Save();
        voice.Dispose();
        widget?.Dispose();
        tray.Visible = false;
        tray.Dispose();
        base.ExitThreadCore();
    }
}
