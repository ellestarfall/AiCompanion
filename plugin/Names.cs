using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>
/// Who's who among the people she's had to do with. On this PC they go by their real names, in her memory and in her diary.
/// The AI only ever gets "player 21", always the same number for the same person, and what it writes is turned back into the name here.
/// Names you've typed yourself it knows anyway. Has no game code in it.
/// </summary>
public sealed class Names
{
    private sealed class Entry
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>As much of it as you've typed yourself.</summary>
        public string Typed { get; set; } = string.Empty;
    }

    private const int Most = 1500, First = 21;
    private readonly string path;
    private readonly object gate = new();
    private readonly List<Entry> all = [];
    private Regex? find;

    /// <param name="path">Where to keep it, or empty to forget it after closing.</param>
    public Names(string path)
    {
        this.path = path;
        try { if (path.Length > 0 && File.Exists(path)) all.AddRange((JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? []).Where(e => e?.Name.Length > 2)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    /// <summary>From now on this one has a number.</summary>
    /// <returns>The name, so it can be written down right away.</returns>
    public string Keep(string name)
    {
        // Whole names only. A single word could be anything.
        if (!Regex.IsMatch(name, @"^[\p{L}'-]{2,} [\p{L}'-]{2,}$")) return name;
        lock (gate)
        {
            if (all.Any(e => e.Name == name)) return name;
            all.Add(new Entry { Id = all.Count == 0 ? First : all.Max(e => e.Id) + 1, Name = name });
            if (all.Count > Most) all.RemoveAt(0);
            find = null;
            Save();
        }
        return name;
    }

    public bool Has(string name) { lock (gate) return all.Any(e => e.Name == name); }

    /// <summary>You typed these, so there's nothing to hide about them.</summary>
    public void Heard(IReadOnlySet<string> words)
    {
        lock (gate)
        {
            var changed = false;
            foreach (var e in all)
                if (string.Join(' ', e.Name.Split(' ').Where(w => words.Contains(w) || e.Typed.Split(' ').Contains(w))) is var typed && typed != e.Typed) { e.Typed = typed; changed = true; }
            if (changed) Save();
        }
    }

    /// <summary>For the AI: numbers instead of names.</summary>
    public string Mask(string text)
    {
        lock (gate)
        {
            if (all.Count == 0) return text;
            // In JSON an apostrophe looks different.
            find ??= new Regex($@"(?<![\p{{L}}'-])(?:{string.Join('|', all.SelectMany(e => new[] { e.Name, e.Name.Replace("'", @"\u0027") }).Distinct().OrderByDescending(n => n.Length).Select(Regex.Escape))})(?![\p{{L}}-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return find.Replace(text, m => all.FirstOrDefault(e => e.Name.Equals(m.Value.Replace(@"\u0027", "'"), StringComparison.OrdinalIgnoreCase)) is { } e ? e.Typed.Length > 0 ? e.Typed : $"player {e.Id}" : m.Value);
        }
    }

    /// <summary>What the AI wrote, with the names back in.</summary>
    /// <param name="first">Only first names, for when others can read it.</param>
    public string Open(string text, bool first = false)
    {
        if (text.Length == 0 || !text.Contains("player ", StringComparison.OrdinalIgnoreCase)) return text;
        lock (gate) return Regex.Replace(text, @"\bplayer (\d{2,5})\b", m => all.FirstOrDefault(e => e.Id == int.Parse(m.Groups[1].Value)) is { } e ? first ? e.Name.Split(' ')[0] : e.Name : "someone", RegexOptions.IgnoreCase);
    }

    /// <summary>For something longer to read: the whole name the first time, and the first name after that.</summary>
    public string Easy(string text)
    {
        lock (gate)
            foreach (var e in all)
            {
                var seen = false;
                if (text.Contains(e.Name)) text = Regex.Replace(text, Regex.Escape(e.Name) + @"(?![\p{L}-])", m => { if (seen) return e.Name.Split(' ')[0]; seen = true; return m.Value; });
            }
        return text;
    }

    public void Clear()
    {
        lock (gate) { all.Clear(); find = null; Save(); }
    }

    private void Save()
    {
        if (path.Length == 0) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".new", JsonSerializer.Serialize(all));
            File.Move(path + ".new", path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
