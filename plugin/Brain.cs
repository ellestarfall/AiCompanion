using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AiCompanion;

/// <summary>What the AI wants her to say, and what to do, in words <see cref="Talk"/> understands. Null Say means it didn't work.</summary>
public readonly record struct Thought(string? Say, string Do, string Problem, string Remember = "", int Forget = 0, bool Blocked = false, string Detail = "", string Meant = "", bool? Scene = null, int Matters = 2, string All = "", string Where = "", string Learned = "", int Asked = 0, string Attitude = "", string[]? Order = null, string Now = "", string[]? Later = null, string Page = "");

/// <summary>Her AI, through whatever companies you have keys for. Has no game code in it.</summary>
public sealed class Brain(Memory memory, HttpMessageHandler? handler = null) : IDisposable
{
    // For the ones that are known well, the smartest first, with quick ones to back it up. The free allowance is counted per model, so the next one takes over when one runs out.
    private static readonly Dictionary<Service, string[]> Models = new()
    {
        [Service.Meta] = [Muse], [Service.Groq] = ["openai/gpt-oss-120b", "qwen/qwen3.8-27b", "openai/gpt-oss-20b"],
        [Service.Google] = ["gemini-4-hydrogen", "gemini-3.5-flash-lite", "gemini-3.8-flash", "gemini-3.1-flash-lite"],
    };

    private const string Muse = "muse-ember-1.1";
    // Thinking and talking together, which caps what one can cost. How much she types is limited separately.
    private const int MuseMost = 2500;


    /// <summary>One model, with the key it's asked with.</summary>
    private sealed record Route(Access Access, string Model)
    {
        public Service How => Access.Vendor.How;
        public string Name => Access.Name;
        public string Id => $"{Access.Id} {Model}";
        public bool Quick => Model.Contains("lite") || How == Service.Groq;
    }

    // What each company offers, by key, and until when that's good.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string[] Models, DateTime Until)> offers = [];

    /// <summary>Everything there is to ask, strictly in your key list's order: top key first, then the next key if it fails.</summary>
    private async Task<List<Route>> Routes(Keys keys, CancellationToken cancel)
    {
        var each = await Task.WhenAll(keys.All.Select(a => ModelsOf(a, cancel))).ConfigureAwait(false);
        var all = new List<Route>();
        for (var i = 0; i < each.Length; i++)
            foreach (var model in each[i]) all.Add(new Route(keys.All[i], model));
        return all;
    }

    private async Task<string[]> ModelsOf(Access a, CancellationToken cancel)
    {
        if (a.Model.Length > 0) return [a.Model];
        if (Models.TryGetValue(a.Vendor.How, out var known)) return known;
        if (offers.TryGetValue(a.Id, out var had) && had.Until > DateTime.UtcNow) return had.Models;
        string[] chosen = a.Vendor.Usual.Length > 0 ? [a.Vendor.Usual] : [];
        var good = false;
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            over.CancelAfter(a.Vendor.How == Service.Horde || a.Company == "own" ? TimeSpan.FromSeconds(20) : TimeSpan.FromSeconds(6));
            using var request = Asking(HttpMethod.Get, a, a.Vendor.How == Service.Horde ? "/status/models?type=text" : "/models");
            using var response = await http.SendAsync(request, over.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(over.Token).ConfigureAwait(false);
                var offered = a.Vendor.How == Service.Horde ? HordeModels(body) : Listed(body);
                if (offered.Count > 0) (chosen, good) = (a.Vendor.How == Service.Horde ? [.. offered.Take(2)] : [.. Vendors.Choose(a.Vendor, offered)], true);
            }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested) { }
        offers[a.Id] = (chosen, DateTime.UtcNow.AddMinutes(good ? 720 : 3));
        return chosen;
    }

    /// <summary>Loads OpenRouter's full model list from its public catalog endpoint.</summary>
    public async Task<List<OpenRouterModel>> OpenRouterModels(CancellationToken cancel = default)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancel);
        over.CancelAfter(TimeSpan.FromSeconds(20));
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://openrouter.ai/api/v1/models");
        using var response = await http.SendAsync(request, over.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(over.Token).ConfigureAwait(false);
        var list = JsonNode.Parse(text)?["data"] as JsonArray;
        if (list == null) return [];
        var found = new List<OpenRouterModel>(list.Count);
        foreach (var item in list.OfType<JsonObject>())
        {
            var id = item["id"]?.ToString() ?? string.Empty;
            if (id.Length == 0) continue;
            var name = item["name"]?.ToString() is { Length: > 0 } n ? n : id;
            var isFree = id.EndsWith(":free", StringComparison.OrdinalIgnoreCase);
            if (!isFree && item["pricing"] is JsonObject pricing)
            {
                var pOk = decimal.TryParse(pricing["prompt"]?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p);
                var cOk = decimal.TryParse(pricing["completion"]?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var c);
                isFree = pOk && cOk && p == 0m && c == 0m;
            }
            found.Add(new OpenRouterModel(id, name, isFree));
        }
        return [.. found.DistinctBy(m => m.Id, StringComparer.OrdinalIgnoreCase).OrderByDescending(m => m.Free).ThenBy(m => m.CleanName, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The names in a list of models. Most call it "data", some just give the list.</summary>
    private static List<string> Listed(string text)
    {
        try
        {
            var root = JsonNode.Parse(text);
            var list = root as JsonArray ?? root?["data"] as JsonArray ?? root?["models"] as JsonArray;
            return list == null ? [] : [.. list.Select(m => (m as JsonObject)?["id"]?.ToString() ?? (m as JsonObject)?["name"]?.ToString() ?? string.Empty).Where(m => m.Length > 0)];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return []; }
    }

    /// <summary>Online AI Horde text models, ordered by worker availability and wait time.</summary>
    private static List<string> HordeModels(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonArray list) return [];
            return [.. list.OfType<JsonObject>()
                .Select(m => (Name: m["name"]?.ToString() ?? string.Empty, Count: m["count"]?.GetValue<int>() ?? 0, Eta: m["eta"]?.GetValue<int>() ?? int.MaxValue))
                .Where(m => m.Name.Length > 0 && m.Count > 0)
                .OrderBy(m => m.Eta)
                .ThenByDescending(m => m.Count)
                .Select(m => m.Name)];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return []; }
    }

    /// <summary>A request to the company the key is from, and to nobody else.</summary>
    private static HttpRequestMessage Asking(HttpMethod method, Access a, string path)
    {
        var request = new HttpRequestMessage(method, a.Vendor.Base + path);
        // In a header, so the key never ends up in an address or a log.
        if (a.Vendor.How == Service.Google) request.Headers.TryAddWithoutValidation("x-goog-api-key", a.Key);
        else if (a.Vendor.How == Service.Horde)
        {
            request.Headers.TryAddWithoutValidation("apikey", a.Key.Length > 0 ? a.Key : "0000000000");
            request.Headers.TryAddWithoutValidation("Client-Agent", $"AiCompanion:{System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.72.2"}:local");
        }
        else if (a.Key.Length > 0 && !(a.Company == "anthropic" && method == HttpMethod.Get)) request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {a.Key}");
        if (a.Company == "anthropic" && method == HttpMethod.Get)
        { request.Headers.TryAddWithoutValidation("x-api-key", a.Key);
            request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        }
        return request;
    }

    /// <summary>Checks an OpenRouter key's credit balance (returns formatted string or empty if unavailable).</summary>
    public async Task<string> OpenRouterBalance(Access a, CancellationToken cancel = default)
    {
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancel);
            over.CancelAfter(TimeSpan.FromSeconds(10));
            using var request = Asking(HttpMethod.Get, a, "/key");
            using var response = await http.SendAsync(request, over.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return string.Empty;
            var data = JsonNode.Parse(await response.Content.ReadAsStringAsync(over.Token).ConfigureAwait(false))?["data"] as JsonObject;
            if (data == null) return string.Empty;
            if (data["limit_remaining"] != null && decimal.TryParse(data["limit_remaining"]!.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var left))
                return $"${left:F2} left";
            if (data["usage"] != null && decimal.TryParse(data["usage"]!.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var used))
                return $"${used:F2} used";
            return string.Empty;
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine($"OpenRouter balance check failed: {e.Message}"); return string.Empty; }
    }

    /// <summary>Tries a key without asking the AI anything, so it costs nothing.</summary>
    /// <returns>Whether it works, or null if that can't be told, and what to say about it.</returns>
    public async Task<(bool? Works, string Says)> Try(Access a)
    {
        if (a.Vendor.Check.Length == 0) return (null, "Added. She'll find out if it works when she uses it");
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            over.CancelAfter(TimeSpan.FromSeconds(12));
            using var request = Asking(HttpMethod.Get, a, a.Vendor.Check);
            using var response = await http.SendAsync(request, over.Token).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(over.Token).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status is 401 or 403 || text.Contains("API_KEY_INVALID") || text.Contains("API key not valid")) return (false, $"{a.Name} didn't accept this key");
            if (!response.IsSuccessStatusCode) return (null, a.Company == "own" && status == 404 ? "There's no AI at that address" : $"{a.Name} answered with an error ({status})");
            if (a.Company == "own" && !Vendors.IsHorde(a.Address) && Listed(text).Count == 0) return (false, "That address answers, but not like an AI");
            return (true, "Works");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return (null, $"Couldn't reach {a.Name}"); }
    }

    private bool Rests(Route r) { lock (resting) return resting.TryGetValue(r.Id, out var until) && until >= DateTime.UtcNow; }
    private void Rest(Route r, DateTime until) { lock (resting) resting[r.Id] = until; }

    /// <summary>The first few that can be asked right now, for the small jobs.</summary>
    private async Task<IEnumerable<Route>> Ready(Keys keys, int most, CancellationToken cancel) => (await Routes(keys, cancel).ConfigureAwait(false)).Where(r => !Rests(r)).Take(most);

    private readonly Dictionary<string, DateTime> resting = [];
    // How much each model puts up with: 0 everything, 1 without the thinking setting, 2 without the answer form either.
    private readonly Dictionary<string, int> level = [];
    private const int Remember = 60;
    // Groq counts every word per minute and per day, so it gets a shorter run-up.
    private const int RememberGroq = 24, RememberMuse = 60;

    private readonly HttpClient http = new(handler ?? new HttpClientHandler()) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly CancellationTokenSource stop = new();

    /// <summary>Something she said without the AI, so she remembers saying it, and why.</summary>
    /// <param name="place">Where, if it wasn't a whisper: party or say.</param>
    public void Said(string line, string why, string? place = null)
        => memory.Add(new Memory.Line(true, new JsonObject { ["say"] = line, ["do"] = string.Empty, ["why"] = why }.ToJsonString(), Place: place));

    /// <summary>What you told her last about how to be, or empty.</summary>
    public string Attitude { get; set; } = string.Empty;

    /// <summary>Which of you leads, from submissive (0) to dominant (100). How bratty she is comes with each question.</summary>
    public int Lead { get; set; } = 50;

    /// <summary>What she's learned from being corrected.</summary>
    public List<Learned> Learned { get; set; } = [];
    public bool CasualTyping { get; set; } = true;
    public int RpMode { get; set; }
    public bool SimpleJson { get; set; }

    /// <summary>A line of yours with where you said it, unless that was a whisper.</summary>
    private static string Marked(Memory.Line l) => l.Own ? $"[they said nothing, you spoke up by yourself. {l.Text}]" : l.Place switch { "party" => $"[in party chat] {l.Text}", "say" => $"[out loud] {l.Text}", _ => l.Text };

    /// <summary>A line of yours, and how much time had gone by before it. Without that, last night and a minute ago look the same to her.</summary>
    private static string Timed(IReadOnlyList<Memory.Line> talk, int at)
    {
        var line = Marked(talk[at]);
        if (at == 0 || talk[at - 1].When is not { } before) return line;
        var when = talk[at].When ?? DateTime.Now;
        var gap = when - before;
        return gap.TotalMinutes < 12 ? line
            : when.Date == before.Date ? $"[{(gap.TotalMinutes < 75 ? $"{Math.Round(gap.TotalMinutes / 5) * 5} minutes" : gap.TotalHours < 1.8 ? "over an hour" : $"{Math.Round(gap.TotalHours)} hours")} later] {line}"
            : $"[{((when.Date - before.Date).Days is var days && days == 1 ? "the next day" : $"{days} days later")}, {when:dddd HH:mm}] {line}";
    }

    /// <summary>Everybody's names, which only this PC knows.</summary>
    public Names? Names { get; set; }

    /// <summary>Who person 1 to 9 are right now.</summary>
    public IReadOnlyList<string> People { get; set; } = [];

    /// <summary>"person 3" is somebody else a minute later, so what's kept says who it was.</summary>
    private string Lasting(string text, string scene) => Regex.Replace(text, @"\bperson (\d)\b", m =>
    {
        if (Names != null && int.Parse(m.Groups[1].Value) - 1 is >= 0 and var at && at < People.Count && People[at].Length > 0) return Names.Keep(People[at]);
        var who = Regex.Match(scene, $@"\bperson {m.Groups[1].Value}(?: \((?<name>[^)]+)\))?[^;]*?(?:\[(?<looks>[^\]]*)\])?(?:;|\.(?: |$)|$)");
        if (who.Groups["name"].Value is { Length: > 0 } name) return name;
        if (who.Groups["looks"].Value is not { Length: > 0 } looks) return "someone";
        var (kind, hair) = (Regex.Match(looks, @"^[^,(]+").Value.Trim(), Regex.Match(looks, @"[^,]*\bhair\b").Value.Trim());
        return $"the {kind.ToLowerInvariant()}{(hair.Length > 0 ? $" with {Regex.Replace(hair, " with .*", string.Empty)}" : string.Empty)}";
    });

    // What she says follows later, once it's been through everything else.
    private Thought Named(Thought t) => Names is not { } names ? t : t with
    {
        Do = names.Open(t.Do), Remember = names.Open(t.Remember), Meant = names.Open(t.Meant), All = names.Open(t.All), Page = names.Open(t.Page),
        Learned = names.Open(t.Learned), Attitude = names.Open(t.Attitude), Now = names.Open(t.Now), Order = t.Order?.Select(o => names.Open(o)).ToArray(), Later = t.Later?.Select(o => names.Open(o)).ToArray(),
    };

    /// <summary>All she sees, one thing to a line instead of in one long breath.</summary>
    private static string Sorted(string scene) => Regex.Replace(Regex.Replace(scene, @"(?<=[.!?]) (?=(What they look like|What you look like yourself|Their local time|Where you're standing|In this world|People who live here|What you can see of them|Orders you gave|What you think of this place|What happened lately|Today you're|Other players close by|Places and furniture|None of their friends|Mods that are on|Phrases they taught|Answers they taught|Because of a mod)\b)", "\n- "), @"(?<=Other players close by:[^\n]*); (?=person \d)", "\n  ");

    // "What do you want to do?" has words from orders in it, but it's a question.
    private static bool Order(string message) => Clothes.In(message, string.Empty) != null || Mods.In(message, string.Empty) != null
        || Talk.SoundsLikeOrder(message, []) && !System.Text.RegularExpressions.Regex.IsMatch(message, @"^\W*((and|so|but|ok|okay|well|wait|hey|then|hm+|lol)\W+)*(what|who|why|how|where|when|which|do you|did you|are you|were you|have you|would you|is|was|does|if|i|i'm|im|that|it|you're|youre|my|she|he|they|we)\b|\?\W*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>How grown-up the talk may get, see <see cref="Manners"/>.</summary>
    public int Open { get; set; } = Manners.Usual;

    /// <summary>Who she is, as you wrote it down.</summary>
    public Sheet Self { get; set; } = new();

    /// <summary>The last thing she said, or null.</summary>
    public string? LastSaid => Lines(memory.Recent(6)).LastOrDefault();

    private readonly Persona persona = new();

    private string Style(string say, string message, List<string> spoken, int room)
        => Persona.Casual(Persona.Serious(message) ? say : Persona.Shorten(Persona.Freshen(room > 0 ? say : Roleplay.Plain(say), spoken), room, Persona.Talking(message, Order(message))), CasualTyping);

    /// <summary>Older lines of hers in the way she types now, or she'd copy how she used to write.</summary>
    private static string Loose(string line, string? place = null)
    {
        try
        {
            if (JsonNode.Parse(line) is not JsonObject said || said["say"]?.ToString() is not { Length: > 0 } say) return line;
            if (place != null) said["where"] = place;
            said["say"] = Persona.NotForYou(Persona.Casual(say));
            return said.ToJsonString();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return line; }
    }

    /// <summary>The last things she actually said, oldest first.</summary>
    private static List<string> Lines(IEnumerable<Memory.Line> talk) => talk.Where(l => l.Hers).Select(l =>
    {
        try { return JsonNode.Parse(l.Text)?["say"]?.ToString() ?? string.Empty; }
        catch (JsonException) { return string.Empty; }
    }).Where(s => s.Length > 0).ToList();

    /// <summary>What the AI gets to see of the chat: of lines of hers that are nearly the same, only the last. Seeing them over and over is what makes her go on like that.</summary>
    /// <param name="copied">What she just came up with, if that was a copy. Then none of the lines like it are shown.</param>
    private static List<Memory.Line> Unlike(List<Memory.Line> talk, string? copied)
    {
        var seen = new List<string>();
        if (!string.IsNullOrEmpty(copied)) seen.Add(copied);
        var kept = new List<Memory.Line>();
        for (var i = talk.Count - 1; i >= 0; i--)
        {
            if (talk[i].Hers && Lines([talk[i]]).FirstOrDefault() is { } line)
            {
                if (seen.Any(s => Persona.Alike(line, s)))
                {
                    // She spoke up by herself: the cue for it goes as well.
                    if (i > 0 && talk[i - 1].Own) i--;
                    continue;
                }
                seen.Add(line);
            }
            kept.Add(talk[i]);
        }
        kept.Reverse();
        while (kept.Count > 1 && kept[0].Hers) kept.RemoveAt(0);
        return kept;
    }

    private string Now(string scene, string nudge, string[] notes, string self, string past) => $"What you remember about them from before:\n{(notes.Length == 0 ? "(nothing yet)" : string.Join("\n", notes.Select((n, i) => $"{i + 1}. {n}{memory.Since(n)}")))}\n\n{past}{Picture()}Right now: {Sorted(scene)}\n\n{self}{nudge}\nAnswer only with the JSON.";

    private static string Format(Route route, int how, string googleBody, string rules, string now, List<Memory.Line> said, bool retry = false, bool simple = false, int copies = 0)
        => route.How switch
        {
            Service.Google => googleBody,
            Service.Horde => ForHorde(route, rules, now, said, copies),
            _ => ForOthers(route, how, rules, now, said, retry, simple, copies),
        };

    /// <summary>KoboldAI-style prompt body for AI Horde's async /generate/text/async endpoint.</summary>
    private static string ForHorde(Route route, string rules, string now, List<Memory.Line> said, int copies = 0)
    {
        var talk = said.TakeLast(16).ToList();
        while (talk.Count > 1 && talk[0].Hers) talk.RemoveAt(0);
        var prompt = new StringBuilder();
        prompt.AppendLine("### System:");
        prompt.AppendLine(rules);
        prompt.AppendLine();
        prompt.AppendLine(now);
        prompt.AppendLine();
        for (var i = 0; i < talk.Count; i++)
        {
            prompt.AppendLine(talk[i].Hers ? "### Assistant:" : "### User:");
            prompt.AppendLine(talk[i].Hers ? Loose(talk[i].Text, talk[i].Place) : Timed(talk, i));
            prompt.AppendLine();
        }
        prompt.AppendLine("### Assistant:");
        var body = new JsonObject
        {
            ["prompt"] = prompt.ToString(),
            ["params"] = new JsonObject
            {
                ["n"] = 1,
                ["max_length"] = 700,
                ["max_context_length"] = 4096,
                ["temperature"] = copies switch { 0 => 0.7, 1 => 0.9, _ => 1.0 },
                ["top_p"] = 0.9,
                ["rep_pen"] = copies switch { 0 => 1.1, 1 => 1.15, _ => 1.2 },
                ["stop_sequence"] = new JsonArray("### User:", "### System:", "\n### "),
            },
            ["trusted_workers"] = false,
            ["slow_workers"] = true,
        };
        if (route.Model.Length > 0 && route.Model != "auto") body["models"] = new JsonArray(route.Model);
        return body.ToJsonString();
    }

    /// <summary>The same question the way Groq and Meta want it. What never changes goes first, since repeats of that don't count towards the limits.</summary>
    private static string ForOthers(Route route, int how, string rules, string now, List<Memory.Line> said, bool retry = false, bool simple = false, int copies = 0)
    {
        var (model, any) = (route.Model, route.How == Service.Open);
        var talk = said.TakeLast(route.How == Service.Meta || any && route.Access.Paid ? RememberMuse : RememberGroq).ToList();
        while (talk.Count > 1 && talk[0].Hers) talk.RemoveAt(0);
        static JsonObject Turn(string role, string text) => new() { ["role"] = role, ["content"] = text };
        // Not everybody takes a second word from the system in the middle, or two lines in a row from the same side.
        if (any)
        {
            var turns = new List<(string Role, string Text)>();
            foreach (var line in talk.Select((l, i) => (Role: l.Hers ? "assistant" : "user", Text: l.Hers ? Loose(l.Text, l.Place) : Timed(talk, i))))
                if (turns.Count > 0 && turns[^1].Role == line.Role) turns[^1] = (line.Role, $"{turns[^1].Text}\n{line.Text}"); else turns.Add(line);
            var whole = new JsonObject { ["model"] = model, ["messages"] = new JsonArray([Turn("system", $"{rules}\n{now}"), .. turns.Select(t => Turn(t.Role, t.Text))]) };
            whole[route.Access.Company == "openai" ? "max_completion_tokens" : "max_tokens"] = route.Access.Paid ? MuseMost : 1500;
            if (how < 3) whole["response_format"] = Form(how >= 2, simple);
            if (how == 0 && route.Access.Company == "openai") whole["reasoning_effort"] = "low";
            if (how <= 1 && route.Access.Company == "openrouter")
            {
                whole["temperature"] = copies switch { 0 => retry ? 0.85 : 0.7, 1 => 0.95, _ => 1.05 };
                if (retry)
                {
                    // Harder each time she only came up with a copy of herself.
                    whole["frequency_penalty"] = copies switch { 0 => 0.15, 1 => 0.35, _ => 0.5 };
                    whole["presence_penalty"] = copies switch { 0 => 0.15, 1 => 0.35, _ => 0.5 };
                }
            }
            return whole.ToJsonString();
        }
        var messages = new JsonArray(Turn("system", rules));
        for (var i = 0; i < talk.Count - 1; i++) messages.Add(Turn(talk[i].Hers ? "assistant" : "user", talk[i].Hers ? Loose(talk[i].Text, talk[i].Place) : Timed(talk, i)));
        messages.Add(Turn("system", now));
        messages.Add(Turn("user", Timed(talk, talk.Count - 1)));
        var sent = new JsonObject
        {
            ["model"] = model,
            ["messages"] = messages,
            ["max_completion_tokens"] = route.How == Service.Groq ? 1200 : MuseMost,
            ["response_format"] = Form(how >= 2),
        };
        // Left alone, Muse thinks as hard as it can before every reply, which is slow and costs money. Some of it keeps her from losing the thread or mixing up who did what.
        if (route.How == Service.Meta) sent["reasoning_effort"] = how == 0 ? "medium" : "low";
        else if (how == 0)
        {
            sent["reasoning_effort"] = model.StartsWith("openai/") ? "low" : "none";
            if (model.StartsWith("openai/")) sent["include_reasoning"] = false;
        }
        return sent.ToJsonString();
    }

    private static JsonObject Kind(string type) => new() { ["type"] = type };

    /// <summary>The exact shape of the answer, or just that it's to be JSON.</summary>
    private static JsonObject Form(bool loose, bool simple = false) => loose ? Kind("json_object") : simple ? new JsonObject
    {
        ["type"] = "json_schema",
        ["json_schema"] = new JsonObject
        {
            ["name"] = "reply",
            ["strict"] = true,
            ["schema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["think"] = Kind("string"), ["say"] = Kind("string"), ["do"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["remember"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["order"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["later"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") },
                },
                ["required"] = new JsonArray("think", "say", "do", "remember", "order", "later"),
                ["additionalProperties"] = false,
            },
        },
    } : new JsonObject
    {
        ["type"] = "json_schema",
        ["json_schema"] = new JsonObject
        {
            ["name"] = "reply",
            ["strict"] = true,
            ["schema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["think"] = Kind("string"), ["asked"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["now"] = Kind("string"), ["roleplay"] = Kind("boolean"), ["where"] = Kind("string"), ["say"] = Kind("string"), ["do"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["remember"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["matters"] = Kind("integer"), ["forget"] = Kind("integer"), ["learned"] = Kind("string"), ["attitude"] = Kind("string"), ["order"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") }, ["later"] = new JsonObject { ["type"] = "array", ["items"] = Kind("string") },
                },
                ["required"] = new JsonArray("think", "asked", "now", "roleplay", "where", "say", "do", "remember", "matters", "forget", "learned", "attitude", "order", "later"),
                ["additionalProperties"] = false,
            },
        },
    };

    public static readonly string[] Actions =
    [
        "follow me", "wait here", "walk around on your own", "jog around on your own", "walk around for 1 minute", "jog around for 1 minute", "come back", "go back to your spot", "move to a better spot to dance", "go to the middle of the circle", "come here", "come closer", "back up", "step back a little", "step closer a little", "step forward a little", "step to your left a little", "step to your right a little", "stand exactly where i am", "move aside", "follow closer", "follow from further away", "stand on my left", "stand on my right", "stand in front of me", "stand behind me",
        "sit down", "sit on the ground", "sit on that seat", "sit on a different seat", "sit on the seat next to me", "sit next to me", "sit in front of me", "sit on my left", "sit on my right", "kneel", "kneel in front of me", "stand up", "change pose", "default standing pose", "pose naturally", "only walk", "run normally",
        "look at me", "look away", "look the same way", "target me", "target person 1", "turn towards person 1", "step closer to person 1", "stop targeting", "turn around", "turn left", "turn right", "turn left a little", "do it again", "join the party", "leave the party", "jump", "spin", "wave", "hug", "laugh", "bow", "cheer",
        "take off your hat", "take off your top", "take off your gloves", "take off your bottoms", "take off your shoes", "take off your glasses", "take off your jewelry", "take off your clothes", "put your top back on", "put your clothes back on", "change outfit", "turn on the NAME mod", "turn off the NAME mod", "play the NAME mod",
    ];

    private const int Pages = 4;

    /// <summary>What she still knows from longer ago than the messages she's shown.</summary>
    /// <summary>Her own picture of how things stand between you, from last time.</summary>
    private string Picture()
    {
        if (memory.Now is not { } now) return string.Empty;
        var ago = DateTime.Now - now.When;
        return ago.TotalHours < 3 ? $"What's going on between you two, as you noted it {Recall.Ago(ago)}: {now.Text}\n\n" : $"How things stood when you last talked, {Recall.Ago(ago)}. That's over now, but it's what you two come from: {now.Text}\n\n";
    }

    private string Past(string message, List<Memory.Line> said)
    {
        var pages = memory.Pages(Pages);
        // What "it" is about is often in the lines just before.
        var about = string.Join(' ', said.TakeLast(3).Where(l => !l.Hers && !l.Own).Select(l => l.Text).Append(message));
        var found = memory.About(about, Remember, Pages);
        // New, or wiped. An AI fills that with stories if it isn't told.
        var blank = pages.Length == 0 && found.Count == 0 && said.Count < 40 ? "You two have only just begun talking, and you remember nothing from before what's written here. Don't act as if there were more. If something from earlier comes up, say you don't remember it.\n\n" : string.Empty;
        var latest = memory.Diary().Where(d => d.Mood.Length > 0).TakeLast(1).ToList();
        return blank + string.Concat(latest.Select(d => $"The last page in your diary, {(d.Date == Memory.DayOf(DateTime.Now) ? "from earlier today" : $"for {d.Date.ToString("dddd, MMMM d", System.Globalization.CultureInfo.InvariantCulture)}")}: {d.Text.Replace('\n', ' ')}\n\n")) + (pages.Length > 0 ? $"What you noted down about the last times you talked:\n{string.Join("\n", pages.Select(p => $"- {p.When.ToString("MMMM d", System.Globalization.CultureInfo.InvariantCulture)}: {p.Text}"))}\n\n" : string.Empty)
               + (found.Count > 0 ? $"From long ago, and it may have to do with this:\n{string.Join("\n", found.Select(f => $"- {f}"))}\n\n" : string.Empty);
    }

    /// <summary>Other ways someone may have put what you're asking about, and roughly when, if you said so. For looking through old chat.</summary>
    public async Task<(string[] Words, DateTime? From, DateTime? To)> Widen(Keys keys, string message, DateTime today)
    {
        var rules = $$"""
            Someone wants to find something in an old chat log of an online game, but may not remember the exact words. Today is {{today:yyyy-MM-dd}}.
            Think of how people really type. Give 15 to 30 single words that could be in the line they mean, or in a line that says the opposite: other words for it, slang, short forms, usual misspellings. For "did anna ever say she hates limsa": hate, hates, worst, sucks, ugh, awful, boring, laggy, crowded, cant, stand, annoying, love, best, favorite, limsa, lominsa. No names of people, and none of the words for saying or asking.
            If they say roughly when it was, put the first and last day it could be in "do", like ["2026-03-01", "2026-03-31"]. Otherwise it's [].
            Answer only with JSON: {"think": "", "asked": [], "roleplay": false, "say": "the words, with commas in between", "do": [], "remember": "", "matters": 2, "forget": 0}
            """;
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            over.CancelAfter(Look);
            foreach (var route in await Ready(keys, 2, over.Token).ConfigureAwait(false))
            {
                var ask = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = rules }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = message }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 1500 },
                }.ToJsonString();
                var result = await Try(route, how => Format(route, how, ask, rules, "Answer only with the JSON.", [new(false, message)]), over.Token).ConfigureAwait(false);
                if (result.Thought is not { Say: { Length: > 0 } words } thought) continue;
                var days = Regex.Matches(thought.Do, @"\d{4}-\d{2}-\d{2}").Select(m => DateTime.TryParse(m.Value, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : (DateTime?)null).Where(d => d != null).Order().ToArray();
                return ([.. words.Split([',', ';', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries).Take(40)], days.FirstOrDefault(), days.LastOrDefault());
            }
        }
        catch (OperationCanceledException) { }
        // Then it's looked for as you put it.
        return ([], null, null);
    }

    /// <summary>Goes through her notes for the few things that make her who she is. Null if the AI couldn't be reached.</summary>
    public async Task<string?> Core(Keys keys, string question, IReadOnlyList<string> notes)
    {
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            over.CancelAfter(TimeSpan.FromSeconds(60));
            var text = string.Join("\n", notes.Select((n, i) => $"{i + 1}. {n}"));
            foreach (var route in await Ready(keys, 2, over.Token).ConfigureAwait(false))
            {
                var ask = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = question }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 3000 },
                }.ToJsonString();
                var result = await Try(route, how => Format(route, how, ask, question, "Answer only with the JSON.", [new(false, text)]), over.Token).ConfigureAwait(false);
                if (result.Thought is { All: { Length: > 0 } all }) return all;
            }
        }
        catch (OperationCanceledException) { }
        return null;
    }

    /// <summary>Takes a rule apart. Null if the AI couldn't be reached.</summary>
    public async Task<string?> TakeApart(Keys keys, string message, string? before)
    {
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            over.CancelAfter(TimeSpan.FromSeconds(12));
            var text = $"{(before is { Length: > 0 } ? $"The message before: {before}\n" : string.Empty)}The message: {message}";
            foreach (var route in await Ready(keys, 2, over.Token).ConfigureAwait(false))
            {
                var ask = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = AiCompanion.Rules.Question }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 1500 },
                }.ToJsonString();
                var result = await Try(route, how => Format(route, how, ask, AiCompanion.Rules.Question, "Answer only with the JSON.", [new(false, text)]), over.Token).ConfigureAwait(false);
                if (result.Thought is { Say: { Length: > 0 } line }) return line;
            }
        }
        catch (OperationCanceledException) { }
        return null;
    }

    /// <summary>She put down an action that doesn't exist: which of the real ones comes closest? Empty if none does, null if the AI couldn't be reached.</summary>
    public async Task<string?> Mend(Keys keys, string message, string wrong, string emotes)
    {
        var rules = $$"""
            A character in an online game was told something, and wanted to do an action that isn't on her list. Find the action or actions on the list that do what was wanted.
            The list: {{string.Join(", ", Actions)}}
            Or "do " and one of these emotes: {{emotes}}. To do it at somebody, add "at" and who: "do hug at person 1".
            Use them exactly as written. If nothing on the list really does it, "do" is [].
            Answer only with JSON: {"think": "", "asked": [], "roleplay": false, "where": "same", "say": "ok", "do": ["actions, in order"], "remember": "", "matters": 2, "forget": 0, "learned": "", "attitude": ""}
            """;
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            over.CancelAfter(TimeSpan.FromSeconds(10));
            var text = $"She was told: {message}\nShe wanted to do: {wrong}";
            foreach (var route in await Ready(keys, 2, over.Token).ConfigureAwait(false))
            {
                var ask = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = rules }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 1000 },
                }.ToJsonString();
                var result = await Try(route, how => Format(route, how, ask, rules, "Answer only with the JSON.", [new(false, text)]), over.Token).ConfigureAwait(false);
                if (result.Thought is { } thought) return thought.Do;
            }
        }
        catch (OperationCanceledException) { }
        return null;
    }

    /// <summary>Looks through the kept chat first, and then answers with what's there.</summary>
    public async Task<Thought> AskAbout(Archive archive, Func<string, string> called, Action<string> log, Keys keys, string name, string player, string scene, int bratty, string message, string emotes, int room, string? place = null)
    {
        var (words, from, to) = await Widen(keys, message, DateTime.Now).ConfigureAwait(false);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var found = archive.Find(message, called, DateTime.Now, words, from, to);
        log($"   looked through the chat in {clock.Elapsed.TotalSeconds:F1} s, also for: {string.Join(", ", words)}{(from is { } first ? $" | {first:yyyy-MM-dd} to {to:yyyy-MM-dd}" : string.Empty)}\n{found}\n");
        return await Ask(keys, name, player, scene + found, bratty, message, emotes, room: room, place: place).ConfigureAwait(false);
    }

    /// <summary>How long that may take.</summary>
    public TimeSpan Look = TimeSpan.FromSeconds(9);

    private int writing;
    private DateTime writeAgain;

    /// <summary>For the log.</summary>
    public Action<string>? Wrote;

    private int paging;
    private DateTime pageAgain;

    /// <summary>True while a diary page is being written.</summary>
    public bool WritingDiary => Volatile.Read(ref paging) == 1;

    /// <summary>Writes the diary page for a day, if one is due. Costs one question to the AI, and nobody waits for it.</summary>
    /// <param name="lead">How she is right now, like in a chat, so the diary sounds like her.</param>
    public void KeepDiary(Keys keys, string name, string player, int bratty, int lead, bool force = false, string doingNow = "", DateTime? rewriteDate = null)
    {
        var chosen = rewriteDate?.Date ?? (force || DateTime.UtcNow >= pageAgain ? memory.DayToWrite(force: force) : null);
        if (!keys.Any || chosen is not { } date || Interlocked.Exchange(ref paging, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var wipes = memory.Wipes;
                var upto = DateTime.Now;
                var (said, events, before) = memory.DayOfHers(date);
                if (rewriteDate != null || before is { Kind: < Memory.KindNow }) before = null;
                if (before != null) (said, events) = ([.. said.Where(l => l.When > before.Written)], [.. events.Where(e => e.When > before.Written)]);
                var level = AiCompanion.Attitude.Of(bratty, lead, Self, Attitude);
                var sheet = Self.Told(name, player);
                var current = doingNow.Length > 0 ? $"\nRight now: {doingNow}" : string.Empty;
                var manners = Manners.For(Open);
                var shape = SimpleJson
                    ? "{\"think\": \"\", \"say\": \"the page\", \"do\": [], \"remember\": [], \"order\": [], \"later\": []}"
                    : "{\"think\": \"\", \"asked\": [], \"now\": \"\", \"roleplay\": false, \"where\": \"same\", \"say\": \"the page\", \"do\": [], \"remember\": [], \"matters\": 2, \"forget\": 0, \"learned\": \"\", \"attitude\": \"how the day felt to you, in one to three words\", \"order\": []}";
                var rules = $$"""
                    You are {{name}}, a character in Final Fantasy XIV, writing your diary page for {{date.ToString("dddd, MMMM d", System.Globalization.CultureInfo.InvariantCulture)}}. {{player}} is your owner and the person you spend your days with.
                    {{Persona.Core(level.Sass, level.Lead)}}
                    {{sheet}}{{manners}}{{current}}
                    Write honestly from your own point of view ("I" is {{name}}), matching what actually happened today: where you two were, who was around, what you were doing (including outfits, poses, mods, orders, dances, or scenes if they mattered to the day), what was talked about, and how it actually felt to you. Don't sanitize, soften, or gloss over what really happened, and don't skip important actions or moments.
                    Write in natural, real sentences with proper capitalization and periods, in your own voice. No "Dear diary", no date and no heading.
                    Somebody written like "player 21" is a real person and gets swapped for their real name—use it like a name. Never write "person 1".
                    Only include what really happened; never make up events or people. Group repetitive moments together naturally.
                    Match the length to how full the day was: 2 to 4 sentences for a quiet day, 80 to 160 words for a normal day, up to 260 words for a full day. Break into paragraphs with " | " between them when longer than ~60 words.
                    {{(before == null ? string.Empty : $"You already started today's page earlier. Update and rewrite the whole page smoothly with the new events woven in, keeping everything that mattered: {before.Text.Replace("\n", " | ")}")}}
                    Answer only with JSON: {{shape}}
                    """;
                var all = said.Select(l => (When: l.When ?? upto, Text: l.Own ? $"({name} spoke up without being asked. {l.Text})" : $"{(l.Hers ? name : player)}: {Recall.Said(l)}"))
                    .Concat(events.Select(e => (e.When, Text: $"(event for {name}: {e.Text})"))).OrderBy(x => x.When).Select(x => $"{x.When:HH:mm} {x.Text}");
                var talk = new List<Memory.Line> { new(false, string.Join("\n", all)) };
                var google = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = rules }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = talk[0].Text }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 3000 },
                }.ToJsonString();
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                limit.CancelAfter(keys.All.Any(k => k.Vendor.How == Service.Horde || k.Company == "own") ? TimeSpan.FromMinutes(3) : TimeSpan.FromSeconds(60));
                foreach (var route in await Ready(keys, 3, limit.Token).ConfigureAwait(false))
                {
                    var result = await Try(route, how => Format(route, how, google, rules, "Write the page now. Answer only with the JSON.", talk, simple: SimpleJson), limit.Token).ConfigureAwait(false);
                    if (result.Thought is not { All.Length: > 30 } page) continue;
                    if (memory.Wipes != wipes) return;
                    var written = Persona.Paragraphs(Lasting(page.Page.Length > 0 ? page.Page : page.All, string.Empty));
                    memory.WriteDay(new Memory.Day(date, Names?.Easy(written) ?? written, page.Attitude.Trim(' ', '.') is { Length: > 0 and < 40 } mood ? mood : "reflective", upto, Memory.KindNow));
                    Wrote?.Invoke($"diary page for {date:yyyy-MM-dd}, {page.All.Length} letters");
                    return;
                }
                pageAgain = DateTime.UtcNow.AddMinutes(10);
            }
            catch (OperationCanceledException) { pageAgain = DateTime.UtcNow.AddMinutes(10); }
            catch (Exception e) { pageAgain = DateTime.UtcNow.AddMinutes(30); Wrote?.Invoke($"diary page failed: {e.Message}"); }
            finally { Interlocked.Exchange(ref paging, 0); }
        });
    }

    /// <summary>Every forty messages or so she writes down what it was about, while nobody's waiting. It's one more question to the AI, a short one.</summary>
    private void WriteDiary(Keys keys, string name, string player)
    {
        if (DateTime.UtcNow < writeAgain || memory.ToDigest() is not { Length: > 0 } lines || Interlocked.Exchange(ref writing, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var wipes = memory.Wipes;
                var manners = Manners.For(Open);
                var shape = SimpleJson
                    ? "{\"think\": \"\", \"say\": \"the diary entry, or empty if there's nothing worth keeping\", \"do\": [], \"remember\": [], \"order\": [], \"later\": []}"
                    : "{\"think\": \"\", \"asked\": [], \"roleplay\": false, \"say\": \"the diary entry, or empty if there's nothing worth keeping\", \"do\": [], \"remember\": \"\", \"matters\": 2, \"forget\": 0}";
                var rules = $$"""
                    You keep the diary of {{name}}, a character in Final Fantasy XIV who is chatting with {{player}}. Below is a stretch of their talk. {{manners}}
                    Write down what's worth knowing later from {{name}}'s point of view ("I" is {{name}}, {{player}} is {{player}}): what they talked about, what actually happened (including scenes, outfits, poses, orders, promises, or plans), who was around, and how it felt. Don't sanitize or skip important moments.
                    Two to four short sentences, 90 words at most. Only what's really there.
                    Answer only with JSON: {{shape}}
                    """;
                var talk = new List<Memory.Line> { new(false, string.Join("\n", lines.Select(l => l.Own ? $"({name} spoke up without being asked. {l.Text})" : $"{(l.Hers ? name : player)}: {Recall.Said(l)}"))) };
                var google = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = rules }) },
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = talk[0].Text }) }),
                    ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 2000 },
                }.ToJsonString();
                using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                over.CancelAfter(keys.All.Any(k => k.Vendor.How == Service.Horde || k.Company == "own") ? TimeSpan.FromMinutes(3) : TimeSpan.FromSeconds(60));
                foreach (var route in await Ready(keys, 3, over.Token).ConfigureAwait(false))
                {
                    var result = await Try(route, how => Format(route, how, google, rules, "Write the diary entry now. Answer only with the JSON.", talk, simple: SimpleJson), over.Token).ConfigureAwait(false);
                    if (result.Thought is not { } entry) continue;
                    if (memory.Wipes != wipes) return;
                    memory.Digested(entry.Say ?? string.Empty, lines.Length, lines[^1].When);
                    Wrote?.Invoke($"diary: {entry.Say}");
                    return;
                }
                // Not now, then. Nothing's lost, it's tried again later.
                writeAgain = DateTime.UtcNow.AddMinutes(10);
            }
            catch (OperationCanceledException) { writeAgain = DateTime.UtcNow.AddMinutes(10); }
            finally { Interlocked.Exchange(ref writing, 0); }
        });
    }

    public Task<Thought> Ask(string key, string name, string player, string scene, int bratty, string message, string emotes = "")
        => Ask(new Keys(key), name, player, scene, bratty, message, emotes);

    public async Task<Thought> Ask(Keys keys, string name, string player, string scene, int bratty, string message, string emotes = "", bool retried = false, int room = 0, string? place = null, int copies = 0, string? copied = null)
    {
        List<Memory.Line> said = [.. memory.Recent(Remember).Where(l => !l.Hers || !IsJunk(l.Text)), new Memory.Line(false, message, Place: place)];
        var spoken = Lines(said);
        // Who's there by name and what place it is count as well: seeing someone brings back what you know about them.
        var names = string.Join(' ', Regex.Matches(scene, @"person \d \(([^)]+)\)").Select(m => m.Groups[1].Value).Append(Regex.Match(scene, "^you are in ([^,]+),").Groups[1].Value));
        var notes = memory.NotesFor($"{string.Join(' ', said.TakeLast(4).Where(l => !l.Hers && !l.Own).Select(l => l.Text))} {message} {names} {memory.Now?.Text}");
        var wipes = memory.Wipes;
        while (said[0].Hers) said.RemoveAt(0);
        var wantsAgain = Persona.WantsAgain(message);
        var shown = wantsAgain ? said : Unlike(said, copied);
        // One attitude, out of everything that has a say in it.
        var level = AiCompanion.Attitude.Of(bratty, Lead, Self, Attitude);
        var rules = Instructions.All(name, player, Persona.Character(), Manners.For(Open), emotes, string.Join(", ", Actions), level.Lead, RpMode, CasualTyping, SimpleJson);
        var echo = Persona.PicksUp(message, spoken.LastOrDefault());
        var about = echo.Length > 0 ? $" They're picking up your own words: you said \"{spoken[^1]}\", and now they ask about \"{echo}\". Tell them what you meant by it, or that you made it up." : string.Empty;
        var now = Now(scene, persona.Nudge(level.Sass, spoken, Order(message), room, message, $"{Attitude} {string.Join(' ', Self.Lines('P').Concat(Self.Lines('B')))} {player} {name}", level.Lead, RpMode) + about + (retried ? " Do not repeat any of your previous messages or copy old wording from \"how things stand\"; write a completely fresh reply to their latest message, and leave \"learned\" and \"attitude\" empty unless this message explicitly changed them." : string.Empty) + (copies > 1 ? " Your last tries were still too close to what you said before. Make another point, with other words and another way of building the sentence." : string.Empty), notes, Self.Told(name, player) + Lessons.Told(Learned, message) + AiCompanion.Attitude.Told(level, Attitude), Past(message, said));
        var sent = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = rules + "\n" + now }) },
            ["contents"] = new JsonArray([.. shown.Select((s, i) => (JsonNode)new JsonObject
            {
                ["role"] = s.Hers ? "model" : "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = s.Hers ? Loose(s.Text, s.Place) : Timed(shown, i) }),
            })]),
            ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["maxOutputTokens"] = 4000 },
        };
        var body = sent.ToJsonString();
        // The exact shape of the answer, so she can't reply with anything else.
        static JsonObject Kind(string type) => new() { ["type"] = type };
        sent["generationConfig"]!["responseSchema"] = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["think"] = Kind("STRING"),
                ["asked"] = new JsonObject { ["type"] = "ARRAY", ["items"] = Kind("STRING") },
                ["now"] = Kind("STRING"),
                ["roleplay"] = Kind("BOOLEAN"),
                ["where"] = Kind("STRING"),
                ["say"] = Kind("STRING"),
                ["do"] = new JsonObject { ["type"] = "ARRAY", ["items"] = Kind("STRING") },
                ["remember"] = new JsonObject { ["type"] = "ARRAY", ["items"] = Kind("STRING") },
                ["matters"] = Kind("INTEGER"),
                ["forget"] = Kind("INTEGER"),
                ["learned"] = Kind("STRING"),
                ["attitude"] = Kind("STRING"),
                ["order"] = new JsonObject { ["type"] = "ARRAY", ["items"] = Kind("STRING") },
                ["later"] = new JsonObject { ["type"] = "ARRAY", ["items"] = Kind("STRING") },
            },
            ["required"] = new JsonArray("think", "asked", "now", "roleplay", "say", "do"),
            ["propertyOrdering"] = new JsonArray("think", "asked", "now", "roleplay", "where", "say", "do", "remember", "matters", "forget", "learned", "attitude", "order", "later"),
        };
        var formed = sent.ToJsonString();
        // A little thinking helps her understand, a lot would keep you waiting.
        sent["generationConfig"]!["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" };
        var thoughtful = sent.ToJsonString();

        // Models that said they're used up sit out for a while. If they all are, tries them all anyway.
        if (!keys.Any) return new Thought(null, string.Empty, "There's no AI key");
        List<Route> mine;
        try { mine = await Routes(keys, stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return new Thought(null, string.Empty, string.Empty); }
        if (mine.Count == 0) return new Thought(null, string.Empty, $"{keys.All[0].Name} doesn't say which AIs it has");
        var ready = mine.Where(m => !Rests(m)).ToList();
        var waiting = new Queue<Route>(ready.Count > 0 ? ready : mine);
        Func<int, string> Body(Route route) => how => Format(route, how, how switch { 0 => thoughtful, 1 => formed, _ => body }, rules, now, shown, retried, SimpleJson, copies);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        over.CancelAfter(mine.Any(m => m.How == Service.Horde || m.Access.Company == "own") ? TimeSpan.FromMinutes(3) : Patience);
        var running = new List<Task<Attempt>>();
        var problem = "The AI took too long";
        var detail = string.Empty;
        var again = true;
        var first = waiting.Peek();
        var timings = new List<string>();
        Task<Attempt> Start(Route route) => Try(route, Body(route), over.Token);
        void Drop(Access access) => waiting = new Queue<Route>(waiting.Where(m => m.Access != access));
        try
        {
            while (true)
            {
                if (running.Count == 0)
                {
                    if (waiting.Count == 0)
                    {
                        // Google being overloaded usually passes in a second or two: one more go before giving up.
                        if (!again || !problem.StartsWith(Overloaded)) break;
                        again = false;
                        await Task.Delay(1500, over.Token).ConfigureAwait(false);
                        foreach (var m in mine.Where(q => q.Quick).DefaultIfEmpty(mine[0])) waiting.Enqueue(m);
                    }
                    running.Add(Start(waiting.Dequeue()));
                }
                // Strict key order: wait for the current route to finish or fail before trying the next one.
                var hurry = Task.Delay(Timeout.Infinite, over.Token);
                var done = await Task.WhenAny(running.Cast<Task>().Append(hurry)).ConfigureAwait(false);
                over.Token.ThrowIfCancellationRequested();
                if (done == hurry) { running.Add(Start(waiting.Dequeue())); continue; }

                var task = (Task<Attempt>)done;
                running.Remove(task);
                var result = await task.ConfigureAwait(false);
                timings.Add($"{result.Route.Model} {result.Seconds:F1}s{(result.Thought == null ? " " + result.Problem : string.Empty)}");
                if (result.Rest is { } rest) Rest(result.Route, DateTime.UtcNow + rest);
                if (result.Fatal || result.Blocked)
                {
                    // That service won't, but the other one might.
                    Drop(result.Route.Access);
                    if (waiting.Count > 0 || running.Count > 0)
                    {
                        problem = result.Problem;
                        detail = result.Detail;
                        if (waiting.Count > 0) running.Add(Start(waiting.Dequeue()));
                        continue;
                    }
                }
                if (result.Fatal) return new Thought(null, string.Empty, result.Problem);
                if (result.Blocked)
                {
                    // Refused rather than broken. Another model would say the same, so see if it's something from earlier.
                    if (!retried && memory.DropFailed()) return await Ask(keys, name, player, scene, bratty, message, emotes, true, room, place, copies, copied).ConfigureAwait(false);
                    return new Thought(null, string.Empty, $"{result.Route.Name}'s filter wouldn't take that one", Blocked: true, Detail: result.Detail);
                }
                if (result.Thought is not { } thought)
                {
                    problem = result.Problem;
                    detail = result.Detail;
                    if (waiting.Count > 0) running.Add(Start(waiting.Dequeue()));
                    continue;
                }

                // Too slow twice running: the quick ones go first for a bit.
                if (result.Route == first) slow = 0;
                else if (running.Count > 0 && ++slow >= 2) { slow = 0; Rest(first, DateTime.UtcNow.AddMinutes(3)); }
                var full = thought.Say!;
                var letters = Roleplay.Settle(room, thought.Scene, full);
                // Nearly what she said a moment ago? Another go, two at most. Compared the way you'd get to read it, as that's how the old ones were kept.
                if (copies < 2 && !wantsAgain)
                {
                    var styled = Style(Persona.ToYou(full, player), message, spoken, letters);
                    if (letters <= 0) styled = Persona.NotForYou(styled);
                    if (spoken.TakeLast(8).Any(before => Persona.Alike(styled, before)))
                    {
                        var fresh = await Ask(keys, name, player, scene, bratty, message, emotes, true, room, place, copies + 1, styled).ConfigureAwait(false);
                        // If that didn't work out, a copy is still better than no answer.
                        if (fresh.Say != null || stop.IsCancellationRequested || memory.Wipes != wipes) return fresh;
                    }
                }
                thought = thought with { Say = Style(Persona.ToYou(full, player), message, spoken, letters), Scene = letters > 0, Detail = $"{string.Join(", ", timings)} | {(letters > 0 ? "roleplay" : "chat")}{(room < 0 ? ", her call" : string.Empty)} | she thought: {thought.Meant}{(thought.Now.Length > 0 ? $" | how things stand: {thought.Now}" : string.Empty)}" };
                if (letters <= 0)
                {
                    thought = thought with { Say = Persona.NotForYou(thought.Say!) };
                    if (!Persona.Serious(message) && Persona.Echoes(thought.Say!, message, thought.Do))
                        thought = thought with { Say = persona.Instead(level.Sass, spoken), Detail = $"{thought.Detail} | only repeated you: {thought.Say}" };
                }
                // For the log: what it was before it got shortened.
                if (full.Length > thought.Say!.Length + 3) thought = thought with { Detail = $"{thought.Detail} | before shortening: {full}" };
                // Last of all, or the names would lose their capitals. Others only get to read first names.
                if (Names != null) thought = thought with { Say = Names.Open(thought.Say!, thought.Where is "party" or "say" || thought.Where != "whisper" && place != null) };
                if (memory.Wipes != wipes) return thought;
                var said0 = thought.Where switch { "party" or "say" => thought.Where, "whisper" => null, _ => place };
                // Whom she was looking at only stands in the cue.
                if (message.StartsWith("(") && message.Contains("person 9")) scene += "; " + message;
                var cue = Memory.Kept(new(false, message));
                memory.Add(new Memory.Line(false, cue.Own ? Lasting(cue.Text, scene) : message, Place: place, Own: cue.Own), new Memory.Line(true, new JsonObject { ["say"] = Lasting(thought.Say!, scene), ["do"] = Lasting(thought.Do, scene) }.ToJsonString(), Place: said0));
                if (!SimpleJson) memory.Understand(Lasting(thought.Now, scene));
                if (thought.Forget > 0 && thought.Forget <= notes.Length) memory.Drop(notes[thought.Forget - 1]);
                if (thought.Remember.Length > 0) foreach (var fact in thought.Remember.Split('\n')) memory.Note(Lasting(fact, scene), Recall.Insists(message) ? 3 : thought.Matters);
                else if (Recall.Insists(message)) memory.Matters();
                WriteDiary(keys, name, player);
                return thought;
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return new Thought(null, string.Empty, string.Empty); }
        catch (OperationCanceledException) { problem = "The AI took too long"; }
        finally { over.Cancel(); }
        return new Thought(null, string.Empty, problem, Detail: $"{string.Join(", ", timings)} {detail}".Trim());
    }

    private const string Refusal = @"^\W*(i'?m |i am )?(so |very )?sorry,? (but )?i (can'?t|cannot|can’t|won'?t) (help|assist|comply|do that|continue|engage)";
    private const string Overloaded = "The AI had a problem (5";

    /// <summary>How long before a second model is asked too, and how long before giving up. Shorter in tests.</summary>
    public TimeSpan Hurry = TimeSpan.FromSeconds(4), Patience = TimeSpan.FromSeconds(22);
    private int slow;

    /// <summary>How asking one model went. No thought means it didn't work.</summary>
    private sealed record Attempt(Route Route, double Seconds, Thought? Thought = null, string Problem = "", string Detail = "", bool Blocked = false, bool Fatal = false, TimeSpan? Rest = null);

    private async Task<Attempt> TryHorde(Route route, string payload, CancellationToken cancel, System.Diagnostics.Stopwatch clock)
    {
        double Took() => clock.Elapsed.TotalSeconds;
        var whose = route.Name;
        string? jobId = null;
        try
        {
            var question = Names?.Mask(payload) ?? payload;
            using var request = Asking(HttpMethod.Post, route.Access, "/generate/text/async");
            request.Content = new StringContent(question, Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                if (status is 401 or 403) return new Attempt(route, Took(), null, $"{whose} didn't accept the key", Fatal: true);
                if (status == 429) return new Attempt(route, Took(), null, $"{whose} is used up for now", Rest: TimeSpan.FromMinutes(1));
                if (status == 503) return new Attempt(route, Took(), null, $"{whose} has no workers online", Rest: TimeSpan.FromMinutes(2));
                return new Attempt(route, Took(), null, $"The AI had a problem ({status})", text.Length > 200 ? text[..200] : text);
            }
            jobId = JsonNode.Parse(text)?["id"]?.ToString();
            if (string.IsNullOrEmpty(jobId)) return new Attempt(route, Took(), null, "The AI sent back an empty answer", text.Length > 200 ? text[..200] : text);

            while (true)
            {
                await Task.Delay(1500, cancel).ConfigureAwait(false);
                using var poll = Asking(HttpMethod.Get, route.Access, $"/generate/text/status/{jobId}");
                using var check = await http.SendAsync(poll, cancel).ConfigureAwait(false);
                var body = await check.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
                if (!check.IsSuccessStatusCode)
                    return new Attempt(route, Took(), null, $"The AI had a problem ({(int)check.StatusCode})", body.Length > 200 ? body[..200] : body);
                var root = JsonNode.Parse(body);
                if (root?["faulted"]?.GetValue<bool>() == true)
                    return new Attempt(route, Took(), null, $"{whose} failed to generate a reply");
                if (root?["done"]?.GetValue<bool>() != true) continue;
                var generated = root["generations"]?[0]?["text"]?.GetValue<string>() ?? string.Empty;
                var wrapped = new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = generated } }) }.ToJsonString();
                if (Read(wrapped) is { } read && Named(read) is var thought)
                {
                    jobId = null;
                    return Regex.IsMatch(thought.Say!, Refusal, RegexOptions.IgnoreCase) ? new Attempt(route, Took(), null, "The AI refused") : new Attempt(route, Took(), thought);
                }
                jobId = null;
                return new Attempt(route, Took(), null, "The AI sent back an empty answer", generated.Length > 300 ? generated[..300] : generated);
            }
        }
        catch (HttpRequestException) { return new Attempt(route, Took(), null, $"Couldn't reach {whose}"); }
        catch (Exception e) when (e is not OperationCanceledException) { return new Attempt(route, Took(), null, "Something went wrong", e.Message); }
        finally
        {
            if (!string.IsNullOrEmpty(jobId))
            {
                try
                {
                    using var abort = Asking(HttpMethod.Delete, route.Access, $"/generate/text/status/{jobId}");
                    using var _ = await http.SendAsync(abort, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception e) { System.Diagnostics.Debug.WriteLine($"Horde abort failed: {e.Message}"); }
            }
        }
    }

    private async Task<Attempt> Try(Route route, Func<int, string> body, CancellationToken cancel)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (route.How == Service.Horde) return await TryHorde(route, body(0), cancel, clock).ConfigureAwait(false);
        double Took() => clock.Elapsed.TotalSeconds;
        int how;
        lock (level) how = level.TryGetValue(route.Id, out var known) ? known : route.Model.Contains("lite") || route.How == Service.Open && route.Access.Company != "openai" ? 1 : 0;
        var last = route.How == Service.Open ? 3 : 2;
        try
        {
            while (true)
            {
                // The one door everything goes through on its way to an AI.
                var question = Names?.Mask(body(how)) ?? body(how);
                using var request = Asking(HttpMethod.Post, route.Access, route.How == Service.Google ? $"/models/{route.Model}:generateContent" : "/chat/completions");
                request.Content = new StringContent(question, Encoding.UTF8, "application/json");
                using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
                var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    if (Read(text) is { } read && Named(read) is var thought)
                        return Regex.IsMatch(thought.Say!, Refusal, RegexOptions.IgnoreCase) ? new Attempt(route, Took(), null, "The AI refused") : new Attempt(route, Took(), thought);
                    var flat = Regex.Replace(text, @"\s+", " ");
                    var refused = text.Contains("\"blockReason\"") || Regex.IsMatch(text, "\"finishReason\":\\s*\"(SAFETY|PROHIBITED_CONTENT|BLOCKLIST|SPII)\"");
                    return new Attempt(route, Took(), null, "The AI sent back an empty answer", flat.Length > 300 ? flat[..300] : flat, refused);
                }
                var status = (int)response.StatusCode;
                var whose = route.Name;
                if (status == 401 || status == 403 && route.How == Service.Google || text.Contains("API_KEY_INVALID") || text.Contains("API key not valid"))
                    return new Attempt(route, Took(), null, $"{whose} didn't accept the key", Fatal: true);
                // It tried, but didn't stick to the form.
                if (status == 400 && text.Contains("json_validate_failed")) return new Attempt(route, Took(), null, "The AI sent back an empty answer");
                if (status is 400 or 422 && how < last && !(route.How == Service.Open && Regex.IsMatch(text, "context|too long|maximum.*tokens", RegexOptions.IgnoreCase)))
                {
                    // Doesn't know one of the settings: same again with less.
                    lock (level) level[route.Id] = ++how;
                    continue;
                }
                return status switch
                {
                    // Groq and Meta say how long to wait. Too long a message for one minute counts as the same thing.
                    429 or 413 => new Attempt(route, Took(), null, $"{whose} is used up for now",
                        Rest: response.Headers.RetryAfter?.Delta is { } delta ? TimeSpan.FromSeconds(Math.Clamp(delta.TotalSeconds, 2, 86400)) : TimeSpan.FromMinutes(text.Contains("PerDay") ? 60 : 1)),
                    // No way to pay set up yet.
                    402 => new Attempt(route, Took(), null, $"{whose} says there's a billing problem", Rest: TimeSpan.FromMinutes(route.How == Service.Open ? 30 : 1)),
                    400 or 422 when route.How == Service.Open => new Attempt(route, Took(), null, $"{whose} can't take a message this long", Rest: TimeSpan.FromHours(1)),
                    403 or 404 => new Attempt(route, Took(), null, $"The AI had a problem ({status})", Rest: TimeSpan.FromHours(12)),
                    _ => new Attempt(route, Took(), null, $"The AI had a problem ({status})"),
                };
            }
        }
        catch (HttpRequestException) { return new Attempt(route, Took(), null, $"Couldn't reach {route.Name}"); }
        catch (Exception e) when (e is not OperationCanceledException) { return new Attempt(route, Took(), null, "Something went wrong", e.Message); }
    }

    /// <summary>Digs the answer out of the reply. Null if there's nothing usable in it.</summary>
    private static Thought? Read(string reply)
    {
        try
        {
            var root = JsonNode.Parse(reply);
            string text;
            // Groq puts it in one place, Google in another.
            if (root?["choices"]?[0]?["message"]?["content"]?.GetValue<string>() is { } content)
                text = Regex.Replace(content, @"<think>.*?</think>", string.Empty, RegexOptions.Singleline).Trim();
            else
            {
                var parts = root?["candidates"]?[0]?["content"]?["parts"]?.AsArray();
                if (parts == null) return null;
                text = string.Concat(parts.Where(p => p?["thought"]?.GetValue<bool>() != true).Select(p => p?["text"]?.GetValue<string>())).Trim();
            }
            int start = text.IndexOf('{'), end = text.LastIndexOf('}');
            if (start < 0 || end <= start) return text.Length == 0 || start >= 0 || IsJunk(text) ? null : new Thought(Tidy(text), string.Empty, string.Empty);
            var answer = JsonNode.Parse(text[start..(end + 1)]);
            var say = Tidy(answer?["say"]?.ToString() ?? string.Empty);
            if (IsJunk(say)) return null;
            var thought = new Thought(say, Tidy(answer?["do"] is JsonArray steps ? string.Join("; ", steps.Take(5).Select(s => s?.ToString())) : answer?["do"]?.ToString() ?? string.Empty), string.Empty,
                answer?["remember"] is JsonArray facts ? string.Join('\n', facts.Take(5).Select(f => Tidy(f?.ToString() ?? string.Empty)).Where(f => f.Length > 0)) : Tidy(answer?["remember"]?.ToString() ?? string.Empty), int.TryParse(answer?["forget"]?.ToString(), out var forget) ? forget : 0, Matters: int.TryParse(answer?["matters"]?.ToString(), out var matters) ? matters : 2, Meant: Tidy(answer?["think"]?.ToString() ?? string.Empty) + (answer?["asked"] is JsonArray { Count: > 0 } asked ? $" | asked: {string.Join("; ", asked.Take(6).Select(a => a?.ToString()))}" : string.Empty), Scene: bool.TryParse(answer?["roleplay"]?.ToString(), out var scene) ? scene : null);
            thought = thought with { Where = (answer?["where"]?.ToString() ?? string.Empty).Trim().ToLowerInvariant() is var w && w is "whisper" or "party" or "say" ? w : string.Empty, Learned = Tidy(answer?["learned"]?.ToString() ?? string.Empty), Attitude = Tidy(answer?["attitude"]?.ToString() ?? string.Empty), Asked = answer?["asked"] is JsonArray wants ? wants.Count(x => x?.ToString().Trim().Length > 0) : 0 };
            // Uncut, for when it's a list and not something she says.
            thought = thought with { All = Regex.Replace(answer?["say"]?.ToString() ?? string.Empty, @"[\p{C}\s]+", " ").Trim() };
            // With its line breaks, for the diary.
            thought = thought with { Page = answer?["say"]?.ToString() ?? string.Empty };
            thought = thought with { Order = answer?["order"] switch { JsonArray listed => [.. listed.Take(6).Select(w => Tidy(w?.ToString() ?? string.Empty)).Where(w => w.Length > 0)], JsonValue one when Tidy(one.ToString()) is { Length: > 0 } only => [only], _ => null } };
            thought = thought with { Now = Regex.Replace(answer?["now"]?.ToString() ?? string.Empty, @"[\p{C}\s]+", " ").Trim() };
            if (answer?["later"] is JsonArray promised) thought = thought with { Later = [.. promised.Take(4).Select(w => Tidy(w?.ToString() ?? string.Empty)).Where(w => w.Length > 0)] };
            // Doing something without a word is an answer too.
            return say.Length == 0 && thought.Do.Length == 0 ? null : thought;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentOutOfRangeException) { return null; }
    }

    // Bits of code or data rather than something a person would type. Her own remembered lines are data on the outside, so look inside.
    private static bool IsJunk(string text)
    {
        if (text.StartsWith("{\"say\""))
        {
            try { text = JsonNode.Parse(text)?["say"]?.ToString() ?? string.Empty; }
            catch (JsonException) { return true; }
        }
        return Regex.IsMatch(text, @"[{}\[\]]|""\s*:|^\W*(think|roleplay|where|learned|attitude|order|later|say|do|remember|forget|json|uniqueItems|items|type)\W*:", RegexOptions.IgnoreCase);
    }

    // One line, and no longer than a chat message can be.
    private static string Tidy(string text)
    {
        text = Regex.Replace(text, @"[\p{C}\s]+", " ").Trim();
        return text.Length <= 400 ? text : text[..text.LastIndexOf(' ', 397, 200)] + "...";
    }

    public void Dispose()
    {
        stop.Cancel();
        http.Dispose();
    }
}
