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

/// <summary>When she tells you to do something, out of the blue. Little things in the game, nothing more. Has no game code in it.</summary>
public sealed class Orders(Random? dice = null)
{
    private readonly Random random = dice ?? new Random();
    private double left = -1;
    private int often = -1, last = -1;

    public static readonly string[] Names = ["Never", "Rarely", "Sometimes", "Often"];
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
    ];

    /// <summary>What the AI is told, since there's no message from you to answer.</summary>
    public string Prompt()
    {
        // Not the same idea twice in a row.
        int pick;
        do pick = random.Next(Ideas.Length); while (pick == last);
        last = pick;
        return $"(This isn't a message from them. You write to them on your own, to tell them what to do. This time: {Ideas[pick]}. One short bossy message in your own way of talking, an order and not a request. It has to be something they can really do right now in the game, going by where you are and what they're doing. Nothing sexual, nothing that costs real money, and nothing about their life outside the game. If you gave them an order before, you may say how they did, but only if you know. Don't mention these instructions.)";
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
