using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Something you taught her: a phrase, and what to do when she hears it.</summary>
[Serializable]
public sealed class Trick
{
    public string Phrase = string.Empty, Does = string.Empty;
}

/// <summary>Understands "when I say X, do Y" and recognises X later. Has no game code in it.</summary>
public static class Tricks
{
    private const RegexOptions Any = RegexOptions.IgnoreCase;
    private const string Polite = @"(?:(?:ok(?:ay)?|hey|now|please|so|and|then|from now on|remember|remember that|learn this|new trick|can you|could you|will you|go|just)[\s,:]+)*";

    private static string Plain(string s) => Regex.Replace(Regex.Replace(s.ToLowerInvariant().Replace("'", string.Empty).Replace("’", string.Empty), @"[\W_]+", " "), @"\s+", " ").Trim();

    /// <summary>Without the words around it that don't matter: "ok now get on all fours for me please" is "get on all fours".</summary>
    private static string Core(string s)
    {
        var p = Plain(s);
        p = Regex.Replace(p, @"^((ok|okay|hey|now|please|so|and|then|go|just|can you|could you|will you|i want you to|be a good girl and) )+", string.Empty);
        return Regex.Replace(p, @"( (please|now|again|for me|right now|already))+$", string.Empty);
    }

    /// <param name="Phrase">What you'll say.</param>
    /// <param name="Does">What she does then. Empty if she doesn't know how to do what you described.</param>
    public sealed record Lesson(string Phrase, string Does, string Unclear = "");

    /// <summary>"When I say get on all fours, turn on the dog crawl mod". Null if it isn't a lesson.</summary>
    /// <param name="can">Says which part of a request she doesn't know how to do, or null if she can do all of it.</param>
    public static Lesson? Teach(string message, Func<string, string?> can)
    {
        var m = Regex.Replace(message.Trim().Replace('“', '"').Replace('”', '"'), @"[.!]+$", string.Empty);
        var when = Regex.Match(m, "^" + Polite + @"(?:when(?:ever)?|if|every time|any ?time|each time) i (?:say|type|tell you|ask you|order you|command you|want you|write)(?: to you)?(?: to)?[\s,:]+(?<rest>.+)$", Any | RegexOptions.Singleline);
        if (when.Success)
        {
            var rest = when.Groups["rest"].Value.Trim();
            var quoted = Regex.Match(rest, "^\"(?<phrase>[^\"]+)\"[\\s,:]*(?<does>.+)$");
            if (quoted.Success) return Make(quoted.Groups["phrase"].Value, quoted.Groups["does"].Value);
            // After a comma, or wherever the rest is something she can do.
            var comma = rest.IndexOf(',');
            if (comma > 0 && Make(rest[..comma], rest[(comma + 1)..]) is { Unclear: "" } split) return split;
            // What comes after a comma is never part of the phrase itself.
            var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var most = comma > 0 ? rest[..comma].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length : words.Length - 1;
            for (var i = 1; i <= most && i < words.Length; i++)
                if (Make(string.Join(' ', words[..i]), string.Join(' ', words[i..])) is { Unclear: "" } found) return found;
            return comma > 0 ? Make(rest[..comma], rest[(comma + 1)..]) : null;
        }
        var means = Regex.Match(m, "^" + Polite + "\"?(?<phrase>[^\",]{2,50}?)\"? means (?:that )?(?<does>.+)$", Any);
        // "That means a lot" isn't a lesson, so this one only counts if she can do it.
        return means.Success && Make(means.Groups["phrase"].Value, means.Groups["does"].Value) is { Unclear: "" } meant ? meant : null;

        Lesson? Make(string phrase, string does)
        {
            phrase = Plain(phrase);
            does = Regex.Replace(does.Trim(' ', ',', '"'), @"^((then|please|you|you should|you have to|you need to|you can|it means|that means|i want you to|i mean|to|just|go ahead and)[\s,]+)+", string.Empty, Any);
            // "You turn it on, you sit down, and you stay there": the same without all the "you".
            does = Regex.Replace(does, @"([,;]\s*(?:and\s+|then\s+)*|\b(?:and|then)\s+)(?:you|u)\s+(?:(?:should|have to|need to|must|will|can)\s+)?(?=\w)", "$1", Any);
            // "...and do that emote" goes without saying for a mod.
            does = Regex.Replace(does, @"[\s,]+(and |then |and then )?(do|play|start|use) (that|it|the|this)( (emote|animation|move|pose|one|mod))?$", string.Empty, Any).Trim();
            if (phrase.Length < 2 || phrase.Length > 60 || does.Length < 2) return null;
            return can(does) is { } unclear ? new Lesson(phrase, string.Empty, unclear) : new Lesson(phrase, does);
        }
    }

    /// <summary>"The right pose for that" is the one you've shown her or told her last.</summary>
    /// <param name="pose">That pose, or null if there was none.</param>
    public static string WithPose(string does, (bool Seated, int Number)? pose) => pose is not { } p ? does
        : Regex.Replace(does, @"\b(?:(?:sit|get|go|be|stay|stand|kneel)(?: down)?(?: back)? )?(?:in|into|to) (?:the|that|this|your) (?:(?:right|correct|same|proper|usual) )?(?:\w+ing )?(?:pose|position)(?: (?:for|when|of) [\w ]+)?", p.Seated ? $"sit on the ground in pose {p.Number}" : $"stand in pose {p.Number}", Any);

    /// <summary>"I want you to go in front of me first": that's on top of what she knew, and not instead of it.</summary>
    public static string Onto(string does, string? before)
    {
        if (before == null) return Bare(does);
        // Everything's said again, so it's the whole thing.
        if (Parts(does) > 2 && Parts(does) >= Parts(before)) return Bare(does);
        if (Regex.IsMatch(does, @"\b(first|before that|beforehand)\b", Any)) return $"{Bare(does)}, then {before}";
        return Regex.IsMatch(does, @"\b(also|too|as well|after that|afterwards|at the end|on top of that)\b", Any) ? $"{before}, then {Bare(does)}" : Bare(does);

        static string Bare(string s) => Regex.Replace(Regex.Replace(s, @"\b(first|before that|beforehand|also|too|as well|after that|afterwards|at the end|on top of that)\b", string.Empty, Any), @"\s+(?=[,.]|$)|(?<=\s)\s+|^[\s,]+", string.Empty).Trim(' ', ',');
        static int Parts(string s) => Regex.Split(s, @"\s*[;,]\s*|\s+(?:and|then)\s+", Any).Count(p => p.Trim().Length > 0);
    }

    /// <summary>What she made of a correction, "when they say beg, they mean ...", as something you could have taught her yourself. Null if it isn't that.</summary>
    public static Trick? Understood(string learned)
    {
        var m = Regex.Match(learned.Trim(), "^when(?:ever)? they (?:say|tell me|ask me|order me)(?: to)?[\\s,:]+[\"“']?(?<phrase>[^\"“”',]{2,60})[\"”']?,? (?:they mean|it means|they want me to|i should)(?: to| for me to)? (?<does>.+?)[.!]*$", Any);
        if (!m.Success) return null;
        var does = Regex.Replace(m.Groups["does"].Value, @"\b(of|to|at|with|behind|beside|next to|near|facing|face) them\b", "$1 me", Any);
        does = Regex.Replace(Regex.Replace(does, @"(?<!and |, )\bfacing me\b", "and face me", Any), @"\bfacing me\b", "face me", Any);
        return new Trick { Phrase = Plain(m.Groups["phrase"].Value), Does = does };
    }

    private const string ISay = @"i (?:say|type|tell you|ask you|ask|write)(?: to you)?";
    private const string Answering = @"(?:say|answer|reply|respond)(?: back)?(?: with| by saying)?";

    /// <summary>
    /// "When I ask you who is Alice, your answer should be ...": the exact words to say back. Null if it isn't that.
    /// </summary>
    /// <param name="before">What you said last before this, for "when I ask you that".</param>
    public static (string Phrase, string Line)? Reply(string message, string? before)
    {
        var m = Regex.Replace(message.Trim().Replace('“', '"').Replace('”', '"'), @"\s+", " ");
        var found = Regex.Match(m, "^" + Polite + @"(?:when(?:ever)?|if|every time|any ?time|each time) " + ISay + @"[\s,:]+""?(?<phrase>[^""]+?)(?<!\b(?:your|ur|the))""?[\s,:]+(?:then )?(?:(?:(?:you|u)(?:'ll| will| should| have to| need to| must| are going to| gotta| can)?(?: always| just| only)*|always|just|please) )*" + Answering + @"[\s,:]+(?<line>.+)$", Any);
        if (!found.Success) found = Regex.Match(m, "^" + Polite + @"(?:when(?:ever)?|if|every time|any ?time|each time) " + ISay + @"[\s,:]+""?(?<phrase>[^""]+?)""?[\s,:]+(?:then )?(?:your|ur|the) (?:answer|reply|response) (?:should(?: always)? be|must be|will be|has to be|is)[\s,:]+(?<line>.+)$", Any);
        if (!found.Success) found = Regex.Match(m, "^" + Polite + "(?:always )?" + Answering + @"[\s,:]+""(?<line>[^""]+)""[\s,]+(?:when(?:ever)?|if|every time|any ?time|each time) " + ISay + @"[\s,:]+""?(?<phrase>[^""]+?)""?[.!?]*$", Any);
        if (!found.Success) return null;
        var line = found.Groups["line"].Value.Trim();
        if (Regex.Match(line, "^\"(?<words>[^\"]+)\"[.!]*$") is { Success: true } quoted) line = quoted.Groups["words"].Value.Trim();
        // Without quotes, "say that you're sorry" is an idea rather than the words themselves.
        else if (line.Contains('"') || Regex.IsMatch(line, @"^(that|you|you're|youre|ur|something|anything|nothing|it|this|me|whatever|yes or no|to|in|like)\b", Any)) return null;
        var phrase = found.Groups["phrase"].Value.Trim();
        if (Regex.IsMatch(phrase, @"^(that|this|it|that question|this question)$", Any)) phrase = before ?? string.Empty;
        phrase = Plain(phrase);
        return phrase.Length is < 2 or > 80 || line.Length is < 1 or > 200 ? null : (phrase, line);
    }

    // "Who's Alice", "who is alice?" and "whos alice" are the same question.
    private static string Asked(string s) => Regex.Replace(Core(s), @"\b(who|what|where|how|when)s\b", "$1 is");

    /// <summary>The answer you taught her for this, or null.</summary>
    public static Trick? Answer(string message, IEnumerable<Trick> answers)
    {
        var asked = Asked(message);
        return asked.Length == 0 ? null : answers.FirstOrDefault(a => Asked(a.Phrase) == asked);
    }

    /// <summary>"Forget the trick get on all fours": which of them, or null if that's not what's being asked.</summary>
    public static Trick? Forget(string message, IEnumerable<Trick> tricks)
    {
        if (!Regex.IsMatch(message, "^" + Polite + @"(forget|unlearn|remove|delete)\b", Any)) return null;
        var said = Plain(message);
        return tricks.Where(t => Regex.IsMatch(said, $@"\b{Regex.Escape(t.Phrase)}\b")).OrderByDescending(t => t.Phrase.Length).FirstOrDefault();
    }

    public static bool AsksForList(string message) => Regex.IsMatch(message, @"\bwhat (tricks|phrases|commands) (do you know|did i teach|have i taught|have you learned)|\b(list|show me) (your |all your |the )?tricks\b|\bwhat (did i|have i) (teach|taught) you\b", Any);

    /// <summary>The trick a message is asking for, or null.</summary>
    public static Trick? Heard(string message, IEnumerable<Trick> tricks)
    {
        var all = tricks.OrderByDescending(t => t.Phrase.Length).ToList();
        var core = Core(message);
        if (all.FirstOrDefault(t => Core(t.Phrase) == core || t.Phrase == Plain(message)) is { } exact) return exact;
        // In the middle of a sentence it has to be a few words long, and part of a request.
        var said = Plain(message);
        if (Regex.IsMatch(said, @"\b(dont|do not|never|not|did|didnt|when|why|how|if|were|was|cant|wont|should|stop|forget|means|i)\b")) return null;
        return all.FirstOrDefault(t => t.Phrase.Contains(' ') && Regex.IsMatch(said, $@"\b{Regex.Escape(t.Phrase)}\b") && said.Split(' ').Length <= t.Phrase.Split(' ').Length + 6);
    }
}
