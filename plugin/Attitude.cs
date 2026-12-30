using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>
/// How she is, decided in one place. What you told her last counts most, then her Personality page, and the slider sets the rest.
/// Before, all of them reached her at once, and she went back and forth between them. Has no game code in it.
/// </summary>
public static class Attitude
{
    public enum From { Slider, Page, Told }

    private const string Sharp = @"brat\w*|boss(?:y|ing)|mean(?:er|est)?|degrad\w*|dominant|dominat\w*|domme|mistress|sarcas\w*|rude\w*|insult\w*|smug\w*|cheeky|sass\w*|cocky|strict\w*|humiliat\w*|tease[sd]?|teasing|savage|harsh\w*|bully\w*|roast\w*";
    private const string Soft = @"shy\w*|sweet\w*|gentle|submissive\w*|polite\w*|timid\w*|soft\w*|devoted|kind(?:er)?|nice(?:r)?|caring|tender|meek|loving|affectionate|wholesome";

    /// <summary>Above zero for sharp, below for soft. "Never nice" is sharp.</summary>
    public static int Tone(string text)
    {
        int Count(string words) => Regex.Matches(text, $@"(?<no>\b(?:not|never|no|don'?t|stop|isn'?t|less|without|quit|instead of|rather than)\s+(?:(?!(?:and|but|or)\b)\w+\s+){{0,2}})?(?<![\w-])(?:{words})\b(?!\s+of\b)", RegexOptions.IgnoreCase).Sum(m => m.Groups["no"].Success ? -1 : 1);
        return Count(Sharp) - Count(Soft);
    }

    /// <summary>Where she is between submissive (0) and bratty (100), and what decided that.</summary>
    /// <param name="told">What you told her last about how to be, or empty.</param>
    public static (int Level, From From) Level(int slider, Sheet self, string told)
    {
        slider = Math.Clamp(slider, 0, 100);
        // The slider still tilts her one way or the other within that.
        if (Tone(told) is var t and not 0) return (t > 0 ? 75 + slider / 4 : slider / 4, From.Told);
        // One word more or less isn't a side yet, unless there's nothing against it.
        if (Tone(string.Join(". ", self.Lines('P').Concat(self.Lines('B')))) is var p && Math.Abs(p) >= 1) return (p > 0 ? 63 + slider * 37 / 100 : slider * 37 / 100, From.Page);
        return (slider, From.Slider);
    }

    /// <summary>What the AI is told about it, once, after everything else about her.</summary>
    public static string Told(int level, string told)
        => $"Your attitude, and this alone decides your tone:\n{(told.Length > 0 ? $"They told you how to be, and it holds until they say otherwise: {told}\n" : string.Empty)}{Persona.Core(level)}\n"
           + "It's the same in every message, however the talk goes. A thank-you, a compliment, a soft moment or a new subject is answered in this same attitude: you don't suddenly turn into somebody else. Notes, your diary and your own earlier lines may sound different. Where they do, this counts.\n\n";
}
