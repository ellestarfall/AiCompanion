using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AiCompanion;

public enum Touch { Slap, Hand, Ears, Tail, Hair, Poke, Hug, Kiss, Leash, Carry }

/// <summary>Something you did with Slappy and Grabby.</summary>
/// <param name="Whom">Who to, as its log calls them: "player 1".</param>
/// <param name="Over">It just ended, rather than began.</param>
public readonly record struct Touched(Touch What, string Whom, bool Over);

/// <summary>What of yours has a hold on her: a leash, your hand, your arms. She stays with it instead of wandering off. Has no game code in it.</summary>
public sealed class Hold
{
    private readonly Dictionary<Touch, int> on = [];
    private float apart;

    public static bool Is(Touch what) => what is Touch.Leash or Touch.Hand or Touch.Tail or Touch.Carry;

    public bool Any => on.Count > 0;
    public bool By(Touch what) => on.ContainsKey(what);

    public void Heard(Touch what, bool over)
    {
        if (!Is(what)) return;
        // Both hands can be on her at once.
        var now = Math.Clamp(on.GetValueOrDefault(what) + (over ? -1 : 1), 0, 2);
        if (now == 0) on.Remove(what); else on[what] = now;
        apart = 0;
    }

    /// <summary>In case the end of it never got through: nobody holds hands across a street.</summary>
    /// <param name="moved">She's being moved right now, so it's certainly still on.</param>
    public void Check(float far, bool moved, float dt)
    {
        if (!Any) return;
        apart = moved || far < 7f ? 0 : apart + dt;
        if (apart > 2f) Clear();
    }

    public void Clear() { on.Clear(); apart = 0; }

    public string Told => By(Touch.Carry) ? "being carried in their arms" : By(Touch.Leash) ? "on a leash, and they're holding the other end" : By(Touch.Tail) ? "being held by your tail" : By(Touch.Hand) ? "holding hands with them" : string.Empty;
}

/// <summary>
/// Follows the log Slappy and Grabby keeps of what's going on, since it doesn't tell other plugins. Only reads, and only what you do yourself.
/// Its sexual actions, and hands on private places, are left out: she doesn't notice those.
/// </summary>
public sealed class Touches(string folder)
{
    private string file = string.Empty;
    private long at;
    private float look, read;
    private string rest = string.Empty;

    public static Touched? Parse(string line)
    {
        var m = Regex.Match(line, @"^\d\d:\d\d:\d\d\.\d{3} did\s+\[(?<area>[a-z ]+)\] (?<over>over after [\d.]+ s: )?you(?<text>\b.*)$");
        if (!m.Success) return null;
        var over = m.Groups["over"].Success;
        var text = m.Groups["text"].Value.TrimEnd();
        Touched? Found(string pattern, Func<Match, Touch?> what)
            => Regex.Match(text, pattern) is { Success: true } f && what(f) is { } touch ? new Touched(touch, f.Groups["whom"].Value, over) : null;
        const string whom = @"(?<whom>(?:player|NPC|actor) \d+)";
        return m.Groups["area"].Value switch
        {
            "hug" => Found($"^ hug {whom}$", _ => Touch.Hug),
            "kiss" => Found($"^ kissing {whom}$", _ => Touch.Kiss),
            "carry" => Found($"^ carrying {whom}:", _ => Touch.Carry),
            "hands" => Found($"^, (left|right) hand: slaps {whom}, ", _ => Touch.Slap)
                       ?? Found($"^, (left|right) hand: {whom} on a leash$", _ => Touch.Leash)
                       ?? Found($"^, (left|right) hand: dragging {whom} by the tail$", _ => Touch.Tail)
                       ?? Found($"^, (left|right) hand: on {whom}, (?<part>.+)$", f => f.Groups["part"].Value switch
                       {
                           "Hand L" or "Hand R" => Touch.Hand,
                           "Left ear" or "Right ear" => Touch.Ears,
                           "Tail" => Touch.Tail,
                           "Hair" => Touch.Hair,
                           "Belly" => Touch.Poke,
                           _ => null,
                       }),
            _ => null,
        };
    }

    /// <summary>It began a new log, so what was going on is told again from the start.</summary>
    public bool Restarted;

    /// <summary>What's new since last time. Its log is written about once a second.</summary>
    public Touched[] Update(float dt)
    {
        if ((read -= dt) > 0) return [];
        read = 0.25f;
        try
        {
            if ((look -= 0.25f) <= 0)
            {
                look = 3f;
                var newest = Directory.Exists(folder) ? Directory.GetFiles(folder, "session-*.log").Max(StringComparer.Ordinal) : null;
                if (newest == null) return [];
                if (newest != file)
                {
                    Restarted = true;
                    // What was there before she started listening is old news.
                    at = file.Length == 0 ? new FileInfo(newest).Length : 0;
                    file = newest;
                    rest = string.Empty;
                }
            }
            if (file.Length == 0) return [];
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= at) { at = Math.Min(at, stream.Length); return []; }
            // Far behind? Then only the latest bit.
            if (stream.Length - at > 65536) { at = stream.Length - 65536; rest = string.Empty; }
            stream.Position = at;
            var bytes = new byte[stream.Length - at];
            var got = stream.ReadAtLeast(bytes, bytes.Length, false);
            at += got;
            var text = rest + Encoding.UTF8.GetString(bytes, 0, got);
            var end = text.LastIndexOf('\n');
            rest = text[(end + 1)..];
            return end < 0 ? [] : [.. text[..end].Split('\n').Select(l => Parse(l.TrimEnd('\r'))).OfType<Touched>()];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
