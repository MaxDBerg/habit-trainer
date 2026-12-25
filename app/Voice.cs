using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace HabitTrainer;

/// <summary>
/// Optional reading aloud. "windows": the page speaks with a Windows voice. "voicevox": recordings from a VOICEVOX
/// the user installed, kept as MP3 in the data folder, and in the note itself when a field for it is chosen.
/// A voice problem never stops a break: the card is shown without it.
/// </summary>
public sealed class Voice(Settings cfg) : IDisposable
{
    static readonly HttpClient Http = new() { BaseAddress = new Uri("http://127.0.0.1:50021"), Timeout = TimeSpan.FromSeconds(30) };
    public static string Cache => Path.Combine(Settings.Dir, "voice");
    readonly Dictionary<string, Task<string?>> making = [];
    Process? engine;

    /// <summary>{ "file": "x.mp3" } or { "say": "text", "lang": "ja-JP" }, or null when this card isn't read aloud.</summary>
    public async Task<JsonObject?> For(JsonObject card, Anki anki)
    {
        if (cfg.Voice == "off" || Text(card) is not { } text) return null;
        if (cfg.Voice == "windows") return new JsonObject { ["say"] = text, ["lang"] = cfg.VoiceLanguage };
        if (await Record(text) is not { } file) return null;
        await Keep(card, file, anki);
        return new JsonObject { ["file"] = file };
    }

    /// <summary>Start the engine early: the first start takes a while.</summary>
    public async void Warm()
    {
        if (cfg.Voice != "voicevox") return;
        try { await EngineReady(); } catch (Exception e) { Log.Info("voice start: " + e.Message); }
    }

    string? Text(JsonObject card)
    {
        if (!cfg.ReadAloud.TryGetValue((string)card["type"]!, out var rule) || rule.From == "") return null;
        var text = Plain((string?)card["fields"]?[rule.From]?["value"] ?? "");
        return text.Length is > 0 and <= 300 ? text : null;
    }

    /// <summary>What to say: no HTML, no sound tags, no furigana (both &lt;rt&gt; and Anki's 漢字[かんじ]), cloze answers filled in.</summary>
    public static string Plain(string field)
    {
        var s = Regex.Replace(field, @"\[(sound|anki):[^\]]*\]", "");
        s = Regex.Replace(s, @"<rt[^>]*>.*?</rt>|<rp[^>]*>.*?</rp>|<(style|script)[^>]*>.*?</\1>", "", RegexOptions.Singleline);
        s = Regex.Replace(s, @"\{\{c\d+::(.*?)(::[^}]*)?\}\}", "$1");
        s = Regex.Replace(s, @"<br\s*/?>|</div>|</p>", " ");
        s = WebUtility.HtmlDecode(Regex.Replace(s, "<[^>]+>", "")).Replace('\u00a0', ' ');
        s = Regex.Replace(s, @" ?([\u3400-\u9fff々〆ヶ]+)\[[^\]]+\]", "$1");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    Task<string?> Record(string text)
    {
        var name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{cfg.VoicevoxSpeaker}|{text}")))[..16].ToLowerInvariant() + ".mp3";
        if (File.Exists(Path.Combine(Cache, name))) return Task.FromResult<string?>(name);
        if (making.TryGetValue(name, out var job) && !(job.IsCompleted && job.Result == null)) return job;
        return making[name] = Make(text, name);
    }

    async Task<string?> Make(string text, string name)
    {
        try
        {
            if (!await EngineReady()) return null;
            using var q = await Http.PostAsync($"/audio_query?speaker={cfg.VoicevoxSpeaker}&text={Uri.EscapeDataString(text)}", null);
            q.EnsureSuccessStatusCode();
            using var body = new StringContent(await q.Content.ReadAsStringAsync(), Encoding.UTF8, "application/json");
            using var r = await Http.PostAsync($"/synthesis?speaker={cfg.VoicevoxSpeaker}", body);
            r.EnsureSuccessStatusCode();
            var wav = await r.Content.ReadAsByteArrayAsync();
            await Task.Run(() => Encode(wav, Path.Combine(Cache, name)));
            return name;
        }
        catch (Exception e)
        {
            Log.Info("voicevox: " + e.Message);
            return null;
        }
    }

    /// <summary>MP3 through Windows' own encoder, which wants 44.1 kHz.</summary>
    static void Encode(byte[] wav, string path)
    {
        Directory.CreateDirectory(Cache);
        MediaFoundationApi.Startup();
        using var reader = new WaveFileReader(new MemoryStream(wav));
        using var resampled = new MediaFoundationResampler(reader, new WaveFormat(44100, 16, 1));
        var tmp = path + ".part.mp3";
        MediaFoundationEncoder.EncodeToMp3(resampled, tmp, 96000);
        File.Move(tmp, path, true);
    }

    /// <summary>Put the recording into the note, if a field was chosen for it and that field is still empty.</summary>
    async Task Keep(JsonObject card, string file, Anki anki)
    {
        var to = cfg.ReadAloud[(string)card["type"]!].SaveTo;
        if (to == "" || card["fields"]?[to] is not { } field || (string?)field["value"] != "") return;
        try
        {
            var name = "habittrainer_" + file;
            await anki.Call("storeMediaFile", new { filename = name, path = Path.Combine(Cache, file) });
            await anki.Call("updateNoteFields", new { note = new { id = (long)card["note"]!, fields = new Dictionary<string, string> { [to] = $"[sound:{name}]" } } });
        }
        catch (Exception e) { Log.Info("voice save: " + e.Message); }
    }

    static async Task<bool> EngineAnswers()
    {
        try
        {
            using var limit = new CancellationTokenSource(1500);
            using var r = await Http.GetAsync("/version", limit.Token);
            return r.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return false; }
    }

    async Task<bool> EngineReady()
    {
        if (await EngineAnswers()) return true;
        if (!File.Exists(cfg.VoicevoxPath)) return false;
        if (engine is not { HasExited: false })
        {
            Log.Info("starting VOICEVOX engine");
            engine = Process.Start(new ProcessStartInfo(cfg.VoicevoxPath, "--host 127.0.0.1 --port 50021")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(cfg.VoicevoxPath) });
        }
        for (var i = 0; i < 40; i++)
        {
            if (await EngineAnswers()) return true;
            await Task.Delay(700);
        }
        return false;
    }

    /// <summary>Voices of a running (or startable) VOICEVOX: [{ id, name }], or null when there is none.</summary>
    public async Task<JsonArray?> Speakers()
    {
        if (!await EngineReady()) return null;
        var list = JsonNode.Parse(await Http.GetStringAsync("/speakers"))!.AsArray();
        return new JsonArray(list.SelectMany(p => p!["styles"]!.AsArray()
            .Where(s => (string?)s!["type"] is null or "talk")
            .Select(s => (JsonNode)new JsonObject { ["id"] = (int)s!["id"]!, ["name"] = $"{p["name"]} · {s["name"]}", ["credit"] = $"VOICEVOX:{p["name"]}" })).ToArray());
    }

    /// <summary>Stop the engine after a break, but only if we started it.</summary>
    public void Dispose()
    {
        try { if (engine is { HasExited: false }) engine.Kill(true); } catch (Exception e) { Log.Info("voicevox stop: " + e.Message); }
        engine = null;
    }
}
