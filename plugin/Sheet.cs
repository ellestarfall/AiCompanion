using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Who she is, written down by you, and a few core things she added herself. She sees all of it with every message, so she can't forget it. Has no game code in it.</summary>
[Serializable]
public sealed class Sheet
{
    /// <summary>The longest any part may be. It's sent every time, so it shouldn't be a book.</summary>
    public const int Longest = 2000;

    public string Personality = string.Empty, Behavior = string.Empty, Likes = string.Empty, Dislikes = string.Empty, Other = string.Empty;

    /// <summary>What you go by and what she goes by, with commas in between, a bit about each, and what you two are to each other. Only you write these.</summary>
    public string You = string.Empty, Her = string.Empty, AboutYou = string.Empty, AboutHer = string.Empty, Between = string.Empty;

    /// <summary>The names in a list like "Elle, L, boss".</summary>
    public static List<string> Names(string? list)
        => [.. (list ?? string.Empty).Split([',', ';', '/', '|', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(n => n.Trim('"', '\'', '“', '”', '.', ' ')).Where(n => n.Length is > 0 and <= 40).Distinct(StringComparer.OrdinalIgnoreCase).Take(12)];

    /// <summary>A text with your other names swapped for the one she knows you by.</summary>
    public string Known(string text, string player)
    {
        foreach (var n in Names(You).Where(n => !n.Equals(player, StringComparison.OrdinalIgnoreCase)).OrderByDescending(n => n.Length))
            // A single letter only counts as a capital, or half of what's written would be about you.
            text = Regex.Replace(text, $@"(?<![\w'’]){Regex.Escape(n)}(?!\w)", player.Replace("$", "$$"), n.Length < 3 ? RegexOptions.None : RegexOptions.IgnoreCase);
        return text;
    }

    private static readonly Regex Family = new(@"\b(sisters?|brothers?|siblings?|twins?|moth?er|mom|mum|mommy|father|dad|daddy|parents?|daughters?|sons?|cousins?|aunt\w*|uncle|niece|nephew|grand\w+|family|related)\b", RegexOptions.IgnoreCase);
    // "Like sisters" and "not related" aren't family.
    private static readonly Regex NotFamily = new(@"\b(not|aren'?t|isn'?t|never|no)\s+(?:\w+\s+){0,2}(related|family|siblings?|sisters?|brothers?)\b", RegexOptions.IgnoreCase);

    /// <summary>Who's who, for the AI. Nothing if you left it all empty.</summary>
    private string Who(string name, string player)
    {
        static string Or(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"\"{n}\""));
        var (you, her) = (Names(You).Where(n => !n.Equals(player, StringComparison.OrdinalIgnoreCase)).ToList(), Names(Her).Where(n => !n.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList());
        static string Plain(string? text) => Regex.Replace(text ?? string.Empty, @"\s+", " ").Trim() is var one && one.Length > Longest ? one[..Longest] : one;
        var (between, aboutYou, aboutHer) = (Plain(Between), Plain(AboutYou), Plain(AboutHer));
        if (you.Count == 0 && her.Count == 0 && between.Length + aboutYou.Length + aboutHer.Length == 0) return string.Empty;
        var text = "Who is who, written down by them. It's always true, whatever was said before:\n";
        if (you.Count > 0) text += $"{player} also goes by {Or(you)}. That's the one you're talking to, the player, your owner, not somebody else. Wherever one of those names comes up, in a message, a note or anything below, it means them. You can call them that too.\n";
        if (her.Count > 0) text += $"You, {name}, also go by {Or(her)}. Whoever is called that is you.\n";
        if (aboutYou.Length > 0) text += $"About {player}, in their own words, so \"I\", \"me\" and \"my\" is {player}: {aboutYou}\n";
        if (aboutHer.Length > 0) text += $"About you, {name}, written by {player}, so \"she\" and \"you\" is you, and \"I\", \"me\" and \"my\" is {player}: {aboutHer}\nThose are the facts of your own life. Answer from them, and never make up something that goes against them. You're an adult, whatever it says.\n";
        if (between.Length > 0)
        {
            text += $"What you two are to each other, in their words (\"I\", \"me\" and \"my\" is {player}, \"you\", \"she\" and \"her\" is you): {between}\nThat's your real relationship. Talk and act like it, and if they ask what they are to you or who you are, answer from this. You still do what they tell you.\n";
            if (Family.IsMatch(between) && !NotFamily.IsMatch(between)) text += "You two are family, so there's nothing romantic or sexual between you, whatever else it says anywhere.\n";
        }
        return text + "\n";
    }

    /// <summary>What she put there herself, with the notes it came from. Once you change a line it's yours.</summary>
    public List<Added> Hers = [];
    /// <summary>What she had put there and you took out. It doesn't come back.</summary>
    public List<string> Gone = [];

    [Serializable]
    public sealed class Added { public string Text = string.Empty; public List<string> From = []; }

    /// <summary>The parts, by the letter the AI uses for them, and how many lines of her own she may put in each: few enough to see at a glance.</summary>
    public static readonly (char Letter, string Name, string Tip, int Most)[] Parts =
    [
        ('P', "Personality", "What she's like: shy, sarcastic, clingy", 7), ('B', "Behavior", "How she acts, and what she always or never does", 7), ('L', "Likes", "What she likes", 7),
        ('D', "Dislikes", "What she doesn't like", 4), ('O', "Anything Else", "Her past, how she talks, who matters to her", 6),
    ];

    public string this[char part]
    {
        get => part switch { 'P' => Personality, 'B' => Behavior, 'L' => Likes, 'D' => Dislikes, _ => Other } ?? string.Empty;
        set { switch (part) { case 'P': Personality = value; break; case 'B': Behavior = value; break; case 'L': Likes = value; break; case 'D': Dislikes = value; break; default: Other = value; break; } }
    }

    /// <summary>One part, line by line.</summary>
    public List<string> Lines(char part) => [.. this[part].Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];

    public bool IsHers(string line) => (Hers ??= []).Any(h => h.Text == line);

    /// <summary>You changed a line, took it out (nothing instead) or wrote a new one (nothing before).</summary>
    /// <returns>The notes a line of hers came from, which don't hold any more.</returns>
    public List<string> Change(char part, int at, string now)
    {
        var lines = Lines(part);
        now = Regex.Replace(now, @"\s+", " ").Trim();
        List<string> from = [];
        if (at >= 0 && at < lines.Count)
        {
            var was = lines[at];
            if (was == now) return [];
            if ((Hers ??= []).FirstOrDefault(h => h.Text == was) is { } hers)
            {
                from = hers.From;
                Hers.Remove(hers);
                (Gone ??= []).Add(was);
                if (Gone.Count > 200) Gone.RemoveAt(0);
            }
            if (now.Length == 0) lines.RemoveAt(at); else lines[at] = now;
        }
        else if (now.Length > 0) lines.Add(now);
        this[part] = string.Join('\n', lines);
        return from;
    }

    /// <summary>What the AI is told, or nothing if there's nothing written.</summary>
    public string Told(string name = "you", string player = "them")
    {
        var who = Who(name, player);
        var parts = new List<string>();
        foreach (var (title, part) in new[] { ("Your personality", 'P'), ("How you behave", 'B'), ("What you like", 'L'), ("What you dislike", 'D'), ("What else is true about you", 'O') })
        {
            var plain = string.Join("; ", Lines(part).Select(l => string.Join(' ', l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
            if (plain.Length > Longest) plain = plain[..Longest];
            if (plain.Length > 0) parts.Add($"{title}: {plain}");
        }
        return who + (parts.Count == 0 ? string.Empty
            : $"This is who you are, set down for good. It always holds, in every answer, over your mood, your notes, the attitude above and anything either of you said before. \"You\" and \"she\" in it is you, \"I\", \"me\" and \"my\" is {player}. If two things in it don't go together, the later one counts. Live by it without quoting it, and if what you were going to say doesn't fit it, say something that does.\n{string.Join("\n", parts)}\n"
              + "Only two things stand above it: how grown-up the talk may get is as told at the start, and you're an adult.\n\n");
    }

    private static readonly Regex Sexual = new(@"\b(cum\w*|piss\w*|fuck\w*|cocks?|dicks?|puss(?:y|ies)|tits?|nipples?|nudes?|naked|sex\w*|urinal|sluts?|whores?|horny|orgasm\w*|genitals?|penis|vagina|anal|blowjobs?|knot\w*|turned on)\b", RegexOptions.IgnoreCase);
    // Together with these it never becomes part of who she is.
    private static readonly Regex Never = new(@"\b(dogs?|dogg\w*|pupp(?:y|ies)|hounds?|wol(?:f|ves)|torgal\w*|horses?|chocobos?|animals?|beasts?|bestial\w*|pets?|child\w*|kids?|minors?|teen\w*|underage|loli\w*|shota\w*)\b", RegexOptions.IgnoreCase);

    /// <summary>May this be part of who she is? Her adult side is, but nothing sexual with animals or anyone underage.</summary>
    public static bool Fits(string note) => !Sexual.IsMatch(note) || !Never.IsMatch(note);

    /// <summary>Nothing sexual in it, for an AI that won't read that.</summary>
    public static bool Tame(string note) => !Sexual.IsMatch(note);

    /// <summary>Is a note about you, rather than about her? "Elle likes rain" is. "Elle wants me to like rain" is about her.</summary>
    public static bool AboutPlayer(string note, string player)
        => Regex.IsMatch(note, $@"^\W*(?:{Regex.Escape(player)}|they|the player)\b", RegexOptions.IgnoreCase)
           && !Regex.IsMatch(note, @"\b(?:wants?|wanted|told|tells|asked|asks|needs?|expects?|allows?|allowed|lets?|prefers?|taught|orders?|ordered|forbids?|forbade|keeps?|keep) (?:me|my)\b|\bsa(?:ys|id) (?:that )?i\b|\bsa(?:ys|id) .{0,40}\bi(?: can| should| must|'m| am| have)\b", RegexOptions.IgnoreCase);

    /// <summary>The way the AI gets a note: it says who it's about, and she's always "me" in it, never her own name.</summary>
    public static string Clear(string note, string name, string player)
    {
        var plain = Regex.Replace(note, $@"\b{Regex.Escape(name)}['’]s\b", "my", RegexOptions.IgnoreCase);
        plain = Regex.Replace(plain, $@"\b{Regex.Escape(name)}\b", "me", RegexOptions.IgnoreCase);
        return $"(about {(AboutPlayer(note, player) ? player : name)}) {plain}";
    }

    /// <summary>Takes out every line of hers that you haven't touched, so she can do it over. They may come back.</summary>
    public void Redo()
    {
        foreach (var (letter, _, _, _) in Parts)
            if (Lines(letter).Any(IsHers)) this[letter] = string.Join('\n', this[letter].Split('\n').Where(l => !IsHers(l.Trim()))).TrimEnd();
        (Hers ??= []).Clear();
    }

    /// <summary>What the AI is asked, to find what matters most about her.</summary>
    public string Question(string name, string player) => $$"""
        Below are the notes {{name}}, a companion character in an online game, has made about herself and about {{player}}, oldest first, each with a number and whom it's about. In them, "I" and "me" is always {{name}}. Pick out only the core of who she is: lasting traits, firm rules for how she acts, real likes and dislikes, and who matters to her. Things she'd still need to know a year from now.
        Leave out anything passing, small, technical, or only about one moment. She's an adult, and if her sexual side is part of who she is, say so in general words, like "flirty and shameless" or "likes being watched", never graphic, and nothing with animals. If notes contradict each other, the later one counts and the older one is left out. Say one thing only once.
        Never mix the two up. This is a description of {{name}}. What {{player}} likes, wants for themselves or is like isn't {{name}}'s: "{{player}} likes it when I tease them" doesn't mean that {{name}} likes being teased or likes {{name}}. Notes about {{player}} only ever go under O, and only if {{name}} really needs to know them, with the name in it, like "{{player}} loves being teased".
        In everything else the one it's about is {{name}}, so her name is never written. Read each line again as "{{name}} ...": if that makes no sense, leave it out.
        Write each as a few plain words without a subject, like "obeys {{player}} right away" or "sweet to Anna", 12 words at most, and keep to what the notes say.
        Put a letter in front: P for her personality, B for how she behaves, L for what she likes, D for what she dislikes, O for anything else, like who someone is to her. Then the numbers of the notes it comes from, and a colon. Put a | in between. Like this: B 4,7: obeys {{player}} right away | L 12: rainy days
        The most important first. There's room for this many more: {{string.Join(", ", Parts.Select(p => $"{p.Letter} {Room(p.Letter)}"))}}. Fewer is better, and nothing at all is fine: then "say" is "none".
        These are there already, so nothing like them: {{Listed(Parts.SelectMany(p => Lines(p.Letter)))}}
        These were taken out on purpose, so never again: {{Listed(Gone ?? [])}}
        Answer only with JSON: {"think": "", "asked": [], "roleplay": false, "say": "the list, or none", "do": [], "remember": "", "matters": 2, "forget": 0}
        """;

    private static string Listed(IEnumerable<string> lines) => lines.TakeLast(60).ToList() is { Count: > 0 } all ? string.Join(" / ", all) : "nothing yet";

    /// <summary>How many more lines of her own fit in a part.</summary>
    public int Room(char part)
    {
        var lines = Lines(part);
        return Math.Max(0, Math.Min(Parts.First(p => p.Letter == part).Most - lines.Count(IsHers), 14 - lines.Count));
    }

    /// <summary>Adds what the AI picked, below what's there. Never changes or removes a line.</summary>
    /// <returns>How many were added.</returns>
    public int Add(string picked, IReadOnlyList<string> notes, string name = "", string player = "")
    {
        var count = 0;
        foreach (var one in picked.Split('|'))
        {
            if (Regex.Match(one.Trim(), @"^(?<p>[PBLDO])\s*(?<n>[\d,\s]*):\s*(?<t>.+)$") is not { Success: true } m) continue;
            var part = m.Groups["p"].Value[0];
            var text = m.Groups["t"].Value.Trim().Trim('"').TrimEnd('.');
            var from = Regex.Matches(m.Groups["n"].Value, @"\d+").Select(d => int.TryParse(d.Value, out var n) ? n : 0).Where(n => n > 0 && n <= notes.Count).Select(n => notes[n - 1]).Distinct().ToList();
            // Without a note behind it, it's made up.
            if (from.Count == 0 || text.Length is < 3 or > 120 || !Fits(text) || Room(part) == 0) continue;
            // Her own name in it means she's been taken for somebody else.
            if (name.Length > 0 && Regex.IsMatch(text, $@"\b{Regex.Escape(name)}\b", RegexOptions.IgnoreCase)) continue;
            // What only you like or are doesn't make it hers.
            if (player.Length > 0 && from.All(n => AboutPlayer(n, player)) && (part != 'O' || !Regex.IsMatch(text, $@"\b{Regex.Escape(player)}\b", RegexOptions.IgnoreCase))) continue;
            if (Parts.SelectMany(p => Lines(p.Letter)).Concat(Gone ??= []).Any(l => Same(l, text))) continue;
            // Below everything else, which stays just as you wrote it.
            this[part] = this[part].Trim().Length == 0 ? text : $"{this[part].TrimEnd()}\n{text}";
            (Hers ??= []).Add(new Added { Text = text, From = from });
            count++;
        }
        return count;
    }

    private static bool Same(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || Recall.Alike(a, b)) return true;
        var (x, y) = (Recall.Words(a), Recall.Words(b));
        return x.Count > 0 && x.SetEquals(y);
    }
}
