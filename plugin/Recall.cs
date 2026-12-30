using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Finds what was said long ago that has to do with what's being said now. Has no game code in it.</summary>
public static class Recall
{
    // Words that are in so many messages that they say nothing about what it's about.
    private static readonly HashSet<string> Empty = [.. ("about after again all already also always another any anything are around back because been before being but can cant come could did didnt does doing dont down each even ever every everyone everything feel for from get getting give goes going gonna good got had has have havent hello her here hers hey him his how into isnt its just keep kind know last later let lets like little look looks lot made make many maybe mean mine more most much must need never next nice not nothing now off okay one only other our out over people please pretty put really right said same say says see she should show some someone something sorry still stop sure take tell than thank thanks that thats the their them then there these they thing things think this those though time told too try turn very wanna want was wasnt way well went were what whats when where which while who whos why will with wont work would yeah yes you your youre yours remember said talked").Split(' ')];

    public static HashSet<string> Words(string text)
        => [.. Regex.Matches(text.ToLowerInvariant().Replace("'", string.Empty).Replace("’", string.Empty), @"[\p{L}\p{N}]{3,}").Select(w => Stem(w.Value)).Where(w => !Empty.Contains(w))];

    // Good enough to see that "raids" and "raiding" are about a raid.
    private static string Stem(string word)
    {
        if (Empty.Contains(word)) return word;
        foreach (var end in new[] { "ing", "ed", "es", "s" })
            if (word.Length > end.Length + 3 && word.EndsWith(end)) return word[..^end.Length];
        return word;
    }

    /// <summary>Two notes that say nearly the same.</summary>
    public static bool Alike(string a, string b)
    {
        // "Not" and "never" turn it around, so those have to match.
        static bool No(string s) => Regex.IsMatch(s, @"\b(not|never|no|hates?|dislikes?|stop|\w+n'?t)\b", RegexOptions.IgnoreCase);
        var (x, y) = (Words(a), Words(b));
        return x.Count > 2 && y.Count > 2 && No(a) == No(b) && x.Intersect(y).Count() >= 0.8 * Math.Max(x.Count, y.Count);
    }

    /// <summary>
    /// The notes for this moment, in the order they were made: how she's supposed to act, always. Then what has to do with what's going on.
    /// Then the newest ones. If there are only a few, it's simply all of them.
    /// </summary>
    /// <param name="weigh">How much a note matters. What's only passing fades after a few days: it's still there when it's talked about, but doesn't come up by itself.</param>
    public static string[] Pick(IReadOnlyList<string> notes, string about, int most, Func<string, Memory.Weight?>? weigh = null, DateTime? now = null)
    {
        var time = now ?? DateTime.Now;
        int Matters(string n) => weigh?.Invoke(n)?.Matters ?? 2;
        bool Faded(string n) => weigh?.Invoke(n) is { Matters: 1 } w && (time - w.When).TotalDays > 4;
        if (notes.Count <= most && !notes.Any(Faded)) return [.. notes];
        var on = Words(about);
        var all = notes.Select((n, i) => (Text: n, At: i, Has: Words(n))).ToList();
        var times = on.ToDictionary(w => w, w => all.Count(n => n.Has.Contains(w)));
        double Fits(HashSet<string> has) => on.Where(has.Contains).Sum(w => Math.Log((notes.Count + 1.0) / times[w]));
        var picked = new HashSet<int>();
        void Take(IEnumerable<int> from, int upTo) { foreach (var i in from) { if (picked.Count >= upTo) return; picked.Add(i); } }
        Take(all.Where(n => IsRule(n.Text) && !Faded(n.Text)).OrderByDescending(n => Fits(n.Has)).ThenByDescending(n => n.At).Select(n => n.At), most / 3);
        Take(all.Where(n => Fits(n.Has) > 0.7).OrderByDescending(n => Fits(n.Has)).ThenByDescending(n => n.At).Select(n => n.At), most * 4 / 5);
        Take(all.Where(n => Matters(n.Text) == 3).OrderByDescending(n => n.At).Select(n => n.At), most * 9 / 10);
        Take(all.Where(n => !Faded(n.Text)).OrderByDescending(n => n.At).Select(n => n.At), most);
        return [.. all.Where(n => picked.Contains(n.At)).Select(n => n.Text)];
    }

    /// <summary>It's clearly about this note: at least two of its words, or most of a short one.</summary>
    public static bool Touches(string note, string about)
    {
        var has = Words(note);
        return has.Count > 0 && Words(about).Count(has.Contains) >= Math.Min(2, has.Count);
    }

    /// <summary>They say in so many words that something is to be remembered.</summary>
    public static bool Insists(string message) => Regex.IsMatch(message, @"\b(remember (this|that)\b(?! (time|day|one|when|night|guy|girl))|(don'?t|never) (ever )?forget|(that|this|it)('?s| is) (really |very |super )?important|important:|keep (this|that) in mind)", RegexOptions.IgnoreCase) && !Regex.IsMatch(message, @"\bdo (you|u) remember\b", RegexOptions.IgnoreCase);

    /// <summary>A note about how she's to behave, rather than something she knows.</summary>
    public static bool IsRule(string note) => Regex.IsMatch(note, @"\b(wants? me to|told me to|i should|i must|i have to|i'?m not allowed|never|always|whenever|when (i|she|he|they|we) |call (me|her|him|them|my)|rule)\b", RegexOptions.IgnoreCase);

    /// <summary>What a line says. Hers are kept with what she did as well.</summary>
    public static string Said(Memory.Line line)
    {
        if (!line.Hers) return line.Text;
        try { return JsonDocument.Parse(line.Text).RootElement.TryGetProperty("say", out var say) ? say.GetString() ?? string.Empty : line.Text; }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return line.Text; }
    }

    /// <summary>The few bits that fit best, oldest first. Empty if nothing really does.</summary>
    public static List<string> Find(string message, IReadOnlyList<Memory.Line> lines, IReadOnlyList<Memory.Page> pages, int most = 4)
    {
        var wanted = Words(message);
        if (wanted.Count == 0) return [];
        // Only the ones with any of the words in them, so a hundred thousand lines take no time.
        var all = new List<(int At, HashSet<string> Has)>();
        string[] look = [.. wanted];
        for (var i = 0; i < lines.Count; i++)
        {
            // The letters first, that's quick. Which words they really are only matters for the few that are left.
            // Nothing's kept from it: lists of words for years of talk would slow down the whole game.
            var near = false;
            foreach (var word in look) if (lines[i].Text.Contains(word, StringComparison.OrdinalIgnoreCase)) { near = true; break; }
            if (near && !lines[i].Own && Words(Said(lines[i])) is var has && wanted.Overlaps(has)) all.Add((i, has));
        }
        var written = pages.Select((p, i) => (At: i, p.Text)).Where(p => wanted.Any(w => p.Text.Contains(w, StringComparison.OrdinalIgnoreCase))).Select(p => (p.At, Has: Words(p.Text))).ToList();
        var total = lines.Count + pages.Count;
        // The rarer a word, the more it says. One that's in every other line says nothing.
        var worth = wanted.ToDictionary(w => w, w => all.Count(l => l.Has.Contains(w)) + written.Count(l => l.Has.Contains(w)) is var n && n > 0 ? Math.Log((total + 1.0) / n) : 0);
        double Score(HashSet<string> has) => wanted.Where(has.Contains).Sum(w => worth[w]);
        var least = Math.Max(1.2, wanted.Max(w => worth[w]) * 0.75);

        var found = new List<(double Score, DateTime When, int Order, string Text)>();
        foreach (var (at, has) in written)
            if (Score(has) is var s && s >= least) found.Add((s * 1.2, pages[at].When, 0, $"{Day(pages[at].When)}, from your diary: {pages[at].Text}"));
        var used = new HashSet<int>();
        foreach (var (at, s) in all.Select(l => (l.At, Is: Score(l.Has))).Where(l => l.Is >= least).OrderByDescending(l => l.Is).ThenByDescending(l => l.At).Take(12))
        {
            if (used.Contains(at)) continue;
            // With what it was an answer to, or what was answered, or it makes no sense.
            var first = lines[at].Hers && at > 0 && !lines[at - 1].Hers ? at - 1 : at;
            var last = first == at && !lines[at].Hers && at + 1 < lines.Count && lines[at + 1].Hers ? at + 1 : at;
            for (var i = first; i <= last; i++) used.Add(i);
            var bit = string.Join(" / ", Enumerable.Range(first, last - first + 1).Select(i => lines[i].Own ? "by yourself" : $"{(lines[i].Hers ? "you" : "them")}: \"{Cut(Said(lines[i]))}\""));
            found.Add((s, lines[at].When ?? DateTime.MinValue, at, $"{Day(lines[at].When)}, {bit}"));
        }
        return [.. found.OrderByDescending(f => f.Score).ThenByDescending(f => f.When).Take(most).OrderBy(f => f.When).ThenBy(f => f.Order).Select(f => f.Text)];
    }

    private static string Cut(string s) => s.Length <= 160 ? s : s[..160] + "...";

    private static string Day(DateTime? when) => when is not { } w || w == DateTime.MinValue ? "a while ago"
        : (DateTime.Now.Date - w.Date).Days switch { 0 => "earlier today", 1 => "yesterday", < 7 and var d => $"{d} days ago", _ => w.ToString("MMMM d", System.Globalization.CultureInfo.InvariantCulture) };

    /// <summary>"3 minutes ago".</summary>
    public static string Ago(TimeSpan t) => t.TotalSeconds < 50 ? "just now" : t.TotalMinutes < 1.8 ? "a minute ago" : t.TotalMinutes < 60 ? $"{Math.Round(t.TotalMinutes)} minutes ago" : t.TotalHours < 1.6 ? "an hour ago" : t.TotalHours < 24 ? $"{Math.Round(t.TotalHours)} hours ago" : t.TotalDays < 1.6 ? "yesterday" : $"{Math.Round(t.TotalDays)} days ago";
}

/// <summary>What's happened around her in the last while, so she knows more than just this very moment.</summary>
public sealed class Lately
{
    public sealed class Entry { public DateTime When { get; set; } public string What { get; set; } = string.Empty; }

    private readonly List<Entry> all = [];
    public List<Entry> All => all;
    public void Load(List<Entry>? saved) { all.Clear(); all.AddRange(saved ?? []); }

    /// <summary>Hears of everything that's added.</summary>
    public Action<string>? Added;

    public void Add(string what, DateTime? now = null)
    {
        Added?.Invoke(what);
        var when = now ?? DateTime.UtcNow;
        // The same again only moves it up.
        all.RemoveAll(a => a.What == what);
        all.Add(new Entry { When = when, What = what });
        if (all.Count > 30) all.RemoveAt(0);
    }

    public void Clear() => all.Clear();

    public string Told(DateTime? now = null)
    {
        var time = now ?? DateTime.UtcNow;
        var fresh = all.Where(a => time - a.When < TimeSpan.FromMinutes(45)).TakeLast(8).ToList();
        return fresh.Count == 0 ? string.Empty : $" What happened lately, oldest first: {string.Join("; ", fresh.Select(a => $"{Recall.Ago(time - a.When)} {a.What}"))}.";
    }
}

/// <summary>Everyone she's really been around, so she knows an old friend from a stranger. Kept in one small file on this PC, and names never go to the AI from here.</summary>
public sealed class Faces
{
    public sealed class Face
    {
        public DateTime First { get; set; }
        public DateTime Last { get; set; }
        public int Days { get; set; }
        public double Minutes { get; set; }
    }

    private const int Most = 400;
    private readonly string path;
    private readonly Dictionary<string, Face> known = [];
    // Passing by isn't meeting someone. How long each has been around today, before it counts.
    private readonly Dictionary<string, double> passing = [];
    private bool changed;

    public Faces(string path)
    {
        this.path = path;
        try { if (path.Length > 0 && System.IO.File.Exists(path)) known = JsonSerializer.Deserialize<Dictionary<string, Face>>(System.IO.File.ReadAllText(path)) ?? []; }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or JsonException) { }
    }

    /// <param name="close">In your party or a friend of yours, so they count right away.</param>
    public void See(string who, bool close, double minutes, DateTime now)
    {
        if (!known.TryGetValue(who, out var face))
        {
            passing[who] = passing.GetValueOrDefault(who) + minutes;
            if (!close && passing[who] < 3) return;
            known[who] = face = new Face { First = now, Last = now, Days = 1, Minutes = passing[who] };
            passing.Remove(who);
            // Out goes who she's hardly seen, and that long ago.
            if (known.Count > Most) known.Remove(known.OrderBy(k => k.Value.Days).ThenBy(k => k.Value.Last).First().Key);
        }
        else
        {
            if (now.Date != face.Last.Date) { face.Days++; Before[who] = face.Last; }
            face.Minutes += minutes;
            face.Last = now;
        }
        changed = true;
    }

    // When she'd last seen them before today.
    private Dictionary<string, DateTime> Before { get; } = [];

    /// <summary>How well she knows them, or nothing if she doesn't.</summary>
    public string Knows(string who, DateTime now)
    {
        if (!known.TryGetValue(who, out var face)) return string.Empty;
        if (face.Days <= 1) return face.Minutes > 20 ? "you met them today and have been around them for a while" : string.Empty;
        var last = Before.TryGetValue(who, out var was) ? was : face.Last;
        var ago = (now.Date - last.Date).Days;
        return $"you know them: {(face.Days > 15 ? "you see them all the time" : face.Days > 5 ? "you've seen them many times" : $"you've been around them on {face.Days} days")}{(ago > 0 ? $", last {(ago == 1 ? "yesterday" : $"{ago} days ago")}" : string.Empty)}";
    }

    /// <summary>Everyone she has been around since then.</summary>
    public List<string> Since(DateTime when) => [.. known.Where(k => k.Value.Last >= when && !k.Key.StartsWith("place:")).Select(k => k.Key)];

    /// <summary>On how many days she's been around them, or somewhere.</summary>
    public int DaysWith(string who) => known.TryGetValue(who, out var face) ? face.Days : 0;

    public void Forget() { known.Clear(); passing.Clear(); Before.Clear(); changed = true; Save(); }

    public void Save()
    {
        if (!changed || path.Length == 0) return;
        changed = false;
        try
        {
            System.IO.File.WriteAllText(path + ".new", JsonSerializer.Serialize(known));
            System.IO.File.Move(path + ".new", path, true);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { }
    }
}
