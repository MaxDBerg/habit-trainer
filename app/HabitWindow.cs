using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HabitTrainer;

/// <summary>One session of a habit: runs the hold timer or asks for the reps, then writes it down.</summary>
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
                web!.Send(new JsonObject
                {
                    ["kind"] = "habit",
                    ["rule"] = JsonSerializer.SerializeToNode(rule, Settings.Json),
                    ["last"] = JsonSerializer.SerializeToNode(past.LastOrDefault(e => e.Result == "done"), Settings.Json),
                    ["week"] = past.Count(e => e.Result == "done" && e.At > DateTime.Now.AddDays(-7)),
                    ["exit"] = locked ? cfg.Strictness : "none",
                });
                break;
            case "started": Shrink(); onStarted(); break;
            case "exit": End("skipped", m); break;
            case "hurts": End("hurts", m); break;
            case "done": End("done", m); break;
        }
        return Task.CompletedTask;
    }

    void End(string how, JsonObject m)
    {
        try
        {
            var values = m["values"]?.Deserialize<Dictionary<string, double>>() ?? [];
            HabitLog.Add(new HabitEntry { Habit = rule.Name, At = DateTime.Now, Result = how, Values = values });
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
