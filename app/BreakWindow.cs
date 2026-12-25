using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;

namespace HabitTrainer;

/// <summary>The study window: goes through the cards of a break and saves every answer in Anki.</summary>
public sealed class BreakWindow : LockWindow
{
    readonly Anki anki;
    readonly Voice voice;
    readonly Action<string> onFinished;
    readonly Task<List<Part>> picking;
    readonly List<(long id, int part)> queue = [];
    List<Part> parts = [];
    int[] doneIn = [];
    readonly Dictionary<long, Task<(JsonObject, Task<JsonObject?>)?>> ready = [];
    readonly HashSet<long> missed = [];
    Task saving = Task.CompletedTask;
    long current;
    int part, done, total;
    bool busy, shown;

    public BreakWindow(Anki anki, Settings cfg, Voice voice, Task<List<Part>> picking, bool locked, Action<string> onFinished)
        : base(cfg, locked, "Habit Trainer", "break.html") =>
        (this.anki, this.voice, this.picking, this.onFinished) = (anki, voice, picking, onFinished);

    /// <summary>Closing an ordinary window after the last card counts as done.</summary>
    protected override void Ended(string result) => onFinished(result == "closed" && total > 0 && done >= total ? "done" : result);

    protected override async Task OnMessage(JsonObject m)
    {
        if ((string?)m["type"] == "exit") { Finish("exit"); return; } // always works, even while Anki is busy
        if ((string?)m["type"] == "ask") { Ask(m); return; } // doesn't touch Anki, so it needn't wait either
        if (busy) return; // a second key press while Anki is still saving
        busy = true;
        try
        {
            switch ((string?)m["type"])
            {
                case "ready":
                    pageReady = true;
                    parts = await picking; // may still be waiting for Anki to start
                    doneIn = new int[parts.Count];
                    queue.AddRange(parts.SelectMany((p, i) => p.Cards.Select(id => (id, i))));
                    total = queue.Count;
                    // Pictures, fonts and sounds come straight from Anki's media folder.
                    web!.CoreWebView2.SetVirtualHostNameToFolderMapping("media.habittrainer", await anki.MediaDir(), CoreWebView2HostResourceAccessKind.Allow);
                    Directory.CreateDirectory(Voice.Cache);
                    web.CoreWebView2.SetVirtualHostNameToFolderMapping("voice.habittrainer", Voice.Cache, CoreWebView2HostResourceAccessKind.Allow);
                    await Next();
                    break;
                case "answer" when current != 0 && (long?)m["id"] == current && (int?)m["ease"] is >= 1 and <= 4:
                    var ease = (int)m["ease"]!;
                    saving = Save(saving, current, ease);
                    if (ease == 1) 
                    {
                        // A miss comes back before the next deck starts.
                        missed.Add(current);
                        queue.Insert(queue.FindLastIndex(q => q.part == part) + 1, (current, part));
                    }
                    else { done++; doneIn[part]++; }
                    await Next();
                    break;
                case "finish":
                    Finish("done");
                    break;
            }
        }
        catch (Exception e) { Fail(e is HttpRequestException ? "Anki stopped answering" : e.Message); }
        finally { busy = false; }
    }

    /// <summary>
    /// Show the next card at once: it was fetched while the previous one was on screen,
    /// and the previous answer is still being saved in the background.
    /// </summary>
    async Task Next()
    {
        while (queue.Count > 0)
        {
            (current, part) = queue[0];
            queue.RemoveAt(0);
            var loaded = await Fetch(current);
            ready.Remove(current);
            if (loaded is not var (card, sound)) { done++; doneIn[part]++; continue; }
            if (sound.IsCompletedSuccessfully) card["voice"] = sound.Result;
            else SendLate(current, sound); // don't keep the user waiting for a recording
            card["kind"] = "card";
            card["part"] = part;
            card["parts"] = new JsonArray(parts.Select((p, i) => (JsonNode)new JsonObject { ["name"] = p.Deck, ["done"] = doneIn[i], ["total"] = p.Cards.Count }).ToArray());
            card["done"] = done;
            card["total"] = total;
            card["four"] = cfg.FourButtons;
            card["play"] = cfg.PlaySounds;
            card["asked"] = List(() => Questions.About((long)card["note"]!));
            card["exit"] = locked ? cfg.Strictness : "none";
            card["credit"] = cfg.Voice == "voicevox" ? cfg.VoicevoxCredit : "";
            web!.Send(card);
            if (!shown) Log.Info($"first card after {(DateTime.Now - opened).TotalMilliseconds:0} ms");
            shown = true;
            if (queue.Count > 0) _ = Fetch(queue[0].id);
            return;
        }
        await saving; // only say "saved" when it is
        web!.Send(new JsonObject { ["kind"] = "done", ["count"] = done, ["answers"] = List(Questions.TakeNew) });
    }

    static JsonArray List(Func<List<Question>> get)
    {
        try { return new JsonArray(get().Select(q => (JsonNode)new JsonObject { ["text"] = q.Text, ["answer"] = q.Answer, ["screen"] = q.Screen }).ToArray()); }
        catch (Exception e) { Log.Info("questions: " + e.Message); return []; } // never in the way of studying
    }

    void Ask(JsonObject m)
    {
        var ok = true;
        try { Questions.Add(new Question { Text = (string)m["text"]!, Note = (long)m["note"]!, Deck = (string)m["deck"]!, Screen = (string?)m["screen"] ?? "" }); }
        catch (Exception e) { ok = false; Log.Info("question not saved: " + e.Message); }
        web!.Send(new JsonObject { ["kind"] = "asked", ["ok"] = ok, ["text"] = (string)m["text"]! });
    }

    /// <summary>The card and its recording; fetched once, also when asked for early. An error shows up when the card is needed.</summary>
    Task<(JsonObject, Task<JsonObject?>)?> Fetch(long id)
    {
        if (ready.TryGetValue(id, out var job)) return job;
        return ready[id] = Load();

        async Task<(JsonObject, Task<JsonObject?>)?> Load()
        {
            if (missed.Contains(id)) await saving; // a card that comes back must show its new state
            return await anki.Card(id) is { } card ? (card, voice.For(card, anki)) : null;
        }
    }

    /// <summary>Answers are saved one after another, in order. If one can't be saved, the break ends with an error.</summary>
    async Task Save(Task before, long id, int ease)
    {
        await before;
        try { await anki.Answer(id, ease); }
        catch (Exception e)
        {
            Log.Info($"answer not saved: {e.Message}");
            Fail("The last answer could not be saved in Anki.");
            throw;
        }
    }

    async void SendLate(long id, Task<JsonObject?> sound)
    {
        try { if (await sound is { } v && id == current && !IsDisposed) web!.Send(new JsonObject { ["kind"] = "voice", ["id"] = id, ["voice"] = v }); }
        catch (Exception e) { Log.Info("late voice: " + e.Message); }
    }
}
