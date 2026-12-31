using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>How a company's AI wants to be asked.</summary>
public enum Service { Google, Groq, Meta, Open, Horde }

/// <summary>An AI company, and what there is to know to use a key of theirs.</summary>
/// <param name="Base">Where its AI is, without the last part.</param>
/// <param name="Starts">How its keys start, if that tells them from others.</param>
/// <param name="Likes">Which of its models suit her, best first. The list itself comes from the company, so new ones are found by themselves.</param>
/// <param name="Usual">What to ask if the list can't be had.</param>
/// <param name="Paid">Using it usually costs money.</param>
/// <param name="In">Dollars per million words it's told, and Out for what it says. Rather too high than too low.</param>
/// <param name="Check">Where a key can be tried without asking anything. Empty if that doesn't tell.</param>
public sealed record Vendor(string Id, string Name, string Base, string[] Starts, string[] Likes, string Usual, bool Paid = false, double In = 3, double Out = 15, Service How = Service.Open, string Check = "/models", string Only = "");

/// <summary>An entry from OpenRouter's public model catalog.</summary>
public sealed record OpenRouterModel(string Id, string Name, bool Free)
{
    public string CleanName => Regex.Replace(Name, @"\s*\(free\)\s*$", string.Empty, RegexOptions.IgnoreCase).Trim();
    public string Label => $"{CleanName} ({(Free ? "Free" : "Paid")})";
}

/// <summary>One of your keys. The company is known by its Id, or "own" for an address you gave yourself.</summary>
public sealed record Access(string Company, string Key, string Address = "", string Model = "")
{
    public Vendor Vendor => Vendors.Of(Company) ?? (Vendors.IsHorde(Address)
        ? new Vendor("own", "AI Horde", Address, [], [], "auto", false, 0, 0, Service.Horde, Check: "/find_user")
        : new Vendor("own", Vendors.Host(Address), Address, [], [], string.Empty, !Vendors.AtHome(Address)));
    /// <summary>It may cost money. An address nobody knows counts too, to be safe.</summary>
    public bool Paid => Vendor.Paid || Company == "openrouter" && Model.Length > 0 && !Model.EndsWith(":free", StringComparison.OrdinalIgnoreCase);
    /// <summary>There's something to ask with. An AI on your own computer needs no key.</summary>
    public bool Usable => Key.Length > 0 || Company == "own" && Address.Length > 0;
    public string Name => Vendor.Name;
    /// <summary>Tells one from another without having the key in it.</summary>
    public string Id => $"{Company} {Address} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Key)))[..12]}";
    /// <summary>Enough of it to know which one it is.</summary>
    public string Shown => Key.Length == 0 ? Company == "own" ? "No key" : "Can't be read, add it again" : Key.Length < 12 ? "********" : $"********{Key[^4..]}";
}

/// <summary>Whom a key belongs to. A key is only ever sent to the company it's from: if that isn't clear, you're asked, and it isn't tried out around the world. Has no game code in it.</summary>
public static class Vendors
{
    private const string Oss = @"gpt-oss-120b", Llama = @"llama-?(?:4|3\.3).*(?:maverick|70b|scout)", Gemma = @"gemma-?[34].*(?:27|31)b";

    public static readonly Vendor[] All =
    [
        new("meta", "Muse", "https://api.meta.ai/v1", ["LLM_", "LLM|"], [], "muse-ember-1.1", true, 0.10, 0.50, Service.Meta),
        new("groq", "Groq", "https://api.groq.com/openai/v1", ["gsk_"], [], "openai/gpt-oss-120b", How: Service.Groq),
        new("google", "Gemini", "https://generativelanguage.googleapis.com/v1beta", ["AIza", "AQ."], [], "gemini-4-hydrogen", How: Service.Google),
        new("horde", "AI Horde", "https://aihorde.net/api/v2", [], [], "auto", false, 0, 0, Service.Horde, Check: "/find_user"),
        // Only its free models, so it can't cost anything.
        new("openrouter", "OpenRouter", "https://openrouter.ai/api/v1", ["sk-or-"], [Oss, Llama, Gemma, @"nemotron.*(?:super|ultra)"], "openai/gpt-oss-120b:free", Check: "/key", Only: @":free$"),
        new("openai", "OpenAI", "https://api.openai.com/v1", ["sk-proj-", "sk-svcacct-"], [@"^gpt-\d+(?:\.\d+)?-mini$", @"^gpt-\d+(?:\.\d+)?-nano$", @"^gpt-4o-mini$"], "gpt-5-mini", true, 1.5, 8),
        new("anthropic", "Claude", "https://api.anthropic.com/v1", ["sk-ant-"], [@"haiku", @"sonnet"], "claude-haiku-5-5", true, 3, 15),
        new("xai", "Grok", "https://api.x.ai/v1", ["xai-"], [@"^grok.*fast(?!.*reasoning)|^grok.*non-reasoning", @"^grok.*mini", @"^grok-\d"], "grok-4-fast", true, 3, 15),
        new("cerebras", "Cerebras", "https://api.cerebras.ai/v1", ["csk-"], [Oss, Llama], "gpt-oss-120b"),
        new("nvidia", "NVIDIA", "https://integrate.api.nvidia.com/v1", ["nvapi-"], [Oss, Llama, @"nemotron.*(?:super|ultra)"], "openai/gpt-oss-120b", Check: ""),
        new("huggingface", "Hugging Face", "https://router.huggingface.co/v1", ["hf_"], [Oss, Llama, Gemma], "openai/gpt-oss-120b", Check: ""),
        new("fireworks", "Fireworks", "https://api.fireworks.ai/inference/v1", ["fw_"], [Oss, Llama], "accounts/fireworks/models/gpt-oss-120b", true, 1, 3),
        new("perplexity", "Perplexity", "https://api.perplexity.ai", ["pplx-"], [@"^sonar$"], "sonar", true, 3, 15, Check: ""),
        new("together", "Together", "https://api.together.xyz/v1", ["tgp_"], [Oss, Llama], "openai/gpt-oss-120b", true, 1, 3),
        // Nothing about these keys says whose they are.
        new("mistral", "Mistral", "https://api.mistral.ai/v1", [], [@"^mistral-medium-latest$", @"^mistral-small-latest$"], "mistral-small-latest", true, 2, 7),
        new("cohere", "Cohere", "https://api.cohere.ai/compatibility/v1", [], [@"^command-a-(?!.*(?:vision|translate|reasoning))", @"^command-r-plus"], "command-a-03-2025", Check: ""),
        new("sambanova", "SambaNova", "https://api.sambanova.ai/v1", [], [Oss, Llama], "gpt-oss-120b", Check: ""),
    ];

    public static Vendor? Of(string id) => All.FirstOrDefault(v => v.Id == id);

    /// <summary>Whose key this is, or null if it doesn't say.</summary>
    public static Vendor? From(string key)
    {
        key = key.Trim();
        if (All.FirstOrDefault(v => v.Starts.Any(s => key.StartsWith(s, StringComparison.Ordinal))) is { } sure) return sure;
        // OpenAI's older ones have this in the middle. Plenty of others start with "sk-" too.
        return key.StartsWith("sk-") && key.Contains("T3BlbkFJ") ? Of("openai") : null;
    }

    /// <summary>Is this a key at all, and not a sentence or half of one?</summary>
    public static bool Fits(string key) => key.Trim() is { Length: >= 12 and <= 400 } k && !Regex.IsMatch(k, @"\s") && !k.Contains("://");

    public static string Host(string address) => Uri.TryCreate(address, UriKind.Absolute, out var u) ? u.IsLoopback ? "This PC" : Regex.Replace(u.Host, @"^(?:api|www|inference|gateway)\.", string.Empty) : "Unknown";

    private static bool Home(Uri u) => u.IsLoopback || Regex.IsMatch(u.Host, @"^(?:192\.168|10|172\.(?:1[6-9]|2\d|3[01]))\.|\.(?:local|lan)$");

    /// <summary>An address the way it's needed, from whatever was copied off a website. Null if it isn't one, or the key would go over the internet in the open.</summary>
    public static string? Address(string typed)
    {
        typed = typed.Trim().Trim('"', '\'');
        if (typed.Length == 0 || Regex.IsMatch(typed, @"\s")) return null;
        if (!typed.Contains("://")) typed = (Regex.IsMatch(typed, @"^(?:localhost|127\.|192\.168\.|10\.)") ? "http://" : "https://") + typed;
        if (!Uri.TryCreate(typed, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http") || u.UserInfo.Length > 0 || !u.IsLoopback && !u.Host.Contains('.')) return null;
        if (u.Scheme == "http" && !Home(u)) return null;
        if (IsHorde(u.AbsoluteUri))
        {
            var hordePath = Regex.Replace(u.AbsolutePath.TrimEnd('/'), @"/(?:generate/text(?:/(?:async|status(?:/[^/]+)?))?|status/models|find_user)$", string.Empty);
            return $"{u.Scheme}://{u.Authority}{(hordePath.Length == 0 ? "/api/v2" : hordePath)}";
        }
        var path = Regex.Replace(u.AbsolutePath.TrimEnd('/'), Home(u)
            ? @"/(?:api/v1(?:/generate)?|chat/completions|completions|chat|models|responses|messages)$"
            : @"/(?:chat/completions|completions|chat|models|responses|messages)$", string.Empty);
        return $"{u.Scheme}://{u.Authority}{(path.Length == 0 ? "/v1" : path)}";
    }

    /// <summary>AI Horde / KoboldAI Horde API (async /api/v2, not OpenAI-compatible).</summary>
    public static bool IsHorde(string address) => Uri.TryCreate(address, UriKind.Absolute, out var u) && Regex.IsMatch(u.Host, @"(?:^|\.)(?:aihorde|stablehorde)\.net$", RegexOptions.IgnoreCase);

    /// <summary>Runs on your own computer, so it's free and needs no key.</summary>
    public static bool AtHome(string address) => Uri.TryCreate(address, UriKind.Absolute, out var u) && Home(u);

    private static readonly Regex NotForTalk = new(@"embed|whisper|tts|speech|audio|voice|image|imagine|dall|video|veo|sora|moderat|guard|safety|rerank|reward|ocr|transcri|realtime|translate|parakeet|clip|bge|codex|coder|code-|devstral|codestral|math|deep-research|search|diffusion|flux|vision-instruct|-base$|preview-tts|computer-use", RegexOptions.IgnoreCase);

    /// <summary>The ones of a company's models to use, best first.</summary>
    /// <param name="offered">What it has, from its own list.</param>
    public static List<string> Choose(Vendor v, IReadOnlyCollection<string> offered, int most = 2)
    {
        var fit = offered.Where(m => !NotForTalk.IsMatch(m) && (v.Only.Length == 0 || Regex.IsMatch(m, v.Only))).ToList();
        string[] likes = v.Likes.Length > 0 ? v.Likes : [Oss, Llama, @"gpt-\d.*mini", @"haiku", Gemma, @"mistral.*(?:medium|small)", @"nemotron", @"llama", @"^auto$"];
        var chosen = new List<string>();
        foreach (var like in likes)
            // The newest of a kind has the highest number.
            if (fit.Where(m => !chosen.Contains(m) && Regex.IsMatch(m, like, RegexOptions.IgnoreCase)).OrderByDescending(Newness, StringComparer.Ordinal).ThenBy(m => m.Length).FirstOrDefault() is { } best) chosen.Add(best);
        if (chosen.Count == 0) chosen.AddRange(fit.Take(most));
        if (chosen.Count == 0 && v.Usual.Length > 0) chosen.Add(v.Usual);
        return [.. chosen.Take(most)];
    }

    // Numbers filled up with zeros, so 10 comes after 9.
    private static string Newness(string model) => string.Join('.', Regex.Matches(model, @"\d+").Take(4).Select(n => n.Value.Length > 6 ? "0" : n.Value.PadLeft(6, '0')));
}

/// <summary>Your keys, in the order they're used. Any one is enough. With more, the others cover when one is slow or used up.</summary>
public sealed class Keys
{
    public IReadOnlyList<Access> All { get; }
    public Keys(IEnumerable<Access> all) => All = [.. all.Where(a => a.Usable).DistinctBy(a => a.Id)];
    public Keys(string gemini, string groq = "", string muse = "") : this(new[] { new Access("meta", muse), new Access("groq", groq), new Access("google", gemini) }) { }

    public bool Any => All.Count > 0;
    /// <summary>One of them costs money.</summary>
    public bool Paid => All.Any(a => a.Paid);
}
