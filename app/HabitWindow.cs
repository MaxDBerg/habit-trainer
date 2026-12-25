using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HabitTrainer;

/// <summary>One session of a habit: shows its screen, keeps what is typed, and writes the result down.</summary>
public sealed class HabitWindow(Settings cfg, HabitRule rule, bool locked, Action onStarted, Action<string> onFinished) : LockWindow(cfg, locked, rule.Name, "habit.html")
{
    protected override Task OnMessage(JsonObject m)
    {
        switch ((string?)m["type"])
        {
            case "ready":
                pageReady = true;
                SetThreadExecutionState(0x80000003); // keep the screen on: nobody touches the PC during a hold
                List<HabitEntry> past = [];
                try { past = HabitLog.Load().Where(e => e.Habit == rule.Name).ToList(); }
                catch (Exception e) { Log.Info("habit log: " + e.Message); }
                HabitEntry? draft = null;
                try { draft = HabitDrafts.Get(rule.Name); }
                catch (Exception e) { Log.Info("habit draft: " + e.Message); }
                var last = new JsonObject(); // the latest answer to each question, also when the last session left it empty
                foreach (var e in past.Where(e => e.Result == "done"))
                {
                    foreach (var (k, v) in e.Values) last[k] = v;
                    foreach (var (k, v) in e.Texts ?? []) last[k] = v;
                }
                web!.Send(new JsonObject
                {
                    ["kind"] = "habit",
                    ["rule"] = JsonSerializer.SerializeToNode(rule, Settings.Json),
                    ["last"] = last,
                    ["draft"] = JsonSerializer.SerializeToNode(draft, Settings.Json),
                    ["draftHours"] = draft == null ? 0 : (DateTime.Now - draft.At).TotalHours,
                    ["week"] = past.Count(e => e.Result == "done" && e.At > DateTime.Now.AddDays(-7)),
                    ["exit"] = locked ? cfg.Strictness : "none",
                });
                break;
            case "started": Shrink(); onStarted(); break;
            case "grow": Grow(); break;
            case "draft":
                try { HabitDrafts.Set(rule.Name, Entry("draft", m)); }
                catch (Exception e) { Log.Info("habit draft not kept: " + e.Message); }
                break;
            case "exit": End("skipped", m); break;
            case "hurts": End("hurts", m); break;
            case "done": End("done", m); break;
        }
        return Task.CompletedTask;
    }

    HabitEntry Entry(string how, JsonObject m) => new()
    {
        Habit = rule.Name, At = DateTime.Now, Result = how,
        Values = m["values"]?.Deserialize<Dictionary<string, double>>() ?? [],
        Texts = m["texts"]?.Deserialize<Dictionary<string, string>>() is { Count: > 0 } t ? t : null,
    };

    /// <summary>Skipping keeps the draft: it's there again next time.</summary>
    void End(string how, JsonObject m)
    {
        try
        {
            HabitLog.Add(Entry(how, m));
            if (how != "skipped") HabitDrafts.Set(rule.Name, null);
        }
        catch (Exception e) { Log.Info("habit not written down: " + e.Message); }
        Finish(how);
    }

    protected override void Ended(string result)
    {
        SetThreadExecutionState(0x80000000);
        onFinished(result);
    }

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
}
