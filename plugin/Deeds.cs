using System;
using System.Collections.Generic;
using System.Linq;

namespace AiCompanion;

/// <summary>What she really did, and what didn't work. She's told this, so she talks about what happened and not about what she meant to do. Has no game code in it.</summary>
public sealed class Deeds
{
    public enum How { Waiting, Doing, Done, Failed, Dropped }

    public sealed class Deed
    {
        public string What { get; set; } = string.Empty;
        public How How { get; set; }
        public string Why { get; set; } = string.Empty;
        public DateTime When { get; set; }
    }

    /// <summary>Oldest first. Kept over a reload.</summary>
    public List<Deed> All { get; private set; } = [];

    /// <summary>One is over: whether it worked, or not.</summary>
    public Action<Deed>? Ended;

    public Deed? Current => All.LastOrDefault(d => d.How == How.Doing);

    /// <summary>She's been told to do these. Whatever was still waiting is off.</summary>
    public void Plan(IEnumerable<string> what, bool more = false, DateTime? now = null)
    {
        if (!more) foreach (var d in All.Where(d => d.How == How.Waiting)) (d.How, d.Why) = (How.Dropped, "they wanted something else first");
        foreach (var w in what.Where(w => w.Length > 0)) Add(w, How.Waiting, now);
    }

    public void Start(string what, DateTime? now = null)
    {
        if (what.Length == 0) return;
        if (Current is { } before) before.How = How.Done;
        if (All.FirstOrDefault(d => d.How == How.Waiting && d.What == what) is { } planned) (planned.How, planned.When) = (How.Doing, now ?? DateTime.UtcNow);
        else Add(what, How.Doing, now);
    }

    /// <summary>What she's doing worked, or not.</summary>
    public void End(bool worked, string why = "")
    {
        if (Current is not { } d) return;
        (d.How, d.Why) = (worked ? How.Done : How.Failed, why);
        Ended?.Invoke(d);
    }

    /// <summary>It was called off. Nobody's fault, so it isn't a failure.</summary>
    public void Drop(string why) { if (Current is { } d) (d.How, d.Why) = (How.Dropped, why); }

    /// <summary>Something went wrong. That's about what she's doing, or what she just did.</summary>
    public void Fail(string why, DateTime? now = null)
    {
        var time = now ?? DateTime.UtcNow;
        var d = Current ?? All.LastOrDefault(x => x.How is How.Done or How.Failed && time - x.When < TimeSpan.FromSeconds(12));
        if (d == null) { Add("what they asked", How.Failed, now); d = All[^1]; }
        (d.How, d.Why) = (How.Failed, why);
        Ended?.Invoke(d);
    }

    /// <summary>She said she'd do it, but there's no such thing.</summary>
    public void Never(string what, string why, DateTime? now = null) { Add(what, How.Failed, now); All[^1].Why = why; }

    public void Clear() => All.Clear();
    public void Load(List<Deed>? saved)
    {
        All = [.. saved ?? []];
        foreach (var d in All.Where(d => d.How is How.Waiting or How.Doing)) d.How = How.Done;
    }

    private void Add(string what, How how, DateTime? now)
    {
        All.Add(new Deed { What = what, How = how, When = now ?? DateTime.UtcNow });
        if (All.Count > 40) All.RemoveAt(0);
    }

    public string Told(DateTime? now = null)
    {
        var time = now ?? DateTime.UtcNow;
        var fresh = All.Where(d => time - d.When < TimeSpan.FromMinutes(20)).TakeLast(7).ToList();
        if (fresh.Count == 0) return string.Empty;
        return $" What you really did last, oldest first, and this is certain: {string.Join("; ", fresh.Select(d => $"\"{d.What}\" {d.How switch { How.Done => $"worked, {Recall.Ago(time - d.When)}", How.Doing => "is what you're doing now", How.Waiting => "comes next", How.Dropped => $"didn't happen, because {d.Why}", _ => $"DIDN'T work{(d.Why.Length > 0 ? $": {d.Why.TrimEnd('.')}" : string.Empty)}" }}"))}. Nothing else happened, so don't claim it did.";
    }

    /// <summary>A step in words, the way the AI puts them.</summary>
    /// <param name="called">What to call somebody.</param>
    public static string Word(Answer a, Func<string, string> called)
    {
        var at = a.At.Length > 0 ? $" at {called(a.At)}" : string.Empty;
        return a.Wish switch
        {
            Wish.None => string.Empty,
            Wish.Emote => $"do {a.Emote}{at}",
            Wish.Go when a.At.Length > 0 => $"go to {called(a.At)}",
            Wish.Go => a.Where == Spot.Closer ? "come closer" : a.Where is Spot.Left or Spot.Right or Spot.Front or Spot.Behind ? $"stand {a.Where.ToString().ToLowerInvariant()} of them" : "come here",
            Wish.Floor when a.Near => "go to the middle of the circle", Wish.Floor => "move to a better spot to dance", Wish.Back => "go back to your spot", Wish.Follow => "follow them", Wish.Wait => "stay put", Wish.Sit => "sit down", Wish.GetUp => "stand up", Wish.Seat => "sit on a seat", Wish.Wander => "walk around on your own",
            Wish.ModOn => $"turn on the {a.Emote} mod", Wish.ModOff => $"turn off the {a.Emote} mod", Wish.ModPlay => $"play the {a.Emote} mod",
            Wish.Undress => $"take off your {Clothing(a.Worn)}", Wish.Dress => $"put your {Clothing(a.Worn)} back on", Wish.Outfit => a.Emote.Length > 0 ? $"change into {a.Emote}" : "change outfit",
            Wish.Leash => a.Other ? "take the leash off them" : "put them on the leash",
            Wish.Place => $"go {a.Worn} {a.At}".Replace("  ", " "), Wish.NextPose => "change pose", Wish.Nudge when a.At.Length > 0 => $"step closer to {called(a.At)}", Wish.Nudge => "move a little", Wish.Turn => "turn", Wish.LookAtMe => "look at them", Wish.LookAway => "turn around", Wish.SameWay => "look the same way", Wish.Party => a.Other ? "leave the party" : "join the party",
            Wish.Target when a.Other => "stop looking at them", Wish.Target => a.At.Length > 0 ? $"turn towards {called(a.At)}" : "turn towards them", Wish.Pace => a.Jog ? "run normally" : "only walk", Wish.Keep => "follow at another distance",
            _ => a.Wish.ToString().ToLowerInvariant(),
        };
    }

    private static string Clothing(string places) => places.Length == 0 ? "clothes" : string.Join(" and ", places.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Clothes.Called).Distinct());
}
