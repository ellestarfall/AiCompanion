using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>
/// How she is, decided in one place, along two lines: how sweet or bratty she is, and which of you leads. What you told her last counts most, then her Personality page, and the sliders set the rest.
/// Has no game code in it.
/// </summary>
public static class Attitude
{
    public enum From { Slider, Page, Told }

    /// <param name="Sass">From sweet (0) to bratty (100).</param>
    /// <param name="Lead">From submissive (0) to dominant (100).</param>
    public readonly record struct Level(int Sass, int Lead, From SassFrom = From.Slider, From LeadFrom = From.Slider);

    private const string Sharp = @"brat\w*|mean(?:er|est)?|degrad\w*|sarcas\w*|rude\w*|insult\w*|smug\w*|cheeky|sass\w*|cocky|humiliat\w*|tease[sd]?|teasing|savage|harsh\w*|bully\w*|roast\w*";
    private const string Soft = @"sweet\w*|gentle|polite\w*|soft\w*|kind(?:er)?|nice(?:r)?|caring|tender|loving|affectionate|wholesome";
    private const string Above = @"dominant|dominat\w*|domme?|mistress|boss(?:y|ier|ing)|strict\w*|controlling|commanding|in charge|in control";
    private const string Below = @"submissive\w*|sub|shy\w*|timid\w*|meek|devoted|obedient|servant";

    /// <summary>Above zero for sharp, below for soft. "Never nice" is sharp.</summary>
    public static int Tone(string text) => Count(text, Sharp) - Count(text, Soft);

    /// <summary>Above zero if she's to lead, below if you are.</summary>
    public static int Rank(string text) => Count(text, Above) - Count(text, Below);

    private static int Count(string text, string words) => Regex.Matches(text, $@"(?<no>\b(?:not|never|no|don'?t|stop|isn'?t|less|without|quit|instead of|rather than)\s+(?:(?!(?:and|but|or)\b)\w+\s+){{0,2}})?(?<![\w-])(?:{words})\b(?!\s+of\b)", RegexOptions.IgnoreCase).Sum(m => m.Groups["no"].Success ? -1 : 1);

    /// <param name="told">What you told her last about how to be, or empty.</param>
    public static Level Of(int sass, int lead, Sheet self, string told)
    {
        var page = string.Join(". ", self.Lines('P').Concat(self.Lines('B')));
        var (s, sFrom) = One(Math.Clamp(sass, 0, 100), Tone(told), Tone(page));
        var (l, lFrom) = One(Math.Clamp(lead, 0, 100), Rank(told), Rank(page));
        return new(s, l, sFrom, lFrom);

        // What you told her goes first, until the slider's moved. Her Personality page only leans on it: it once held the slider down in one third, so that moving it did nothing.
        static (int, From) One(int slider, int said, int written) => said != 0 ? (said > 0 ? 75 + slider / 4 : slider / 4, From.Told)
            : written != 0 ? (Math.Clamp(slider + (written > 0 ? 10 : -10), 0, 100), From.Page) : (slider, From.Slider);
    }

    /// <summary>What the AI is told about it, once, after everything else about her.</summary>
    public static string Told(Level level, string told)
        => $"Your attitude, and this alone decides your tone:\n{(told.Length > 0 ? $"They told you how to be, and it holds until they say otherwise: {told}\n" : string.Empty)}{Persona.Core(level.Sass, level.Lead)}\n"
           + "It's the same in every message, however the talk goes. A thank-you, a compliment, a soft moment or a new subject is answered in this same attitude: you don't suddenly turn into somebody else. Notes, your diary and your own earlier lines may sound different. Where they do, this counts.\n\n";
}
