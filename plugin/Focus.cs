using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AiCompanion;

/// <summary>
/// The one place that knows what she's in the middle of. There's a main thing, like dancing with the others or sitting somewhere, and
/// short things that only interrupt it, like a hug. Once those are done she goes on with the main one. Has no game code in it.
/// </summary>
public sealed class Focus
{
    public enum What { Follow, Stay, Sit, Chair, Pose, Perform }

    /// <summary>
    /// Who wants something of her, from what can wait to what can't. Whatever's higher cuts in, and she goes back to the rest afterwards:
    /// her own little ideas, what she's in the middle of, your standing rules, other people at her, you at her, and what you tell her.
    /// </summary>
    public enum Layer { Own, Main, Rule, Social, You, Order }

    /// <summary>May this cut in on what's going on?</summary>
    /// <param name="running">What she's busy with, or null.</param>
    /// <param name="planted">She's playing dead, asleep or the like, because you said so. Only you get her out of that.</param>
    public static bool Cuts(Layer by, Layer? running, bool planted = false)
        => by == Layer.Order || !(planted && by < Layer.Order) && (running is not { } now || by > now);

    /// <param name="Name">The emote or mod she's keeping up.</param>
    /// <param name="You">Where you were.</param>
    /// <param name="Told">She was told to stay there, so it doesn't matter where you go.</param>
    /// <param name="Dance">It's a dance.</param>
    /// <param name="Ordered">You told her to, so it goes on whether anyone else does or not.</param>
    public readonly record struct Activity(What What, string Name, Vector3 At, float Facing, uint Zone, Vector3 You, bool Told = false, bool Dance = false, int Pose = 0, bool Ordered = false)
    {
        public bool Same(Activity other) => What == other.What && Pose == other.Pose && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);
        public override string ToString() => What switch { What.Follow => "with you", What.Stay => "staying put", What.Sit => "sitting", What.Chair => "in a chair", What.Pose => $"pose {Pose}{(Name.Length > 0 ? $" of {Name}" : string.Empty)}", _ => Name };
    }

    /// <summary>A spot she stands on without being told to stay there: she leaves it when you do.</summary>
    /// <param name="Look">What she looks at from there, or null for <paramref name="Facing"/>.</param>
    /// <param name="Leash">How far you can go before she comes along.</param>
    /// <param name="Quiet">She doesn't say anything if she can't get there.</param>
    public sealed record Spot(Vector3 You, Vector3? Look, float Facing, float Leash, bool Dance, bool Quiet) { public bool Arrived { get; set; } }

    /// <summary>What she's doing, apart from things that are over in a moment.</summary>
    public Activity Main { get; private set; }

    /// <summary>What she was doing before something came up. She goes back to it.</summary>
    public Activity? Paused { get; private set; }
    private bool samePlace;

    /// <summary>Where she was before she was sent off, for "go back to your spot".</summary>
    public Activity? Left { get; private set; }

    public Spot? Bound;

    /// <summary>How much what she's told to do changes what she's in the middle of.</summary>
    public enum Cut { Nothing, Break, Shift, New }

    private float quiet, waiting;

    /// <summary>Called while nothing else is going on: then what she's doing is the main thing.</summary>
    /// <returns>Whether it's something else than before.</returns>
    public bool Observe(Activity now)
    {
        if (Paused != null) return false;
        var other = !Main.Same(now);
        Main = now;
        return other;
    }

    /// <param name="lasts">Whether an emote goes on until she's told to stop.</param>
    public static Cut Sort(IEnumerable<Answer> steps, Func<string, bool> lasts)
    {
        var most = Cut.Nothing;
        foreach (var s in steps)
        {
            var one = s.Wish switch
            {
                Wish.None or Wish.Pace or Wish.Target or Wish.Party or Wish.ModOn or Wish.ModOff or Wish.ModPlay => Cut.Nothing,
                Wish.Undress or Wish.Dress or Wish.Outfit => Cut.Nothing,
                Wish.Place when s.Worn is Places.Look or Places.Name or Places.NameHers or Places.Forget => Cut.Nothing,
                Wish.Emote => lasts(s.Emote) ? Cut.New : Cut.Break,
                Wish.Jump or Wish.Spin or Wish.Wave or Wish.Hug or Wish.Laugh or Wish.Bow or Wish.Cheer or Wish.Nod or Wish.Blush or Wish.Comfort => Cut.Break,
                // Another place or direction, for the same thing.
                Wish.LookAtMe or Wish.LookAway or Wish.SameWay or Wish.Turn or Wish.Nudge or Wish.Floor => Cut.Shift,
                _ => Cut.New,
            };
            if (one > most) most = one;
        }
        return most;
    }

    /// <summary>Something comes up.</summary>
    /// <param name="party">People are dancing here. Then "come to my right" only means dancing somewhere else.</param>
    /// <param name="there">She's sent somewhere to dance there: "dance by the pond".</param>
    public void Interrupt(IReadOnlyList<Answer> steps, Func<string, bool> lasts, bool party, bool there = false)
    {
        var cut = Sort(steps, lasts);
        if (cut == Cut.Nothing) return;
        var was = Paused ?? Main;
        if (cut == Cut.New && party && was is { What: What.Perform, Dance: true } && steps.All(s => s is { Wish: Wish.Go, At.Length: 0, Sit: false } || Sort([s], lasts) < Cut.New)) cut = Cut.Shift;
        if (cut == Cut.New && there && was is { What: What.Perform, Dance: true } && steps.All(s => s is { Wish: Wish.Go or Wish.Place, Sit: false } && s.Worn is not Places.Sit || Sort([s], lasts) < Cut.New)) cut = Cut.Shift;
        // Sent off somewhere: that's the spot she'd go back to. Unless going back is the first thing, then it's the one from before.
        if (Paused == null && steps[0].Wish != Wish.Back && steps.Any(s => s.At.Length > 0 && s.Wish is Wish.Emote or Wish.Go or Wish.Place || s.Wish is Wish.Wander or Wish.Back or Wish.Nudge || s.Wish == Wish.Go && Main.What != What.Follow)) Left = Main;
        else if (Paused is { } paused && samePlace) Left = paused;
        quiet = waiting = 0;
        if (cut == Cut.New || was.What == What.Follow && !(Bound is { Arrived: true })) { Paused = null; return; }
        samePlace = cut == Cut.Break && (Paused == null || samePlace);
        Paused = was;
    }

    /// <summary>Called off: she was called, taken by the hand, or it isn't going on any more.</summary>
    public void Drop() { Paused = null; quiet = waiting = 0; }

    /// <summary>From before a reload.</summary>
    public void Load(Activity main, Activity? paused, Activity? left, Spot? bound) { (Main, Paused, Left, Bound) = (main, paused, left, bound); samePlace = true; }

    public void Clear() { Drop(); Main = default; Left = null; Bound = null; }

    /// <summary>What it takes to go on with what she was doing, once she's free again. Null as long as there's nothing to do.</summary>
    /// <param name="free">She's done with what came up.</param>
    /// <param name="party">The others are still dancing.</param>
    /// <param name="emote">Whether something she keeps up is an emote, rather than a mod.</param>
    public List<Answer>? Resume(Activity now, bool free, bool party, Func<string, bool> emote, float dt)
    {
        if (Paused is not { } was) return null;
        // Something never ended. Better to let it go than to stand around.
        if ((waiting += dt) > 90f || now.Zone != was.Zone || !was.Told && Flat(now.You - was.You) > 8f) { Drop(); return null; }
        if (!free) { quiet = 0; return null; }
        // A moment to breathe, the way anyone would.
        if ((quiet += dt) < 0.9f) return null;
        var place = samePlace;
        Drop();
        List<Answer> steps = [];
        var away = place && (Flat(now.At - was.At) > 0.35f || MathF.Abs(now.At.Y - was.At.Y) > 1f);
        // They stopped in the meantime.
        if (was is { Dance: true, Told: false, Ordered: false } && !party) return null;
        var sits = was.What is What.Sit or What.Chair;
        if (away || sits && !now.Same(was))
        {
            Left = was;
            steps.Add(new Answer(string.Empty, Wish.Back, Sit: sits, Near: was.What == What.Chair, Ground: true));
        }
        if (!now.Same(was) || away)
            switch (was.What)
            {
                case What.Perform: steps.Add(new Answer(string.Empty, emote(was.Name) ? Wish.Emote : Wish.ModPlay, Emote: was.Name)); break;
                case What.Pose when was.Name.Length > 0: steps.Add(new Answer(string.Empty, Wish.ModPlay, Emote: was.Name)); break;
                case What.Pose: steps.Add(new Answer(string.Empty, Wish.NextPose, Pose: was.Pose, Up: true)); break;
            }
        return steps.Count > 0 ? steps : null;
    }

    /// <summary>Is it time to leave the spot she's on?</summary>
    /// <param name="over">What she went there for is over.</param>
    public bool Leaves(Vector3 you, bool over)
    {
        if (Bound is not { } spot || !(Flat(you - spot.You) > spot.Leash || spot.Dance && over && Paused == null)) return false;
        Bound = null;
        return true;
    }

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
}
