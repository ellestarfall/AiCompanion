using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>How things really are at this moment, seen from outside. Not what she thinks about it: if she's wrong about something, that's what has to be noticed.</summary>
public readonly record struct Facts
{
    /// <summary>How far away from you she is.</summary>
    public float Away { get; init; }
    public bool Running { get; init; }
    /// <summary>The last thing you told her was to stay somewhere, by the record of your orders.</summary>
    public bool AskedToStay { get; init; }
    /// <summary>She believes that she's been told to stay.</summary>
    public bool ThinksToStay { get; init; }
    /// <summary>On her way to somebody or some place.</summary>
    public bool Errand { get; init; }
    public bool Wanders { get; init; }
    public bool Fighting { get; init; }
    /// <summary>A friend has her.</summary>
    public bool Taken { get; init; }
    /// <summary>She believes you're holding, hugging or carrying her.</summary>
    public bool HeldByYou { get; init; }
    public bool Thinking { get; init; }
    /// <summary>Something you said that she hasn't looked at yet.</summary>
    public bool Unread { get; init; }
    /// <summary>How many things she still has to do.</summary>
    public int Steps { get; init; }
    /// <summary>In the middle of a change of clothes or mods.</summary>
    public bool Changing { get; init; }
    public bool Dancing { get; init; }
    public bool ToldToDance { get; init; }
    /// <summary>You or most of your friends are dancing.</summary>
    public bool Party { get; init; }
    /// <summary>Nothing speaks against her dancing too.</summary>
    public bool MayDance { get; init; }
    /// <summary>She's put something off, to go on with it later.</summary>
    public bool PutOff { get; init; }
    /// <summary>Syncing is on, but there's no connection.</summary>
    public bool CutOff { get; init; }
    /// <summary>She's standing in a pond, though nobody sent her in and you're not in it.</summary>
    public bool InWater { get; init; }
    /// <summary>She's dancing, but away from everyone who is.</summary>
    public bool Apart { get; init; }
    /// <summary>For how many seconds a rule of hers has been due.</summary>
    public float RuleDue { get; init; }
}

/// <summary>
/// Checks that she does what she should: comes along, reacts, does what she's told and what she says, answers, dances, keeps your rules.
/// Each check is about what can be seen from outside, and says so when it didn't happen. Changes nothing about her. Has no game code in it.
/// </summary>
/// <param name="tell">Something's wrong: a short name for it, and what it is.</param>
public sealed class Checks(Action<string, string> tell)
{
    public enum Area { Following, Reacting, Orders, Promises, Answers, Dancing, Rules, Looks, Talking, Moments }

    private sealed class Hope
    {
        public Area Area;
        public string Kind = string.Empty;
        public Func<string> What = null!;
        public Func<bool> Met = null!;
        public Func<bool> Off = null!;
        public float Left, Within;
        /// <summary>Does it over, once.</summary>
        public Action? Again;
    }

    private readonly List<Hope> open = [];
    private readonly Dictionary<string, float> wrong = [];
    private readonly Dictionary<Area, (int Fine, int Bad)> counts = [];
    private readonly Queue<(double At, string Line)> lines = new();
    private double now;
    private bool far;
    private int steps;

    /// <summary>From now on this should happen, or something's wrong.</summary>
    /// <param name="off">It doesn't have to happen after all, like when you've told her something else.</param>
    /// <param name="again">Before it counts as wrong she gets another go at it.</param>
    public void Expect(Area area, string kind, Func<string> what, float within, Func<bool> met, Func<bool> off, Action? again = null)
    {
        open.RemoveAll(h => h.Kind == kind);
        if (open.Count > 30) open.RemoveAt(0);
        open.Add(new Hope { Area = area, Kind = kind, What = what, Met = met, Off = off, Left = within, Within = within, Again = again });
    }

    public void Fine(Area area) => counts[area] = counts.GetValueOrDefault(area) is var c ? (c.Fine + 1, c.Bad) : default;

    public void Bad(Area area, string kind, string what)
    {
        var c = counts.GetValueOrDefault(area);
        counts[area] = (c.Fine, c.Bad + 1);
        tell(kind, what);
    }

    /// <summary>She's gone for now: nothing's expected of her.</summary>
    public void Clear() { open.Clear(); wrong.Clear(); far = false; steps = 0; }

    // Wrong for a moment is nothing. Wrong for that long is.
    private void Lasts(Area area, string kind, bool is_, float after, float dt, Func<string> what)
    {
        if (!is_) { wrong.Remove(kind); return; }
        var was = wrong.GetValueOrDefault(kind);
        wrong[kind] = was + dt;
        if (was < after && was + dt >= after) Bad(area, kind, what());
    }

    public void Update(in Facts f, float dt)
    {
        now += dt;
        foreach (var h in open.ToList())
        {
            if (h.Met()) { open.Remove(h); Fine(h.Area); }
            else if (h.Off()) open.Remove(h);
            else if ((h.Left -= dt) > 0) { }
            else if (h.Again is { } again) { (h.Again, h.Left) = (null, h.Within); again(); }
            else { open.Remove(h); Bad(h.Area, h.Kind, h.What()); }
        }

        var (away, count, due) = (f.Away, f.Steps, f.RuleDue);
        var bound = f.AskedToStay || f.Taken || f.Fighting;
        // Each time you go off and she comes along counts as one that went well.
        if (away > 10f) far = true;
        else if (far && away < 6f) { far = false; if (!bound) Fine(Area.Following); }
        Lasts(Area.Following, "stays behind", away > 10f && !bound && !f.Running && !f.Changing && !f.HeldByYou && !(f.Errand && away < 40f) && !(f.Wanders && away < 30f), 12f, dt, () => $"You went away, and she's still {away:F0} m off, though you never told her to stay");
        Lasts(Area.Orders, "stays for nothing", f.ThinksToStay && !f.AskedToStay && !f.Errand, 5f, dt, () => "She thinks you told her to stay, but you didn't");
        Lasts(Area.Moments, "held for nothing", f.HeldByYou && away > 12f, 10f, dt, () => $"She thinks you're holding her, but you're {away:F0} m away");
        Lasts(Area.Answers, "thinks forever", f.Thinking, 75f, dt, () => "She's been thinking about an answer for over a minute");
        Lasts(Area.Answers, "doesn't listen", f.Unread && !f.Thinking, 20f, dt, () => "You said something, and she isn't even thinking about it");
        // Any progress starts it over.
        if (count != steps) { steps = count; wrong.Remove("doesn't get on"); }
        Lasts(Area.Orders, "doesn't get on", count > 0 && !f.Wanders, 75f, dt, () => $"She still has {count} {(count == 1 ? "thing" : "things")} to do, and hasn't got on with it for over a minute");
        Lasts(Area.Looks, "stuck changing", f.Changing, 25f, dt, () => "She's been in the middle of changing for 25 seconds");
        Lasts(Area.Dancing, "sits it out", f.Party && !f.Dancing && f.MayDance, 330f, dt, () => "Everyone's been dancing for over five minutes, and she isn't, though nothing speaks against it");
        Lasts(Area.Dancing, "dances alone", f.Dancing && !f.Party && !f.ToldToDance, 45f, dt, () => "She's dancing by herself, though nobody else is and you didn't tell her to");
        Lasts(Area.Moments, "in the water", f.InWater, 6f, dt, () => "She's standing in the water, though nobody sent her there");
        Lasts(Area.Dancing, "dances apart", f.Dancing && f.Party && f.Apart && !f.AskedToStay, 60f, dt, () => "She's dancing, but away from everyone else who is");
        Lasts(Area.Moments, "never goes back", f.PutOff, 110f, dt, () => "She put off what she was doing and never went back to it");
        Lasts(Area.Moments, "cut off", f.CutOff, 240f, dt, () => "Syncing is on, but she's had no connection for four minutes");
        Lasts(Area.Rules, "rule waits", due > 90f && !f.Fighting && !f.Taken && !f.Thinking, 3f, dt, () => "Someone did something she has a rule for, and a minute and a half later she still hasn't done it");
    }

    /// <summary>She said something. The words aren't kept anywhere.</summary>
    public void Said(string line)
    {
        while (lines.Count > 0 && (now - lines.Peek().At > 1200 || lines.Count > 25)) lines.Dequeue();
        var plain = Regex.Replace(line.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
        if (plain.Length < 14) return;
        if (lines.FirstOrDefault(l => l.Line == plain) is { Line: not null } same) Bad(Area.Talking, "repeats herself", $"She said the very same thing twice, {Math.Max(1, (now - same.At) / 60):F0} min apart");
        else Fine(Area.Talking);
        lines.Enqueue((now, plain));
    }

    /// <summary>Whom she claims to be right next to, by their number, to compare with how far they really are.</summary>
    public static IEnumerable<int> Near(string line)
        => Regex.Matches(line, @"\b(?:elbow\w*|bump\w*(?: into)?|squish\w*|squash\w*|next to|beside|squeez\w*(?: \w+){0,2}|stepp?\w* on|touching|on top of|crowding|against)\s+(?:\w+\s+)?person (\d)\b", RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value[0] - '0');

    /// <summary>What she says she's doing or about to do, if that's something she can do. None if she only talks.</summary>
    public static Wish Promises(string line)
    {
        const RegexOptions any = RegexOptions.IgnoreCase;
        // Not if she won't, asks, or it depends on something.
        if (Regex.IsMatch(line, @"\b(not|never|won'?t|can'?t|don'?t|if|unless|when|maybe|later|would|could|should|was|were|used to|beg|make me)\b|n't\b|\?", any)) return Wish.None;
        const string me = @"(?:^|[.!,*]\s*|\b(?:ok(?:ay)?|fine|alright|yes|yeah|sure)[ ,]+)(?:i'?m |im |i am |i'?ll |ill |i will |gonna |i'?m gonna )?(?:just |already |right )?";
        if (Regex.IsMatch(line, me + @"(coming(?: over| to (?:you|u))?|on my way|be right there|right behind (?:you|u)|following (?:you|u))(?=\s*(?:[.!,*]|now\b|mommy\b|$))", any)) return Wish.Follow;
        if (Regex.IsMatch(line, me + @"(?:sitting down|sit down|take a seat|taking a seat)\b", any)) return Wish.Sit;
        if (Regex.IsMatch(line, me + @"(?:getting up|standing up|get up)(?=\s*(?:[.!,*]|now\b|$))", any)) return Wish.GetUp;
        if (Regex.IsMatch(line, me + @"(?:staying (?:right )?here|stay(?:ing)? put|waiting (?:right )?here|wait here)\b", any)) return Wish.Wait;
        return Wish.None;
    }

    /// <summary>How everything went so far, so it's plain that it was looked at.</summary>
    public string Told => counts.Count == 0 ? "nothing to check yet" : string.Join(", ", counts.OrderBy(c => c.Key).Select(c => $"{c.Key.ToString().ToLowerInvariant()} {c.Value.Fine} fine{(c.Value.Bad > 0 ? $" and {c.Value.Bad} not" : string.Empty)}"));
}
