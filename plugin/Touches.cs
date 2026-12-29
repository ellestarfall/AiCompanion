using System;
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
