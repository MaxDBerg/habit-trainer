using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HabitTrainer;

/// <summary>A problem the user can do something about; the message is shown as it is.</summary>
public sealed class AnkiException(string message) : Exception(message);

/// <summary>One deck's cards in a break.</summary>
public sealed record Part(string Deck, List<long> Cards);

public sealed record DeckInfo(string Name, int Due, int New);

/// <summary>Talks to a running Anki through the AnkiConnect add-on (this PC only), and starts Anki when it isn't running.</summary>
public sealed class Anki(Settings cfg)
{
    // A new connection for every call: AnkiConnect closes them right after answering, so reusing one fails now and then.
    readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.Zero }) { BaseAddress = new Uri($"http://127.0.0.1:{cfg.AnkiConnectPort}"), Timeout = TimeSpan.FromSeconds(20) };

    public async Task<JsonNode?> Call(string action, object? args = null)
    {
        // StringContent, not PostAsJsonAsync: that sends chunks, which AnkiConnect's small web server doesn't read.
        var text = JsonSerializer.Serialize(new { action, version = 6, @params = args ?? new { } });
        using var res = await Send(text);
        var body = JsonNode.Parse(await res.Content.ReadAsStringAsync()) as JsonObject ?? throw new InvalidOperationException("no answer from Anki");
        if (body["error"] is { } e) throw new InvalidOperationException($"{action}: {e}");
        return body["result"];
    }

    /// <summary>A refused connection means Anki was busy and got nothing, so trying again can't save an answer twice.</summary>
    async Task<HttpResponseMessage> Send(string text)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await Http.PostAsync("", new StringContent(text)); }
            catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConnectionError && attempt < 5) { await Task.Delay(150 * attempt); }
        }
    }

    async Task<bool> Answers()
    {
        try
        {
            using var limit = new CancellationTokenSource(1500);
            using var req = new StringContent("""{"action":"version","version":6}""");
            using var res = await Http.PostAsync("", req, limit.Token);
            return res.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return false; }
    }

    /// <summary>Make sure Anki is open with the right profile. Throws AnkiException with a text for the user.</summary>
    public async Task Ready()
    {
        if (!await Answers())
        {
            if (Process.GetProcessesByName("anki").Length == 0) Start();
            var until = DateTime.Now.AddSeconds(45);
            while (!await Answers())
            {
                if (DateTime.Now > until)
                    throw new AnkiException("Anki is open but doesn't answer. Is the AnkiConnect add-on installed? (Anki: Tools > Add-ons > Get Add-ons, code 2055492159)");
                await Task.Delay(700);
            }
        }
        // AnkiConnect answers before a profile is open, for example while Anki asks which one to use.
        for (var i = 0; ; i++)
        {
            var active = (string?)await Call("getActiveProfile");
            if (active != null && (cfg.AnkiProfile == "" || active == cfg.AnkiProfile)) return;
            if (active != null) throw new AnkiException($"Anki has the profile \"{active}\" open, but your decks are in \"{cfg.AnkiProfile}\".");
            if (cfg.AnkiProfile != "" && i == 2) await Call("loadProfile", new { name = cfg.AnkiProfile });
            if (i > 30) throw new AnkiException("Anki is waiting for you to choose a profile.");
            await Task.Delay(700);
        }
    }

    void Start()
    {
        var exe = FindExe() ?? throw new AnkiException("Can't find Anki. Install it from apps.ankiweb.net, or set ankiPath in the settings file.");
        var args = cfg.AnkiArgs + (cfg.AnkiProfile != "" ? $" -p \"{cfg.AnkiProfile}\"" : "");
        Log.Info("starting Anki");
        Process.Start(new ProcessStartInfo(exe, args.Trim()) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Minimized });
    }

    string? FindExe()
    {
        string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        return new[]
        {
            cfg.AnkiPath,
            Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "Programs", "Anki", "anki.exe"),
            Path.Combine(Folder(Environment.SpecialFolder.ProgramFiles), "Anki", "anki.exe"),
        }.FirstOrDefault(p => p != "" && File.Exists(p));
    }

    public async Task<string> MediaDir() => (string)(await Call("getMediaDirPath"))!;

    public async Task<List<string>> Profiles() => Strings(await Call("getProfiles"));

    /// <summary>Decks with what Anki would show today, daily limits included.</summary>
    public async Task<List<DeckInfo>> Decks()
    {
        var names = Strings(await Call("deckNames"));
        var stats = (await Call("getDeckStats", new { decks = names }))!.AsObject();
        var ids = (await Call("deckNamesAndIds"))!.AsObject();
        return names.Select(n =>
        {
            var s = stats[ids[n]!.ToString()];
            return new DeckInfo(n, s == null ? 0 : (int)s["learn_count"]! + (int)s["review_count"]!, s == null ? 0 : (int)s["new_count"]!);
        }).ToList();
    }

    /// <summary>
    /// Cards for one break, deck by deck in the chosen order. In each deck: due cards first, then new ones up to
    /// Anki's own daily limit. One place is kept for a new card, so a pile of reviews never stops new ones completely.
    /// </summary>
    public async Task<List<Part>> Pick()
    {
        var known = Strings(await Call("deckNames"));
        // A chosen deck covers its subdecks, so leave out subdecks of another chosen deck.
        var rules = cfg.Decks.Where(d => known.Contains(d.Name) && !cfg.Decks.Any(p => d.Name.StartsWith(p.Name + "::"))).ToList();
        if (rules.Count == 0) throw new AnkiException("None of the chosen decks is in Anki. Open the setup and choose again.");
        var stats = (await Decks()).ToDictionary(d => d.Name);
        HashSet<long> notes = [];

        async Task<List<long>> Get(string query, int max, bool isNew = false)
        {
            if (max <= 0) return [];
            var ids = await Find(query);
            if (isNew && ids.Length > 200)
                foreach (var pos in new[] { 50, 500, 5000 }) // the first ones in deck order, without asking about thousands
                    if (await Find($"{query} prop:pos<={pos}") is { Length: > 0 } first && (first.Length >= max * 3 || pos == 5000)) { ids = first; break; }
            if (ids.Length > 400) Random.Shared.Shuffle(ids);
            List<long> picked = [];
            if (ids.Length == 0) return picked;
            var info = (await Call("cardsInfo", new { cards = ids.Take(400) }))!.AsArray();
            foreach (var c in info.Where(c => c!["cardId"] != null).OrderBy(c => (long)c!["due"]!))
            {
                if (picked.Count == max) break;
                // Image occlusion needs Anki's own drawing code; without it the card would show its answer.
                if (((string?)c!["question"])?.Contains("anki.imageOcclusion") == true) continue;
                if (notes.Add((long)c["note"]!)) picked.Add((long)c["cardId"]!);
            }
            return picked;
        }

        List<Part> parts = [];
        foreach (var rule in rules)
        {
            var deck = $"\"deck:{rule.Name.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("*", "\\*").Replace("_", "\\_")}\" -is:suspended -is:buried";
            // Everything due goes before anything new, so new cards stop by themselves while there is a pile to get through.
            var cards = await Get($"{deck} is:due is:learn", rule.Cards);
            cards.AddRange(await Get($"{deck} is:due -is:learn", Math.Min(stats[rule.Name].Due, rule.Cards - cards.Count)));
            var fresh = await Get($"{deck} is:new", Math.Min(Math.Min(rule.New, stats[rule.Name].New), rule.Cards - cards.Count), isNew: true);
            // Too little for half a share: add what is due next, but nothing that was already studied today.
            if (cfg.StudyAhead)
                foreach (var range in new[] { " prop:due<=3", " prop:due<=30", "" })
                    cards.AddRange(await Get($"{deck} is:review -is:due -is:learn -rated:1{range}", (rule.Cards + 1) / 2 - cards.Count - fresh.Count));
            var reviews = cards.Count; // spread the new ones out instead of putting them all at the end
            for (var i = 0; i < fresh.Count; i++)
                cards.Insert(Math.Min(cards.Count, (int)Math.Round((i + 1) * reviews / (fresh.Count + 1.0)) + i), fresh[i]);
            if (cards.Count > 0) parts.Add(new Part(rule.Name, cards));
        }
        return parts;
    }

    /// <summary>Numbers for the overview: the chosen decks, answers per day and what is due soon. Only reads.</summary>
    public async Task<JsonObject> Overview(DateTime now)
    {
        var today = now.AddHours(-4).Date; // Anki's day starts at 04:00
        var o = new JsonObject { ["today"] = today.ToString("yyyy-MM-dd") };
        var info = (await Decks()).ToDictionary(d => d.Name);
        var decks = cfg.Decks.Select(d => d.Name).Where(info.ContainsKey).ToList();
        if (decks.Count == 0) return o;

        string Q(string deck) => $"\"deck:{deck.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("*", "\\*").Replace("_", "\\_")}\"";
        string[] stages = ["is:new", "is:learn", "prop:ivl<21 -is:new -is:learn", "prop:ivl>=21 -is:learn"];
        var all = "(" + string.Join(" or ", decks.Select(Q)) + ") -is:suspended -is:buried ";
        List<string> queries = [.. decks.SelectMany(d => stages.Select(s => $"{Q(d)} {s}")), .. Enumerable.Range(0, 14).Select(i => all + (i == 0 ? "is:due" : $"prop:due={i}"))];
        var counts = (await Call("multi", new { actions = queries.Select(q => new { action = "findCards", version = 6, @params = new { query = q } }) }))!.AsArray()
            .Select(r => ((r as JsonObject)?["result"] ?? r) is JsonArray a ? a.Count : throw new InvalidOperationException("no card count: " + r)).ToList();
        o["decks"] = new JsonArray(decks.Select((d, i) => (JsonNode)new JsonObject
        {
            ["name"] = d, ["due"] = info[d].Due, ["fresh"] = info[d].New,
            ["stages"] = new JsonArray(counts.Skip(i * 4).Take(4).Select(n => (JsonNode)n).ToArray()),
        }).ToArray());
        o["ahead"] = new JsonArray(counts.Skip(decks.Count * 4).Select(n => (JsonNode)n).ToArray());

        // Each review: time, card, sync number, answer (0 = moved by hand, not an answer), ...
        SortedDictionary<string, int[]> days = [];
        var from = new DateTimeOffset(today.AddDays(-90)).ToUnixTimeMilliseconds();
        foreach (var name in info.Keys.Where(n => decks.Any(d => n == d || n.StartsWith(d + "::"))))
            foreach (var r in (await Call("cardReviews", new { deck = name, startID = from }))!.AsArray())
            {
                if ((int)r![3]! == 0) continue;
                var day = DateTimeOffset.FromUnixTimeMilliseconds((long)r[0]!).LocalDateTime.AddHours(-4).ToString("yyyy-MM-dd");
                if (!days.TryGetValue(day, out var n)) days[day] = n = [0, 0];
                n[(int)r[3]! == 1 ? 1 : 0]++;
            }
        o["days"] = JsonSerializer.SerializeToNode(days);
        return o;
    }

    async Task<long[]> Find(string query) => (await Call("findCards", new { query }))!.AsArray().Select(x => (long)x!).ToArray();

    /// <summary>The card as Anki renders it, plus its templates (they tell which sound file each play button means).</summary>
    public async Task<JsonObject?> Card(long id)
    {
        var card = (await Call("cardsInfo", new { cards = new[] { id } }))![0]!.AsObject();
        if (card["cardId"] == null) return null; // deleted meanwhile
        var templates = await Call("modelTemplates", new { modelName = (string)card["modelName"]! });
        var conf = await Call("getDeckConfig", new { deck = (string)card["deckName"]! });
        var limit = Limit(cfg, cfg.ComebackDays > 0 && await LastReview(id) is { } l ? (DateTimeOffset.Now - l).TotalDays : 0);
        return new JsonObject
        {
            ["id"] = id,
            ["note"] = card["note"]!.DeepClone(),
            ["type"] = card["modelName"]!.DeepClone(),
            ["question"] = card["question"]!.DeepClone(),
            ["answer"] = card["answer"]!.DeepClone(),
            ["ord"] = card["ord"]!.DeepClone(),
            ["fields"] = card["fields"]!.DeepClone(),
            ["next"] = new JsonArray(Strings(card["nextReviews"]).Select((t, i) => (JsonNode)(i == 0 ? t : Capped(t, limit))).ToArray()),
            ["deck"] = card["deckName"]!.DeepClone(),
            ["templates"] = new JsonArray(templates!.AsObject().Select(t => t.Value!.DeepClone()).ToArray()),
            ["autoplay"] = conf?["autoplay"]?.DeepClone() ?? JsonValue.Create(true),
        };
    }

    /// <summary>Save an answer. After a long pause Anki can send a card more than a year away; hold that back if the user wants.</summary>
    public async Task Answer(long id, int ease)
    {
        var last = cfg.ComebackDays > 0 && ease > 1 ? await LastReview(id) : null;
        var ok = await Call("answerCards", new { answers = new[] { new { cardId = id, ease } } });
        if (ok is not JsonArray { Count: 1 } a || !(bool)a[0]!) throw new InvalidOperationException("Anki did not accept the answer");
        if (ease == 1) return;

        var limit = Limit(cfg, last is { } l ? (DateTimeOffset.Now - l).TotalDays : 0);
        if (limit == 0) return;
        var card = (await Call("cardsInfo", new { cards = new[] { id } }))![0]!;
        var interval = (int)card["interval"]!;
        if ((int)card["type"]! != 2 || interval <= limit) return;
        var today = (int)card["due"]! - interval; // Anki counts days from when the collection was made
        await Call("setSpecificValueOfCard", new { card = id, keys = new[] { "ivl", "due" }, newValues = new[] { limit, today + limit }, warning_check = true });
        Log.Info($"held a card at {limit} days instead of {interval}");
    }

    /// <summary>Anki's text on a button ("3.6mo", "1.2y"), or our own limit when that comes sooner.</summary>
    public static string Capped(string text, int limit)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text, @"([\d.,]+)[^\w<>]*(d|mo|y)\b");
        if (limit == 0 || !m.Success || !double.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out var n)) return text;
        return n * (m.Groups[2].Value switch { "y" => 365, "mo" => 30, _ => 1 }) > limit ? $"{limit}d" : text;
    }

    /// <summary>Longest gap allowed after an answer; 0 = no limit.</summary>
    public static int Limit(Settings cfg, double daysSinceLast)
    {
        var limits = new[] { daysSinceLast >= 60 ? cfg.ComebackDays : 0, cfg.MaxGapDays }.Where(x => x > 0).ToList();
        return limits.Count == 0 ? 0 : limits.Min();
    }

    async Task<DateTimeOffset?> LastReview(long id)
    {
        var all = (await Call("getReviewsOfCards", new { cards = new[] { id } }))![id.ToString()]?.AsArray();
        var real = all?.Where(r => (int)r!["ease"]! > 0).Select(r => (long)r!["id"]!).ToList();
        return real is { Count: > 0 } ? DateTimeOffset.FromUnixTimeMilliseconds(real.Max()) : null;
    }

    /// <summary>Cards reviewed per day ("yyyy-MM-dd"), the last ten days. Counts reviews done in Anki itself too.</summary>
    public async Task<Dictionary<string, int>> Days() =>
        (await Call("getNumCardsReviewedByDay"))!.AsArray().Take(10).ToDictionary(x => (string)x![0]!, x => (int)x![1]!);

    public static List<string> Strings(JsonNode? n) => n!.AsArray().Select(x => (string)x!).ToList();
}
