using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Works out which of your party messages are for her: the ones with her name in them, or any while you're looking at her. Has no game code in it.</summary>
public static class PartyTalk
{
    /// <returns>What you said to her, without her name around it, or null if it's not for her.</returns>
    /// <param name="looking">You have her targeted.</param>
    /// <param name="others">The others who read it. A message that starts or ends with one of their names is for them, whoever you're looking at.</param>
    public static string? ForHer(string message, string name, bool looking = false, IEnumerable<string>? others = null)
    {
        message = message.Trim();
        var first = Regex.Escape(name.Split(' ')[0]);
        if (looking && !Regex.IsMatch(message, $@"\b{first}\b", RegexOptions.IgnoreCase))
            foreach (var other in others ?? [])
                if (other.Split(' ')[0] is { Length: > 1 } called && Regex.IsMatch(message, $@"^\W*(?:(?:hey|hi|hello|ok|okay|yo|lol|haha|yes|no|yeah|and|so) )*{Regex.Escape(called)}\b|\b{Regex.Escape(called)}\W*$", RegexOptions.IgnoreCase)) return null;
        if (message.Length == 0) return null;
        if (first.Length < 2 || !Regex.IsMatch(message, $@"\b{first}\b", RegexOptions.IgnoreCase)) return looking ? message : null;
        // "Tina, sit" and "sit tina": her name isn't part of the order.
        var last = name.Contains(' ') ? $"( {Regex.Escape(name.Split(' ')[^1])})?" : string.Empty;
        var bare = Regex.Replace(message, $@"^\W*((hey|hi|ok|okay) )?{first}{last}\b[\s,:!.-]+", string.Empty, RegexOptions.IgnoreCase);
        bare = Regex.Replace(bare, $@"[\s,]+{first}{last}([.!?]*)$", "$2", RegexOptions.IgnoreCase);
        if (!name.Contains(' ')) bare = Regex.Replace(bare, @"\$2$", string.Empty);
        return bare.Trim().Length > 0 ? bare.Trim() : message;
    }
}

/// <summary>Being told, by tell, to say something in the party or out loud. Has no game code in it.</summary>
/// <param name="Line">Word for word what to say, or null if that's up to her.</param>
/// <param name="Only">There's nothing else in the message, like something to do.</param>
/// <param name="Again">It's about what was said just before: "no, in party chat".</param>
/// <param name="Loud">In say chat rather than the party.</param>
public readonly record struct Errand(string? Line, bool Only, bool Again = false, bool Loud = false)
{
    private const string OutLoud = @"(?:(?:in|on|into|to|through|over|using)\s+(?:the\s+|your\s+)?(?:/s(?:ay)?|say|local|public)(?:\s*-?chat)?(?!\w)|\b(?:out[\s-]?loud|aloud)\b)";
    private const string InParty = @"(?:in|on|into|to|through|over)\s+(?:the\s+|our\s+|my\s+|your\s+)?(?:party|pt)(?:\s*-?chat)?\b";
    private const string Verb = @"(?:say|tell|type|write|post|send|ask|answer|reply|greet|announce|yell|shout|scream|repeat|put)";
    private const string Lead = @"^\W*(?:(?:hey|ok|okay|now|please|pls|and|then|no|go|can you|could you|will you|would you|i want you to|i need you to|try to|just)\b[\s,]*)*";
    private const RegexOptions Any = RegexOptions.IgnoreCase;

    public static Errand? In(string message) => Find(message, InParty, false) ?? Find(message, OutLoud, true);

    /// <summary>"Talk in say chat from now on" is true, "go back to whispering" is false, and anything else is null.</summary>
    public static bool? Voice(string message)
    {
        var m = message.Trim();
        if (m.Contains('"') || m.EndsWith('?') && !Regex.IsMatch(m, @"^\W*(can|could|will|would) you\b", Any)) return null;
        const string talk = @"(?:talk(?:ing)?|speak(?:ing)?|reply(?:ing)?|answer(?:ing)?|respond(?:ing)?|typ(?:e|ing)|chat(?:ting)?|use|using)";
        const string rest = @"(?:\s*(?:please|pls|now|from now on|until i (?:say|tell you) (?:otherwise|to stop|so)|again|instead|only|to me|with me|me))*\W*$";
        const string whisper = @"(?:(?:in|to|by|through|with)\s+)?(?:the\s+)?(?:whisper(?:s|ing)?|tells?|dms?|private)(?:\s*-?(?:chat|messages?))?";
        if (Regex.IsMatch(m, $@"{Lead}(?:stop|quit|no more|don'?t)\s+(?:{talk}\s+)?(?:to me\s+)?{OutLoud}{rest}", Any)) return false;
        if (Regex.IsMatch(m, $@"{Lead}(?:go back to|back to|switch(?: back)? to|return to)\s+{whisper}{rest}", Any) || Regex.IsMatch(m, $@"{Lead}{talk}\s+(?:to me\s+|back\s+)*{whisper}{rest}", Any) || Regex.IsMatch(m, $@"{Lead}whisper(?: to)? me{rest}", Any)) return false;
        if (Regex.IsMatch(m, $@"{Lead}(?:start\s+|only\s+|always\s+)*{talk}\s+(?:to me\s+|with me\s+|back\s+)*{OutLoud}{rest}", Any) || Regex.IsMatch(m, $@"{Lead}(?:switch|change|go)\s+to\s+(?:the\s+)?(?:/s|say|local|public)(?:\s*-?chat){rest}", Any) || Regex.IsMatch(m, $@"{Lead}(?:start\s+)?us(?:e|ing)\s+(?:the\s+)?(?:/s|say)(?:\s*-?chat){rest}", Any)) return true;
        return null;
    }

    private static Errand? Find(string message, string Place, bool loud)
    {
        message = message.Trim().Replace('“', '"').Replace('”', '"');
        if (Regex.IsMatch(message, $@"^\W*(?:(?:no|nah|nope|not here|i meant?|i said|but|again|now|please|pls|ok|okay|do|say|send|type|put|post|write|it|that|this|one)\b[\s,.]*)*{Place}(?:\s*(?:please|pls|i meant?|not here|not to me|instead|now|again|too|silly|dummy))*(?:[\s,]+(?:you|u|ya|like i (?:said|told you)|dumb\w*|silly|stupid|idiot|loser|bitch|babe|love|ffs|omg|god)(?:\s+[\w']+){{0,3}})?\W*$", Any)) return new Errand(null, true, true, loud);
        var quote = Regex.Match(message, "\"(?<line>[^\"]+)\"") is { Success: true } q ? q.Groups["line"].Value.Trim() : null;
        // Only what's around the words themselves says whether it's an order.
        var order = quote == null ? message : Regex.Replace(message, "\"[^\"]*\"", "\"\"");
        if (Regex.IsMatch(order, @"\b(don'?t|do not|never|stop|did you|do you|why|when|if|whenever|who'?s|what did|was|were)\b", Any) && !Regex.IsMatch(order, $@"{Lead}{Verb}\b(?!\s+me\b)", Any)) return null;
        if (Regex.IsMatch(order, $@"\b(?:don'?t|do not|never|stop|i|i'?ll|i will|we|they|he|she)\s+{Verb}\b|\btell me\b", Any)) return null;
        var there = Regex.IsMatch(order, $@"\b{Verb}\b.*\b{Place}", Any) || Regex.IsMatch(order, $@"(?:^|[,.;!]|\b(?:and|then|now|please|but|just)\b)\W*{Place}[\s,:]*(?:please |just |now )*{Verb}\b", Any)
            || !loud && Regex.IsMatch(order, @"\b(tell|ask|greet|answer)\s+(the\s+|our\s+|my\s+)?(whole\s+|entire\s+)?(party|pt)\b(?!\s+(leader|finder|member))", Any);
        if (!there) return null;
        // "say in party chat: hi all" is word for word as well.
        if (quote == null && Regex.Match(message, $@"{Lead}{Verb}\s+(?:this\s+|it\s+)?{Place}\s*:\s*(?<line>.+)$", Any) is { Success: true } plain) return new Errand(plain.Groups["line"].Value.Trim(), true, Loud: loud);
        var only = quote != null && Regex.IsMatch(order, $@"{Lead}{Verb}\s+(?:this |it |exactly )*(?:{Place}|(?:the |my )?(?:whole )?(?:party|pt))?[\s,:]*""\W*(?:{Place})?(?:\s*(?:please|pls|now|for me))*\W*$", Any);
        return new Errand(quote, only, Loud: loud);
    }

    /// <summary>Talks about saying things out loud at all.</summary>
    public static bool Mentions(string message) => Regex.IsMatch(message, OutLoud, Any);

    /// <summary>The line itself, without her announcing that she's saying it out loud.</summary>
    public static string Bare(string line)
    {
        var parts = Regex.Split(line, @"(?<=[.!?,])\s+").Where(p => !Regex.IsMatch(p, $@"{OutLoud}|\b(?:said|told|saying) (?:it|that|her|him|them)\b|\bthere\b\W*$|^\W*there\W*$", Any)).ToArray();
        return parts.Length == 0 ? line : string.Join(' ', parts).Trim().TrimEnd(',');
    }

    /// <summary>What was in quotes the time before, if you were telling her to say it.</summary>
    public static string? Quoted(string message) => Regex.IsMatch(message, $@"\b{Verb}\b", Any) && Regex.Match(message.Replace('“', '"').Replace('”', '"'), "\"(?<line>[^\"]+)\"") is { Success: true } q ? q.Groups["line"].Value.Trim() : null;
}

/// <summary>How the game writes a row of the party list. Has no game code in it.</summary>
public static class PartyNames
{
    /// <summary>The little box with a number in it.</summary>
    public static string Slot(int number) => number is >= 1 and <= 8 ? ((char)(0xE08F + number)).ToString() : string.Empty;

    /// <summary>Her name, with the level in front if yours has one there, in the same lettering.</summary>
    /// <param name="yours">What it says in your own row.</param>
    public static string Row(string yours, string name)
    {
        // The game's own small "Lv", and its small digits from zero up.
        var level = Regex.Match(yours, @"^(?<lv>\s*(?:\uE06A|Lv\.?|LV\.?)\s*)(?<digits>[0-9\uE060-\uE069]+)(?<gap>\s*)");
        if (!level.Success) return name;
        var one = level.Groups["digits"].Value[0] >= 0xE060 ? "\uE061" : "1";
        return level.Groups["lv"].Value + one + level.Groups["gap"].Value + name;
    }
}
