using System.Numerics;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AiCompanion;

/// <summary>When she joins in with people dancing, and when she's done. Has no game code in it.</summary>
public sealed class DanceFloor(int seed = 0)
{
    private readonly Random random = seed == 0 ? new Random() : new Random(seed);
    private float seen, gone, after, rest;
    private bool refused;

    /// <summary>She's dancing because of the others, or on her way to it.</summary>
    public bool Joined { get; private set; }

    /// <summary>She did something else in the meantime. After a few minutes she looks again whether you're still dancing. If she was told to stop, she leaves it at that until everyone's done.</summary>
    public bool SittingOut { get; private set; }

    public enum Step { Nothing, Join, Stop }

    public bool Refused => refused;

    /// <summary>She was already dancing with them before a reload.</summary>
    public void Resume() { Joined = true; SittingOut = false; }

    /// <summary>Something short got her out of it. She has another look in a moment, rather than in a few minutes.</summary>
    public void Soon() { if (SittingOut) rest = MathF.Min(rest, 6f); }

    /// <summary>You told her not to dance, or that she may again.</summary>
    public void Told(bool stop)
    {
        refused = stop;
        if (!stop) rest = 0;
    }

    /// <summary>Are most of the people you know dancing? At least two of them. Once she's in, half of them is enough, so one taking a break doesn't end it.</summary>
    public static bool Most(int dancing, int near, bool joined) => joined ? dancing > 0 && dancing * 2 >= near : dancing >= 2 && dancing * 2 > near;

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
            Joined = SittingOut = refused = false;
            seen = after = 0;
            return was ? Step.Stop : Step.Nothing;
        }
        gone = 0;
        if (Joined)
        {
            if (!still) { Joined = false; SittingOut = true; rest = 120f + (float)random.NextDouble() * 120f; }
            return Step.Nothing;
        }
        if (refused) return Step.Nothing;
        if (SittingOut)
        {
            if ((rest -= dt) > 0 || !free) return Step.Nothing;
            SittingOut = false;
            seen = after = 0;
        }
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
    /// <summary>
    /// "Turn on the dog sit mod, sit down, pose 1": the pose is for sitting, also if she isn't down yet when its turn comes. And the mod's only turned on,
    /// as what to do with it is said right there. If it isn't said whether to sit or stand, the mod that has that very pose decides.
    /// </summary>
    /// <param name="poses">The poses a mod changes.</param>
    public static List<Answer> Posed(List<Answer> steps, Func<string, IReadOnlyCollection<(bool Seated, int Number)>> poses)
    {
        var all = steps.ToList();
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i] is not { Wish: Wish.NextPose, Pose: >= 0 and var number } step) continue;
            var last = all.FindLastIndex(i, s => s.Wish is Wish.Sit or Wish.Seat or Wish.GetUp or Wish.Follow or Wish.Wander || s.Wish is Wish.Go or Wish.Place && s.Sit || s is { Wish: Wish.Place, Worn: Places.Sit });
            var mods = all.Select((s, at) => (s, at)).Where(x => x.at < i && x.s.Wish == Wish.ModOn).Select(x => (x.at, x.s.Emote, Has: poses(x.s.Emote))).Where(x => x.Has.Count > 0).ToList();
            if (!step.Sit && !step.Up)
            {
                if (last >= 0) step = all[last].Wish is Wish.Sit or Wish.Seat or Wish.Go or Wish.Place ? step with { Sit = true } : step with { Up = true };
                else if (mods.LastOrDefault(m => m.Has.Any(p => p.Number == number)) is { Has.Count: > 0 } its) step = its.Has.Any(p => p == (true, number)) && !its.Has.Contains((false, number)) ? step with { Sit = true } : step with { Up = true };
            }
            // Whose pose it is, so she lets go of it when that mod goes off.
            if (mods.LastOrDefault(m => m.Has.Contains((step.Sit, number))) is { Has.Count: > 0 } whose && (step.Sit || step.Up)) step = step with { Emote = whose.Emote };
            foreach (var (at, _, _) in mods) all[at] = all[at] with { Still = true };
            all[i] = step;
        }
        return all;
    }

    public static List<Answer> AfterMod(List<Answer> steps, string message)
    {
        var at = steps.FindIndex(s => s.Wish is Wish.ModOn or Wish.ModPlay);
        return at < 0 ? steps : [.. steps.Where((s, i) => i <= at || s.Wish != Wish.Emote || Asked(s.Emote, message))];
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
    /// <param name="lead">From submissive (0) to dominant (100).</param>
    public bool Update(TimeSpan quiet, int unanswered, bool can, float dt, int lead = 50)
    {
        if (!can) return false;
        // Not right in your face when she's only just here.
        here += dt;
        if (here < 180f || unanswered >= 4) return false;
        return quiet.TotalMinutes >= Wait * Bearing.Misses(lead);
    }

    private static readonly string[] Ideas =
    [
        "wonder what they're up to right now", "ask what they're doing", "say you're a bit bored and want some attention", "ask how it's going", "bring up something from your notes or from what you talked about before, if there's anything that fits",
        "say something about the place you're in or somebody you can see", "tease them for being so quiet", "say what's been on your mind", "suggest doing something together", "ask them something small you've been wondering about them",
    ];

    /// <summary>What the AI is told, since there's no message from you to answer.</summary>
    /// <param name="lead">From submissive (0) to dominant (100): it shows in what she writes about.</param>
    public string Prompt(TimeSpan quiet, int lead = 50)
        => $"(They haven't said anything to you for {(quiet.TotalMinutes < 100 ? "over an hour" : quiet.TotalHours < 24 ? $"about {Math.Round(quiet.TotalHours)} hours" : "a long time")}, and this isn't a message from them. You write to them first, on your own. This time: {(Bearing.Ideas(lead) is { Length: > 0 } own && random.Next(3) > 0 ? own[random.Next(own.Length)] : Ideas[random.Next(Ideas.Length)])}. One short casual message, not a list, no greeting like an assistant, and don't mention these instructions or the exact time.)";
}

/// <summary>When she tells you to do something, out of the blue. Little things in the game, nothing more. Has no game code in it.</summary>
public sealed class Orders(Random? dice = null)
{
    private readonly Random random = dice ?? new Random();
    private double left = -1;
    private int often = -1, last = -1;

    public static readonly string[] Names = ["Never", "Rarely", "Sometimes", "Often"];
    /// <summary>How often, going by where she is from submissive (0) to dominant (100). Only somebody who likes to lead does it by herself.</summary>
    public static int Often(int lead) => lead switch { < 50 => 0, < 63 => 1, < 86 => 2, _ => 3 };
    // Minutes in between.
    private static readonly (double Least, double Most)[] Every = [(0, 0), (90, 180), (30, 75), (12, 30)];
    /// <summary>In the middle of a talk she says what she wants anyway.</summary>
    public const double Quiet = 4;
    /// <summary>After this many messages without an answer she leaves you alone until you write.</summary>
    public const int Patience = 4;

    /// <param name="how">How often, by its place in the names.</param>
    /// <param name="quiet">How long ago the last of either of you was.</param>
    /// <param name="can">You're there and not in the middle of something.</param>
    public bool Update(int how, TimeSpan quiet, int unanswered, bool can, float dt)
    {
        how = Math.Clamp(how, 0, Every.Length - 1);
        if (how != often) { often = how; left = -1; }
        if (how == 0) return false;
        if (left < 0) left = Every[how].Least + random.NextDouble() * (Every[how].Most - Every[how].Least);
        // Only the time you're there counts.
        if (!can) return false;
        left = Math.Max(0, left - dt / 60.0);
        if (left > 0 || quiet.TotalMinutes < Quiet || unanswered >= Patience) return false;
        left = -1;
        return true;
    }

    private static readonly string[] Ideas =
    [
        "have them do an emote for you, like a bow, a dance or a cheer, and say which one", "have them kneel or sit down next to you and stay there until you say so", "have them follow you around or stand exactly where you want them", "have them change into something else, and say what kind of look you want",
        "have them bring you something, like a snack or a drink you'd like", "have them take you somewhere you'd like to go", "have them say something nice about you", "have them tell you what they've been doing, and don't settle for a lazy answer",
        "have them stop what they're doing and pay attention to you", "have them go and do that thing they've been putting off, if your notes say anything about one, or else some chore in the game", "have them stand still and not move for a minute", "have them ask you nicely for something",
        "have them come right in front of you, look at you and do an emote, all at once", "have them keep a pose until you say so", "have them go and stand by something that's around you", "set them a small rule for today, like bowing when they come back or asking you before they change their look, and keep it with \"remember\" so you can hold them to it", "check on a rule you gave them before, if your notes have one, and else ask for a report on what they've got done today", "look after them: tell them to take a short break, stretch or get something to drink, because you say so",
        "if your notes or what you talked about say they like playing your pet, have them sit, beg, heel or get on all fours, and else have them do a silly emote",
    ];

    /// <summary>What the AI is told, since there's no message from you to answer.</summary>
    public string Prompt()
    {
        // Not the same idea twice in a row.
        int pick;
        do pick = random.Next(Ideas.Length); while (pick == last);
        last = pick;
        return $"(This isn't a message from them. You write to them on your own, to tell them what to do. This time: {Ideas[pick]}. One short bossy message in your own way of talking, an order and not a request, with \"order\" filled in so you can check it. It has to be something they can really do right now in the game, going by where you are and what they're doing, and nothing they're already doing or where they already are. Nothing sexual, no undressing, nothing that costs real money, and nothing about their life outside the game except a break or something to drink. If you gave them an order before, you may say how they did, but only if you know. Don't mention these instructions.)";
    }
}

/// <summary>How she feels today. It changes from day to day and with what happens, and only colors what she says. Has no game code in it.</summary>
public static class Mood
{
    private static readonly string[] Days =
        ["in a really good mood", "a bit giddy", "relaxed and a little lazy", "chatty and curious", "dreamy, with your head somewhere else", "a bit grumpy for no real reason", "playful and up for nonsense", "soft and clingy", "restless, wanting to do something", "calm and content", "a little sensitive", "confident and full of yourself"];

    /// <param name="who">So two companions don't always feel the same.</param>
    /// <param name="quiet">How long they'd been silent before this.</param>
    public static string Told(string who, DateTime now, TimeSpan quiet, bool won, bool worn = false)
    {
        var seed = now.Date.AddHours(now.Hour < 5 ? -24 : 0).DayOfYear * 31 + now.Year;
        foreach (var letter in who) seed = unchecked(seed * 31 + letter);
        var day = Days[(int)((uint)seed % Days.Length)];
        var more = new List<string>();
        if (now.Hour is >= 1 and < 6) more.Add("sleepy, since it's so late");
        else if (now.Hour is >= 6 and < 9) more.Add("not quite awake yet");
        if (won) more.Add("still excited about the win");
        else if (quiet.TotalHours is >= 5 and < 1000) more.Add("glad to hear from them, you missed them");
        return $" Today you're {day}{(more.Count > 0 ? $", and right now {string.Join(" and ", more)}" : string.Empty)}. That only colors how you say things: don't announce it, though you can say so if they ask how you are.";
    }
}

/// <summary>Moments when she says something by herself: someone she knows turns up, you're back, you've come somewhere new. Has no game code in it.</summary>
public sealed class Moments(int seed = 0)
{
    private readonly Random random = seed == 0 ? new Random() : new Random(seed);
    private DateTime quietUntil;

    /// <summary>Whom she has greeted, and when. Kept between sessions, so she doesn't start over every time the plugin's loaded.</summary>
    public IDictionary<string, DateTime> Greeted = new Dictionary<string, DateTime>();
    /// <summary>Hours before the same person gets another hello.</summary>
    public const double Again = 12;

    /// <summary>Greets each person once, and then not for the rest of the day.</summary>
    public bool Greets(string who, DateTime now)
    {
        // A clock that was set back doesn't keep her quiet forever.
        if (Greeted.TryGetValue(who, out var last) && now >= last && now - last < TimeSpan.FromHours(Again)) return false;
        if (Greeted.Count > 400) foreach (var old in Greeted.Where(g => now - g.Value > TimeSpan.FromHours(Again)).Select(g => g.Key).ToList()) Greeted.Remove(old);
        Greeted[who] = now;
        return true;
    }

    /// <summary>A remark that isn't needed, so only sometimes, and never two in short order.</summary>
    public bool Remarks(double chance, DateTime now)
    {
        if (now < quietUntil || random.NextDouble() >= chance) return false;
        quietUntil = now.AddMinutes(25 + random.NextDouble() * 35);
        return true;
    }

    /// <summary>"Anna, Bob and Cleo".</summary>
    public static string Names(IReadOnlyList<string> names) => names.Count <= 1 ? string.Concat(names) : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";

    private static readonly string[] Hellos = ["hi {0}, nice to see you again", "hey {0}, good to see you again", "hi {0}! good to see you", "hey {0}, how have you been", "hello again {0}", "hi {0}, nice to have you here"];
    private int lastHello = -1;

    /// <summary>A plain, friendly hello to someone she's met before. Never the same one twice in a row.</summary>
    public string Plain(string names)
    {
        var at = random.Next(Hellos.Length);
        if (at == lastHello) at = (at + 1) % Hellos.Length;
        return string.Format(Hellos[lastHello = at], names);
    }
}

/// <summary>The way people really type: a message in two goes, or a typo and then the word again. Has no game code in it.</summary>
public static class Typing
{
    /// <summary>What she sends, one after another, and how long each takes her after the one before.</summary>
    public static List<(string Line, float After)> Send(string line, Random random)
    {
        // Not when it's a scene, or something that should be exactly so.
        if (line.Contains('*') || line.Contains('"') || line.Any(char.IsDigit) || line.Contains("://")) return [(line, 0)];
        var parts = new List<string> { line };
        // Two thoughts, two messages.
        if (random.NextDouble() < 0.4 && System.Text.RegularExpressions.Regex.Matches(line, @"(?<=[a-z]{2}[.!?]) (?=\S)|(?<=\w{2}), (?=(but|and also|also|wait|anyway|oh)\b)") is { Count: > 0 } cuts)
        {
            var at = cuts[cuts.Count / 2];
            var (first, rest) = (line[..at.Index].TrimEnd('.'), line[(at.Index + at.Length)..]);
            if (first.Length > 7 && rest.Length > 7) parts = [first, rest];
        }
        if (random.NextDouble() < 0.045 && Slip(parts[^1], random) is { } slip) parts = [.. parts.SkipLast(1), slip.Wrong, slip.Fix];
        return [.. parts.Select((p, i) => (p, i == 0 ? 0f : p.StartsWith('*') ? 1.3f + (float)random.NextDouble() : 0.9f + MathF.Min(3f, p.Length * 0.04f)))];
    }

    /// <summary>Two letters the wrong way round in one of the longer words, and the word again the way it should be.</summary>
    public static (string Wrong, string Fix)? Slip(string line, Random random)
    {
        var words = System.Text.RegularExpressions.Regex.Matches(line, @"(?<![\p{L}'])[a-z]{5,9}(?![\p{L}'])").Where(w => Enumerable.Range(1, w.Length - 3).Any(i => w.Value[i] != w.Value[i + 1])).ToList();
        if (words.Count == 0) return null;
        var word = words[random.Next(words.Count)];
        var spots = Enumerable.Range(1, word.Length - 3).Where(i => word.Value[i] != word.Value[i + 1]).ToList();
        var at = spots[random.Next(spots.Count)];
        var wrong = word.Value[..at] + word.Value[at + 1] + word.Value[at] + word.Value[(at + 2)..];
        return (line[..word.Index] + wrong + line[(word.Index + word.Length)..], $"*{word.Value}");
    }
}

/// <summary>What she thinks of a place. Always the same for the same place, so she has her favorites. Has no game code in it.</summary>
public static class Taste
{
    private static readonly string[] Feelings =
        ["one of your favorite places in the whole world", "you like it here, it feels like home", "it's pretty and it makes you a bit dreamy", "it's fine, nothing special", "you get bored here quickly", "it's a little too loud for you, but you'd never say no to coming along", "something about it gives you the creeps", "you always find something new to look at here", "it makes you want to run around and explore", "it's nice, but you'd rather be somewhere cozier"];

    /// <param name="days">On how many days she's been here before.</param>
    public static string Of(string who, string place, int days)
    {
        var seed = 17;
        foreach (var letter in who + "|" + place) seed = unchecked(seed * 31 + letter);
        return $" What you think of this place: {Feelings[(int)((uint)seed % Feelings.Length)]}. {(days <= 1 ? "It's the first time you two are here together." : days < 6 ? $"You two have been here on {days} days." : "You two are here all the time.")}";
    }
}

/// <summary>Going back to where she was, and going on with what she did. Has no game code in it.</summary>
public static class WayBack
{
    private const System.Text.RegularExpressions.RegexOptions Any = System.Text.RegularExpressions.RegexOptions.IgnoreCase;

    /// <summary>"Come back to where you're standing now", "go back to your spot". Not "come back", which is to you.</summary>
    public static bool Returns(string message)
        => System.Text.RegularExpressions.Regex.IsMatch(message, @"\b(?:go|goes|come|get|walk|run|head|move|return|be|step)\b(?:\s+(?:right|straight|all the way|then|over))*\s+(?:back\s+)?(?:(?:in)?to\s+|at\s+|in\s+)?(?:(?:your|the|that|ur)\s+(?:exact\s+)?(?:(?:same|old|last|original|previous|first|dance|dancing)\s+)*(?:spot|place|position)\b(?!\s+(?:of|next|by|in|on|near|behind)\b)|(?:exactly\s+)?where\s+(?:you|u|ya)(?:\s+(?:are|were|was|just|had|have|stood|danced|stand)\b|['’]?re\b))", Any)
           && !System.Text.RegularExpressions.Regex.IsMatch(message, @"\b(?:don'?t|do not|never|didn'?t|did you|why)\b", Any);

    /// <summary>With the AI's "come back", which would be to you, turned into that. And put in if it's missing: after what she does at someone else, before the rest.</summary>
    public static List<Answer> Settle(List<Answer> steps)
    {
        var all = steps.ToList();
        var at = all.FindIndex(s => s.Wish is Wish.Go or Wish.Nudge && s.At.Length == 0 || s.Wish is Wish.Follow or Wish.Back);
        if (at < 0) { at = all.FindLastIndex(s => s.At.Length > 0) + 1; all.Insert(at, new Answer(string.Empty)); }
        all[at] = new Answer(string.Empty, Wish.Back);
        // Facing the same way comes with it.
        return [.. all.Where((s, i) => i == at || !(i > at && s.Wish is Wish.Turn or Wish.SameWay or Wish.LookAway) && s.Wish is not (Wish.Back or Wish.Follow or Wish.Wait) && !(s.Wish is Wish.Go or Wish.Nudge && s.At.Length == 0))];
    }

    /// <summary>"Continue dancing".</summary>
    public static bool Continues(string message) => System.Text.RegularExpressions.Regex.IsMatch(message, @"\b(?:continu\w*|keep(?:\s+on)?|carry\s+on|resume|go\s+on|(?:go|get|come)\s+back\s+to)\b(?:\s+(?:with|to|on|the|your|that|same))*\s+danc", Any)
        && !System.Text.RegularExpressions.Regex.IsMatch(message, @"\b(?:another|different|other|new)\b.{0,12}\bdanc", Any);
}

/// <summary>Someone who's dancing: where, and which way they face.</summary>
public readonly record struct Dancer(Vector3 At, float Facing);

/// <summary>Where to stand among people who are dancing. Has no game code in it.</summary>
public static class DanceSpot
{
    public enum Shape { Nobody, One, Pair, Line, Circle, Crowd }

    /// <summary>"Find a better spot to dance", "get in the circle", "dance closer to the others". Which spot that is, she works out from where everyone stands, and not from the furniture.</summary>
    /// <param name="dances">She's dancing, so "find a better spot" can only be about that.</param>
    public static bool Asked(string message, bool dances)
    {
        const System.Text.RegularExpressions.RegexOptions any = System.Text.RegularExpressions.RegexOptions.IgnoreCase;
        bool Has(string p) => System.Text.RegularExpressions.Regex.IsMatch(message, p, any);
        // With a place of its own, like "by the pond", it's that place.
        if (Has(@"\b(don'?t|do not|never|did|didn'?t|why|what|how)\b|^\W*who\b") || Has(@"\b(sit|seat|sleep|chair)\b")) return false;
        var dance = Has(@"\bdanc");
        if (InMiddle(message)) return true;
        if ((dance || dances) && Has(@"\b(?:come|get|go|move|dance|step|scoot|be|stand)\b.{0,20}\b(?:closer|nearer|near|close)(?: to)? (?:us|the others|the group|everyone|everybody|the rest|the circle)\b")) return true;
        var spot = Has(@"\b(find|get|pick|choose|take|look for|move to|go to|go|try|use|need|want)\b.{0,25}\b(better|good|nicer?|different|other|another|new|proper|closer|best)\s+(dance\s+|dancing\s+)?(spot|place|position)\b");
        if (spot) return (dance || dances) && !Has(@"\b(?:spot|place|position)\b\s+(?:to dance\s+|for dancing\s+)?(?:by|near|next to|beside|in|on|behind|in front of|at)\s+(?!(?:the )?(?:others|group|circle|crowd|line|middle|us|everyone|everybody|them)\b)");
        return Has(@"\b(?:get|go|come|move|step|fit|be|stand|dance|join)\b.{0,20}\b(?:in|into|to|with|closer to|near|by|next to)\s+(?:the |our |this |that )?(?:dance )?(?:circle|dance ?floor|dancers|dancing|others who|line of dancers)\b")
               || (dance || dances) && Has(@"^\W*(?:(?:ok|okay|now|please|and|hey|go|come|can you|could you)\s+)*(?:get|go|come|move|step|dance|join|stand)\b(?:\s+(?:over|up|in|closer|back))*(?:\s+(?:to|with|by|near|next to|in with))?\s+(?:the others|the group|everyone|everybody|the rest|us)\b");
    }

    /// <summary>"Get in the middle of our circle". The middle of a room or a pond is something else.</summary>
    public static bool InMiddle(string message)
        => System.Text.RegularExpressions.Regex.IsMatch(message, @"\b(?:get|go|come|move|step|stand|dance|be|hop|jump|run|walk|into|in|to)\b.{0,25}\b(?:the )?(?:middle|cent(?:er|re))\b(?:\s+of\s+(?:(?:our|the|this|that|your|my)\s+)?(?:little\s+|dance\s+|dancing\s+)?(?:circle|group|crowd|dance ?floor|dancers|ring|party|line|us|everyone|everybody|them|it all|all of us|all of them)\b|\s*(?:$|[,.!?]|and\b|so\b|then\b|to dance|please|now))", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
           && !System.Text.RegularExpressions.Regex.IsMatch(message, @"\b(?:don'?t|do not|never|did|why|who is|who'?s|what)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The middle of the people standing together.</summary>
    public static Vector3? Middle(IReadOnlyList<Dancer> people)
    {
        if (people.Count < 2) return null;
        var core = people.OrderBy(d => people.Sum(o => Far(o.At, d.At))).First().At;
        var group = people.Where(d => Far(d.At, core) < 6f).ToList();
        if (group.Count < 2) return null;
        var middle = group.Aggregate(Vector3.Zero, (sum, d) => sum + d.At) / group.Count;
        return Ring(group, middle) is { } ring ? ring.Middle with { Y = middle.Y } : middle;
    }

    private static float Far(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
    private static Vector3 Way(float turn) => new(MathF.Sin(turn), 0, MathF.Cos(turn));

    /// <summary>The good spots, best first, and where to look from there.</summary>
    /// <param name="from">Where she is now.</param>
    /// <param name="fine">She's standing well already.</param>
    public static List<Vector3> Find(IReadOnlyList<Dancer> dancers, Vector3 from, out Vector3 look, out Shape shape, out bool fine)
    {
        (look, shape, fine) = (from, Shape.Nobody, false);
        if (dancers.Count == 0) return [];
        // Someone far off from the rest doesn't count.
        var core = dancers.OrderBy(d => dancers.Sum(o => Far(o.At, d.At))).First().At;
        var group = dancers.Where(d => Far(d.At, core) < 6f).ToList();
        var middle = group.Aggregate(Vector3.Zero, (sum, d) => sum + d.At) / group.Count;
        look = middle;
        var nearest = group.Min(d => Far(d.At, from));
        var level = MathF.Abs(from.Y - middle.Y) < 1f;
        var spots = new List<Vector3>();
        if (group.Count == 1)
        {
            shape = Shape.One;
            // In front of you, where you can see each other.
            fine = level && nearest is > 0.8f and < 2.4f && Ahead(group[0], from) > 0.2f;
            foreach (var side in new[] { 0f, 0.5f, -0.5f, 1f, -1f, 1.6f, -1.6f }) spots.Add(group[0].At + Way(group[0].Facing + side) * 1.6f);
            return spots;
        }

        // How long and how wide the group is.
        float xx = 0, zz = 0, xz = 0;
        foreach (var d in group) { var (x, z) = (d.At.X - middle.X, d.At.Z - middle.Z); xx += x * x; zz += z * z; xz += x * z; }
        var along = Way(MathF.PI / 2f - 0.5f * MathF.Atan2(2 * xz, xx - zz));
        var across = new Vector3(along.Z, 0, -along.X);
        var wide = group.Max(d => MathF.Abs(Vector3.Dot(d.At - middle, across)));
        var length = group.Max(d => MathF.Abs(Vector3.Dot(d.At - middle, along)));
        if (group.Count == 2 || wide < MathF.Max(0.6f, length * 0.28f))
        {
            shape = group.Count == 2 ? Shape.Pair : Shape.Line;
            // In front of them, going by which way most of them face. If they face each other, either side will do.
            var ahead = group.Sum(d => Vector3.Dot(Way(d.Facing), across)) / group.Count;
            var front = MathF.Abs(ahead) > 0.35f ? MathF.Sign(ahead) : Vector3.Dot(from - middle, across) < 0 ? -1f : 1f;
            var side = Vector3.Dot(from - middle, across) * front;
            fine = level && side is > 0.9f and < 2.6f && MathF.Abs(Vector3.Dot(from - middle, along)) < length + 0.6f && nearest > 0.75f;
            foreach (var away in new[] { 1.7f, 2.1f, 1.4f })
                foreach (var shift in new[] { 0f, 0.7f, -0.7f, 1.4f, -1.4f })
                    if (MathF.Abs(shift) <= length + 0.5f) spots.Add(middle + across * (front * away) + along * shift);
            // No room in front: at the end of the line, then.
            spots.Add(middle + along * (length + 1.1f));
            spots.Add(middle - along * (length + 1.1f));
            return spots;
        }

        // Nobody in the middle, and everyone about as far from it: a circle. One with a piece missing pulls the average to one side, so the real middle is worked out.
        if (Ring(group, middle) is { } ring)
        {
            shape = Shape.Circle;
            look = ring.Middle;
            var turns = group.Select(d => MathF.Atan2(d.At.X - ring.Middle.X, d.At.Z - ring.Middle.Z)).Order().ToList();
            var gaps = turns.Select((t, i) => (Start: t, Size: i + 1 < turns.Count ? turns[i + 1] - t : turns[0] + MathF.Tau - t)).ToList();
            fine = level && MathF.Abs(Far(from, ring.Middle) - ring.Radius) < 0.6f && nearest > 0.75f;
            foreach (var (start, size) in gaps.OrderByDescending(g => g.Size - Far(ring.Middle + Way(g.Start + g.Size / 2f) * ring.Radius, from) * 0.02f))
            {
                // In the middle of the gap. If it's a big one, next to someone is good as well.
                spots.Add(ring.Middle + Way(start + size / 2f) * ring.Radius);
                var next = 1.3f / MathF.Max(ring.Radius, 0.8f);
                if (size > next * 2.5f) { spots.Add(ring.Middle + Way(start + next) * ring.Radius); spots.Add(ring.Middle + Way(start + size - next) * ring.Radius); }
            }
            // All closed up: right behind the widest gap.
            foreach (var (start, size) in gaps.OrderByDescending(g => g.Size)) spots.Add(ring.Middle + Way(start + size / 2f) * (ring.Radius + 0.9f));
            return spots;
        }

        shape = Shape.Crowd;
        var reach = group.Max(d => Far(d.At, middle));
        fine = level && nearest is > 0.75f and < 2f && Far(from, middle) < MathF.Max(reach, 1f) + 0.7f;
        return [.. group.SelectMany(d => new[] { 1.1f, 1.4f, 1.8f }.SelectMany(r => Enumerable.Range(0, 12).Select(i => d.At + Way(i * MathF.PI / 6f) * r))).OrderBy(p => Far(p, middle) + Far(p, from) * 0.15f)];
    }

    private static float Ahead(Dancer d, Vector3 at) => Vector3.Dot(Way(d.Facing), Vector3.Normalize(new Vector3(at.X - d.At.X, 0, at.Z - d.At.Z) + new Vector3(0, 0, 0.0001f)));

    /// <summary>The circle that fits best, or null if it isn't much of one.</summary>
    private static (Vector3 Middle, float Radius)? Ring(List<Dancer> group, Vector3 around)
    {
        if (group.Count < 3) return null;
        double sx = 0, sz = 0, sxx = 0, szz = 0, sxz = 0, sr = 0, sxr = 0, szr = 0, n = group.Count;
        foreach (var d in group)
        {
            double x = d.At.X - around.X, z = d.At.Z - around.Z, r = x * x + z * z;
            sx += x; sz += z; sxx += x * x; szz += z * z; sxz += x * z; sr += r; sxr += x * r; szr += z * r;
        }
        double a = sxx - sx * sx / n, b = sxz - sx * sz / n, e = szz - sz * sz / n, f = (sxr - sx * sr / n) / 2, g = (szr - sz * sr / n) / 2, det = a * e - b * b;
        if (Math.Abs(det) < 1e-4) return null;
        var middle = around + new Vector3((float)((f * e - g * b) / det), 0, (float)((a * g - b * f) / det));
        var far = group.Select(d => Far(d.At, middle)).ToList();
        var radius = far.Average();
        if (radius is < 0.9f or > 5.5f || far.Any(r => MathF.Abs(r - radius) > MathF.Max(0.45f, radius * 0.22f))) return null;
        // Three people always fit on some circle, so it has to go around far enough, or they have to look inward.
        var turns = group.Select(d => MathF.Atan2(d.At.X - middle.X, d.At.Z - middle.Z)).Order().ToList();
        var gap = turns.Select((t, i) => i + 1 < turns.Count ? turns[i + 1] - t : turns[0] + MathF.Tau - t).Max();
        var inward = group.Count(d => Ahead(d, middle) > 0.5f) * 2 > group.Count;
        return gap < (inward ? 4.6f : 3.4f) ? (middle, radius) : null;
    }
}
