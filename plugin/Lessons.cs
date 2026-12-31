using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Something she got wrong once, and what you really meant.</summary>
[Serializable]
public sealed class Learned
{
    public string Text = string.Empty;
    public DateTime When;
    public int Times = 1;
}

/// <summary>What she learned from being corrected, so the same mistake doesn't happen twice. Has no game code in it.</summary>
public static class Lessons
{
    public const int Most = 150;

    /// <summary>Is it about what their words mean? Anything else is a note, not a lesson.</summary>
    public static bool Fits(string text) => Regex.IsMatch(text, @"\b(when|if|whenever)\b.*\b(means?|meant|wants?|talking about|should|do|not)\b|\bmeans?\b|\bmeant\b", RegexOptions.IgnoreCase);

    /// <returns>Whether there's something new to keep.</returns>
    public static bool Add(List<Learned> all, string text, DateTime now)
    {
        text = Regex.Replace(text, @"\s+", " ").Trim().Trim('"');
        if (text.Length is < 8 or > 220 || Regex.IsMatch(text, @"^\W*(none|empty|nothing|n/?a)\W*$", RegexOptions.IgnoreCase) || Regex.IsMatch(text, @"[{}\[\]]") || !Fits(text)) return false;
        // About the same thing as before: the latest word counts. Ignore exact duplicates so models don't keep looping them.
        if (all.FirstOrDefault(l => Recall.Alike(l.Text, text) || About(l.Text) is { Length: > 0 } a && a == About(text)) is { } known)
        {
            if (known.Text.Equals(text, StringComparison.OrdinalIgnoreCase)) return false;
            (known.Text, known.When, known.Times) = (text, now, known.Times + 1);
            return true;
        }
        all.Add(new Learned { Text = text, When = now });
        if (all.Count > Most) all.Remove(all.OrderBy(l => l.Times).ThenBy(l => l.When).First());
        return true;
    }

    // What it's about: the words between the first quotes.
    private static string About(string text) => Regex.Match(text, "[\"“'‘](?<x>[^\"”’]{2,60})[\"”'’](?!\\w)") is { Success: true } m ? m.Groups["x"].Value.ToLowerInvariant() : string.Empty;

    /// <summary>The ones that have to do with what's being said, and the latest few.</summary>
    public static string Told(IReadOnlyList<Learned> all, string message)
    {
        if (all.Count == 0) return string.Empty;
        var said = Recall.Words(message);
        var fit = all.Select(l => (L: l, Fit: Recall.Words(l.Text).Count(said.Contains))).Where(x => x.Fit > 0).OrderByDescending(x => x.Fit).ThenByDescending(x => x.L.When).Take(8).Select(x => x.L);
        var told = fit.Concat(all.OrderByDescending(l => l.When).Take(5)).Distinct().ToList();
        return $"What you've learned from being corrected by them. It goes before what you'd think otherwise:\n{string.Join("\n", told.Select(l => $"- {l.Text}"))}\n\n";
    }
}
