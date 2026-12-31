using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AiCompanion;

/// <summary>Somebody around, as she sees them.</summary>
/// <param name="Dance">The dance they're doing, or null.</param>
public readonly record struct Someone(ulong Id, string Name, Vector3 At, float Facing, Tie Tie, string? Dance = null, bool You = false);

/// <summary>What her body can do. The game's side of it is in the plugin.</summary>
public interface IBody
{
    bool Knows(string emote);
    /// <summary>It goes on until she stops.</summary>
    bool Lasts(string emote);
    bool IsDance(string name);
    /// <summary>What she's keeping up right now, like a dance, or null.</summary>
    string? Keeps { get; }
    /// <summary>Playing dead, asleep or the like.</summary>
    bool Planted { get; }
    /// <summary>In the middle of something short, or just about to start it.</summary>
    bool Acting { get; }
    /// <summary>She's here, dressed, and not about to be drawn again.</summary>
    bool Ready { get; }
    /// <summary>Starts an emote, or what she was keeping up under that name.</summary>
    /// <returns>Whether that's possible the way she is now, sitting or standing.</returns>
    bool Start(string name, bool sitting, bool chair);
    void Stop();
    /// <summary>Clothes, mods, poses, pace, the party: things that don't change where she is or whom she's turned to.</summary>
    void Do(Answer step);
    /// <summary>Finds her a seat and sends her there.</summary>
    (Vector3 At, float Facing)? Seat(Answer step);
    /// <summary>Where a place or a piece of furniture is, and whether that's a spot you named.</summary>
    (Vector3 At, bool Yours)? Thing(string name);
}

/// <summary>
/// What she wants, and the one place that decides it. There's a single picture of how things should be: where she stands, whom she's turned to,
/// whom she looks at and what she does. Orders and her own decisions change that picture. Anything short, like a slap that needs an answer or a hug,
/// only borrows her for a moment. Afterwards she goes back to the picture, whatever got in between. Has no game code in it.
/// </summary>
public sealed class Mind(Follower legs, IBody body, int seed = 0)
{
    public enum At { With, ByYou, Spot, By, Seat, Wander }

    /// <summary>Where she's supposed to be.</summary>
    public sealed record Place
    {
        public At Kind { get; init; }
        /// <summary>By whom, for <see cref="At.By"/>.</summary>
        public ulong Who { get; init; }
        public Spot Side { get; init; } = Spot.Beside;
        public Vector3 Here { get; init; }
        public float Facing { get; init; }
        /// <summary>What she looks at from there, if nothing else was said.</summary>
        public Vector3? Look { get; init; }
        /// <summary>How far you can go before she comes along. You've told her to stay there if it's endless.</summary>
        public float Leash { get; init; } = float.MaxValue;
        public Vector3 You { get; init; }
        /// <summary>Among the ones who dance, and in the middle of them.</summary>
        public bool Dance { get; init; }
        public bool Middle { get; init; }
        /// <summary>Right on it, rather than next to it.</summary>
        public bool Inside { get; init; } = true;
        public bool Jog { get; init; }
        public float For { get; init; }
        public bool Told => Kind is At.Spot or At.By or At.Seat && Leash > 1000f;
    }

    /// <summary>Whom or what she's turned to. Nothing set means whatever comes natural.</summary>
    public sealed record Turn(ulong Who = 0, Vector3? Thing = null, float? Way = null);

    /// <param name="Told">You told her to, so it goes on whether anyone else does or not.</param>
    public sealed record Deed(string Name, bool Told, bool Dance);

    /// <summary>The whole picture.</summary>
    public sealed record Life
    {
        public Place Place { get; init; } = new();
        public Turn? Turn { get; init; }
        public Deed? Doing { get; init; }
        /// <summary>Whom she looks at, eyes only. 0 for whoever she's turned to.</summary>
        public ulong Eyes { get; init; }
        /// <summary>Sitting on the ground.</summary>
        public bool Low { get; init; }
    }

    /// <summary>How things should be.</summary>
    public Life Wants { get; private set; } = new();
    /// <summary>How they were before she was sent off, for "go back to your spot".</summary>
    public Life? Earlier { get; private set; }

    // Something short that has her for a moment.
    private sealed class Moment
    {
        public Focus.Layer By;
        public string Why = string.Empty;
        /// <summary>Whom it's about. She turns to them for it.</summary>
        public ulong Who;
        /// <summary>One of these, whichever she can do.</summary>
        public string[] Emotes = [];
        /// <summary>How near she goes first, or 0 to stay where she is.</summary>
        public float Gap, Close;
        public Spot? From;
        public Answer? Step;
        public float For = 1f, Wait;
        public Stage Now;
        public float Age, Since;
        public bool Walked;
        /// <summary>Turns and looks only, no emote.</summary>
        public bool Only;
    }
    private enum Stage { Start, Going, Turning, Doing, Done }
    private Moment? moment, after;
    private float afterFor;

    private readonly Random random = seed == 0 ? new Random() : new Random(seed);
    private readonly List<(Answer Step, Focus.Layer By)> todo = [];

    /// <summary>Everyone she can see, you among them.</summary>
    public IReadOnlyList<Someone> People { get; private set; } = [];
    private Someone you;
    private readonly Dictionary<ulong, (Vector3 At, float Still)> still = [];

    public Action<string> Log = _ => { };
    /// <summary>A step has begun, and how it went.</summary>
    public Action<Answer> Began = _ => { };
    public Action<Answer, bool, string> Ended = (_, _, _) => { };
    /// <summary>She's with whoever she went to.</summary>
    public Action<ulong> Reached = _ => { };
    /// <summary>A step was called off, because of you or because something else came up.</summary>
    public Action<Answer, string> Off = (_, _) => { };
    /// <summary>It can't be done, and you should hear about it: what she says, and why.</summary>
    public Action<string, string> Trouble = (_, _) => { };
    /// <summary>What's wanted doesn't come about, however often she tries.</summary>
    public Action<string, string> Wrong = (_, _) => { };

    // ---- What others may ask ----

    public bool Busy => moment != null || todo.Count > 0;
    /// <summary>Who has her right now, if anyone.</summary>
    public Focus.Layer? Running => moment?.By ?? (todo.Count > 0 ? todo[0].By : null);
    /// <summary>Nothing going on besides the picture itself.</summary>
    public bool Free => body.Ready && moment == null && todo.Count == 0 && under == null && !Held && (There || Wants.Place.Kind == At.ByYou && placed != Placed.No);
    /// <summary>How things should be, without what she's only up to for the moment. That's what's worth keeping.</summary>
    public Life Keeps => idea != null ? new Life { Eyes = Wants.Eyes } : Wants;
    public bool ToldToStay => Wants.Place.Told;
    /// <summary>She isn't walking along with you at the moment.</summary>
    public bool Stays => Wants.Place.Kind is At.Spot or At.By or At.Seat;
    public bool Dancing => Wants.Doing is { Dance: true };
    public int Waiting => todo.Count;
    public string About => moment?.Why ?? string.Empty;
    /// <summary>Someone else moves her: a leash, a hand, arms around her.</summary>
    public bool Held { get; private set; }

    /// <summary>May this cut in now?</summary>
    public bool Can(Focus.Layer by) => body.Ready && !Held && Focus.Cuts(by, Running, body.Planted);

    public Someone? Find(ulong id) => id == 0 ? null : People.Where(p => p.Id == id).Select(p => (Someone?)p).FirstOrDefault();
    private Someone? Named(string name) => People.Where(p => !p.You && p.Name == name).Select(p => (Someone?)p).FirstOrDefault();

    /// <summary>Whom her eyes are on.</summary>
    public ulong Eyes => moment is { Who: not 0 } m ? m.Who : glance is { } g ? g.Who : Wants.Eyes != 0 ? Wants.Eyes : Wants.Turn?.Who ?? 0;

    // ---- What changes the picture ----

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
    private float ToYou => Flat(you.At, legs.Position);

    private void Set(Life life, string why)
    {
        if (life == Wants) return;
        idea = null;
        var was = Wants;
        Wants = life;
        if (life.Place != was.Place) { coming = false; nearing = 0; placed = Placed.No; tries = 0; placeAge = 0; }
        if (life.Doing != was.Doing) { starts = 0; startIn = 0; }
        // Whatever she glanced at doesn't matter any more.
        if (life.Turn != was.Turn || life.Eyes != was.Eyes) glance = null;
        Log($"{why}: {Say(life)}");
    }

    /// <summary>In words, for the log.</summary>
    public string Say(Life l)
    {
        var p = l.Place;
        var where = p.Kind switch
        {
            At.With => "with you", At.ByYou => $"{p.Side} of you", At.Spot => $"at {p.Here:F1}{(p.Dance ? p.Middle ? ", in the middle" : ", among the dancers" : string.Empty)}{(p.Told ? ", told to" : $", until you're {p.Leash:F0} m off")}",
            At.By => $"{p.Side} of {Short(p.Who)}", At.Seat => "on a seat", _ => "walking around",
        };
        return $"{where}{(l.Low ? ", sitting" : string.Empty)}, {(l.Turn is { } t ? t.Who != 0 ? $"turned to {Short(t.Who)}" : t.Thing != null ? "turned to a thing" : "turned some way" : "turned as it comes")}, {(l.Doing is { } d ? $"{d.Name}{(d.Told ? " (told to)" : string.Empty)}" : "nothing special")}";
    }

    private string Short(ulong id) => Find(id) is { } p ? p.You ? "you" : p.Name.Split(' ')[0] : "someone gone";

    /// <summary>Things you told her, or a rule of yours. One after another.</summary>
    /// <param name="there">You said something about dancing, so going somewhere means dancing there.</param>
    /// <param name="more">On top of what she's doing already.</param>
    public void Obey(IReadOnlyList<Answer> steps, Focus.Layer by, bool there = false, bool more = false)
    {
        if (steps.Count == 0) return;
        if (!more)
        {
            // Something new from you: what's still waiting is off, and so is whatever has her.
            if (under is { } was) { under = null; Off(was, "they wanted something else first"); }
            todo.Clear();
            after = null;
            if (moment != null && by >= moment.By) Finish(false, "they wanted something else first");
        }
        for (var i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            // "Go in front of Anna and hug her": going there is part of the hug, and not where she's to stay.
            if (s.Wish == Wish.Go && s.At.Length > 0 && !s.Sit && i + 1 < steps.Count && steps[i + 1] is { Wish: Wish.Emote } next && next.At == s.At && !body.Lasts(next.Emote))
            {
                todo.Add((next with { Where = s.Where is Spot.Behind or Spot.Left or Spot.Right ? s.Where : next.Where }, by));
                i++;
                continue;
            }
            todo.Add((s, by));
        }
        danceThere = there;
        // Dancing goes on somewhere else if that's what it's about. Otherwise going somewhere is the end of it.
        if (by == Focus.Layer.Order && Wants.Doing != null && !(Dancing && (there || partying)) && steps.Any(s => s.Wish is Wish.Go or Wish.Place && s.Worn is not (Places.Look or Places.Name or Places.NameHers or Places.Forget)) && steps.All(s => s.Wish != Wish.Emote || !body.Lasts(s.Emote))) endDance = true;
        stepIn = 0;
    }
    private bool danceThere, endDance;

    /// <summary>Somebody did something to her, or at her: she turns to them and answers it.</summary>
    /// <param name="who">Who it was. It's them she turns to, whoever she was turned to before.</param>
    /// <param name="hug">She goes up to them for it, if they aren't right there.</param>
    /// <returns>Whether she does.</returns>
    public bool React(ulong who, string[] with, Focus.Layer by, string why, bool hug = false)
    {
        // In the middle of something you told her: a friend gets their answer right after.
        var later = by < Focus.Layer.You && body.Ready && !Held && !body.Planted && (Running == Focus.Layer.Order || under != null && underBy == Focus.Layer.Order);
        if (!later && !Can(by) && !(body.Ready && !Held && !body.Planted && moment is { } now && now.By == by)) return false;
        if (Find(who) is not { } them || with.Length == 0 || Flat(them.At, legs.Position) > 12f) return false;
        var m = new Moment { By = by, Why = why, Who = who, Emotes = [.. with.OrderBy(_ => random.Next())], Wait = 0.25f + random.NextSingle() * 0.35f, Gap = hug && Flat(them.At, legs.Position) > 0.9f ? 0.75f : 0, Close = 0.35f };
        // Already answering someone just as important: that gets to end first.
        if (later || moment is { Now: Stage.Doing } running && running.By == by) { (after, afterFor) = (m, 12f); return true; }
        Begin(m);
        return true;
    }

    /// <summary>Something short of her own: a wave, a stretch, a look at someone.</summary>
    public bool Fancy(string[] with, ulong who, Focus.Layer by, string why, float wait = 0.2f)
    {
        if (!Can(by) || moment != null || with.Length == 0 && who == 0) return false;
        // What she's been told to be turned to counts more than an idea of hers.
        if (by == Focus.Layer.Own && Wants.Turn != null && who != 0 && who != Wants.Turn.Who) return false;
        if (by == Focus.Layer.Own && body.Keeps != null) return false;
        Begin(new Moment { By = by, Why = why, Who = who, Emotes = with, Wait = wait, Only = with.Length == 0, For = with.Length == 0 ? 2f + random.NextSingle() * 3f : 1f });
        return true;
    }

    /// <summary>Only her eyes, for a moment.</summary>
    public void Glance(ulong who, float seconds) { if (Wants.Eyes == 0 && Wants.Turn == null) glance = (who, seconds); }
    private (ulong Who, float Left)? glance;

    /// <summary>A little walk, or over to you, because she feels like it.</summary>
    public void Roam(float seconds) { if (Free && !Stays && Wants.Doing == null) Set(Wants with { Place = new Place { Kind = At.Wander, For = seconds, You = you.At }, Turn = null }, "takes a walk"); }
    public void ComeBeside() { if (Free && Wants is { Place.Kind: At.With, Doing: null }) Set(Wants with { Place = new Place { Kind = At.ByYou, You = you.At } }, "comes closer"); }

    // Something she's up to by herself, and for how much longer.
    private sealed class Idea { public float Left; public string[] Emotes = []; public bool Did; }
    private Idea? idea;
    /// <summary>She's busy with something of her own.</summary>
    public bool OnHerOwn => idea != null;

    /// <summary>Something of her own while nobody needs her: a visit to a friend, a look at something, a rest. It ends by itself, or as soon as you want her.</summary>
    public bool Try(Place place, Turn? turn, Deed? doing, bool low, float seconds, string[] emotes, string why)
    {
        if (!Free || Posed || Wants is not { Doing: null, Turn: null, Low: false } || Wants.Place is { Told: true } or { Dance: true } or { Kind: At.By or At.Seat or At.Wander }) return false;
        Set(new Life { Eyes = Wants.Eyes, Place = place with { You = you.At, Leash = 6f }, Turn = turn, Doing = doing, Low = low }, why);
        idea = new Idea { Left = seconds, Emotes = emotes };
        return true;
    }

    /// <summary>You want something of her, or you're looking at her: whatever she was up to by herself can wait.</summary>
    public void Attend() { if (idea != null) { Set(new Life { Eyes = Wants.Eyes }, "you want her attention"); legs.Follow(); } }

    /// <summary>With you and your friends standing around: she joins them.</summary>
    public void StandAmong(Vector3 spot, Vector3 look) { if (Free && Wants is { Place.Kind: At.With, Doing: null, Turn: null }) Set(Wants with { Place = new Place { Kind = At.Spot, Here = spot, Look = look, Leash = 2.5f, You = you.At } }, "joins the group"); }

    /// <summary>Something she turned on herself began: a mod's own animation, or an emote that goes with it. From now on that's what she does.</summary>
    public void Plays(string name, bool dance, bool told) => Set(Wants with { Doing = new Deed(name, told, dance), Low = false }, "a mod plays");

    /// <summary>Whatever she's keeping up is over.</summary>
    public void StopDoing(string why) { if (Wants.Doing != null) Set(Wants with { Doing = null }, why); }

    /// <summary>Come along, and leave everything else.</summary>
    public void Come(string why)
    {
        todo.Clear();
        after = null;
        moment = null;
        under = null;
        endDance = false;
        Set(new Life { Eyes = Wants.Eyes }, why);
        placed = Placed.No;
        if (body.Keeps != null) body.Stop();
        legs.Follow();
    }

    /// <summary>A pose or a mod that's done sitting down, or standing.</summary>
    /// <summary>She sits, or is about to.</summary>
    public bool Sits => Wants.Low || Wants.Place.Kind == At.Seat;
    public void Posture(bool low) => Set(Wants with { Low = low, Doing = null, Place = !low && Wants.Place.Kind == At.Seat ? new Place() : Wants.Place }, low ? "sits for a pose" : "stands for a pose");

    /// <summary>From before a reload, or after a loading screen in the same place.</summary>
    public void Load(Life life, Life? earlier) { Wants = life; Earlier = earlier; placed = legs.InChair && life.Place.Kind == At.Seat ? Placed.There : Placed.No; back = false; tries = 0; todo.Clear(); moment = after = null; }

    /// <summary>She has to be put back the way she should be: she's been drawn again.</summary>
    public void Again() { moment = after = null; placed = legs.InChair && Wants.Place.Kind == At.Seat ? Placed.There : Placed.No; starts = 0; startIn = 0.5f; tries = 0; }

    public void Clear() { Wants = new(); Earlier = null; todo.Clear(); moment = after = null; under = null; placed = Placed.No; glance = null; idea = null; endDance = false; Floor.Told(false); }

    // ---- Dancing with others ----

    public DanceFloor Floor { get; } = new(seed);
    /// <summary>Which dance she'd join in with, and what that takes. The plugin knows the mods.</summary>
    public Func<string?, List<Answer>>? Joins;
    private bool partying;
    public bool Partying => partying;
    private float joining, lookFloor, floorAge, apart, alone;
    private List<Dancer> dancers = [];
    public IReadOnlyList<Dancer> Dancers => dancers;
    /// <summary>You're fighting or away: no dancing along.</summary>
    public bool NoParty;
    /// <summary>Holding a pose you gave her: she doesn't leave it to dance along.</summary>
    public bool Posed;

    private void WatchFloor(float dt)
    {
        if ((lookFloor -= dt) > 0) return;
        lookFloor = 0.25f;
        var company = NoParty ? [] : People.Where(p => !p.You && p.Tie >= Tie.Friend && Flat(p.At, you.At) < 10f).ToList();
        var moving = company.Where(p => p.Dance != null).ToList();
        var yours = NoParty ? null : you.Dance;
        dancers = [.. moving.Select(p => new Dancer(p.At, p.Facing))];
        if (yours != null) dancers.Insert(0, new(you.At, you.Facing));
        var most = DanceFloor.Most(moving.Count, company.Count, Floor.Joined);
        partying = yours != null || most;
        var idle = Free && !Posed && Wants.Doing == null && !Wants.Low && Wants.Place.Kind is not (At.Seat or At.Wander) && ToYou < 25f && (yours != null || legs.PlayerSettled);
        // On her way to it, or a mod for it is still being loaded: that counts as dancing.
        joining = Dancing ? 0 : MathF.Max(0, joining - 0.25f);
        if (joining > 0 && body.Ready && moment == null && todo.Count == 0 && joining < 20f && placed == Placed.There) joining = 0;
        switch (Floor.Update(yours != null, most ? moving.Count : 0, 0, idle, Dancing || joining > 0, 0.25f))
        {
            case DanceFloor.Step.Join:
                var steps = Joins?.Invoke(yours ?? moving.GroupBy(d => d.Dance!).MaxBy(g => g.Count())?.Key) ?? [];
                Log($"dances because {(yours != null ? "you are" : $"{moving.Count} of {company.Count} friends are")}");
                if (idea != null) Set(new Life { Eyes = Wants.Eyes }, "they're dancing, that's more fun");
                // Told to be somewhere? Then she dances there.
                if (!Wants.Place.Told && Wants.Place.Kind != At.By) ToFloor(false, "joins the dancers");
                floorAge = 0;
                joining = 30f;
                foreach (var s in steps) todo.Add((s, Focus.Layer.Main));
                if (steps.Count == 0) Floor.Told(true);
                break;
            case DanceFloor.Step.Stop when Wants.Doing is { Dance: true, Told: false }: OffFloor("the dancing's over"); break;
        }
        if (Wants.Doing is { Dance: true, Told: false } && !partying && idea == null) { if ((alone += 0.25f) > 12f) { alone = 0; OffFloor("nobody's dancing any more"); } }
        else alone = 0;
        KeepUp();
    }

    private void OffFloor(string why) => Set(Wants with { Doing = null, Place = Wants.Place.Dance ? new Place() : Wants.Place, Turn = Wants.Place.Dance ? null : Wants.Turn }, why);

    /// <summary>Among the dancers, or in the middle of everyone.</summary>
    /// <param name="other">Not where she is now.</param>
    private bool ToFloor(bool other, string why)
    {
        var spot = legs.SpotAmong(dancers.Count > 0 ? dancers : [new(you.At, you.Facing)], out var look, out var shape, other);
        if (spot is not { } there)
        {
            Log($"a spot to dance, {shape}");
            if (other) return false;
            // Fine where she is, as long as that's near them.
            there = legs.Position;
            if (dancers.Count > 0 && dancers.Min(d => Flat(d.At, there)) > 3f) return false;
        }
        Set(Wants with { Place = new Place { Kind = At.Spot, Here = there, Look = look, Leash = 7f, You = you.At, Dance = true }, Turn = null }, $"{why}, {shape}");
        return true;
    }

    private List<Dancer> Circle() => [.. People.Where(p => p.You || p.Tie >= Tie.Friend && Flat(p.At, you.At) < 7f).Select(p => new Dancer(p.At, p.Facing))];

    private bool ToMiddle(string why)
    {
        if (legs.MiddleOf(Circle()) is not { } there) return false;
        Set(Wants with { Place = new Place { Kind = At.Spot, Here = there, Look = you.At, Leash = 7f, You = you.At, Dance = true, Middle = true }, Turn = null }, why);
        return true;
    }

    /// <summary>Every few minutes she looks whether she still stands well with them. Sooner if they've clearly moved on.</summary>
    private void KeepUp()
    {
        if (!Dancing || !Wants.Place.Dance || !Free || dancers.Count == 0 || placed != Placed.There) { apart = 0; return; }
        floorAge += 0.25f;
        var off = Wants.Place.Middle ? DanceSpot.Middle(Circle()) is { } m && Flat(m, legs.Position) > 1.6f : dancers.Min(d => Flat(d.At, legs.Position)) > 3f;
        apart = off ? apart + 0.25f : 0;
        if (apart < 6f && floorAge < 170f) return;
        (apart, floorAge) = (0, random.NextSingle() * 60f);
        var turn = Wants.Turn;
        if (Wants.Place.Middle) { if (off) ToMiddle("the middle moved"); }
        else if (legs.SpotAmong(dancers, out _, out _) is { } better && Flat(better, legs.Position) is > 1.2f and < 15f) ToFloor(false, "they moved");
        // Whom you told her to be turned to stays the same.
        if (turn != null && Wants.Turn == null) Set(Wants with { Turn = turn }, "still");
    }

    // ---- From moment to moment ----

    /// <param name="held">Someone else moves her.</param>
    /// <param name="steady">Whether you've been standing for a moment.</param>
    public void Update(IReadOnlyList<Someone> people, bool held, float dt)
    {
        People = people;
        you = people.FirstOrDefault(p => p.You);
        foreach (var p in people) still[p.Id] = still.TryGetValue(p.Id, out var s) && Flat(s.At, p.At) < 0.15f ? (s.At, s.Still + dt) : (p.At, 0);
        if (still.Count > 200) foreach (var gone in still.Keys.Where(k => people.All(p => p.Id != k)).ToList()) still.Remove(gone);
        if (glance is { } g) glance = (g.Left -= dt) > 0 && Find(g.Who) != null ? g : null;

        if (held && !Held)
        {
            // Taken by the hand or on a leash: whatever she was in the middle of is over.
            if (moment != null) Finish(false, "someone took hold of you");
            after = null;
            if (body.Keeps != null) body.Stop();
            if (Wants.Place.Kind is At.With or At.ByYou) stood = legs.Position;
        }
        if (!held && Held)
        {
            // Set down somewhere else? Then she's with you again, unless she was told where to be. After a hug on the spot she goes on where she was.
            if (!Wants.Place.Told && (!Stays || Flat(stood, legs.Position) > 3f)) Set(Wants with { Place = new Place(), Doing = Dancing && Flat(stood, legs.Position) < 3f ? Wants.Doing : null }, "let go");
            placed = Placed.No;
            back = Stays;
            tries = 0;
            startIn = 0.6f;
        }
        Held = held;
        if (Held) { legs.Toward = null; return; }
        if (!body.Ready) return;

        Leaving(dt);
        WatchFloor(dt);
        if (moment != null) Live(dt);
        if (after != null && (afterFor -= dt) <= 0) after = null;
        if (moment == null && todo.Count == 0 && under == null && after is { } next) { after = null; Begin(next); }
        if (moment == null) Next(dt);
        if (moment == null) Settle(dt);
        if (idea is { } own && moment == null && todo.Count == 0)
        {
            if (There && own is { Did: false, Emotes.Length: > 0 }) { own.Did = true; Begin(new Moment { By = Focus.Layer.Own, Why = "says hello her way", Who = Wants.Place.Who, Emotes = own.Emotes, Wait = 0.4f }); }
            else if ((own.Left -= dt) <= 0 || placed == Placed.Failed) { Set(new Life { Eyes = Wants.Eyes }, "done with that"); legs.Follow(); }
        }
        Face();
    }

    private float leaving;

    /// <summary>You walk off. Unless you told her to stay, that goes before everything else she's doing.</summary>
    private void Leaving(float dt)
    {
        var p = Wants.Place;
        var order = Running == Focus.Layer.Order;
        var from = Flat(you.At, p.You);
        var gone = p.Kind switch
        {
            // Told to stay, or already coming along.
            At.Spot or At.By or At.Seat => !p.Told && from > p.Leash && ToYou > MathF.Min(p.Leash, 4f),
            At.ByYou => from > 3.5f,
            At.Wander => false,
            _ => ToYou > 6f && (Wants.Doing != null || Wants.Low || Wants.Turn is { Who: var w } && w != you.Id),
        };
        // A little group she joined by herself isn't worth a pause.
        var late = p.Kind == At.Spot && p.Leash < 5f ? 0.2f : 0.7f;
        leaving = gone && !order && !body.Planted ? leaving + dt : 0;
        if (leaving > late)
        {
            leaving = 0;
            var doing = Wants.Doing;
            if (moment != null) { Finish(false, "they left"); }
            if (under is { } was) { under = null; Off(was, "they left"); }
            todo.Clear();
            after = null;
            Set(new Life { Eyes = Wants.Turn == null ? Wants.Eyes : 0 }, "you're leaving, so she comes along");
            if (doing != null && body.Keeps != null) body.Stop();
            legs.Follow();
        }
        // A reaction isn't worth being left behind for.
        else if (moment is { By: < Focus.Layer.Order } && !ToldToStay && ToYou > 9f && !legs.PlayerSettled) Finish(false, "they left");
    }

    private void Begin(Moment m)
    {
        if (moment != null) Finish(false, "something else came first");
        moment = m;
        glance = null;
        Log($"{m.By}: {m.Why}");
        // Up from a dance for it. Sitting, she does it sitting.
        if (body.Keeps != null && (!m.Only || m.Gap > 0)) { body.Stop(); m.Wait += 0.35f; }
        if (m.Gap > 0) placed = Placed.No;
        else { legs.Halt(); if (placed is Placed.Going or Placed.Nudged) (placed, tries) = (Placed.No, 0); }
    }

    private bool failing;
    private void Finish(bool worked, string why)
    {
        if (moment is not { } m) return;
        moment = null;
        startIn = 0.4f;
        if (legs.Visiting) legs.Relax();
        if (m.Step is { } step) { if (worked || failing) Ended(step, worked, why); else Off(step, why); }
        if (!worked) Log($"broke off, {why}: {m.Why}");
    }

    private void Live(float dt)
    {
        var m = moment!;
        m.Age += dt;
        m.Since += dt;
        var them = Find(m.Who);
        if (m.Who != 0 && them == null) { Finish(false, "they left"); return; }
        switch (m.Now)
        {
            case Stage.Start:
                if (m.Gap > 0 && them is { } far && Flat(far.At, legs.Position) > MathF.Max(m.Close, 0.5f) + 0.15f || m.From != null && m.Gap > 0)
                {
                    var id = m.Who;
                    legs.GoUpTo(() => Find(id)?.At, m.Gap, m.From, () => Find(id)?.Facing ?? 0f, m.Close);
                    m.Walked = true;
                    Go(Stage.Going);
                }
                else Go(Stage.Turning);
                break;
            case Stage.Going:
                if (legs.VisitReady) { legs.VisitReady = false; legs.StayAWhile(20f); Go(Stage.Turning); m.Wait = 0; }
                else if (!legs.Visiting && m.Since > 0.3f || m.Since > 25f) { Fail("you couldn't get to them"); }
                break;
            case Stage.Turning:
                if (m.Since < m.Wait) break;
                if (them is { } t && !Faces(t.At, 0.45f) && !legs.InChair && m.Since < m.Wait + 1.6f) break;
                if (m.Walked) Reached(m.Who);
                if (m.Only) { Go(Stage.Doing); break; }
                if (m.Emotes.FirstOrDefault(e => body.Knows(e) && body.Start(e, legs.Seated, legs.InChair)) == null) { Fail(m.Step == null ? "nothing she can do like this" : "you can't do that one while you're sitting"); break; }
                Go(Stage.Doing);
                break;
            case Stage.Doing:
                if (m.Only) { if (m.Since > m.For) Finish(true, string.Empty); break; }
                // Something without an end, done at somebody by a rule: for a while.
                if (body.Keeps != null) { if (m.Since > MathF.Max(8f, m.For)) { body.Stop(); Finish(true, string.Empty); } break; }
                if (m.Since > 0.7f && !body.Acting || m.Since > 25f) Finish(true, string.Empty);
                break;
        }

        void Go(Stage next) { m.Now = next; m.Since = 0; }
        void Fail(string why)
        {
            var told = m is { By: Focus.Layer.Order, Step: not null };
            failing = true;
            Finish(false, why);
            failing = false;
            if (told) Trouble("i couldn't do that", $"You tried, but {why}.");
        }
    }

    private static bool Touches(string emote) => Reach(emote) < 1f;
    /// <summary>How near she has to be for it to look right.</summary>
    private static float Reach(string emote) => emote switch { "hug" or "embrace" => 0.35f, "dote" or "comfort" or "soothe" or "poke" => 0.5f, "pet" or "slap" or "high five" or "fist bump" => 0.6f, _ => 1.1f };

    private bool Faces(Vector3 at, float within) => Flat(at, legs.Position) < 0.2f || MathF.Abs(Follower.WrapAngle(MathF.Atan2(at.X - legs.Position.X, at.Z - legs.Position.Z) - legs.Rotation)) < within;

    private float stepIn, stepAge;
    private Answer? under;
    private Focus.Layer underBy;

    /// <summary>The next thing she was told. It changes the picture, and the one after it waits until that's how things are.</summary>
    private void Next(float dt)
    {
        if (under is { } now)
        {
            stepAge += dt;
            if (!Done() && stepAge < 30f) return;
            under = null;
            if (placed == Placed.Failed) { Ended(now, false, "you couldn't find a way there"); Trouble("i can't find a way there", "You couldn't find a way to walk to that place."); }
            else Ended(now, stepAge < 30f, stepAge < 30f ? string.Empty : "it took too long");
        }
        if (todo.Count == 0 || (stepIn -= dt) > 0) return;
        var (step, by) = todo[0];
        if (body.Planted && by < Focus.Layer.Order) { todo.Clear(); return; }
        // Something short gets to end first.
        if (body.Acting && step.Wish is not (Wish.Wait or Wish.GetUp)) { if ((stepIn += 0.2f) < 12f && (waited += dt) < 12f) { stepIn = 0; return; } }
        waited = 0;
        todo.RemoveAt(0);
        if (endDance) { endDance = false; Set(Wants with { Doing = null }, "that ends the dance"); }
        Began(step);
        stepAge = 0;
        stepIn = 0.15f;
        Applying = by;
        var problem = Apply(step, by);
        if (problem.Length > 0) { Ended(step, false, problem); return; }
        if (moment == null) (under, underBy) = (step, by);
        // What it started ends by itself.
        else if (moment.Step == null) Ended(step, true, string.Empty);

        bool Done() => stepAge > 0.25f && (placed is Placed.There or Placed.Failed || Wants.Place.Kind is At.With or At.Wander or At.ByYou && legs.Settled && stepAge > 0.6f)
                       && (Wants.Doing == null || body.Keeps != null || starts > 2) && !body.Acting;
    }
    private float waited;
    /// <summary>Who the step is from that's being done right now.</summary>
    public Focus.Layer Applying { get; private set; } = Focus.Layer.Main;

    /// <summary>What a step makes of the picture.</summary>
    /// <returns>Why it can't be done, or nothing.</returns>
    private string Apply(Answer s, Focus.Layer by)
    {
        var life = Wants;
        var why = $"{(by == Focus.Layer.Order ? "told" : by.ToString().ToLowerInvariant())}: {s.Wish}{(s.At.Length > 0 ? $" {s.At.Split(' ')[0]}" : string.Empty)}{(s.Emote.Length > 0 ? $" {s.Emote}" : string.Empty)}";
        var sent = s.Wish is Wish.Go or Wish.Place or Wish.Wander or Wish.Seat or Wish.Nudge or Wish.Floor or Wish.Sit;
        if (sent && by == Focus.Layer.Order) Earlier = Spotted();
        switch (s.Wish)
        {
            case Wish.None: return string.Empty;
            case Wish.Follow: Set(new Life { Eyes = life.Eyes }, why); legs.Follow(); return string.Empty;
            case Wish.Wait:
                Set(life with { Place = new Place { Kind = At.Spot, Here = legs.UsingSeat ? life.Place.Here : legs.Position, Facing = legs.Rotation, You = you.At, Look = life.Place.Look, Dance = life.Place.Dance }, Turn = life.Turn ?? new Turn(Way: legs.Rotation) }, why);
                if (legs.InChair) Set(Wants with { Place = Wants.Place with { Kind = At.Seat } }, why);
                (placed, stood) = (Placed.There, legs.Position);
                return string.Empty;
            case Wish.GetUp:
                Set(life with { Low = false, Doing = null, Place = life.Place.Kind is At.Seat or At.Spot ? new Place() : life.Place }, why);
                body.Do(s);
                legs.GetUp();
                return string.Empty;
            case Wish.Sit when !s.Kneel && !s.Ground && s.Sit && body.Seat(s) is { } chair: Set(new Life { Eyes = life.Eyes, Place = Seated(chair) }, why); placed = Placed.Going; return string.Empty;
            case Wish.Sit:
                body.Do(s);
                Set(life with { Low = true, Doing = null, Place = life.Place.Kind == At.Seat ? new Place() : life.Place }, why);
                return string.Empty;
            case Wish.Seat:
                if (body.Seat(s) is { } seat) { Set(new Life { Eyes = life.Eyes, Place = Seated(seat) }, why); placed = Placed.Going; return string.Empty; }
                if (s.Ground) { Set(life with { Low = true, Doing = null }, why); return string.Empty; }
                Trouble("there's no free seat around here", "There's no free seat nearby.");
                return "there's no free seat nearby";
            case Wish.Go when s.At.Length > 0:
                if (Named(s.At) is not { } by0) return "they aren't here";
                if (by == Focus.Layer.Rule) { Begin(new Moment { By = by, Why = why, Who = by0.Id, Only = true, For = 2f, Gap = 1.1f, Close = 1.1f, From = s.Where is Spot.Beside or Spot.Closer ? null : s.Where, Step = s }); return string.Empty; }
                // In front of them, or up close, means turned to them. At their side or back she looks where they look.
                Set(life with { Place = new Place { Kind = At.By, Who = by0.Id, Side = s.Where, You = you.At, Leash = 12f }, Turn = s.Where is Spot.Front or Spot.Closer or Spot.Beside ? new Turn(by0.Id) : null, Low = s.Sit, Eyes = 0 }, why);
                return string.Empty;
            case Wish.Go when s is { Sit: true, Kneel: false, Ground: false } && s.Where is Spot.Beside or Spot.Left or Spot.Right or Spot.Front && body.Seat(s) is { } next: Set(new Life { Eyes = life.Eyes, Place = Seated(next) }, why); placed = Placed.Going; return string.Empty;
            case Wish.Go:
                if (s.Kneel) body.Do(s);
                Set(life with { Place = new Place { Kind = At.ByYou, Side = s.Where, You = you.At }, Turn = s.Where is Spot.Closer or Spot.Front ? new Turn(you.Id) : null, Low = s.Sit, Eyes = life.Eyes == you.Id ? life.Eyes : 0 }, why);
                return string.Empty;
            case Wish.Floor when s.Near:
                if (ToMiddle(why)) return string.Empty;
                Trouble(Circle().Count < 2 ? "what circle, it's just u" : "there's no room for me in the middle, make some space", "There's no room for you in the middle of them.");
                return "there's no room in the middle of them";
            case Wish.Floor:
                if (ToFloor(true, why)) return string.Empty;
                Trouble("there's no free spot over there rn, this is the best one", "Everything else around the dancers is taken.");
                return "there's no better spot, everything else around the dancers is taken";
            case Wish.Place when s.Worn is Places.Name or Places.NameHers or Places.Forget: body.Do(s); return string.Empty;
            case Wish.Place:
                if (body.Thing(s.At) is not { } thing) return "it isn't there any more";
                if (s.Worn == Places.Look) { Set(life with { Turn = new Turn(Thing: thing.At), Eyes = 0 }, why); return string.Empty; }
                if (s.Worn == Places.Sit && body.Seat(s) is { } on) { Set(new Life { Place = Seated(on) }, why); placed = Placed.Going; return string.Empty; }
                var inside = thing.Yours && s.Worn is not (Places.Front or Places.Behind) || s.Worn is Places.In or Places.Sit;
                Set(life with { Place = new Place { Kind = At.Spot, Here = thing.At, Inside = inside, Look = inside ? null : thing.At, Side = s.Worn == Places.Front ? Spot.Front : s.Worn == Places.Behind ? Spot.Behind : Spot.Beside, You = you.At }, Turn = null, Low = s.Worn == Places.Sit, Eyes = 0 }, why);
                return string.Empty;
            case Wish.Back:
                if (Earlier is not { } before) return "you don't know which spot that was";
                // What she does stays as it is, it's about the spot.
                Set(before with { Doing = life.Doing ?? (partying || before.Doing is { Told: true } ? before.Doing : null), Turn = before.Turn ?? new Turn(Way: before.Place.Facing), Place = before.Place with { You = you.At } }, why);
                return string.Empty;
            case Wish.Wander: Set(new Life { Place = new Place { Kind = At.Wander, Jog = s.Jog, For = s.For, You = you.At } }, why); return string.Empty;
            case Wish.Nudge when s.At.Length > 0:
                if (Named(s.At) is not { } near) return "they aren't here";
                var gap = Flat(near.At, legs.Position);
                if (gap > 2.5f) { Set(life with { Place = new Place { Kind = At.By, Who = near.Id, Side = Spot.Closer, You = you.At, Leash = 12f }, Turn = new Turn(near.Id), Eyes = 0 }, why); return string.Empty; }
                if (gap < 0.55f || !Step([Way(near.At), Way(near.At) + 0.4f, Way(near.At) - 0.4f], MathF.Min(s.For, gap - 0.45f), why, new Turn(near.Id))) { Trouble("i'm already as close as i can get", "You're as close to them as you can get."); return "you're as close as you can get"; }
                return string.Empty;
            case Wish.Nudge:
                const float quarter = MathF.PI / 2f;
                var her = legs.Rotation;
                if (s.Ground) { if (!legs.Step(null, 0, you.Facing)) legs.ComeClose(); Set(life with { Place = new Place { Kind = At.Spot, Here = you.At, Leash = 2.5f, You = you.At } }, why); placed = Placed.Nudged; return string.Empty; }
                float[] ways = s.Where switch
                {
                    Spot.Left => [(s.Near ? you.Facing : her) + quarter], Spot.Right => [(s.Near ? you.Facing : her) - quarter], Spot.Closer => [Way(you.At)], Spot.Front => [her], Spot.Behind => [her + quarter, her - quarter],
                    _ => [her + MathF.PI, her + MathF.PI - 0.6f, her + MathF.PI + 0.6f],
                };
                if (Step(ways, s.For, why, life.Turn)) return string.Empty;
                Trouble(s.Where == Spot.Closer ? "I'm already as close as I can get." : "There's no room that way.", "Something's in the way there.");
                return "something's in the way there";
            case Wish.Turn: Set(life with { Turn = new Turn(Way: Follower.WrapAngle(s.Near ? you.Facing + (s.Where == Spot.Left ? 1 : -1) * MathF.PI / 2f : legs.Rotation + (s.Where == Spot.Left ? 1 : -1) * s.For * MathF.PI / 180f)), Eyes = 0 }, why); return Chair();
            case Wish.LookAway: Set(life with { Turn = new Turn(Way: Follower.WrapAngle(legs.Rotation + MathF.PI)), Eyes = 0 }, why); return Chair();
            case Wish.SameWay: Set(life with { Turn = new Turn(Way: you.Facing), Eyes = 0 }, why); return Chair();
            case Wish.LookAtMe: Set(life with { Turn = new Turn(you.Id), Eyes = you.Id }, why); return Chair();
            case Wish.Target when s.Other: Set(life with { Turn = null, Eyes = 0 }, why); return string.Empty;
            case Wish.Target:
                if ((s.At.Length == 0 ? you : Named(s.At)) is not { } whom) return "they aren't here";
                Set(life with { Turn = new Turn(whom.Id), Eyes = whom.Id }, why);
                return Chair();
            case Wish.Emote when s.At.Length > 0:
                if (Named(s.At) is not { } at) return "they aren't here";
                if (body.Lasts(s.Emote) && by != Focus.Layer.Rule)
                {
                    // Dancing at somebody: in front of them, turned to them, for as long as it goes on.
                    Set(life with { Place = Flat(at.At, legs.Position) < 2.5f && Stays && placed == Placed.There ? life.Place : new Place { Kind = At.By, Who = at.Id, Side = Spot.Front, You = you.At, Leash = 12f }, Turn = new Turn(at.Id), Eyes = 0, Low = false, Doing = new Deed(s.Emote, by == Focus.Layer.Order, body.IsDance(s.Emote)) }, why);
                    return string.Empty;
                }
                // Afterwards she's back where she was anyway, so that's her spot.
                if (by == Focus.Layer.Order) Earlier = Spotted();
                Begin(new Moment { By = by, Why = why, Who = at.Id, Emotes = [s.Emote], Gap = Touches(s.Emote) ? 0.75f : 1.1f, Close = Reach(s.Emote), From = s.Where is Spot.Beside or Spot.Closer or Spot.Front ? null : s.Where, Step = s });
                return string.Empty;
            // Light sticks and the like, for a big moment: only for a bit.
            case Wish.Emote when body.Lasts(s.Emote) && by == Focus.Layer.Main && !body.IsDance(s.Emote): Begin(new Moment { By = by, Why = why, Who = you.Id, Emotes = [s.Emote], Step = s }); return string.Empty;
            case Wish.Emote when body.Lasts(s.Emote):
                Set(life with { Doing = new Deed(s.Emote, by == Focus.Layer.Order, body.IsDance(s.Emote)), Low = false, Place = life.Place.Kind == At.Seat ? new Place() : life.Place }, why);
                return string.Empty;
            case Wish.Emote:
                // For you, unless she's turned to somebody else and it isn't said that it's meant for you.
                var near0 = Touches(s.Emote);
                Begin(new Moment { By = by, Why = why, Who = s.Near || life.Turn == null ? you.Id : life.Turn.Who, Emotes = [s.Emote], Step = s, Gap = s.Near && near0 && ToYou > 1f ? 0.75f : 0, Close = s.Near && near0 ? Reach(s.Emote) : 0 });
                return string.Empty;
            case Wish.Wave or Wish.Hug or Wish.Laugh or Wish.Bow or Wish.Cheer or Wish.Nod or Wish.Blush or Wish.Comfort:
                var name = s.Wish switch { Wish.Laugh => "chuckle", Wish.Nod => "yes", var w => w.ToString().ToLowerInvariant() };
                Begin(new Moment { By = by, Why = why, Who = you.Id, Emotes = [name], Step = s, Gap = s.Wish is Wish.Hug or Wish.Comfort && ToYou > 1f ? 0.75f : 0, Close = s.Wish == Wish.Hug ? 0.35f : 0.5f });
                return string.Empty;
            case Wish.Jump: legs.Jump(); return string.Empty;
            case Wish.Spin: legs.Spin(); return string.Empty;
            default: body.Do(s); return string.Empty;
        }

        // Where she is and what she does there, to come back to.
        Life Spotted() => Wants.Place.Kind == At.Seat ? Wants : Wants with { Place = Wants.Place.Kind is At.With or At.Wander or At.ByYou ? new Place { Kind = At.Spot, Here = legs.Position, Facing = legs.Rotation, You = you.At, Leash = 7f } : Wants.Place with { Kind = At.Spot, Here = legs.Position, Facing = legs.Rotation, Inside = true } };
        Place Seated((Vector3 At, float Facing) on) => new() { Kind = At.Seat, Here = on.At, Facing = on.Facing, You = you.At, Leash = 6f };
        float Way(Vector3 to) => MathF.Atan2(to.X - legs.Position.X, to.Z - legs.Position.Z);
        string Chair() => legs.InChair ? "you can only turn your head while you're sitting in a chair" : string.Empty;
        bool Step(float[] ways, float far, string why0, Turn? turn)
        {
            if (body.Keeps != null) body.Stop();
            if (!ways.Any(w => legs.Step(w, far))) return false;
            // She stays there: as long as before, or until you move on if she was only with you.
            Set(life with { Place = new Place { Kind = At.Spot, Here = legs.Position, Leash = life.Place.Told ? float.MaxValue : life.Place.Kind is At.Spot or At.By ? life.Place.Leash : 2.5f, You = you.At, Dance = life.Place.Dance, Look = life.Place.Look }, Turn = turn }, why0);
            placed = Placed.Nudged;
            return true;
        }
    }

    private enum Placed { No, Going, Nudged, There, Failed }
    private Placed placed;
    private Vector3 stood, theirs;
    /// <summary>Where she last stood the way she should.</summary>
    public Vector3 Stood => Stays && placed == Placed.There ? stood : Wants.Place.Here;
    private int tries, starts;
    private float placeAge, startIn, lowIn;
    /// <summary>She's where she should be.</summary>
    public bool There => placed == Placed.There || Wants.Place.Kind is At.With or At.Wander;

    /// <summary>Compares how things are with how they should be, and sees to whatever's different.</summary>
    private void Settle(float dt)
    {
        var p = Wants.Place;
        placeAge += dt;
        startIn -= dt;
        lowIn -= dt;
        // On her way: no dancing meanwhile.
        if (placed is Placed.Going or Placed.Nudged && body.Keeps != null) body.Stop();
        switch (placed)
        {
            case Placed.No:
                // Too far to find a way from here: along with you until she's nearer.
                if (p.Kind is At.Spot or At.By && !back && Goal(p) is { } goal && Flat(goal, legs.Position) > 13f && Flat(goal, you.At) < 8f && ToYou > 6f && (nearing += dt) < 40f) { if (body.Keeps != null) body.Stop(); coming = true; return; }
                (coming, nearing) = (false, 0);
                // Nobody walks while dancing. It starts again once she's there.
                if (p.Kind is not (At.With or At.Wander) && body.Keeps != null && !Near(p)) { body.Stop(); startIn = 0.8f; return; }
                if (startIn > 0.4f && body.Keeps == null && p.Kind != At.With) return;
                if (++tries > 3) { placed = Placed.Failed; Log("can't get there"); GiveUp(p); return; }
                placeAge = 0;
                Set2(p);
                return;
            case Placed.Going:
                if (p.Kind == At.Seat)
                {
                    if (legs.InChair) Arrived();
                    else if (!legs.UsingSeat && placeAge > 0.5f || placeAge > 30f) { legs.CantReach = false; placed = Placed.No; if (tries >= 2) { placed = Placed.Failed; GiveUp(p); } }
                    return;
                }
                if (p.Kind == At.ByYou) { if (legs.Settled && placeAge > 0.5f || placeAge > 20f) Arrived(); return; }
                if (p.Kind == At.By && legs.VisitReady) { legs.VisitReady = false; Arrived(); Reached(p.Who); return; }
                if (p.Kind == At.By && Find(p.Who) == null) { Set(Wants with { Place = new Place(), Turn = null }, "they left"); return; }
                if (legs.AtPlace) { legs.AtPlace = false; if (hop) { (placed, tries) = (Placed.No, 0); return; } Arrived(); return; }
                if (legs.NoWayThere || !legs.Visiting && placeAge > 0.5f || placeAge > 30f) { legs.NoWayThere = false; placed = Placed.No; }
                return;
            case Placed.Nudged:
                if (legs.Settled && placeAge > 0.3f) { Arrived(); Wants = Wants with { Place = Wants.Place with { Here = legs.Position } }; }
                return;
        }

        // Whoever she's to stand by moved on: she goes along, once they've stopped.
        if (p.Kind == At.By)
        {
            if (Find(p.Who) is not { } them) { Set(Wants with { Place = new Place(), Turn = null }, "they left"); return; }
            if (Flat(them.At, theirs) > 1.2f && still[p.Who].Still > 0.8f) { placed = Placed.No; tries = 0; return; }
        }
        // Pushed or pulled away from where she's to stand, or back from a hug.
        if (p.Kind is At.Spot or At.By && placed == Placed.There && !legs.Visiting && Flat(stood, legs.Position) > 0.45f) { back = true; placed = Placed.No; tries = 0; return; }
        if (p.Kind == At.Seat && placed == Placed.There && !legs.InChair) { if (legs.UsingSeat) return; Set(Wants with { Place = new Place() }, "got up"); return; }
        if (p.Kind == At.Wander && !legs.Wandering && placeAge > 0.5f) { Set(Wants with { Place = new Place() }, "done walking"); return; }
        if (p.Kind == At.ByYou && !legs.Beckoned && p.Side != Spot.Closer && placeAge > 1f && Flat(you.At, p.You) > 1.5f) { Set(Wants with { Place = new Place() }, "with you again"); return; }

        // Sitting on the ground, or not.
        if (Wants.Low && legs.Standing && lowIn <= 0 && legs.Still) { legs.Sit(); lowIn = 4f; return; }
        if (!Wants.Low && legs.Seated && !legs.UsingSeat && lowIn <= 0) { legs.GetUp(); lowIn = 3f; return; }

        // And what she's to be doing.
        if (Wants.Doing is not { } deed)
        {
            if (body.Keeps != null && startIn <= 0) { body.Stop(); startIn = 1f; }
            return;
        }
        // Something else than she's at now.
        if (body.Keeps is { } other && !other.Equals(deed.Name, StringComparison.OrdinalIgnoreCase)) { if (startIn <= 0) { body.Stop(); startIn = 0.6f; } return; }
        if (body.Keeps != null || body.Acting || startIn > 0 || !legs.Settled && p.Kind != At.With || !legs.Still) { if (body.Keeps != null) starts = 0; return; }
        if (!legs.Standing) { if (lowIn <= 0) { legs.GetUp(); lowIn = 3f; } return; }
        // Turned the right way before it begins.
        if (Facing() is { } f && !Faces(f, 0.6f) && (turnFirst += dt) < 1.8f) return;
        turnFirst = 0;
        if (++starts > 3)
        {
            Wrong("doesn't start", $"She should be doing {deed.Name}, but it doesn't start");
            Set(Wants with { Doing = null }, "it doesn't start");
            return;
        }
        startIn = 2.5f;
        body.Start(deed.Name, false, false);
    }
    private Vector3? Goal(Place p) => p.Kind == At.By ? Find(p.Who)?.At : p.Here;
    private float nearing;
    // On her way with you, since where she's to be is still too far off.
    private bool coming, hop;
    private float turnFirst;
    // Only going back to where she stood, exactly there.
    private bool back;

    private bool Near(Place p) => p.Kind switch
    {
        At.Spot => p.Inside && Flat(p.Here, legs.Position) < 0.4f,
        At.ByYou => false,
        _ => false,
    };

    private void Arrived()
    {
        placed = Placed.There;
        tries = 0;
        back = false;
        stood = legs.Position;
        theirs = Find(Wants.Place.Who)?.At ?? default;
        // From here on she just stands there. Beside you she goes on minding which way you turn.
        if (Wants.Place.Kind is At.Spot or At.By) legs.Relax();
        startIn = MathF.Max(startIn, 0.2f);
        if (Wants.Place is { Kind: At.ByYou, Side: Spot.Closer }) { legs.Relax(); Wants = Wants with { Place = new Place { Kind = At.Spot, Here = legs.Position, Leash = 1.8f, You = you.At } }; }
    }

    private void GiveUp(Place p)
    {
        if (Wants.Place.Told) Wrong("no way", "She was sent somewhere, but couldn't find a way there");
        // Then it's wherever she got to.
        stood = legs.Position;
        if (p.Kind == At.By || !p.Told) { Wants = Wants with { Place = p.Dance ? p with { Here = legs.Position } : new Place() }; if (p.Dance) (placed, stood) = (Placed.There, legs.Position); }
        else Wants = Wants with { Place = p with { Here = legs.Position, Inside = true } };
    }

    private void Set2(Place p)
    {
        placed = Placed.Going;
        legs.AtPlace = legs.NoWayThere = legs.VisitReady = false;
        // A long way: one stretch after another.
        hop = (back ? stood : Goal(p)) is { } far && p.Kind is At.Spot or At.By && Flat(far, legs.Position) > 13f;
        if (hop)
        {
            var goal = back ? stood : Goal(p)!.Value;
            legs.GoToPlace(legs.Position + Vector3.Normalize((goal - legs.Position) with { Y = 0 }) * 9f, true);
            return;
        }
        switch (p.Kind)
        {
            case At.With: if (legs.UsingSeat) legs.GetUp(); legs.Relax(); placed = Placed.There; break;
            case At.Wander: legs.Wander(p.Jog, p.For); placed = Placed.There; break;
            case At.ByYou when p.Side == Spot.Closer: legs.ComeClose(); break;
            case At.ByYou: legs.ComeHere(p.Side, false); break;
            case At.Seat: if (!legs.SitOn(p.Here, p.Facing)) placed = Placed.No; break;
            case At.By when back: legs.GoToPlace(stood, true); break;
            case At.By:
                var id = p.Who;
                if (p.Side is Spot.Closer) legs.GoUpTo(() => Find(id)?.At, 0.75f, null, () => Find(id)?.Facing ?? 0f, 0.5f);
                else legs.StandBy(() => Find(id)?.At, () => Find(id)?.Facing ?? 0f, p.Side);
                break;
            default:
                if (back) legs.GoToPlace(stood, true);
                else if (Near(p)) { Arrived(); }
                else legs.GoToPlace(p.Here, p.Inside, p.Side is Spot.Front or Spot.Behind ? p.Side : null);
                break;
        }
    }

    /// <summary>What she's to be turned to at this moment, or null if that's up to her.</summary>
    private Vector3? Facing()
    {
        if (moment is { Who: not 0 } m) return Find(m.Who)?.At;
        if (Wants.Turn is { } t)
        {
            if (t.Who != 0)
            {
                if (Find(t.Who) is { } them && Flat(them.At, legs.Position) < 15f) return them.At;
                Wants = Wants with { Turn = null };
                return null;
            }
            if (t.Thing is { } thing) return thing;
            if (t.Way is { } way) return legs.Position + new Vector3(MathF.Sin(way), 0, MathF.Cos(way)) * 5f;
        }
        return Wants.Place is { Look: { } look } && placed == Placed.There ? look : null;
    }

    private void Face()
    {
        // Walking along with you she looks where she's going.
        legs.Toward = legs.InChair || moment is { Now: Stage.Going } ? null : Facing();
    }

    /// <summary>Whether she's to stay where she is, for her legs.</summary>
    public bool Stand => moment is { Now: not Stage.Going } || Wants.Place.Told && Wants.Place.Kind != At.Wander && !coming || !coming && Wants.Place.Kind is At.Spot or At.By or At.Seat && placed is Placed.There or Placed.Failed or Placed.No && moment is not { Now: Stage.Going };
    /// <summary>In the middle of something short: no walking off.</summary>
    public bool Committed => moment is { Now: Stage.Doing, Only: false };
    /// <summary>What she's with right now, for the report.</summary>
    public string State => $"{Say(Wants)} | {placed}{(moment is { } m ? $" | {m.By}: {m.Why}, {m.Now}" : string.Empty)}{(todo.Count > 0 ? $" | to do: {string.Join(", ", todo.Select(t => t.Step.Wish))}" : string.Empty)}{(under is { } u ? $" | on: {u.Wish}" : string.Empty)}{(Held ? " | held" : string.Empty)}";
}
