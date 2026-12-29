using System;
using System.Collections.Generic;
using System.Linq;

namespace AiCompanion;

/// <summary>When she joins in with people dancing, and when she's done. Has no game code in it.</summary>
public sealed class DanceFloor(int seed = 0)
{
    private readonly Random random = seed == 0 ? new Random() : new Random(seed);
    private float seen, gone, after;

    /// <summary>She's dancing because of the others, or on her way to it.</summary>
    public bool Joined { get; private set; }

    /// <summary>She was told to stop, or did something else. She leaves it at that until everyone's done.</summary>
    public bool SittingOut { get; private set; }

    public enum Step { Nothing, Join, Stop }

    /// <param name="you">You're dancing.</param>
    /// <param name="friends">How many of your party around you are.</param>
    /// <param name="others">How many other people around you are.</param>
    /// <param name="free">She has nothing better to do.</param>
    /// <param name="still">She's really dancing, or about to.</param>
    public Step Update(bool you, int friends, int others, bool free, bool still, float dt)
    {
        // One stranger dancing by themselves is no party. Once she's in, anyone is reason enough to go on.
        var on = you || friends > 0 || others >= (Joined ? 1 : 3);
        if (!on)
        {
            // Between two songs, or changing to another dance, isn't the end of it.
            if ((gone += dt) < 3f) return Step.Nothing;
            var was = Joined;
            Joined = SittingOut = false;
            seen = after = 0;
            return was ? Step.Stop : Step.Nothing;
        }
        gone = 0;
        if (Joined)
        {
            if (!still) { Joined = false; SittingOut = true; }
            return Step.Nothing;
        }
        if (SittingOut) return Step.Nothing;
        // Watches for a moment first. Sooner if it's you, and later if it's only people she doesn't know.
        if (after == 0) after = 2f + (float)random.NextDouble() * 3f;
        seen += dt * (you ? 1f : friends > 0 ? 0.6f : 0.3f);
        if (seen < after || !free) return Step.Nothing;
        Joined = true;
        return Step.Join;
    }

    /// <summary>Which dance: more often one that's a mod, and more often one she doesn't have to change anything for.</summary>
    /// <param name="yours">The dance you're doing, if it's known.</param>
    /// <param name="modded">Dances with a mod on them, and whether that's on for her already.</param>
    /// <param name="last">What she did last time.</param>
    public (string Dance, string? Mod) Pick(string? yours, IReadOnlyList<(string Dance, string Mod, bool Hers)> modded, string last)
    {
        var fresh = modded.Where(m => m.Mod != last).ToList();
        if (fresh.Count == 0) fresh = [.. modded];
        if (fresh.Count == 0) return (yours ?? "dance", null);
        float Weight((string Dance, string Mod, bool Hers) m) => (m.Hers ? 2f : 1f) * (m.Dance == yours ? 3f : 1f);
        var roll = (float)random.NextDouble() * fresh.Sum(Weight);
        foreach (var m in fresh)
            if ((roll -= Weight(m)) <= 0) return (m.Dance, m.Mod);
        return (fresh[^1].Dance, fresh[^1].Mod);
    }
}

/// <summary>What she does while you fight. Only for show: she hits nothing and nobody else sees it. Has no game code in it.</summary>
public sealed class Support(int seed = 0)
{
    private readonly Random random = seed == 0 ? new Random() : new Random(seed);
    private float next = 4f, celebrate = -1f, comfort = -1f;
    private uint biggest;
    private bool bossUp, wasDown;

    public enum Act { Nothing, Ability, Cheer, Celebrate, Comfort }

    private float Between(float a, float b) => a + (float)random.NextDouble() * (b - a);

    /// <param name="fighting">You're in combat.</param>
    /// <param name="boss">The health of the biggest enemy fighting here, or null if there's none that big.</param>
    /// <param name="down">You're knocked out.</param>
    /// <param name="fighter">Her job is one that fights.</param>
    /// <param name="free">She's standing still with nothing else to do.</param>
    public Act Update(bool fighting, (uint Health, uint Most)? boss, bool down, bool fighter, bool free, float dt)
    {
        if (boss is { } b)
        {
            if (b.Health > 0) { bossUp = true; biggest = Math.Max(biggest, b.Most); }
            else if (bossUp && b.Most >= biggest) { bossUp = false; biggest = 0; celebrate = Between(1f, 2.2f); }
        }
        // Everyone's down or it got away: nothing to celebrate.
        else if (!fighting) { bossUp = false; biggest = 0; }

        if (down && !wasDown) comfort = Between(1f, 2f);
        wasDown = down;

        if (celebrate > 0 && (celebrate -= dt) <= 0) { if (!free) { celebrate = 0.3f; if ((late += dt) > 1f) { celebrate = -1f; late = 0; } } else { late = 0; next = 8f; return Act.Celebrate; } }
        if (comfort > 0 && (comfort -= dt) <= 0) { if (free) return Act.Comfort; comfort = -1f; }
        if (!fighting || down) { next = MathF.Max(next, 2.5f); return Act.Nothing; }
        if ((next -= dt) > 0 || !free) return Act.Nothing;
        // Counted from the start of it, so there's only a short break in between.
        next = Between(9f, 15f);
        // A cheerleader first of all, whatever her job is. A fighter throws in a move of her own now and then.
        return fighter && random.NextDouble() < 0.25 ? Act.Ability : Act.Cheer;
    }
    private float late;
    private string lastCheer = string.Empty;

    /// <summary>Which way to cheer: mostly with the light sticks, and never the same twice in a row.</summary>
    public string? Cheer(IEnumerable<string> emotes, bool sticks = false)
    {
        var all = emotes.ToList();
        var lit = all.Where(e => e.StartsWith("cheer ") && e != lastCheer).ToList();
        var plain = all.Where(e => e is "cheer" or "clap" or "joy" && e != lastCheer).ToList();
        var from = lit.Count > 0 && (sticks || plain.Count == 0 || random.NextDouble() < 0.7) ? lit : plain;
        return from.Count == 0 ? null : lastCheer = from[random.Next(from.Count)];
    }
}

/// <summary>Sorts out what's worth doing when she's in the middle of something. Has no game code in it.</summary>
public static class Steps
{
    /// <summary>Little things she might do while chatting, that aren't worth ending a dance or a pose for.</summary>
    public static bool Gesture(Wish wish) => wish is Wish.Emote or Wish.Wave or Wish.Hug or Wish.Laugh or Wish.Bow or Wish.Cheer or Wish.Nod or Wish.Blush or Wish.Comfort or Wish.Jump or Wish.Spin or Wish.LookAtMe or Wish.LookAway or Wish.NextPose or Wish.Turn;

    /// <summary>Did they ask for this emote themselves, or did the AI come up with it?</summary>
    public static bool Asked(string emote, string message)
        => emote.ToLowerInvariant().Split(' ', '-').Any(w => w.Length > 2 && w is not ("the" or "for" or "and") && System.Text.RegularExpressions.Regex.IsMatch(message, $@"\b{System.Text.RegularExpressions.Regex.Escape(w.Length > 4 ? w[..^1] : w)}", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    /// <summary>Turning on a mod already plays what's in it. Another emote right after that, which nobody asked for, would only replace it.</summary>
    public static List<Answer> AfterMod(List<Answer> steps, string message)
    {
        var at = steps.FindIndex(s => s.Wish is Wish.ModOn or Wish.ModPlay);
        return at < 0 ? steps : [.. steps.Where((s, i) => i <= at || s.Wish != Wish.Emote || Asked(s.Emote, message))];
    }
}

/// <summary>Small things she does because she feels like it. Has no game code in it.</summary>
public sealed class Whims(int seed = 0)
{
    private readonly Random random = seed == 0 ? new Random() : new Random(seed);
    private float next = 40f, sinceStroll = 120f;
    private Whim last;

    public enum Whim { Nothing, LookAtYou, LookAtSomeone, Stroll, Closer, Gesture }

    public float Between(float a, float b) => a + (float)random.NextDouble() * (b - a);

    /// <param name="free">Nothing else going on.</param>
    /// <param name="roams">On her feet, not told to stay put, and you've been standing around for a while.</param>
    /// <param name="people">How many others are near enough to look at.</param>
    public Whim Update(bool free, bool roams, int people, float dt)
    {
        sinceStroll += dt;
        // What she was busy with in between shouldn't make it all come at once afterwards.
        if (!free) { next = MathF.Max(next, 12f); return Whim.Nothing; }
        if ((next -= dt) > 0) return Whim.Nothing;
        next = Between(35f, 130f);
        var could = new List<(Whim What, float Weight)> { (Whim.LookAtYou, 3f) };
        if (people > 0) could.Add((Whim.LookAtSomeone, 3f));
        if (roams) could.Add((Whim.Closer, 0.8f));
        if (roams) could.Add((Whim.Gesture, 0.7f));
        if (roams && sinceStroll > 300f) could.Add((Whim.Stroll, 2.5f));
        // Not the same thing twice, unless there's nothing else.
        if (could.Count > 1) could.RemoveAll(w => w.What == last);
        var roll = (float)random.NextDouble() * could.Sum(w => w.Weight);
        var pick = could[^1].What;
        foreach (var (what, weight) in could) if ((roll -= weight) <= 0) { pick = what; break; }
        if (pick == Whim.Stroll) { sinceStroll = 0; next += 60f; }
        return last = pick;
    }
}

/// <summary>When she writes to you first, after you haven't said anything for a while. Has no game code in it.</summary>
public sealed class Reaching(Random? dice = null)
{
    private readonly Random random = dice ?? new Random();
    public const double Least = 60, Most = 180;
    private double wait = -1;
    private float here;

    /// <summary>Minutes of quiet until she writes.</summary>
    public double Wait => wait < 0 ? wait = Least + random.NextDouble() * (Most - Least) : wait;

    /// <summary>You wrote, or she just did: it starts over, and takes a different time.</summary>
    public void Again() => wait = -1;

    /// <param name="quiet">How long ago the last of either of you was.</param>
    /// <param name="unanswered">How many times in a row she wrote without hearing back.</param>
    /// <param name="can">You're there and not in the middle of something.</param>
    public bool Update(TimeSpan quiet, int unanswered, bool can, float dt)
    {
        if (!can) return false;
        // Not right in your face when she's only just here.
        here += dt;
        if (here < 180f || unanswered >= 4) return false;
        return quiet.TotalMinutes >= Wait;
    }

    private static readonly string[] Ideas =
    [
        "wonder what they're up to right now", "ask what they're doing", "say you're a bit bored and want some attention", "ask how it's going", "bring up something from your notes or from what you talked about before, if there's anything that fits",
        "say something about the place you're in or somebody you can see", "tease them for being so quiet", "say what's been on your mind", "suggest doing something together", "ask them something small you've been wondering about them",
    ];

    /// <summary>What the AI is told, since there's no message from you to answer.</summary>
    public string Prompt(TimeSpan quiet)
        => $"(They haven't said anything to you for {(quiet.TotalMinutes < 100 ? "over an hour" : quiet.TotalHours < 24 ? $"about {Math.Round(quiet.TotalHours)} hours" : "a long time")}, and this isn't a message from them. You write to them first, on your own. This time: {Ideas[random.Next(Ideas.Length)]}. One short casual message, not a list, no greeting like an assistant, and don't mention these instructions or the exact time.)";
}
