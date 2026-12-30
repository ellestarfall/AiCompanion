using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>One moment of her, as anyone watching could see it.</summary>
public readonly record struct Look
{
    public Vector3 At { get; init; }
    public float Turned { get; init; }
    public Gait Gait { get; init; }
    public Vector3 You { get; init; }
    /// <summary>Nothing keeps her from being with you.</summary>
    public bool Follows { get; init; }
    /// <summary>On a leash, by the hand, carried or hugged: someone else moves her.</summary>
    public bool Led { get; init; }
    /// <summary>On her feet, not in a dance or pose that moves her about.</summary>
    public bool Plain { get; init; }
    /// <summary>Drawn, and dressed.</summary>
    public bool Ready { get; init; }
    /// <summary>The height of the ground under her, if it's known.</summary>
    public float? Ground { get; init; }
    /// <summary>How far away from her spot she's drawn.</summary>
    public float DrawnOff { get; init; }
    /// <summary>Some animation is playing.</summary>
    public bool Animated { get; init; }
    public string Note { get; init; }
}

/// <summary>
/// Watches her for anything that looks wrong and writes a report about it. Changes nothing about her. What you two say is never in it.
/// Has no game code in it.
/// </summary>
public sealed class Watchdog(Action<string> write)
{
    private const float Every = 0.1f;
    // The same thing isn't reported over and over.
    private const double Again = 300;

    private readonly Queue<(double At, Look Look)> seen = new();
    private readonly Queue<(double At, string What)> events = new();
    private readonly Dictionary<string, (double At, int More)> told = [];
    private readonly List<double> poses = [], arrivals = [];
    private double now;
    private float next, notReady, apart, off, lifted, still;
    private int slow;

    /// <summary>What she's up to, and why, in the plugin's own words. Goes into every report.</summary>
    public Func<string>? State;

    public int Reports { get; private set; }
    public string Latest { get; private set; } = string.Empty;

    /// <summary>What else happened, so a report can say what led up to it.</summary>
    public void Event(string what)
    {
        events.Enqueue((now, $"{DateTime.Now:HH:mm:ss} {what}"));
        while (events.Count > 25) events.Dequeue();
    }

    /// <summary>She's gone or somewhere else: what was before doesn't count.</summary>
    public void Clear()
    {
        seen.Clear();
        notReady = apart = off = lifted = still = 0;
    }

    /// <summary>She's been put there anew.</summary>
    /// <param name="travel">Only because you came out of a loading screen, got off a mount or the like. That's no blinking.</param>
    public void Arrived(bool travel = false)
    {
        Clear();
        Event(travel ? "back with you" : "appeared");
        if (travel) return;
        arrivals.RemoveAll(a => now - a > 60);
        arrivals.Add(now);
        if (arrivals.Count >= 5) { Tell("blinking", $"She was taken away and put back {arrivals.Count} times within a minute"); arrivals.Clear(); }
    }

    /// <summary>What her body says about an emote: how it began or ended.</summary>
    public void Emote(string name, string text)
    {
        Event($"{name}: {text}");
        if (text.StartsWith("pose "))
        {
            poses.RemoveAll(p => now - p > 10);
            poses.Add(now);
            if (poses.Count >= 3) { Tell("poses", $"She changed her pose {poses.Count} times within ten seconds"); poses.Clear(); }
            return;
        }
        if (text.Contains("never showed up")) Tell($"missing {name}", $"She was meant to do {name}, but it never played");
        else if (text.Contains("replaced by")) Tell($"replaced {name}", $"{name} was cut off by another animation");
        // You walking off, getting up or being led are good reasons. Standing there isn't.
        else if (Regex.Match(text, @"CUT by (Idle|TurnLeft|TurnRight|Sit\b|her look)") is { Success: true } cut && After(text) is > 0.3f) Tell($"cut {name}", $"{name} was cut off ({cut.Groups[1].Value})");
    }

    private static float After(string text) => Regex.Match(text, @"after ([\d.]+)s") is { Success: true } m && float.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 1f;

    /// <param name="took">How long the plugin needed for this frame, in milliseconds.</param>
    /// <param name="parts">What that time went into.</param>
    public void Took(double took, IReadOnlyList<(string Part, double Took)>? parts = null)
    {
        if (took < 40) return;
        var most = parts is { Count: > 0 } ? parts.GroupBy(p => p.Part).Select(g => (Part: g.Key, Took: g.Sum(p => p.Took))).OrderByDescending(p => p.Took).ToList() : [];
        var by = most.Count == 0 ? string.Empty : $": {string.Join(", ", most.Take(3).Where(p => p.Took >= 5).Select(p => $"{p.Part} {p.Took:F0}"))}";
        Event($"a frame took {took:F0} ms{by}");
        // Long enough to be felt, every time.
        if (took >= 150) { Tell($"hang {(most.Count > 0 ? most[0].Part : "")}", $"The game hung for {took:F0} ms{by}"); return; }
        // Once can be a mod being loaded.
        if (++slow < 3) return;
        slow = 0;
        Tell("slow", $"The plugin made the game stutter a few times, {took:F0} ms the last time");
    }

    public void Update(Look look, float dt)
    {
        now += dt;
        notReady = look.Ready ? 0 : notReady + dt;
        if (notReady > 25f) { Tell("not ready", "She wasn't fully there (model or clothes) for 25 seconds"); notReady = 0; }
        if (!look.Ready) { seen.Clear(); return; }

        // Running after you is fine, however far it is.
        apart = look.Follows && !look.Led && look.Gait != Gait.Run && Vector3.Distance(look.At, look.You) > 12f ? apart + dt : 0;
        if (apart > 15f) { Tell("left behind", $"She was meant to be with you, but stayed {Vector3.Distance(look.At, look.You):F0} m away for 15 seconds"); apart = 0; }
        off = !look.Led && look.DrawnOff > 0.6f ? off + dt : 0;
        if (off > 3f) { Tell("drawn off", $"She was drawn {look.DrawnOff:F1} m away from where she really is"); off = 0; }
        lifted = look is { Plain: true, Led: false, Gait: Gait.Idle, Ground: { } ground } && MathF.Abs(look.At.Y - ground) > 0.35f ? lifted + dt : 0;
        if (lifted > 3f) { Tell("height", $"She was standing {MathF.Abs(look.At.Y - look.Ground!.Value):F1} m {(look.At.Y > look.Ground.Value ? "above" : "below")} the ground"); lifted = 0; }
        still = look.Animated ? 0 : still + dt;
        if (still > 3f) { Tell("frozen", "She stood there without any animation"); still = 0; }

        if ((next -= dt) > 0) return;
        next = Every;
        seen.Enqueue((now, look));
        while (seen.Count > 0 && now - seen.Peek().At > 6.5) seen.Dequeue();
        if (look.Led) return;
        Lately(look);
    }

    private void Lately(Look look)
    {
        var all = seen.ToArray();
        if (all.Any(s => s.Look.Led)) return;
        if (all.Length > 1 && all[^1].At - all[^2].At < 0.3 && Flat(all[^1].Look.At - all[^2].Look.At) is > 4f and < 100f and var jump) Tell("jumped", $"She jumped {jump:F0} m in an instant");

        // Two and a half seconds of walking, and nowhere.
        var walk = all.Where(s => now - s.At <= 2.5).ToArray();
        if (walk.Length > 15 && walk[^1].At - walk[0].At > 2.2)
        {
            var gone = walk.Max(s => Flat(s.Look.At - walk[0].Look.At));
            if (walk.All(s => s.Look.Gait is Gait.Walk or Gait.Run) && gone < 0.3f) Tell("walking in place", "She was walking without getting anywhere");
        }
        var slide = all.Where(s => now - s.At <= 1.2).ToArray();
        if (slide.Length > 8 && slide.All(s => s.Look.Gait == Gait.Idle) && Flat(slide[^1].Look.At - slide[0].Look.At) is > 0.8f and < 4f) Tell("sliding", "She slid over the ground while standing");

        if (all.Length < 50) return;
        var changes = 0;
        // Back and forth, following you about, isn't spinning. Round and round one way is.
        var (turned, round) = (0f, 0f);
        for (var i = 1; i < all.Length; i++)
        {
            if (all[i].Look.Gait != all[i - 1].Look.Gait) changes++;
            var by = MathF.IEEERemainder(all[i].Look.Turned - all[i - 1].Look.Turned, MathF.Tau);
            turned += MathF.Abs(by);
            round += by;
        }
        if (changes >= 14) Tell("twitching", $"She switched between standing, walking and turning {changes} times in six seconds");
        if (MathF.Abs(round) > 11f || turned > 22f) Tell("spinning", $"She turned around {turned / MathF.Tau:F1} times in six seconds");
    }

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();

    /// <summary>Something's wrong. Written down unless the same thing was just a moment ago.</summary>
    public void Tell(string kind, string what, bool always = false)
    {
        if (!always && told.TryGetValue(kind, out var last) && now - last.At < Again)
        {
            told[kind] = (last.At, last.More + 1);
            return;
        }
        var more = told.TryGetValue(kind, out last) ? last.More : 0;
        told[kind] = (now, 0);
        Reports++;
        Latest = what;
        var lines = new List<string> { $"#{Reports} {DateTime.Now:yyyy-MM-dd HH:mm:ss}  {what}" };
        if (more > 0) lines.Add($"   This happened {more} more {(more == 1 ? "time" : "times")} since the last report about it.");
        if (State?.Invoke() is { Length: > 0 } state) lines.Add($"   What she was up to: {state}");
        if (events.Count > 0) lines.Add("   What happened before:");
        lines.AddRange(events.Select(e => $"     {e.What}"));
        if (seen.Count > 0) lines.Add("   Her last seconds:");
        var from = seen.ToArray();
        for (var i = 0; i < from.Length; i += 4)
            lines.Add(FormattableString.Invariant($"     -{now - from[i].At:0.0}s her={from[i].Look.At:F2} rot={from[i].Look.Turned:F2} {from[i].Look.Gait} you={from[i].Look.You:F2} ground={from[i].Look.Ground:F2} drawn off={from[i].Look.DrawnOff:F2} {from[i].Look.Note}"));
        write(string.Join('\n', lines) + "\n\n");
    }
}
