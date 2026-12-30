using System;
using System.Collections.Generic;
using System.Linq;

namespace AiCompanion;

/// <summary>How close somebody is to you two.</summary>
public enum Tie { Stranger, Known, Friend, Party }

/// <summary>
/// Why she does something by herself. How often she looks up is a matter of time, but what she does then comes from what's going on:
/// somebody talks, a friend turns up, nothing happens for a while. Has no game code in it.
/// </summary>
public sealed class Reasons(int seed = 0)
{
    private readonly Random random = seed == 0 ? new Random() : new Random(seed);

    /// <summary>From submissive (0) to dominant (100). Whoever follows watches you and stays close, whoever leads does as she likes.</summary>
    public int Lead { get; set; } = 50;

    public enum Whim { Nothing, LookAtYou, LookAtSomeone, Greet, Stroll, Closer, Gesture, Visit, Explore, Rest, Dance }

    /// <param name="Doing">In the middle of an emote.</param>
    public readonly record struct Person(ulong Id, Tie Tie, bool Doing);

    /// <param name="Free">Nothing else going on.</param>
    /// <param name="Roams">On her feet, not told to stay put, and you're standing around.</param>
    /// <param name="Away">You're away from the keyboard.</param>
    /// <param name="Bad">Rain, snow or the like.</param>
    /// <param name="Ignored">For how many seconds you haven't paid her any attention: no word, no emote, not targeted.</param>
    /// <param name="Things">There's something around worth a closer look.</param>
    /// <param name="Seats">There's somewhere to sit.</param>
    public readonly record struct Around(bool Free, bool Roams, bool Away, bool Bad, bool Late, IReadOnlyList<Person> Near, float Ignored = 0, bool Things = false, bool Seats = false);

    /// <param name="Mood">For a gesture: greet, cold, tired or bored.</param>
    public readonly record struct Act(Whim What, ulong Who, string Why, string Mood = "");
    private static readonly Act None = new(Whim.Nothing, 0, string.Empty);

    private double now = 1000, talked = -1000, spoken = -1000, happened = 1000, check = 1008;
    private ulong speaker, arrived;
    private double came = -1000;
    private Tie cameAs;
    private readonly Dictionary<Whim, double> last = [];
    private readonly HashSet<ulong> watched = [];
    private double strollAfter = 420, gestureAfter = 150;

    public float Between(float a, float b) => a + (float)random.NextDouble() * (b - a);

    /// <summary>You said something to her, or she to you.</summary>
    public void Talked() => talked = happened = now;

    /// <summary>Somebody near said something out loud or in the party.</summary>
    public void Heard(ulong who) => (speaker, spoken, happened) = (who, now, now);

    /// <summary>Somebody you know turned up.</summary>
    public void Arrived(ulong who, Tie tie) => (arrived, came, cameAs, happened) = (who, now, tie, now);

    /// <summary>Anything else worth looking up for: another place, a fight, a change of weather.</summary>
    public void Happened() => happened = now;

    /// <summary>You two are in the middle of talking.</summary>
    public bool Talking => now - talked < 60;
    /// <summary>People around are talking.</summary>
    public bool Lively => now - spoken < 45;
    /// <summary>For how many seconds nothing has happened.</summary>
    public double Bored => now - happened;

    private bool Since(Whim what, double seconds) => now - last.GetValueOrDefault(what, -10000) > seconds;

    public Act Update(Around a, float dt)
    {
        now += dt;
        if (!a.Free) { check = Math.Max(check, now + 4); return None; }
        if (now < check) return None;
        check = now + Between(4f, 9f);
        var act = Pick(a);
        if (act.What == Whim.Nothing) return act;
        last[act.What] = now;
        if (act.What == Whim.Stroll) { strollAfter = Between(360f, 720f); check = now + 60; }
        if (act.What == Whim.Gesture) gestureAfter = Between(150f, 330f);
        return act;
    }

    private Act Pick(Around a)
    {
        // A friend turned up: that comes first, whatever's being talked about.
        if (now - came < 25 && a.Near.Any(p => p.Id == arrived))
        {
            came = -1000;
            return cameAs >= Tie.Friend && a.Roams && !Talking && Since(Whim.Greet, 60) ? new(Whim.Greet, arrived, "a friend just turned up", "greet") : new(Whim.LookAtSomeone, arrived, "someone you know just turned up");
        }
        // Whoever talks gets looked at. In a talk with you, that's you.
        if (now - talked < 60) return Since(Whim.LookAtYou, 25) ? new(Whim.LookAtYou, 0, "you're talking with them") : None;
        if (now - spoken < 7 && a.Near.Any(p => p.Id == speaker)) return Since(Whim.LookAtSomeone, 6) ? new(Whim.LookAtSomeone, speaker, "they were saying something") : None;
        // In the middle of other people's talk she listens. No strolling off, no yawning.
        if (Lively) return None;
        // Something to see. Once each.
        foreach (var p in a.Near.Where(p => !p.Doing)) watched.Remove(p.Id);
        if (a.Near.Where(p => p.Doing && !watched.Contains(p.Id)).OrderByDescending(p => p.Tie).FirstOrDefault() is { Id: not 0 } busy && (busy.Tie >= Tie.Known || Bored > 60) && Since(Whim.LookAtSomeone, 20))
        {
            watched.Add(busy.Id);
            return new(Whim.LookAtSomeone, busy.Id, "they're doing something worth watching");
        }
        if (a.Roams && a.Bad && Bored > 40 && Since(Whim.Gesture, gestureAfter * 1.5)) return new(Whim.Gesture, 0, "the weather's bad", "cold");
        if (Bored < 75) return None;

        var could = new List<(Act Act, float Weight)>();
        void Could(Whim what, double after, float weight, ulong who, string why, string mood = "") { if (Since(what, after)) could.Add((new Act(what, who, why, mood), weight)); }
        var friends = a.Near.Where(p => p.Tie >= Tie.Known).ToList();
        // People you know are more interesting than strangers. Those are only for when there's nobody else and it's been quiet for long.
        var look = friends.Count > 0 ? friends[random.Next(friends.Count)] : Bored > 180 && a.Near.Count > 0 ? a.Near[random.Next(a.Near.Count)] : default;
        if (look.Id != 0) Could(Whim.LookAtSomeone, 45, friends.Count > 0 ? 3f : 1.5f, look.Id, "it's quiet, so you look around");
        Could(Whim.LookAtYou, 75 / Bearing.Watches(Lead), (a.Away ? 1f : 3f) * Bearing.Watches(Lead), 0, a.Away ? "they've been away for a while" : "it's quiet, and you like looking at them");
        if (a.Roams)
        {
            Could(Whim.Gesture, gestureAfter, 2f, 0, a.Late ? "it's late" : a.Away ? "they're away and nothing's happening" : "nothing's happening", a.Late ? "tired" : "bored");
            Could(Whim.Closer, 600 / Bearing.Clings(Lead), (a.Away ? 0.3f : 1f) * Bearing.Clings(Lead), 0, Bearing.Leads(Lead) ? "it's quiet and you want them to notice you" : "it's quiet and you want to be closer");
            // With friends around she stays, and so she does if it's only been a minute.
            if (friends.Count(p => p.Tie >= Tie.Friend) == 0 && Bored > (a.Away ? 150 : 300)) Could(Whim.Stroll, strollAfter / Bearing.Roams(Lead), (a.Away ? 4f : 2f) * Bearing.Roams(Lead), 0, a.Away ? "they've been away for a while and you got restless" : "you were bored");
        }
        // Nobody's minding her, so she finds herself something to do. Not one thing right after the other.
        if (a.Roams && a.Ignored > Bearing.Waits(Lead) && Bored > 90 && Since(Whim.Visit, 200 / Bearing.Roams(Lead)) && Since(Whim.Explore, 200 / Bearing.Roams(Lead)) && Since(Whim.Rest, 240) && Since(Whim.Dance, 300))
        {
            var pals = a.Near.Where(p => p.Tie >= Tie.Friend && !p.Doing).ToList();
            if (pals.Count > 0) Could(Whim.Visit, 420 / Bearing.Roams(Lead), 4f * Bearing.Roams(Lead), pals[random.Next(pals.Count)].Id, "they're busy, so you kept a friend of theirs company");
            if (a.Things) Could(Whim.Explore, 360 / Bearing.Roams(Lead), 3f * Bearing.Roams(Lead), 0, "nobody needed you, so you had a look around");
            if (!a.Bad) Could(Whim.Rest, Bearing.Follows(Lead) ? 500 : 900, Bearing.Follows(Lead) ? 4f : a.Seats ? 2.5f : 1.2f, 0, Bearing.Follows(Lead) ? "you like being at their feet when they're busy" : "you'd been standing around for ages");
            if (!a.Late && a.Near.Count < 12) Could(Whim.Dance, 1200, 1f, 0, "you were bored and nobody was looking");
        }
        if (could.Count == 0) return None;
        var roll = (float)random.NextDouble() * could.Sum(c => c.Weight);
        foreach (var (act, weight) in could) if ((roll -= weight) <= 0) return act;
        return could[^1].Act;
    }
}
