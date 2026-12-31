using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Something she said she'd get back to you about.</summary>
[Serializable]
public sealed class Promise
{
    /// <summary>What it's about, and what you said.</summary>
    public string What = string.Empty, Asked = string.Empty;
    /// <summary>When it's time. For somebody coming or leaving it's when she stops looking out for it.</summary>
    public DateTime Due, Made;
    /// <summary>Whom she's looking out for, and whether it's about them leaving.</summary>
    public string Who = string.Empty;
    public bool Leaves;
    /// <summary>They were there, so they can leave.</summary>
    public bool Seen;
}

/// <summary>
/// Keeps what she's promised to tell you later, so she really writes to you by herself: after some time, at a certain time, or once somebody shows up or
/// leaves. Has no game code in it.
/// </summary>
public static class Promises
{
    private const RegexOptions Any = RegexOptions.IgnoreCase;
    public const int Most = 12;
    private static readonly TimeSpan Usual = TimeSpan.FromMinutes(8), Watches = TimeSpan.FromHours(12), TooLate = TimeSpan.FromDays(2);

    /// <summary>What the AI is told about it.</summary>
    public const string Told = """
        "later" is how you get back to them. You can write to them first, but only if it's in there: just saying "i'll let u know" does nothing. Use it whenever they want you to let them know, tell them, message them or remind them later, whatever it's about, and whenever you say yourself that you will. Each one is WHEN: WHAT, with one of these for WHEN: "in 20 minutes", "at 21:30" (their local time), "when NAME comes" or "when NAME leaves" for people. If they don't say when, or it's about something only you'd know, like when you've made up your mind or when something in your story happens, you pick a time that fits, mostly between 3 and 20 minutes. WHAT is what you'll write to them about, with everything you'll need to know by then: "in 20 minutes: remind them that the pizza is in the oven". It's [] in every other message, and never for something you're already going to.
        """;

    private const string Later = @"(?:let (?:me|us) know|lmk|(?:tell|message|msg|dm|text|whisper|ping|warn|notify|update|remind|write)(?: to)? me|get back to me|report back|give me a (?:shout|heads up|poke)|come back to me|keep me (?:posted|updated))";

    /// <summary>"Let me know when ...", "remind me in ten minutes", "get back to me on that": they want to hear from her later.</summary>
    public static bool Asks(string message)
    {
        var m = message.Trim();
        if (Regex.IsMatch(m, @"\b(?:don'?t|do not|no need to|never|stop|didn'?t|did you|why)\b[^.!?]{0,24}\b" + Later, Any)) return false;
        // "Let me know what you think" is for right now, unless it says when.
        const string When = @"\b(?:when(?:ever)?|once|if|as soon as|after|before|later|in (?:a|an|\d+|one|two|three|five|ten|fifteen|twenty|thirty|half)\b|at \d|tonight|tomorrow|until|every)\b";
        return Regex.IsMatch(m, $@"\b(?:get back to me|report back|keep me (?:posted|updated)|remind me (?:to|about|that|of|in|at|later))\b", Any) && !Regex.IsMatch(m, @"\bremind me (?:of (?:a|the|my|some)|what|who|why|how|where)\b", Any)
            || Regex.IsMatch(m, $@"\b{Later}\b.*{When}", Any) || Regex.IsMatch(m, $@"{When}.*\b{Later}\b", Any);
    }

    /// <summary>She says that she will, without having been asked to.</summary>
    public static bool Says(string line) => Regex.IsMatch(line, @"\b(?:i'?ll|i will|imma|gonna) (?:let (?:you|u) know|(?:tell|message|msg|text|write|remind|whisper|poke|update)(?: to)? (?:you|u)\b|get back to (?:you|u)|keep (?:you|u) (?:posted|updated))", Any);

    /// <summary>"Never mind, you don't have to tell me".</summary>
    public static bool CallsOff(string message) => Regex.IsMatch(message, @"\b(?:don'?t|do not|no need to|(?:don'?t|do not) (?:have|need) to|you can stop|stop) (?:have to |need to )?(?:" + Later[3..^1] + @"|reminding me|messaging me)", Any) && !Regex.IsMatch(message, @"\bdon'?t forget to\b", Any);

    /// <summary>Reads one of hers, "in 20 minutes: remind them of the pizza".</summary>
    public static Promise? Read(string line, string asked, DateTime now)
    {
        var m = Regex.Match(line.Trim().Trim('"'), @"^(?<when>(?:[^:]|(?<=\d):(?=\d\d))+?)\s*:(?!\d)\s*(?<what>.+)$", RegexOptions.Singleline);
        var (when, what) = m.Success ? (m.Groups["when"].Value.Trim(), m.Groups["what"].Value.Trim()) : (line.Trim(), string.Empty);
        if (what.Length > 300) what = what[..300];
        if (Regex.Match(when, @"^(?:when|once|if|as soon as) (?<who>.+?) (?<how>comes?|arrives?|shows? up|is (?:here|back|online)|gets? here|logs? (?:in|on)|joins?|appears?|leaves?|is gone|goes|logs? (?:off|out))\b", Any) is { Success: true } who && Named(who.Groups["who"].Value))
            return new Promise { Who = who.Groups["who"].Value.Trim(' ', '"', '\''), Leaves = Regex.IsMatch(who.Groups["how"].Value, @"^(?:leave|is gone|goes|logs? (?:off|out))", Any), What = what, Asked = Short(asked), Made = now, Due = now + Watches };
        if (what.Length == 0) return null;
        return new Promise { What = what, Asked = Short(asked), Made = now, Due = Time(when, now) ?? now + Usual };
    }

    private static bool Named(string who) => who.Length is > 1 and < 40 && !Regex.IsMatch(who, @"^(?:i|you|it|they|we|he|she|someone|somebody|anyone|the .*|my .*|your .*|a .*)$", Any);
    private static string Short(string s) => s.Length <= 200 ? s : s[..200];

    /// <summary>She agreed, but didn't write down when. Then it's worked out from what they said.</summary>
    public static Promise From(string message, DateTime now) =>
        Regex.Match(message, @"\b(?:when(?:ever)?|once|if|as soon as) (?<who>(?-i:[\p{Lu}][\p{L}'-]+(?: [\p{Lu}][\p{L}'-]+)?)) (?<how>comes?|arrives?|shows? up|is (?:here|back|online)|gets? (?:here|on)|logs? (?:in|on)|joins?|leaves?|logs? (?:off|out))\b", Any) is { Success: true } who && Named(who.Groups["who"].Value)
            ? new Promise { Who = who.Groups["who"].Value, Leaves = Regex.IsMatch(who.Groups["how"].Value, "^(?:leave|logs? (?:off|out))", Any), What = "tell them it happened", Asked = Short(message), Made = now, Due = now + Watches }
            : new Promise { What = "do what they asked you to", Asked = Short(message), Made = now, Due = Time(message, now) ?? now + Usual };

    private static readonly Dictionary<string, double> Words = new() { ["a"] = 1, ["an"] = 1, ["one"] = 1, ["two"] = 2, ["a couple"] = 2, ["a couple of"] = 2, ["three"] = 3, ["a few"] = 4, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["fifteen"] = 15, ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["fortyfive"] = 45, ["sixty"] = 60, ["half an"] = 0.5, ["half a"] = 0.5 };

    /// <summary>"In 20 minutes", "in half an hour", "at 9:30 pm", "at 21:30", "tomorrow". Null if it says no time.</summary>
    public static DateTime? Time(string text, DateTime now)
    {
        var t = text.ToLowerInvariant().Replace("-", string.Empty);
        if (Regex.Match(t, @"\b(?:in|after|about|for)?\s*(?<n>\d+(?:[.,]\d+)?|half an?|a couple(?: of)?|a few|" + string.Join("|", Words.Keys.Where(k => !k.Contains(' ')).OrderByDescending(k => k.Length)) + @")\s*(?<and>and a half )?(?<u>s|secs?|seconds?|m|mins?|minutes?|h|hrs?|hours?|days?)\b") is { Success: true } span)
        {
            var n = double.TryParse(span.Groups["n"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : Words[span.Groups["n"].Value];
            if (span.Groups["and"].Success) n += 0.5;
            var minutes = n * (span.Groups["u"].Value[0] switch { 's' => 1 / 60.0, 'm' => 1, 'h' => 60, _ => 1440 });
            return now.AddMinutes(Math.Clamp(minutes, 0.25, 60 * 24 * 14));
        }
        if (Regex.Match(t, @"\b(?:at|by|around)\s+(?<h>\d{1,2})(?::(?<m>\d\d))?\s*(?<half>am|pm)?\b|\b(?<h>\d{1,2}):(?<m>\d\d)\s*(?<half>am|pm)?\b|\b(?<h>\d{1,2})\s*(?<half>am|pm)\b") is { Success: true } clock && int.Parse(clock.Groups["h"].Value) is >= 0 and < 24 and var hour)
        {
            var minute = clock.Groups["m"].Success ? Math.Min(59, int.Parse(clock.Groups["m"].Value)) : 0;
            var half = clock.Groups["half"].Value;
            if (half == "pm" && hour < 12) hour += 12;
            if (half == "am" && hour == 12) hour = 0;
            var at = now.Date.AddHours(hour).AddMinutes(minute);
            // "At 9" is the next nine o'clock there is.
            if (half.Length == 0 && hour is > 0 and <= 12) while (at <= now) at = at.AddHours(12);
            if (at <= now) at = at.AddDays(1);
            return at;
        }
        if (Regex.IsMatch(t, @"\btomorrow\b")) return now.Date.AddDays(1).AddHours(Math.Max(10, now.Hour));
        if (Regex.IsMatch(t, @"\b(?:a bit|a while|a little|later|soon)\b")) return now.AddMinutes(12);
        return null;
    }

    /// <summary>Keeps one more. About the same thing, the new one takes the place of the old.</summary>
    public static void Add(List<Promise> all, Promise one)
    {
        static HashSet<string> Words(string s) => [.. Regex.Matches(s.ToLowerInvariant(), @"\p{L}{4,}").Select(m => m.Value).Where(w => w is not ("them" or "tell" or "that" or "remind" or "when" or "about" or "know"))];
        var its = Words(one.What);
        all.RemoveAll(p => one.Who.Length > 0 ? p.Who.Equals(one.Who, StringComparison.OrdinalIgnoreCase) && p.Leaves == one.Leaves : p.Who.Length == 0 && (p.Asked == one.Asked && p.What == one.What || its.Count > 0 && Words(p.What) is { Count: > 0 } other && its.Count(other.Contains) >= 0.7 * Math.Min(its.Count, other.Count)));
        all.Add(one);
        if (all.Count > Most) all.RemoveAt(0);
    }

    /// <summary>One it's time for, or null. It's still in the list, until she's really said it.</summary>
    /// <param name="here">The names of everybody she can see.</param>
    public static Promise? Due(List<Promise> all, IReadOnlyCollection<string> here, DateTime now, IDictionary<Promise, DateTime> gone)
    {
        // Nobody wants to hear about it days later.
        all.RemoveAll(p => p.Who.Length > 0 ? now > p.Due : now - p.Due > TooLate);
        foreach (var p in all.ToList())
        {
            if (p.Who.Length == 0) { if (now >= p.Due) return p; continue; }
            var there = here.Any(n => n.Equals(p.Who, StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(n, $@"\b{Regex.Escape(p.Who)}\b", Any));
            if (!p.Leaves) { if (there) return p; continue; }
            if (there) { p.Seen = true; gone.Remove(p); }
            else if (p.Seen)
            {
                // Out of sight for a moment isn't gone.
                if (!gone.TryGetValue(p, out var since)) gone[p] = now;
                else if (now - since > TimeSpan.FromSeconds(15)) return p;
            }
        }
        return null;
    }

    /// <summary>What she's told when it's time.</summary>
    public static string Prompt(Promise p, DateTime now)
    {
        var late = p.Who.Length == 0 ? now - p.Due : TimeSpan.Zero;
        var what = p.Who.Length > 0 ? $"{p.Who} {(p.Leaves ? "just left" : "is here now")}. {p.What}" : p.What;
        return $"Earlier they told you: \"{p.Asked}\", and you said you'd get back to them. It's time for that now{(late > TimeSpan.FromMinutes(30) ? ", or really a while ago already, as they weren't here" : string.Empty)}. What it's about: {what}. Write to them about exactly that. If it's something only you'd know, like what you've decided or what happened in your story, then you know it now and tell them. If it's about something out there that you can't see, don't make it up: ask them about it instead.";
    }

    /// <summary>What she still owes them, so she knows it herself.</summary>
    public static string Open(IReadOnlyList<Promise> all, DateTime now) => all.Count == 0 ? string.Empty
        : $" You still owe them: {string.Join("; ", all.TakeLast(6).Select(p => $"{p.What} ({(p.Who.Length > 0 ? $"when {p.Who} {(p.Leaves ? "leaves" : "comes")}" : p.Due <= now ? "now" : (p.Due - now).TotalMinutes < 90 ? $"in {Math.Max(1, Math.Round((p.Due - now).TotalMinutes))} minutes" : $"at {p.Due:HH:mm}")})"))}. That happens by itself, so don't put it in \"later\" again.";
}
