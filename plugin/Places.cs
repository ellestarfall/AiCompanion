using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>A spot you've given a name, like "the yard".</summary>
[Serializable]
public sealed class NamedSpot
{
    public string Name = string.Empty;
    /// <summary>Which house or area it's in.</summary>
    public string Area = string.Empty;
    public float X, Y, Z;
}

/// <summary>What to do with a place or a piece of furniture. Has no game code in it.</summary>
public static class Places
{
    public const string In = "in", By = "by", Front = "front", Behind = "behind", Sit = "sit", Look = "look", Name = "name", NameHers = "name hers", Forget = "forget";

    private const RegexOptions Any = RegexOptions.IgnoreCase;
    private const string The = @"(?:the |that |this |a |an |my |our )?";
    // Words that never are a thing to go to.
    private const string NotAThing = @"^(?:me|you|us|them|him|her|here|there|it|person \d.*|(?:my|your|their|his|her) .*|(?:that |a |the |a different |another )?(?:seat|ground|floor|spot|chair next to me)\b.*|place|bed ?time|sleep|i am.*|where .*|exactly .*|left.*|right.*|front.*|back|same way|away|around.*|self|sit|stand|own.*|on your own.*|all fours|knees.*|hands and.*|top of .*|work|line|bed with .*)$";

    private static readonly (string How, string Pattern)[] Ways =
    [
        (Name, @"^(?:name|call|remember) (?:this|my|their|the) (?:spot|place|area)(?: as)? (?<name>.+)$"),
        (NameHers, @"^(?:name|call|remember) (?:your|her) (?:spot|place|area)(?: as)? (?<name>.+)$"),
        (Forget, @"^forget (?:the )?(?:spot|place|area) (?:called )?(?<name>.+)$"),
        (Look, $@"^(?:look|face|turn|stare) (?:at|to|towards?) {The}(?<name>.+)$"),
        (Front, $@"^(?:go|get|walk|run|stand|move|come|kneel|wait)(?: over| up)? in front of {The}(?<name>.+)$"),
        (Behind, $@"^(?:go|get|walk|run|stand|move|come|hide|kneel|wait)(?: over)? behind {The}(?<name>.+)$"),
        (Sit, $@"^(?:sit|sit down|take a seat|go sit|go and sit|relax) (?:on|in|at|inside|by|next to) {The}(?<name>.+)$"),
        (In, $@"^(?:go|get|walk|run|climb|crawl|step|stand|move|hop|jump|lie|lie down|lay|lay down|sleep|kneel|hide|wait|stay|come)(?: back| over| down| up)*(?: in| into| inside| in to| on| onto| on top of| under) {The}(?<name>.+)$"),
        (By, $@"^(?:go|get|walk|run|stand|move|head|kneel|wait|stay|come)(?: back| over| up)*(?: to| at| by| near| next to| beside| over to) {The}(?<name>.+)$"),
    ];

    /// <summary>Which way and which name a request is about, whether or not there's anything by that name.</summary>
    public static (string How, string Name)? Read(string wording)
    {
        wording = Regex.Replace(wording.Trim().TrimEnd('.', '!', '?').Replace("\"", string.Empty), @"^(?:(?:ok|okay|now|please|then|and|go and|hey|can you|could you|i want you to)\b[\s,]*)+|(?:[\s,]+(?:now|please|again|for me|over there))+$", string.Empty, Any);
        foreach (var (how, pattern) in Ways)
            if (Regex.Match(wording, pattern, Any) is { Success: true } m && m.Groups["name"].Value.Trim() is { Length: > 1 and <= 60 } name)
                return how is not (Name or NameHers or Forget) && Regex.IsMatch(name, NotAThing, Any) ? null : (how, Regex.Replace(name, "^(the|a|an) ", string.Empty, Any));
        return null;
    }

    /// <summary>Something with water in it, going by its name.</summary>
    public static bool Water(string name) => Regex.IsMatch(name, @"\b(?:ponds?|pools?|fountains?|hot ?springs?|baths?|bathtubs?|onsen|lakes?|streams?|brooks?|paddling)\b", Any) && !Regex.IsMatch(name, @"\b(?:mat|towels?|screen|curtain|sign|lamp|rug|stool|table|tile|robe)\b", Any);

    private static string[] Words(string s) => [.. Regex.Matches(s.ToLowerInvariant().Replace("'", string.Empty), @"[\p{L}\p{N}]+").Select(m => m.Value).Where(w => w is not ("the" or "a" or "an" or "of")).Select(w => w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss") ? w[..^1] : w)];

    /// <summary>The one that's meant, or null. With several alike, the first, so the closest should come first.</summary>
    public static string? Find(string name, IReadOnlyList<string> known)
    {
        var wanted = Words(name);
        if (wanted.Length == 0) return null;
        return known.FirstOrDefault(k => Words(k).SequenceEqual(wanted))
            ?? known.FirstOrDefault(k => wanted.All(Words(k).Contains))
            // "The wooden cage" for something that's only called a cage.
            ?? known.FirstOrDefault(k => Words(k) is { Length: > 0 } all && all.All(wanted.Contains));
    }

    /// <summary>Is a word from its name in what you said?</summary>
    public static bool Mentioned(string name, string message) => Words(name).Where(w => w.Length > 2).Intersect(Words(message)).Any();
}
