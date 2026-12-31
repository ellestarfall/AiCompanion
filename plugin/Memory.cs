using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AiCompanion;

/// <summary>What she keeps between play sessions: short notes, and the end of your last conversation. One small file on this PC.</summary>
public sealed class Memory
{
    /// <param name="Place">Where it was said, if it wasn't a whisper: party or say.</param>
    /// <param name="Own">Nobody said this: it's what had her speak up by herself.</param>
    public sealed record Line(bool Hers, string Text, DateTime? When = null, string? Place = null, bool Own = false);
    /// <summary>A few sentences about a stretch of talk, so she still knows about it when the words themselves are long gone.</summary>
    public sealed record Page(DateTime When, string Text);
    private sealed record Saved(List<string> Notes, List<Line> Talk, List<Page>? Diary = null, int Undigested = 0, Dictionary<string, Weight>? Weights = null, Page? Now = null, List<Day>? Days = null, List<Page>? Events = null);
    /// <summary>One page of the diary you can read: a whole day the way she saw it.</summary>
    /// <param name="Written">What happened after this isn't in it yet.</param>
    public sealed record Day(DateTime Date, string Text, string Mood, DateTime Written, int Kind = 0);
    /// <summary>How pages are written nowadays. The last few from before get written anew.</summary>
    public const int KindNow = 3;

    /// <summary>"Person 1" was whoever stood nearest at that moment. Nobody can say any more who that was.</summary>
    private static string Unnumbered(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\b(p)erson [1-9]\b", m => m.Value[0] == 'P' ? "Someone" : "someone", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static Line Unnumbered(Line l) => l.Hers || l.Own ? l with { Text = Unnumbered(l.Text) } : l;
    /// <summary>How much a note matters, from 1 for something passing to 3 for something she'd never forget, and when she made it.</summary>
    public sealed record Weight(int Matters, DateTime When);

    private const int MostNotes = 10000, MostLines = 200;
    private readonly string path;
    private readonly object gate = new();
    private readonly List<string> notes = [];
    private readonly List<Line> talk = [];
    // Everything that's too old for the list above, from the very first day. Only looked through, never sent as a whole.
    private readonly List<Line> old = [];
    private readonly List<Page> diary = [];
    private readonly Dictionary<string, Weight> weights = [];
    private int undigested;
    private Page? now;
    private readonly List<Day> days = [];
    // What happened, for the day's page. Only the last few days.
    private readonly List<Page> events = [];
    private DateTime eventsSaved = DateTime.Now;

    /// <summary>A night out belongs to the evening it began.</summary>
    public static DateTime DayOf(DateTime when) => when.AddHours(-5).Date;

    /// <summary>Something happened to her or around her.</summary>
    public void Happened(string what, DateTime? when = null)
    {
        lock (gate)
        {
            var time = when ?? DateTime.Now;
            if (events.Any(e => e.Text == what && time - e.When < TimeSpan.FromHours(1))) return;
            events.Add(new Page(time, what));
            events.RemoveAll(e => (time - e.When).TotalDays > 4);
            if (events.Count > 500) events.RemoveAt(0);
            if (time - eventsSaved > TimeSpan.FromMinutes(5)) { eventsSaved = time; Save(); }
        }
    }

    /// <summary>The day whose page is to be written or gone on with now. A day that's over always gets finished, today's grows a few times.</summary>
    public DateTime? DayToWrite(DateTime? at = null, bool force = false)
    {
        lock (gate)
        {
            var time = at ?? DateTime.Now;
            var today = DayOf(time);
            foreach (var group in talk.Where(l => l.When != null).Select(l => (When: l.When!.Value, Said: true)).Concat(events.Select(e => (e.When, Said: false))).GroupBy(x => DayOf(x.When)).OrderBy(g => g.Key))
            {
                if ((today - group.Key).Days > 3) continue;
                var page = days.FirstOrDefault(d => d.Date == group.Key);
                if (page is { Kind: < KindNow } && group.Count() >= 4) return group.Key;
                var fresh = group.Where(x => page == null || x.When > page.Written).ToList();
                var (said, all) = (fresh.Count(x => x.Said), fresh.Count);
                if (force && fresh.Count > 0) return group.Key;
                if (group.Key < today ? page == null ? said >= 4 || all >= 6 : said >= 4 || all >= 8
                    : (said >= 8 || all >= 12) && time - (page?.Written ?? fresh.Min(x => x.When)) > (page == null ? TimeSpan.FromMinutes(10) : TimeSpan.FromMinutes(30))) return group.Key;
            }
            return null;
        }
    }

    /// <summary>Everything she has for a day's page: what was said, and what happened.</summary>
    public (List<Line> Said, List<Page> Events, Day? Page) DayOfHers(DateTime date)
    {
        lock (gate) return ([.. old.Concat(talk).Where(l => l.When is { } w && DayOf(w) == date).TakeLast(300)], [.. events.Where(e => DayOf(e.When) == date).TakeLast(90)], days.FirstOrDefault(d => d.Date == date));
    }

    public void WriteDay(Day day)
    {
        lock (gate)
        {
            days.RemoveAll(d => d.Date == day.Date);
            days.Add(day);
            days.Sort((a, b) => a.Date.CompareTo(b.Date));
            Save();
        }
    }

    public bool DeleteDay(DateTime date)
    {
        lock (gate)
        {
            var removed = days.RemoveAll(d => d.Date.Date == date.Date) > 0;
            removed |= diary.RemoveAll(p => DayOf(p.When) == date.Date) > 0;
            if (removed) Save();
            return removed;
        }
    }

    /// <summary>Her diary from the first page to the last. Days from before she wrote whole pages have what she'd noted down then.</summary>
    public List<Day> Diary()
    {
        lock (gate)
        {
            var today = DayOf(DateTime.Now);
            return [.. days.Concat(diary.GroupBy(p => DayOf(p.When)).Where(g => g.Key < today && days.All(d => d.Date != g.Key)).Select(g => new Day(g.Key, string.Join("\n", g.Select(p => p.Text)), string.Empty, g.Max(p => p.When)))).OrderBy(d => d.Date)];
        }
    }

    /// <summary>Goes up with every new page, so the window needn't ask for all of them all the time.</summary>
    public (int, DateTime) DiaryMark { get { lock (gate) return (days.Count + diary.Count * 10000 + Wipes * 100000000, days.Count > 0 ? days.Max(d => d.Written) : default); } }

    /// <summary>What's going on between you two, in a few sentences, as she sees it. She brings it up to date with every answer, so she never has to work it out again from scratch.</summary>
    public Page? Now { get { lock (gate) return now; } }

    public void Understand(string text)
    {
        lock (gate)
        {
            if (text.Length < 8) return;
            var trimmed = text.Length > 700 ? text[..700] : text;
            // Ignore verbatim duplicates so a stuck model doesn't keep refreshing stale context.
            if (now != null && string.Equals(now.Text, trimmed, StringComparison.OrdinalIgnoreCase)) return;
            now = new Page(DateTime.Now, trimmed);
            Save();
        }
    }

    /// <summary>What she's told to do by herself, cut down to what it was about. It used to be kept as if you had said all of it.</summary>
    public static Line Kept(Line l)
    {
        if (l.Hers || l.Own || !l.Text.StartsWith('(') || !System.Text.RegularExpressions.Regex.IsMatch(l.Text, @"isn't a message from them|don't mention these instructions")) return l;
        var about = string.Join(' ', System.Text.RegularExpressions.Regex.Split(l.Text.Trim('(', ')', ' '), @"(?<=[.!?])\s+")
            .Where(p => !System.Text.RegularExpressions.Regex.IsMatch(p, @"^(This |Whisper|Write|Say |Point |Tell |One |Honest|Give |It has|Nothing|If |Don't|Do not|Now say|You write|You may|They haven't said|Mention|Ask |Keep |Make |No )|isn't a message|instructions")));
        about = System.Text.RegularExpressions.Regex.Replace(about, @"(wearing [^.\]]{40})[^.\]]*", "$1...");
        return l with { Own = true, Text = about.Length < 5 ? "You started talking by yourself." : about.Length > 260 ? about[..260] + "..." : about };
    }

    /// <summary>How long ago she learned this, or nothing if it was today.</summary>
    public string Since(string note)
    {
        lock (gate) return weights.GetValueOrDefault(note) is { } w && (DateTime.Now.Date - w.When.Date).Days is > 0 and var days ? $" (since {(days == 1 ? "yesterday" : days < 14 ? $"{days} days ago" : w.When.ToString("MMMM d", System.Globalization.CultureInfo.InvariantCulture))})" : string.Empty;
    }
    private const int MostOld = 200000, MostPages = 20000;
    private string OldPath => path + ".old";

    /// <summary>Goes up when she's wiped, so a late answer doesn't bring anything back.</summary>
    public int Wipes { get; private set; }

    public string Problem { get; private set; } = string.Empty;

    /// <param name="path">Where to keep it, or empty to remember nothing after closing.</param>
    public Memory(string path)
    {
        this.path = path;
        try
        {
            if (path.Length == 0 || !File.Exists(path)) return;
            if (JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) is not { } saved) return;
            notes.AddRange((saved.Notes ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(Unnumbered));
            talk.AddRange((saved.Talk ?? []).Where(l => !string.IsNullOrWhiteSpace(l?.Text)).Select(Kept).Select(Unnumbered));
            now = saved.Now is { } then ? then with { Text = Unnumbered(then.Text) } : null;
            days.AddRange((saved.Days ?? []).Where(d => !string.IsNullOrWhiteSpace(d?.Text)).Select(d => d with { Text = Unnumbered(d.Text) }));
            events.AddRange((saved.Events ?? []).Where(e => !string.IsNullOrWhiteSpace(e?.Text)).Select(e => e with { Text = Unnumbered(e.Text) }));
            diary.AddRange((saved.Diary ?? []).Where(p => !string.IsNullOrWhiteSpace(p?.Text)).Select(p => p with { Text = Unnumbered(p.Text) }));
            // From before she kept a diary: she catches up on what's still there.
            undigested = saved.Diary == null ? talk.Count : saved.Undigested;
            foreach (var (note, weight) in saved.Weights ?? []) weights[Unnumbered(note)] = weight;
            LoadOld();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Problem = e.Message;
            // Kept aside rather than overwritten, in case it can be rescued.
            try { File.Copy(path, path + ".broken", true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        }
    }

    public string[] Notes { get { lock (gate) return [.. notes]; } }
    public Line[] Recent(int count) { lock (gate) return [.. talk.TakeLast(count)]; }

    public void Add(params Line[] lines)
    {
        lock (gate)
        {
            talk.AddRange(lines.Select(l => Kept(l.When == null ? l with { When = DateTime.Now } : l)));
            undigested += lines.Length;
            if (talk.Count > MostLines)
            {
                PutAway(talk.Take(talk.Count - MostLines).ToList());
                talk.RemoveRange(0, talk.Count - MostLines);
            }
            Save();
        }
    }

    public void Note(string note, int matters = 2)
    {
        lock (gate)
        {
            if (note.Length > 200) note = note[..200];
            if (note.Length < 3 || notes.Contains(note, StringComparer.OrdinalIgnoreCase)) return;
            // Nearly the same as one she has: the new one takes its place, instead of keeping both.
            notes.RemoveAll(n => Recall.Alike(n, note));
            notes.Add(note);
            weights[note] = new Weight(Math.Clamp(matters, 1, 3), DateTime.Now);
            if (notes.Count > MostNotes) notes.RemoveAt(0);
            foreach (var gone in weights.Keys.Except(notes).ToList()) weights.Remove(gone);
            Save();
        }
    }

    /// <summary>How many notes are newer than this, and whether one of them really matters.</summary>
    public (int Count, bool Big) NewSince(DateTime when)
    {
        lock (gate)
        {
            var fresh = notes.Select(n => weights.GetValueOrDefault(n)).Where(w => when == default || w != null && w.When > when).ToList();
            return (fresh.Count, fresh.Any(w => w is { Matters: 3 }));
        }
    }

    /// <summary>Drops one note by its text, so a list that changed in the meantime can't lose the wrong one.</summary>
    public void Drop(string note) { lock (gate) { if (notes.Remove(note)) Save(); } }

    /// <summary>Clears only recent chat turns and the live scene snapshot, keeping notes, diary, and older memories intact.</summary>
    public void ClearRecent()
    {
        lock (gate)
        {
            Wipes++;
            talk.Clear();
            now = null;
            undigested = 0;
            Save();
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            Wipes++;
            notes.Clear();
            weights.Clear();
            talk.Clear();
            old.Clear();
            diary.Clear();
            now = null;
            days.Clear();
            events.Clear();
            undigested = 0;
            Save();
            try { if (path.Length > 0) { File.Delete(path + ".broken"); File.Delete(OldPath); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Forgets lines the AI never got to answer, along with the stand-in reply. One of them may be what Google's filter objects to.
    /// </summary>
    public bool DropFailed()
    {
        lock (gate)
        {
            var before = talk.Count;
            for (var i = talk.Count - 1; i > 0; i--)
                if (talk[i].Hers && talk[i].Text.Contains("while you were distracted") && !talk[i - 1].Hers) talk.RemoveRange(--i, 2);
            if (talk.Count == before) return false;
            Save();
            return true;
        }
    }

    private void LoadOld()
    {
        if (!File.Exists(OldPath)) return;
        foreach (var line in File.ReadLines(OldPath))
            try { if (JsonSerializer.Deserialize<Line>(line) is { Text.Length: > 0 } l) old.Add(Unnumbered(Kept(l))); }
            catch (JsonException) { }
        if (old.Count > MostOld) old.RemoveRange(0, old.Count - MostOld);
    }

    private void PutAway(List<Line> lines)
    {
        old.AddRange(lines);
        if (old.Count > MostOld) old.RemoveRange(0, old.Count - MostOld);
        if (path.Length == 0) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllLines(OldPath, lines.Select(l => JsonSerializer.Serialize(l)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = e.Message; }
    }

    /// <summary>The latest pages of her diary, oldest first.</summary>
    public Page[] Pages(int count) { lock (gate) return [.. diary.TakeLast(count)]; }

    /// <summary>What hasn't been written about in her diary yet, once there's enough of it. Leaves out the last few lines, since that talk may still be going.</summary>
    public Line[]? ToDigest(int enough = 40, int leave = 6)
    {
        lock (gate)
        {
            if (undigested < enough + leave) return null;
            // The oldest first, a stretch at a time, however far behind she is.
            var missing = Math.Min(undigested, old.Count + talk.Count);
            undigested = missing;
            var from = old.Count + talk.Count - missing;
            return [.. old.Skip(from).Concat(talk.Skip(Math.Max(0, from - old.Count))).Take(Math.Min(60, missing - leave))];
        }
    }

    public void Digested(string text, int lines, DateTime? when = null)
    {
        lock (gate)
        {
            undigested = Math.Max(0, undigested - lines);
            if (text.Length > 600) text = text[..600];
            if (text.Length > 0) diary.Add(new Page(when ?? DateTime.Now, text));
            if (diary.Count > MostPages) diary.RemoveAt(0);
            Save();
        }
    }

    /// <summary>The notes that matter right now. She keeps all of them, but nobody has everything they know on their mind at once.</summary>
    /// <param name="about">What's being said, who's there and where they are.</param>
    public string[] NotesFor(string about, int most = 32)
    {
        lock (gate)
        {
            // What comes up again sticks better, like with anyone: a passing thing that's talked about isn't so passing.
            foreach (var note in notes)
                if (weights.GetValueOrDefault(note) is { Matters: 1 } w && (DateTime.Now - w.When).TotalHours > 6 && Recall.Touches(note, about)) weights[note] = new Weight(2, DateTime.Now);
            return Recall.Pick(notes, about, most, n => weights.GetValueOrDefault(n));
        }
    }

    /// <summary>"That's important": the latest note goes to the top.</summary>
    public void Matters() { lock (gate) { if (notes.Count == 0) return; weights[notes[^1]] = new Weight(3, DateTime.Now); Save(); } }

    /// <summary>What was said or written down long ago that has to do with this.</summary>
    /// <param name="recent">How many of the last lines she sees anyway.</param>
    public List<string> About(string message, int recent, int pages)
    {
        lock (gate)
        {
            var before = old.Concat(talk.SkipLast(Math.Min(recent, talk.Count))).ToList();
            return Recall.Find(message, before, [.. diary.SkipLast(Math.Min(pages, diary.Count))]);
        }
    }

    private void Save()
    {
        if (path.Length == 0) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Written next to it and swapped in, so a crash can't leave half a file.
            File.WriteAllText(path + ".new", JsonSerializer.Serialize(new Saved(notes, talk, diary, undigested, weights, now, days, events)));
            File.Move(path + ".new", path, true);
            Problem = string.Empty;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = e.Message; }
    }
}
