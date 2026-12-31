using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Understands "turn on the ... mod" and works out which one is meant. Has no game code in it.</summary>
public static class Mods
{
    /// <summary>Whether something is the name of an installed mod, so "turn on X" works without saying "mod".</summary>
    public static Func<string, bool>? Known;

    /// <summary>Whether something is the name of a mod she has turned on, so just its name is enough to have her do it.</summary>
    public static Func<string, bool>? TurnedOn;

    public static bool Is(Wish wish) => wish is Wish.ModOn or Wish.ModOff or Wish.ModPlay;

    public static Answer? In(string message, string line)
    {
        var m = Regex.Replace(message.Trim(), @"[?!]+$|(?<=\w)[.,]+$", string.Empty);
        m = Regex.Replace(m, @"\s*,\s*", " ");
        const RegexOptions any = RegexOptions.IgnoreCase;
        // "Make sure the dog sit mod is on" is the same as turning it on.
        m = Regex.Replace(m, @"^(?<before>\W*(?:(?:ok(?:ay)?|now|please|can you|could you|will you|go|and|then|hey|you can|just) )*)(?:make sure|see to it|check|be sure|ensure)(?: that)? (?:the |your |that )?(?<name>.+?)(?: is|'s| are| gets| stays)(?: turned| switched)? (?<way>on|off|enabled|disabled)\b",
            x => $"{x.Groups["before"].Value}turn {(x.Groups["way"].Value.ToLowerInvariant() is "on" or "enabled" ? "on" : "off")} the {x.Groups["name"].Value}", any);
        if (Regex.IsMatch(m, @"\b(don'?t|do not|never|did|didn'?t|why|how|should|i|i'?m|i'?ll)\b", any)) return null;
        const string verb = @"(?<verb>turn|switch|put|enable|activate|disable|deactivate)", polite = @"^\W*((ok(ay)?|now|please|can you|could you|will you|go|and|then|hey|you can|just|try to|try|to) )*";
        // "Play the dog crawl mod", "do the dog crawl", or just "dog crawl" once it's on.
        var play = Regex.Match(m, polite + @"((do|play|start|use|show me|perform|try|repeat) )?(the |your |that |a )?(?<name>.+?)(?<mod>( (mod|animation|emote))*)( (please|now|again|for me))*$", any);
        if (play.Success && !Regex.IsMatch(m, polite + verb + @"\b", any))
        {
            var what = play.Groups["name"].Value.Trim(' ', '"', '\'');
            var asked = play.Groups["mod"].Value.Contains("mod", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(m, polite + @"(do|play|start|use|show me|perform|try|repeat) ", any);
            if (what.Length > 1 && !Regex.IsMatch(what, @"^(you|we|they|it|this|that)\b", any) && (asked || TurnedOn?.Invoke(what) == true)) return new Answer(line, Wish.ModPlay, Emote: what);
        }
        var found = Regex.Match(m, polite + verb + @" (?<way>on |off |back on )?(?<name>.+?)( (?<late>back on|on|off))?( (please|now|again|for me))*$", any);
        if (!found.Success) return null;
        var way = (found.Groups["way"].Value + found.Groups["late"].Value).Trim().ToLowerInvariant();
        var word = found.Groups["verb"].Value.ToLowerInvariant();
        bool on;
        if (word is "enable" or "activate") on = true;
        else if (word is "disable" or "deactivate") on = false;
        else if (way.Length > 0) on = way.EndsWith("on");
        else return null;
        var name = found.Groups["name"].Value.Trim();
        var says = Regex.IsMatch(name, @"\bmods?\b", any);
        // "Turn off the crawl mod and get up": only the first part is the name.
        name = Regex.Replace(name, @"(?<=\bmod) (and|then) .+$", string.Empty, any);
        name = Regex.Replace(name, @"^(the|your|that|a|an|my) |^(penumbra )?mods? (called |named )?|( penumbra)? mods?$|^""|""$", string.Empty, any).Trim(' ', '"', '\'');
        name = Regex.Replace(name, @"^(penumbra )?mods? (called |named )?", string.Empty, any).Trim(' ', '"', '\'');
        if (name.Length < 2 || !says && Known?.Invoke(name) != true) return null;
        // "Put" is mostly about clothes.
        if (word == "put" && !says) return null;
        return new Answer(line, on ? Wish.ModOn : Wish.ModOff, Emote: name);
    }

    /// <summary>For bare names: all of it, or at least two words of it, so "dance" isn't taken for a mod called "better dance".</summary>
    public static bool Names(string mod, string said)
    {
        var (a, b) = (Plain(mod), Plain(said));
        return b.Length > 1 && (a == b || b.Contains(' ') && Regex.IsMatch(a, $@"\b{Regex.Escape(b)}\b"));
    }

    /// <summary>
    /// What to do about mods, going by both what you typed and what the AI made of it: your spelling of the name, and the AI's word on
    /// whether it goes on or off when you only said the name.
    /// </summary>
    /// <param name="exists">Whether a name fits an installed mod.</param>
    public static List<Answer> Settle(string message, List<Answer> steps, Func<string, bool> exists)
    {
        // Several at once are all named already.
        if (steps.Count(s => Is(s.Wish)) > 1) return steps;
        var typed = Regex.Split(message, @"\s+(?:and then|and|then)\s+|[.;]+", RegexOptions.IgnoreCase).Prepend(message).Select(p => In(p, string.Empty)).FirstOrDefault(a => a is { } x && exists(x.Emote));
        if (typed is not { } mod) return steps;
        var at = steps.FindIndex(s => Is(s.Wish));
        if (at < 0) return mod.Wish == Wish.ModPlay ? [mod] : [.. steps, mod];
        var said = Regex.IsMatch(message, @"\b(turn|switch|enable|activate|disable|deactivate|play|start)\b", RegexOptions.IgnoreCase);
        steps[at] = mod with { Wish = said ? mod.Wish : steps[at].Wish };
        return steps;
    }

    /// <summary>"Turn on the A and B mods" becomes "turn on the A mod and turn on the B mod".</summary>
    public static string Each(string message) => Regex.Replace(Regex.Replace(message, @"\b(turn|switch) ((?:the |my |your |both )?[^.;]*?(?:,| and | & )[^.;,]*? mods) (on|off)\b", m => Regex.IsMatch(m.Groups[2].Value, @"\b(turn|switch|then|on|off)\b", RegexOptions.IgnoreCase) ? m.Value : $"{m.Groups[1].Value} {m.Groups[3].Value} {m.Groups[2].Value}", RegexOptions.IgnoreCase), @"\b(?<do>(?:turn|switch) (?:on|off)|enable|disable|activate|deactivate) (?:(?:both|all) )?(?:of )?(?:the |my |your )?(?<names>[^.;]*?(?:,| and | & )[^.;,]*?) mods\b",
        m => m.Groups["names"].Value is var names && Regex.IsMatch(names, @"\bmods?\b|\b(turn|switch|then)\b", RegexOptions.IgnoreCase) ? m.Value
            : string.Join(" and ", Regex.Split(names, @"\s*,\s*(?:and\s+)?|\s+(?:and|&)\s+", RegexOptions.IgnoreCase).Where(n => n.Length > 0).Select(n => $"{m.Groups["do"].Value} the {Regex.Replace(n, "^the ", string.Empty)} mod")), RegexOptions.IgnoreCase);

    /// <summary>An installed mod, as she gets to see it.</summary>
    /// <param name="Folder">Which folder it's in, to look up more about it.</param>
    public readonly record struct Entry(string Name, string Author, bool On, string Folder = "");

    /// <summary>
    /// What to put on so that a mod shows. One thing for each place, as long as everything it changes there looks the same without it.
    /// A mod that changes many different things in one place, like a body, says nothing about what to wear there.
    /// </summary>
    /// <param name="changed">Everything the mod changes, by the game's names.</param>
    /// <param name="find">The place and look of an item, or null if it isn't one.</param>
    public static List<string> ToWear(IEnumerable<string> changed, Func<string, (string Place, int Model)?> find)
        => [.. changed.Select(c => (Name: c, Is: find(c))).Where(c => c.Is != null).GroupBy(c => c.Is!.Value.Place).Where(g => g.Select(c => c.Is!.Value.Model).Distinct().Count() == 1).Select(g => g.OrderBy(c => c.Name.Length).ThenBy(c => c.Name).First().Name)];

    /// <summary>Do two mods get in each other's way? They do if both change what the new one shows on, or the same animation.</summary>
    /// <param name="shows">What she puts on for the new one.</param>
    public static bool Clash(IReadOnlyCollection<string> shows, IReadOnlyCollection<string> moves, IEnumerable<string> oldChanges, IEnumerable<string> oldMoves)
        => oldChanges.Any(shows.Contains) || oldMoves.Any(moves.Contains);

    /// <summary>What a mod changes, in a few words for the list.</summary>
    public static string Changes(IEnumerable<string> changed, Func<string, bool> isItem)
    {
        var all = changed.ToList();
        var items = all.Where(isItem).ToList();
        var emotes = all.Where(c => c.StartsWith("Emote: ")).Select(c => c[7..]).ToList();
        static string Some(List<string> from, int most) => string.Join(", ", from.Take(most)) + (from.Count > most ? $" and {from.Count - most} more" : string.Empty);
        var parts = new List<string>();
        if (items.Count > 0) parts.Add($"shows on {Some(items, 4)}");
        if (emotes.Count > 0) parts.Add($"changes the emote {Some(emotes, 3)}");
        return string.Join(" and ", parts);
    }

    /// <summary>Is this about mods, or could it be? Then she gets to see the list.</summary>
    public static bool Concerns(string message, IEnumerable<Entry> all)
    {
        if (Regex.IsMatch(message, @"\b(mods?|modded|penumbra|enable|disable|activate|deactivate|animations?)\b|\b(turn|switch|put|take|have|get|leave|keep)\b.*\b(on|off)\b|\b(wear|change into|play|use|swap|dye)\b", RegexOptions.IgnoreCase)) return true;
        var said = Told(message);
        if (said.Count == 0) return false;
        var known = all.ToList();
        if (known.Any(m => Fits(m, said) >= 2 || m.Author.Length > 3 && Told(m.Author).Overlaps(said))) return true;
        // One word is enough if hardly any mod has it in its name: "get in the pillory".
        return Regex.IsMatch(message, @"\b(get|go|be|do|into|in|on|show|try|give|let)\b", RegexOptions.IgnoreCase) && said.Any(w => w.Length > 4 && known.Count(m => Told(m.Name).Contains(w)) is > 0 and <= 4);
    }

    // The words that could tell one mod from another.
    private static HashSet<string> Told(string s) => [.. Plain(s).Split(' ').Where(w => w.Length > 2 && w is not ("the" or "and" or "for" or "you" or "your" or "that" or "this" or "with" or "mod" or "mods" or "turn" or "off" or "one" or "from" or "can" or "see" or "penumbra" or "list" or "are" or "have" or "what" or "which" or "get" or "put" or "now" or "please"))
        .Select(w => w.Length > 4 && w.EndsWith('s') ? w[..^1] : w)];

    private static int Fits(Entry mod, HashSet<string> said) => Told(mod.Name).Count(w => said.Contains(w) || w.Length > 4 && said.Any(s => s.Length > 3 && (w.StartsWith(s) || s.StartsWith(w))));

    /// <param name="changes">What a mod changes. Only asked for the first few that fit, and for those that are on.</param>
    /// <summary>The list for the AI: what fits the message first, then what's on, then the rest, as much as there's room for.</summary>
    public static string List(IReadOnlyList<Entry> all, string message, int room = 14000, Func<Entry, string>? changes = null)
    {
        if (all.Count == 0) return string.Empty;
        var said = Told(message);
        var sorted = all.OrderByDescending(m => Fits(m, said) + (m.Author.Length > 0 && Told(m.Author).Overlaps(said) ? 2 : 0)).ThenByDescending(m => m.On).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase);
        var lines = new List<string>();
        var length = 0;
        var told = 0;
        foreach (var m in sorted)
        {
            var what = changes != null && told < 15 && (Fits(m, said) > 0 || m.Author.Length > 0 && Told(m.Author).Overlaps(said)) ? changes(m) : string.Empty;
            if (what.Length > 0) told++;
            var line = $"\"{m.Name.Replace('"', '\'').Replace('\n', ' ')}\"{(m.Author.Length > 0 ? $" by {(m.Author.Length > 40 ? m.Author[..40] : m.Author)}" : string.Empty)}{(m.On ? " (on)" : string.Empty)}{(what.Length > 0 ? $" [{what}]" : string.Empty)}";
            if (length + line.Length > room) break;
            length += line.Length + 2;
            lines.Add(line);
        }
        return $" Their Penumbra mods, {all.Count} in all: {string.Join("; ", lines)}.{(lines.Count < all.Count ? $" There was no room for the other {all.Count - lines.Count}, so if it isn't here, ask for a word from its name." : string.Empty)}";
    }

    /// <summary>"Turn on the NAME mod" with a name straight from the list, whatever odd signs are in it.</summary>
    /// <param name="exact">Whether there's a mod called exactly that.</param>
    public static Answer? Exactly(string action, Func<string, bool> exact)
    {
        var m = Regex.Match(action.Trim(), "^(?<what>turn on|turn off|play) (?:the )?\"?(?<name>.+?)\"?(?: mod)?$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!m.Success) return null;
        var name = m.Groups["name"].Value.Trim();
        if (!exact(name) && exact(name + " mod")) name += " mod";
        return exact(name) ? new Answer(string.Empty, m.Groups["what"].Value.ToLowerInvariant() switch { "turn on" => Wish.ModOn, "turn off" => Wish.ModOff, _ => Wish.ModPlay }, Emote: name) : null;
    }

    /// <summary>Is a mod a dance, going by its name? Many that sit on a dance emote aren't: poses, sounds, props.</summary>
    public static bool Dances(string name)
        => Regex.IsMatch(name, @"danc|choreo|night ?-?life|night ?-?club|twerk|shuffle|ballet|waltz|tango|salsa|samba|macarena|hip ?-?hop|k-?pop|j-?pop|tik ?-?tok|\brave|\bgroov|\bsway|\bjig\b|fortnite|\bmmd\b|go-?go\b|pole ?(work|routine)|\bbop\b|\btwist\b", RegexOptions.IgnoreCase)
           // Adult animations often sit on dance emotes and say so in their name. Those are never a dance she joins in with.
           && !Adult(name)
           && !Regex.IsMatch(name, @"\b(sfx|sounds?|music only|vfx only|poses?)\b(?!.*danc)", RegexOptions.IgnoreCase);

    /// <summary>Is it a mod for adults, going by its name, or the name of an option?</summary>
    public static bool Adult(string name)
        => Regex.IsMatch(name, @"ivcs|(?<!\bnon[- ]?|\bnot |\bno )nsfw|nflb|18 ?\+|\+ ?18|\bsex|\blewd|\berp\b|\berotic|\bhentai|\bporn|\bnud(e|ity)\b|\bnaked\b|strip ?(tease|club|per|dance)|\blap ?dance|\bhorny\b|\bslut|\bxxx\b|\bfuck|\bnot safe for work|\badults? ?only|\bfor adults\b|\bboob ?job|\bblow ?job|\bride me\b|\borgasm|\bmasturbat", RegexOptions.IgnoreCase);

    /// <summary>And going by what its maker wrote about it. Plenty of harmless dances mention what body they were made with, so that alone says nothing.</summary>
    public static bool AdultText(string about) => Adult(Regex.Replace(about, @"ivcs\d*", string.Empty, RegexOptions.IgnoreCase));

    /// <summary>Did they ask for an adult dance, or for this mod by its name?</summary>
    public static bool Meant(string message, string mod)
        => Regex.IsMatch(message, @"\b(nsfw|not safe for work|lewd\w*|sexy|sexual\w*|dirty|naughty|erotic|adult|strip\w*|slutty|18\+|lap ?dance|nude|naked|horny)\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(message, @"\b(no|not|non|without|don'?t|nothing)\W+(?:\w+\W+){0,3}(nsfw|lewd|sexy|dirty|adult|sexual)\b", RegexOptions.IgnoreCase)
           || Told(message).Any(w => w is not ("nsfw" or "ivcs" or "dance" or "dancing" or "dancer" or "pack" or "her" or "him" or "again" or "please" or "some" or "something" or "start") && Told(mod).Contains(w));

    /// <summary>They only said to dance, so which one is up to her. Not if they named one, or want the plain one.</summary>
    /// <param name="emote">The dance it would be.</param>
    public static bool AnyDance(string message, string emote)
    {
        if (Regex.IsMatch(message, @"\b(default|normal|regular|plain|basic|vanilla|unmodded|un-modded|original|standard)\b|\b(without|no) (?:\w+ )?mods?\b", RegexOptions.IgnoreCase)) return false;
        return !Regex.Split(emote.ToLowerInvariant().Replace("'", string.Empty), @"[^\w]+").Any(w => w.Length > 2 && w is not ("dance" or "the" or "step" or "lali" or "get") && Regex.IsMatch(message.Replace("'", string.Empty), $@"\b{Regex.Escape(w)}\b", RegexOptions.IgnoreCase))
               && !Regex.IsMatch(message, @"\b(lali|step dance|get fantasy)\b", RegexOptions.IgnoreCase);
    }

    /// <summary>With these mods on the emote somebody's doing, is it still a dance? Without any it's the game's own.</summary>
    public static bool StillDance(IReadOnlyCollection<string> on) => on.Count == 0 || on.Any(Dances);

    public static bool Alike(string a, string b) => Plain(a) == Plain(b);

    private static string Plain(string s) => Regex.Replace(s.ToLowerInvariant().Replace("'", string.Empty), @"[\W_]+", " ").Trim();

    /// <summary>The mods that come closest to a name that none has, the best first. Typos and mixed-up names.</summary>
    /// <returns>And whether the first is so close that it can only be that one.</returns>
    public static (List<(string Folder, string Name)> Near, bool Sure) Close(IEnumerable<KeyValuePair<string, string>> mods, string wanted)
    {
        var want = Plain(wanted).Split(' ').Where(w => w.Length > 2 && w is not ("the" or "and" or "mod" or "mods" or "for" or "one" or "with")).ToList();
        if (want.Count == 0) return ([], false);
        var all = mods.Select(m => (Folder: m.Key, Name: m.Value, Words: Plain(m.Value).Split(' ').Where(w => w.Length > 1).ToList())).ToList();
        // Something in lots of names, like who made them, says little.
        double Rare(string word) => 1.0 / Math.Sqrt(Math.Max(1, all.Count(m => m.Words.Contains(word))));
        var found = all.Select(m =>
        {
            var fits = want.Select(w => m.Words.Select(x => (Word: x, Alike: Alikeness(w, x))).OrderByDescending(x => x.Alike).FirstOrDefault()).ToList();
            return (m.Folder, m.Name, Score: fits.Where(f => f.Alike > 0).Sum(f => f.Alike * (0.4 + Rare(f.Word))), Whole: fits.All(f => f.Alike >= 0.75));
        }).Where(m => m.Score > 0.35).OrderByDescending(m => m.Score).ThenBy(m => m.Name.Length).ToList();
        if (found.Count == 0) return ([], false);
        var near = found.Where(m => m.Score >= found[0].Score * 0.45).Take(4).ToList();
        return ([.. near.Select(m => (m.Folder, m.Name))], near[0].Whole && near.Count(m => m.Whole) == 1);
    }

    /// <summary>1 for the same word, less for one with a letter wrong or another ending, 0 for something else.</summary>
    private static double Alikeness(string a, string b)
    {
        if (a == b) return 1;
        var (few, many) = (Math.Min(a.Length, b.Length), Math.Max(a.Length, b.Length));
        if (few >= 4 && (a.StartsWith(b) || b.StartsWith(a))) return 0.9;
        if (few < 4) return 0;
        // How many letters have to change. Two the wrong way round are only one mistake.
        var row = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) row[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) row[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                row[i, j] = Math.Min(Math.Min(row[i - 1, j] + 1, row[i, j - 1] + 1), row[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) row[i, j] = Math.Min(row[i, j], row[i - 2, j - 2] + 1);
            }
        var off = row[a.Length, b.Length];
        if (few >= 5 && off <= (few >= 7 ? 2 : 1)) return 0.8;
        // The same start, like squat and squatting pole's squats.
        return few >= 5 && a[..4] == b[..4] ? 0.6 : 0;
    }

    /// <summary>The mods that fit a name best: one if it's clear, several if it could be any of them.</summary>
    public static List<(string Folder, string Name)> Find(IEnumerable<KeyValuePair<string, string>> mods, string wanted)
    {
        var want = Plain(wanted);
        if (want.Length < 2) return [];
        var all = mods.Select(m => (Folder: m.Key, Name: m.Value, Plain: Plain(m.Value))).OrderBy(m => m.Name.Length).ToList();
        foreach (var fits in new Func<string, bool>[]
                 {
                     n => n == want,
                     n => Regex.IsMatch(n, $@"\b{Regex.Escape(want)}\b"),
                     n => want.Split(' ').All(w => Regex.IsMatch(n, $@"\b{Regex.Escape(w)}")),
                     n => n.Replace(" ", string.Empty).Contains(want.Replace(" ", string.Empty)),
                 })
            if (all.Where(m => fits(m.Plain)).Select(m => (m.Folder, m.Name)).ToList() is { Count: > 0 } hits) return hits;
        return [];
    }
}
