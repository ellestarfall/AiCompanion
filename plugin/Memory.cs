using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AiCompanion;

/// <summary>What she keeps between play sessions: short notes, and the end of your last conversation. One small file on this PC.</summary>
public sealed class Memory
{
    public sealed record Line(bool Hers, string Text);
    private sealed record Saved(List<string> Notes, List<Line> Talk);

    private const int MostNotes = 200, MostLines = 200;
    private readonly string path;
    private readonly object gate = new();
    private readonly List<string> notes = [];
    private readonly List<Line> talk = [];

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
            notes.AddRange((saved.Notes ?? []).Where(n => !string.IsNullOrWhiteSpace(n)));
            talk.AddRange((saved.Talk ?? []).Where(l => !string.IsNullOrWhiteSpace(l?.Text)));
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
            talk.AddRange(lines);
            if (talk.Count > MostLines) talk.RemoveRange(0, talk.Count - MostLines);
            Save();
        }
    }

    public void Note(string note)
    {
        lock (gate)
        {
            if (note.Length > 200) note = note[..200];
            if (note.Length < 3 || notes.Contains(note, StringComparer.OrdinalIgnoreCase)) return;
            notes.Add(note);
            if (notes.Count > MostNotes) notes.RemoveAt(0);
            Save();
        }
    }

    /// <summary>Drops one note by its text, so a list that changed in the meantime can't lose the wrong one.</summary>
    public void Drop(string note) { lock (gate) { if (notes.Remove(note)) Save(); } }

    public void Clear()
    {
        lock (gate)
        {
            Wipes++;
            notes.Clear();
            talk.Clear();
            Save();
            try { if (path.Length > 0) File.Delete(path + ".broken"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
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

    private void Save()
    {
        if (path.Length == 0) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Written next to it and swapped in, so a crash can't leave half a file.
            File.WriteAllText(path + ".new", JsonSerializer.Serialize(new Saved(notes, talk)));
            File.Move(path + ".new", path, true);
            Problem = string.Empty;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = e.Message; }
    }
}
