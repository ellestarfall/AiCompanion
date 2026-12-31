using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

public enum Wish { None, Go, Jump, Spin, Emote, NextPose, Wander, Seat, Sit, GetUp, Follow, Wait, LookAtMe, LookAway, SameWay, Wave, Hug, Laugh, Bow, Cheer, Nod, Blush, Comfort, Undress, Dress, Outfit, ModOn, ModOff, ModPlay, Pace, Nudge, Turn, Target, Again, Keep, Party, Place, Back, Floor }

/// <summary>What she says, and what she does about it.</summary>
public readonly record struct Answer(string Line, Wish Wish = Wish.None, Spot Where = Spot.Beside, bool Sit = false, string Emote = "", bool Kneel = false, int? Pose = null, string At = "", bool Missing = false, bool Near = false, bool Other = false, bool Ground = false, bool Jog = false, float For = 0, string Worn = "", bool Up = false, int Times = 1, bool Still = false);

/// <summary>
/// Simple stand-in replies until the AI chat arrives. Has no game code in it.
/// </summary>
public sealed class Talk(int seed = 0)
{
    private readonly Random random = seed == 0 ? new Random() : new Random(seed);
    private string last = string.Empty;

    private const string Halt = @"\b(don'?t|do not|not to|stop|quit) (you )?(move|moving|follow|following|go anywhere|leave)\b|\b(stay|stand|wait|hold|sit) (right |over )?(here|there|put|still|where you are|in place)\b(?! (and|then) (dance|wave))|\bfreeze\b|\b(stay|wait) (for me|until)\b|^\W*(stay|wait|stop)\W*$";

    // First match wins, so requests come before small talk.
    private static readonly (string Pattern, Wish Wish, string[] Lines)[] Rules =
    [
        (@"\b(change|switch|different|another|other|next) (your )?(pose|position)\b|\bpose differently\b|\bnot like that\b", Wish.NextPose, ["How about this?", "Like this, then?"]),
        (Halt, Wish.Wait, ["Okay, not moving.", "I'll stay right here."]),
        (@"\b(don'?t|stop) follow|\b(wait|stay)\b(?! (nice|up late))|\bdon'?t move\b", Wish.Wait, ["Okay, I'll wait right here.", "Sure, I'm not going anywhere.", "I'll be here when you get back."]),
        (@"\bfollow\b|\blet'?s go\b|\bcome (on|with|along)\b|\bkeep up\b", Wish.Follow, ["Right behind you!", "Lead the way.", "Okay, let's go!"]),
        (@"\b(turn|look|face) (away|around|the other way)\b", Wish.LookAway, ["Okay, not peeking.", "Hm? Is this a surprise?"]),
        (@"\b(look|face) (the )?same (way|direction)|\b(look|face) (where|the way) i\b|\blook over there\b", Wish.SameWay, ["What are we looking at?", "Oh, over there?"]),
        (@"\b(look at|face|turn to(wards?)?|watch) me\b|\blook here\b", Wish.LookAtMe, ["Hm? What is it?", "I'm looking!"]),
        (@"\b(jump|hop|leap)\b(?! (on|in|into|to) (a|the|my|discord|voice|call))", Wish.Jump, ["Hup!", "Like this?", "Boing!"]),
        (@"\b(spin|twirl|pirouette)\b", Wish.Spin, ["Wheee!", "Ta-da!"]),
        (@"\bdance\b", Wish.None, ["You start, I'll join in!", "Show me your moves first."]),
        (@"\bhug\b|\bcuddle\b", Wish.Hug, ["Come here, you.", "Always."]),
        (@"\bwave\b", Wish.Wave, ["Like this?", "Hiii!"]),
        (@"\blaugh\b|\bsmile\b", Wish.Laugh, ["Hehe!", "You make it easy."]),
        (@"\bbow\b", Wish.Bow, ["At your service."]),
        (@"\bcheer\b", Wish.Cheer, ["You can do it!"]),
        (@"\b(sad|upset|tired|rough|awful|bad day|lonely|stressed)\b", Wish.Comfort, ["I'm sorry. Want to just stand here for a bit?", "That sounds hard. Do you have a friend you can tell about it, too?"]),
        (@"\b(love you|ily|cute|pretty|beautiful|adorable|gorgeous)\b", Wish.Blush, ["Oh! Stop it, you.", "You're going to make me blush.", "Well, look who's talking."]),
        (@"\bhow (are|r) (you|u)|\bhow'?s it going|\bhow do you feel|\byou ok", Wish.None, ["I'm good! How about you?", "Pretty happy, actually. You?", "Can't complain. Nice company."]),
        (@"\bwho are you|\bwhat'?s your name|\bwhat are you", Wish.None, ["I'm {name}! Your companion, remember?", "{name}, level 1 and proud of it."]),
        (@"\bwhere are (you|we)|\bwhat are you doing", Wish.None, ["Standing around, looking lovely.", "Wherever you are, mostly."]),
        (@"\b(thanks|thank you|thx|ty)\b", Wish.Nod, ["Any time!", "You're welcome.", "Of course."]),
        (@"\bsorry\b", Wish.Nod, ["It's fine, really.", "Already forgotten."]),
        (@"\b(good ?night|bye|goodbye|see you|cya|gn)\b", Wish.Wave, ["Bye for now!", "Good night. Rest well.", "See you soon!"]),
        (@"^\W*(hi+|hey+|hello+|heya|yo|hiya|sup|good (morning|evening|afternoon)|morning)\b", Wish.Wave, ["Hey, you!", "Hi! What are we up to?", "Hello there."]),
        (@"\b(lol|lmao|haha\w*|hehe\w*|xd)\b", Wish.Laugh, ["Hehe.", "Glad one of us is funny."]),
        (@"\bjoke\b", Wish.Laugh, ["Why don't chocobos tell secrets? They always squawk.", "I'd tell you a moogle joke, but you'd have to pay for it, kupo."]),
        (@"\?\s*$", Wish.None, ["Hmm, good question. I'm still learning.", "I'm not sure yet. Ask me again when I'm smarter?", "What do you think?"]),
    ];

    private static readonly string[] Fallback = ["Mm-hm.", "Oh, really?", "I'm listening.", "Heh, okay.", "I don't quite get that yet, but I like hearing it."];

    private static bool Has(string message, string pattern) => Regex.IsMatch(message, pattern, RegexOptions.IgnoreCase);

    /// <summary>"Stand on my left", "sit in front of me", "come here" and so on.</summary>
    private static (Wish Wish, Spot Where, bool Sit)? Movement(string m)
    {
        if (Has(m, @"\b(different|another|other|next) (pose|position)\b")) return null;
        if (Has(m, @"\b(stand|get|wake) up\b|\bon your feet\b|\brise\b|\bget off the (floor|ground)\b|\bcome back to life\b|\b(stop|quit) (dancing|playing dead|sleeping|lying|laying|that|it|doing)\b|\b(don'?t|stop) sit")) return (Wish.GetUp, default, false);
        var sit = Kneels(m) || Has(m, @"\bsit\b|\b(have|take|grab) a seat\b");
        Spot? where = null;
        if (Has(m, @"\b(give me (some )?(space|room)|back (up|off)|(step|move|go|scoot) back(?! (to|in|home))|too close)\b")) where = Spot.Back;
        else if (Has(m, @"\b(come|get|move|step|scoot) (a (bit|little) )?closer\b|^\W*((even|much|way|a|little|bit|still|no|just|come|scoot) )*closer\b|\b(come|get|move|stand|step|scoot|be|sit|stay) (over )?(here )?(and )?(stand |sit |get )?((really|very|super|right|so|real|much|even|way|extra|a lot|nice and|up) )*(close(r)?( to me| up)?\W*($|please|now)|close(r)? to me\b|up (against|to|on) me\b|against me\b)|\bas close as (you can|possible)\b|\b(right )?up against me\b")) where = Spot.Closer;
        else if (Has(m, @"\b(my|the|to|on) left\b|\bleft side\b")) where = Spot.Left;
        else if (Has(m, @"\b(my|the|to|on) right\b|\bright side\b")) where = Spot.Right;
        else if (Has(m, @"\bin front( of me)?\b|\bacross from me\b")) where = Spot.Front;
        else if (Has(m, @"\bbehind me\b")) where = Spot.Behind;
        else if (!Has(m, @"\bcome (on |along )?with me\b(?!.*\bsit\b)") && Has(m, @"\b(next to|beside|by|with) me\b") && (sit || Has(m, @"\b(stand|come|get|move|go|stay|walk over)\b"))
                 || Has(m, @"\bcome (over )?here\b|\bcome (right |on )?back\b(?! (to|in|from) (?!me\b))|\bget back here\b|\breturn to me\b|\bstop (wandering|walking|running|roaming|jogging|exploring)\b|\bcome over\b|\bover here\b|\bget over here\b|\bcome to me\b|^\W*here\W*$|\bby my side\b")) where = Spot.Beside;

        // "You were right behind me" isn't a request: it needs a doing word, or to be just the place itself.
        var asked = sit || Has(m, @"\b(stand|come|go|get|move|step|scoot|walk|be|stay|over|give|back|closer|too close)\b") || m.Trim().Split(' ').Length <= 4;
        if (where is { } spot && asked && !Has(m, @"\b(don'?t|did|were|was)\b")) return (Wish.Go, spot, sit);
        return sit && !Has(m, @"\b(don'?t|did|were|was)\b") ? (Wish.Sit, default, true) : null;
    }

    // Said on their own these are just conversation, not a request to act them out.
    private static readonly string[] OnlyWhenAsked =
        ["yes", "no", "me", "huh", "happy", "upset", "angry", "furious", "shocked", "surprised", "sad", "doubt", "welcome", "goodbye", "greeting", "alert",
         "content", "worried", "annoyed", "scared", "amazed", "confused", "ouch", "sit", "sit on ground", "stand up", "consider", "concentrate", "insist", "confirm", "guard", "break fast"];

    /// <summary>"Can you do a backflip please" becomes "backflip". Null if that's not an emote.</summary>
    public static string? EmoteIn(string message, Func<string, bool> exists)
    {
        var m = Regex.Replace(message.ToLowerInvariant(), @"[^\w\s'-]", " ");
        m = Regex.Replace(m, @"\s+", " ").Trim();
        var bare = Regex.Replace(m, @"^((come|go|walk|run) (here |over |up |there )*(and |to |then )?|hey |okay |ok |now |please |can you |could you |will you |would you |try to |i want you to |go |let me see (you |a )?|show me (you |your |a )?|give me (a |an )?|do (a |an |the |your )?|act |look )+", "");
        var asked = bare != m;
        bare = Regex.Replace(bare, @"( (for me|with me|at me|to me|before me|in front of me|for your (owner|master|mistress)|down|already|right now|me|please|now|again|a bit|a little))+$", "").Trim();
        if (bare.Length < 2 || !asked && OnlyWhenAsked.Contains(bare)) return null;
        return exists(bare) ? bare : null;
    }

    /// <summary>"Stand behind Alice", "go to my friend", "sit next to her": a place by somebody else.</summary>
    private static Answer? BySomeone(string message, IReadOnlyList<string> nearby, string? pointed)
    {
        var m = Regex.Replace(message, @"[^\w\s'-]", " ");
        if (!Has(m, @"\b(stand|go|come|walk|get|move|run|step|sit|kneel|stay|scoot|hide|wait|head|jog)\b|^\W*(behind|in front|next to|beside)\b")
            || Has(m, @"\b(don'?t|didn'?t|did|were|was|say|tell|talk|give|ask|stop)\b")) return null;
        foreach (var (name, called) in nearby.SelectMany(n => n.Split(' ').Append(n).Select(c => (n, c))).Where(c => c.c.Length > 1).OrderByDescending(c => c.c.Length))
            if (Place(Regex.Escape(called)) is { } spot) return Found(name, spot);
        if (Place(@"(?:my (?:target|friend|buddy)|them|him|her|that (?:guy|girl|person|player|one))(?! (?:chair|seat|bench))") is { } there)
            return pointed == null ? new Answer(string.Empty, Missing: true) : Found(pointed, there);
        // A place next to a name nobody here has.
        return Has(m, @"\b(behind|in front of|next to|beside) (?!me\b|us\b|you\b|the\b|a\b|an\b|my\b|that\b|this\b|your\b|it\b|there\b)[a-z]{2,}") ? new Answer(string.Empty, Missing: true) : null;

        Answer Found(string name, Spot spot) => new(string.Empty, Wish.Go, spot, Has(m, @"\b(sit|kneel)\b"), At: name, Kneel: Kneels(m));

        Spot? Place(string who)
        {
            if (Has(m, $@"\bbehind {who}\b")) return Spot.Behind;
            if (Has(m, $@"\b(in front of|across from|facing) {who}\b")) return Spot.Front;
            if (Has(m, $@"\bleft( side)? of {who}\b|\b{who}(?:'s)? left\b")) return Spot.Left;
            if (Has(m, $@"\bright( side)? of {who}\b|\b{who}(?:'s)? right\b")) return Spot.Right;
            if (Has(m, $@"\b(next to|beside|by|near|close to|with) {who}\b|\b{who}(?:'s)? side\b")) return Spot.Beside;
            return Has(m, $@"\b(to|towards?) {who}\b") ? Spot.Front : null;
        }
    }

    /// <summary>
    /// "Wave at Alice": the emote, and who it's for out of the people nearby. "At them" means whoever you're targeting.
    /// Who is null when it's clearly meant for someone, but they aren't around.
    /// </summary>
    public static (string Emote, string? Who)? EmoteAt(string message, Func<string, bool> exists, IReadOnlyList<string> nearby, string? target)
        => EmoteAtFrom(Regex.Replace(message, From, " ", RegexOptions.IgnoreCase), exists, nearby, target);

    private const string From = @"\bfrom (the |her |his |their )?(front|behind|back|left|right|side)( side)?\b";

    private static (string Emote, string? Who)? EmoteAtFrom(string message, Func<string, bool> exists, IReadOnlyList<string> nearby, string? target)
    {
        var m = Regex.Replace(message, @"[^\w\s'-]", " ");
        // Longest first, so "Alice Smith" counts before a different "Alice".
        foreach (var called in nearby.SelectMany(n => n.Split(' ').Append(n).Select(c => (Name: n, Called: c))).Where(c => c.Called.Length > 1).OrderByDescending(c => c.Called.Length))
        {
            var pattern = $@"(\b(at|to|with|for|on|towards?) )?\b{Regex.Escape(called.Called)}\b";
            if (!Has(m, pattern)) continue;
            if (EmoteIn(Regex.Replace(m, pattern, " ", RegexOptions.IgnoreCase), exists) is { } emote) return (emote, called.Name);
        }
        const string pointing = @"\b((at|to|with|for|on|towards?) )?(them|him|her|my (target|friend|buddy)|that (guy|girl|person|player|one))\b";
        if (Has(m, pointing) && EmoteIn(Regex.Replace(m, pointing, " ", RegexOptions.IgnoreCase), exists) is { } aimed) return (aimed, target);
        // An emote at a name nobody here has.
        const string someone = @"\b(at|to) (?!me\b|us\b|you\b|the\b|my\b|everyone\b|everybody\b)\w+( \w+)?\W*$";
        return Has(m, someone) && EmoteIn(Regex.Replace(m, someone, " ", RegexOptions.IgnoreCase), exists) is { } lost ? (lost, null) : null;
    }

    /// <summary>"Sit on that bench", "take a seat", "go sit over there": furniture rather than the ground.</summary>
    private static Answer? OnFurniture(string m)
    {
        if (Kneels(m) || Has(m, @"\b(ground|floor|grass|sand)\b|\b(don'?t|didn'?t|did|were|was|sat|stop)\b|^\W*(i|we|they|he|she|that'?s|there'?s)\b(?! (want|need|wanna) )|\bup\b")) return null;
        var thing = Has(m, @"\b(chair|armchair|bench|stool|couch|sofa|seat|throne|furniture)(es|s)?\b") && Has(m, @"\b(sit|take|have|grab|use|find|hop|go|get|try|pick)\b");
        var place = Has(m, @"\bsit\b") && Has(m, @"\b(somewhere|over there|there|on (that|this|it|the|one)|anywhere)\b");
        if (!thing && !place) return null;
        // If there's nothing to sit on, these are happy with the ground.
        var easy = Has(m, @"\b(take|have|grab) a seat\b|\bsomewhere\b|\banywhere\b");
        return new Answer(string.Empty, Wish.Seat, Near: Has(m, @"\b(next to|beside|by|with|near) me\b"), Other: Has(m, @"\b(different|another|other|else|new)\b"), Ground: easy);
    }

    /// <summary>"Go walk around", "jog around for a bit and come back": off by herself. Going for a walk together is something else.</summary>
    private static Answer? OnHerOwn(string m)
    {
        if (Has(m, @"\b(don'?t|didn'?t|did|were|was|stop|let'?s|we|us|with me|me and you)\b")) return null;
        if (!Has(m, @"\b(walk|wander|roam|explore|jog|run|stroll|play|skip|move) (around|about|off)\b|\b(go|take|have) (for |on )?(a |an )?(little |quick |short |nice )?(walk|jog|run|stroll|wander|explore|exploring|jogging|running|walking|wandering|roam|roaming)\b|\bexplore\b|\bstretch your legs\b|\b(your|on) own (thing|way)\b|\bfree time\b|\bwander\b")) return null;
        var time = 0f;
        if (Regex.Match(m, @"\b(\d+|a|one|two|three|five|ten)( more)? (second|minute|min)s?\b", RegexOptions.IgnoreCase) is { Success: true } said)
        {
            var many = said.Groups[1].Value.ToLowerInvariant() switch { "a" or "one" => 1, "two" => 2, "three" => 3, "five" => 5, "ten" => 10, var d => int.TryParse(d, out var n) ? n : 1 };
            time = Math.Clamp(many * (said.Groups[3].Value.StartsWith('s') ? 1f : 60f), 10f, 3600f);
        }
        else if (Has(m, @"\b(for a (bit|while|little|moment|sec)|come (right )?back|and return)\b")) time = 60f;
        return new Answer(string.Empty, Wish.Wander, Jog: Has(m, @"\b(jog|run)(ging|ning)?\b"), For: time);
    }

    /// <summary>"Walk around" followed by "come back" means coming back after a while, not at once.</summary>
    public static List<Answer> Sensible(List<Answer> steps)
    {
        // Switching a mod makes her blink out and back, so she changes clothes first and it's only once.
        var lastClothes = steps.FindLastIndex(s => Clothes.Is(s.Wish));
        for (var i = lastClothes - 1; i >= 0; i--)
        {
            if (!Mods.Is(steps[i].Wish)) continue;
            steps.Insert(lastClothes + 1, steps[i]);
            steps.RemoveAt(i);
            lastClothes--;
        }
        // "Go behind her and hug her" is a hug from behind, not a walk there and then a hug from the front.
        for (var i = 0; i + 1 < steps.Count; i++)
        {
            if (steps[i] is not { Wish: Wish.Go, At.Length: > 0, Sit: false } || steps[i + 1] is not { Wish: Wish.Emote } then || then.At.Length > 0 && then.At != steps[i].At) continue;
            steps[i + 1] = then with { At = steps[i].At, Where = steps[i].Where };
            steps.RemoveAt(i);
        }
        for (var i = 0; i + 1 < steps.Count; i++)
        {
            if (steps[i].Wish != Wish.Wander) continue;
            if (steps[i].For <= 0) steps[i] = steps[i] with { For = 60f };
            if (steps[i + 1] is { Wish: Wish.Go, Sit: false } or { Wish: Wish.Follow }) steps.RemoveAt(i + 1);
        }
        return steps;
    }

    /// <summary>
    /// A plain request for her to do something, or null. For when the AI only talks about it and doesn't do it.
    /// </summary>
    public Answer? Command(string message, Func<string, bool> exists, IReadOnlyList<string> nearby, string? target)
    {
        // "Don't move" is about the only order that starts with a don't.
        if (PlainPose(message) is { } plain) return plain;
        if (Named(message) is { } named) return named;
        if (Pace(message) is { } pace) return pace;
        if (IsHalt(message)) return new Answer(string.Empty, Wish.Wait);
        if (WayBack.Returns(message) && !Has(message, @"[,;]|\b(and|then)\b")) return new Answer(string.Empty, Wish.Back);
        if (Little.In(message, nearby, target) is { } little) return little.Missing ? null : little;
        if (message.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 12 || Has(message, @"\b(don'?t|not|never|didn'?t|did|were|was|if|when|why|how|used to|yesterday|earlier|remember)\b")) return null;
        var before = last;
        var answer = Reply(message, string.Empty, exists, nearby, target);
        last = before;
        return !answer.Missing && answer.Wish is Wish.Go or Wish.Wander or Wish.Seat or Wish.Sit or Wish.GetUp or Wish.Follow or Wish.Wait or Wish.Jump or Wish.Spin
            or Wish.Emote or Wish.NextPose or Wish.LookAtMe or Wish.LookAway or Wish.SameWay or Wish.Undress or Wish.Dress or Wish.Outfit or Wish.ModOn or Wish.ModOff or Wish.ModPlay or Wish.Nudge or Wish.Turn or Wish.Target or Wish.Again or Wish.Keep or Wish.Party ? answer : null;
    }

    /// <summary>
    /// Several things in one go: "get up and bow", or the AI's list. Null if any part isn't something she can do.
    /// </summary>
    public List<Answer>? Steps(string message, Func<string, bool> exists, IReadOnlyList<string> nearby, string? target) => Steps(message, exists, nearby, target, out _);

    /// <summary>
    /// A request with one or more parts, where every part has to be understood. Otherwise it's null, with the first part that wasn't.
    /// </summary>
    public List<Answer>? Everything(string message, Func<string, bool> exists, IReadOnlyList<string> nearby, string? target, out string unclear)
    {
        if (Steps(message, exists, nearby, target, out unclear) is { } several) return several;
        // One thing, or a name with an "and" in it.
        if (Command(message, exists, nearby, target) is { } one && (unclear.Length == 0 || (Mods.Is(one.Wish) || one.Wish == Wish.Outfit) && one.Emote.Contains(unclear, StringComparison.OrdinalIgnoreCase) && !Has(one.Emote, @"\bmods?\b"))) { unclear = string.Empty; return [one]; }
        if (unclear.Length == 0) unclear = message;
        return null;
    }

    private List<Answer>? Steps(string message, Func<string, bool> exists, IReadOnlyList<string> nearby, string? target, out string unclear)
    {
        unclear = string.Empty;
        // "Turn on the dog crawl and dog sit mods" is two mods, and not a mod and sitting down.
        message = Mods.Each(message);
        var parts = Regex.Split(message, @"\s*[;,.!]+\s*(?:and |then )*|\s+(?:and then|and|then)\s+", RegexOptions.IgnoreCase).Where(p => p.Trim().Length > 0).ToArray();
        if (parts.Length < 2) return null;
        if (parts.Length > 8) { unclear = "that many things"; return null; }
        var steps = new List<Answer>();
        foreach (var part in parts)
        {
            if (Command(part, exists, nearby, target) is not { } step) { unclear = part.Trim(); return null; }
            steps.Add(step);
        }
        return Sensible(steps);
    }

    /// <summary>
    /// What the AI put down as one action. It doesn't always spell things the way it was told, so the closest emote will do.
    /// </summary>
    /// <summary>"Slap me", "do bow at me": meant for you, so she turns to you for it, and comes up to you if it takes that.</summary>
    public static bool AtMe(string wording) => Regex.IsMatch(wording, @"\b(?:at|to|on|for|with|towards?|before) me\b|\b(?:slap|hug|embrace|poke|pet|comfort|soothe|kiss|high five|fist bump|dote) me\b", RegexOptions.IgnoreCase);

    public Answer? Action(string wording, Func<string, bool> exists, IEnumerable<string> emotes, IReadOnlyList<string> nearby, string? target)
    {
        if (Named(wording) is { } named) return named;
        if (WayBack.Returns(wording)) return new Answer(string.Empty, Wish.Back);
        if (DanceSpot.Asked(wording, true)) return new Answer(string.Empty, Wish.Floor, Near: DanceSpot.InMiddle(wording));
        var before = last;
        var answer = Reply(wording, string.Empty, exists, nearby, target);
        last = before;
        // For a gesture, the emote it named beats the general idea.
        var gesture = answer.Wish is Wish.Wave or Wish.Hug or Wish.Laugh or Wish.Bow or Wish.Cheer or Wish.Nod or Wish.Blush or Wish.Comfort;
        if (answer.Wish == Wish.Emote && answer.At.Length == 0) return answer with { Near = AtMe(wording) };
        if (answer.Wish != Wish.None && !gesture || answer.Missing) return answer;
        var closest = emotes.Where(e => !OnlyWhenAsked.Contains(e) && Has(wording, $@"\b{Regex.Escape(e)}\b")).OrderByDescending(e => e.Length).FirstOrDefault();
        return closest == null ? gesture ? answer : null : new Answer(string.Empty, Wish.Emote, Emote: closest, Near: AtMe(wording));
    }

    /// <summary>
    /// "Can you see Alice?", "who's around?": which of the people nearby it's about. All of them for a general question,
    /// null if it's not that kind of question, and an empty list if the one asked about isn't here.
    /// </summary>
    public static List<string>? AsksWhoIsHere(string message, IReadOnlyList<string> nearby)
    {
        var see = Has(message, @"\b(can|do|did|could) (you|u) (even |still |actually )?(see|spot|notice|recognize)\b|\byou see\b.*\?");
        if (Has(message, @"\bwho (all )?(do|can|else do|else can) (you|u) see\b|\bwho('?s| is| all is| else is|'?s all)? (here|around|nearby|near (us|me|you)|next to (us|me|you)|with us)\b")
            || see && Has(message, @"\b(anyone|anybody|someone|somebody|people|everyone|other players|my friends)\b")) return [.. nearby];
        if (!see) return null;
        var found = nearby.Where(n => n.Split(' ').Append(n).Any(c => c.Length > 1 && Has(message, $@"\b{Regex.Escape(c)}\b"))).ToList();
        if (found.Count > 0) return found;
        // A capital letter in the middle means a name. Anything else might be a tree.
        return Regex.IsMatch(message, @"\b(see|spot|notice|recognize) [A-Z][a-z]+") ? [] : null;
    }

    /// <summary>Every emote there is, by its name in the game. Set by the plugin.</summary>
    public static Func<IEnumerable<string>> AllEmotes = () => [];

    /// <summary>
    /// An emote by its full name, however it's punctuated: "do the cheer jump red emote". Those names can have words in them that mean something
    /// else by themselves, like jump or step, so this is looked at before anything else. Only for names of two words or more.
    /// </summary>
    public static Answer? Named(string message)
    {
        static string Plain(string t) => Regex.Replace(Regex.Replace(t.ToLowerInvariant().Replace("'", string.Empty).Replace("’", string.Empty), @"[^\p{L}\p{N}]+", " "), @"\s+", " ").Trim();
        var said = Regex.Replace(Plain(message), @"( (emote|please|pls|again|now|for (me|us)|then|instead|ok|okay))+$", string.Empty);
        if (Regex.IsMatch(said, @"\b(dont|not|never|stop|quit|why|how|when|if|no more)\b")) return null;
        said = Regex.Replace(said, @"^(.*\b)?(do|use|try|perform|play|show)( (me|us|the|your|a|that))* ", string.Empty);
        if (said.Count(c => c == ' ') is 0 or > 5) return null;
        string? longer = null;
        foreach (var emote in AllEmotes())
        {
            if (emote is "stand up" or "draw weapon" or "sheathe weapon" || emote.StartsWith("sit") || emote.StartsWith("change pose")) continue;
            var plain = Plain(emote);
            if (plain == said) return new Answer(string.Empty, Wish.Emote, Emote: emote);
            // Without the color: any of them will do.
            if (longer == null && emote.StartsWith("cheer") && plain.StartsWith(said + " ")) longer = emote;
        }
        return longer == null ? null : new Answer(string.Empty, Wish.Emote, Emote: longer);
    }

    /// <summary>An order to stay put.</summary>
    public static bool IsHalt(string message) => Has(message, Halt) && !Has(message, @"\b(sit|sitting) |\b(why|did|didn'?t|were|was|i'?ll|i will|i'?m|i am)\b|\bstop (moving|following) (him|her|them)\b");

    /// <summary>"Only walk", "don't run", "you can run again": how fast she may go. Jog means she may run.</summary>
    public static Answer? Pace(string message)
    {
        foreach (var m in Regex.Split(message, @"[.?!;\n]+"))
        {
            if (Has(m, @"\b(why|did|didn'?t|were|was|i'?m|i am|i will|i'?ll|should i|can i)\b")) continue;
            if (Has(m, @"\b(you can|you may|you'?re allowed to|start|go back to) run(ning)?\b|\b(run|move|walk) (like )?normal(ly)?\b|\b(stop|no more|quit) (the )?(rp|only) ?walk(ing)?\b|\bdon'?t (have to )?(only |just |rp )walk\b"))
                return new Answer(string.Empty, Wish.Pace, Jog: true);
            if (Has(m, @"\brp[ -]?walk(ing|s)?\b|\b(only|always) (ever )?(use )?walk(ing)?\b|\bjust walk(ing)?\b(?! (around|about|away|off|to|over|up|behind|with|on|in|here|there|back|next))|\bwalk(ing)? only\b|\bno (more )?running\b|\b(don'?t|do not|never|not|stop|quit|without) run(ning)?\b(?! (away|off|out|into|late|around on))|\bwalk (slow(ly|er)?|everywhere)\b|\bslow down\b"))
                return new Answer(string.Empty, Wish.Pace);
        }
        return null;
    }

    /// <summary>"Stay in the default standing pose": the plain one, until told otherwise. Or the other way round, "you can change poses again".</summary>
    private static Answer? PlainPose(string m)
    {
        if (Has(m, @"\b(did|didn'?t|were|was|why|when|i'?m|i)\b")) return null;
        if (Has(m, @"\b(you can|feel free to|go back to|start|keep) (chang(e|ing)|switch(ing)?|us(e|ing)) (your |other |different )?(poses?|positions?)\b|\b(pose|stand|move) (normally|naturally|however you (want|like))\b|\b(any|whatever) pose\b"))
            return new Answer(string.Empty, Wish.NextPose, Pose: -1);
        var plain = Has(m, @"\b(default|normal|regular|plain|basic|standard|neutral|original|first)( standing| sitting| idle)? (pose|stance|position|idle)\b|\bstand (normal|regular|plain)\b")
                    || Has(m, @"\b(don'?t|do not|stop|quit|no( more)?) (chang(e|ing)|switch(ing)?|shift(ing)?) (your |the )?(poses?|positions?|stance)\b");
        return plain ? new Answer(string.Empty, Wish.NextPose, Sit: Has(m, @"\bsit(ting)?\b"), Pose: 0, Up: Has(m, @"\bstand(ing)?\b")) : null;
    }

    /// <summary>Could this be asking her to do something, rather than just talking?</summary>
    public static bool SoundsLikeOrder(string message, IEnumerable<string> emotes)
        => MeansStop(message) || Has(message, @"\b(do|get|stand|sit|lie|lay|come|go|move|follow|stop|wake|rise|turn|look|face|walk|run|jog|jump|spin|kneel|stay|wait|show|give|try|now|take|put|step|back|scoot|closer|shift|slide|target|focus|again|more|rotate|wear|change|remove|turn on|turn off|enable|disable)\b")
           || emotes.Any(e => !OnlyWhenAsked.Contains(e) && Has(message, $@"\b{Regex.Escape(e)}\b"));

    /// <summary>"Stop" or "that's enough": the end of whatever she's keeping up.</summary>
    public static bool MeansStop(string message) => Has(message, @"^\W*(ok(ay)? |alright |you can )*(stop|enough|that'?s enough|quit it|cut it out)( it| that| now| please)*\W*$");

    /// <summary>When the AI can't be reached and she'd only be guessing: better to admit she missed it.</summary>
    public string Missed(string name) => Pick(["Sorry, I spaced out. Say that again?", "Hm? I missed that, my head was somewhere else.", "Wait, what was that? Ask me again.", "I lost my train of thought. One more time?"], name);

    public string NoSeat(string name) => Pick(["I don't see anything to sit on here.", "Sit on what? I can't find a free seat."], name);
    public string SeatOutOfReach(string name) => Pick(["I can't get to that seat.", "I can't find a way over there."], name);

    private static bool Kneels(string m) => Has(m, @"\bkneel\b|\bon (your|you|ur) knees\b|\bseiza\b");

    public Answer Reply(string message, string name, Func<string, bool>? emoteExists = null, IReadOnlyList<string>? nearby = null, string? target = null)
    {
        if (Mods.In(message, string.Empty) is { } mod) return mod with { Line = Pick(["Like this?", "There.", "Better?"], name) };
        if (Clothes.In(message, string.Empty) is { } clothes) return clothes with { Line = Pick(["Like this?", "There.", "Better?"], name) };
        if (Little.In(message, nearby ?? [], target) is { } little)
            return little with { Line = Pick(little.Missing ? ["I don't see them around here.", "Who? I can't find them."] : ["Like this?", "Okay.", "Here?"], name) };
        if (Little.Times(message) is > 1 and var times)
        {
            var once = Reply(Little.WithoutTimes(message), name, emoteExists, nearby, target);
            return once.Wish is Wish.Jump or Wish.Spin or Wish.Emote && once.At.Length == 0 ? once with { Times = times } : once;
        }
        if (nearby != null && BySomeone(message, nearby, target) is { } beside)
            return beside with { Line = Pick(beside.Missing ? ["I don't see them around here.", "Who? I can't find them."] : ["Going!", "On my way over."], name) };
        if (emoteExists != null && nearby != null && EmoteAt(message, emoteExists, nearby, target) is { } at)
            return at.Who == null
                ? new Answer(Pick(["I don't see them around here.", "Who? I can't find them."], name), Missing: true)
                : new Answer(Pick(["Okay, watch this.", "Like this?"], name), Wish.Emote, Has(message, @"\bfrom (the |her |his |their )?(behind|back)\b") ? Spot.Behind : Has(message, @"\bfrom (the |her |his |their )?left\b") ? Spot.Left : Has(message, @"\bfrom (the |her |his |their )?right\b") ? Spot.Right : Has(message, @"\bfrom (the |her |his |their )?side\b") ? Spot.Beside : Spot.Front, Emote: at.Emote, At: at.Who);
        if (Pace(message) is { } pace) return pace with { Line = Pick(pace.Jog ? ["Finally!", "Okay, running again."] : ["Okay, only walking.", "Slow and steady, got it."], name) };
        if (PlainPose(message) is { } plain) return plain with { Line = Pick(["Like this?", "Okay, just like this."], name) };
        // "Pose 2", "/dpose 2" or "sit in pose 2", numbered the way the game does it.
        if (Regex.Match(message, @"\b[cd]?pose (number |#)?(\d)\b", RegexOptions.IgnoreCase) is { Success: true } numbered)
            return new Answer(Pick(["Like this?", "How's this?"], name), Wish.NextPose, Sit: Has(message, @"\bsit(ting)?\b"), Pose: numbered.Groups[2].Value[0] - '0');
        if (OnHerOwn(message) is { } outing)
            return outing with { Line = Pick(outing.For > 0 ? ["Okay, back in a bit!", "Be right back."] : ["Ooh, okay! Call me if you need me.", "I'll have a look around."], name) };
        if (OnFurniture(message) is { } furniture)
            return furniture with { Line = Pick(["Ooh, good idea.", "Okay, sitting.", "Don't mind if I do."], name) };
        if (Movement(message) is { } move)
        {
            string[] lines = move switch
            {
                (Wish.GetUp, _, _) => ["Up we go.", "Okay, okay, I'm up."],
                (Wish.Sit, _, _) when Kneels(message) => ["Like this?", "Okay, kneeling."],
                (Wish.Sit, _, _) => ["Good idea, my feet hurt.", "Don't mind if I do."],
                (_, Spot.Back, _) => ["Oh, sorry! Is this better?", "Okay, giving you some room."],
                (_, Spot.Closer, _) => ["Close enough?", "Scooting over."],
                (_, Spot.Left, _) => ["Left side, got it.", "Your left? Okay."],
                (_, Spot.Right, _) => ["Right side, got it.", "Your right? Okay."],
                (_, Spot.Front, true) => ["Sure, face to face.", "Okay, scoot over a little."],
                (_, Spot.Front, _) => ["Front and center!", "Here?"],
                (_, Spot.Behind, _) => ["Got your back.", "Hiding behind you, okay."],
                _ => ["Coming!", "On my way.", "Okay, scooting in."],
            };
            return new Answer(Pick(lines, name), move.Wish, move.Where, move.Sit, Kneel: move.Sit && Kneels(message));
        }
        if (emoteExists != null && EmoteIn(message, emoteExists) is { } emote)
            return new Answer(Pick(["Like this?", "Watch me!", "Okay, here goes.", "Just for you."], name), Wish.Emote, Emote: emote);
        foreach (var (pattern, wish, lines) in Rules)
            if (Has(message, pattern)) return new Answer(Pick(lines, name), wish);
        return new Answer(Pick(Fallback, name));
    }

    public string NoRoom(string name) => Pick(["It's too crowded there, I can't fit!", "There's no free spot there. Somewhere else?", "I can't find a gap there."], name);

    private string Pick(string[] lines, string name)
    {
        var fresh = lines.Where(l => l != last).ToArray();
        last = fresh.Length > 0 ? fresh[random.Next(fresh.Length)] : lines[0];
        return last.Replace("{name}", name.Split(' ')[0] == "My" ? "your companion" : name.Split(' ')[0]).Replace("your companion! Your companion", "your companion");
    }

    /// <summary>
    /// Finds what was said to her in a line typed into chat, or null if the line isn't for her.
    /// </summary>
    /// <param name="line">The line as typed.</param>
    /// <param name="name">Her full name.</param>
    /// <param name="tellingHer">The chat box is set to send tells to her.</param>
    /// <param name="replyingToHer">She was the last one to send you a tell, for "/r".</param>
    /// <param name="targetingHer">She's the current target, for "/tell &lt;t&gt;".</param>
    public static string? MessageFor(string line, string name, bool tellingHer, bool targetingHer, bool replyingToHer = false)
    {
        line = line.Trim();
        if (line.Length == 0 || name.Length == 0) return null;
        if (line[0] != '/') return tellingHer ? line : null;

        var space = line.IndexOf(' ');
        var command = (space < 0 ? line : line[..space]).ToLowerInvariant();
        if (command is "/r" or "/reply" && replyingToHer) return space < 0 ? null : line[space..].Trim();
        if (command is not ("/tell" or "/t") || space < 0) return null;
        var rest = line[space..].TrimStart();
        if (rest.StartsWith("<t>", StringComparison.OrdinalIgnoreCase) && targetingHer) return rest[3..].Trim();
        if (rest.StartsWith('"')) rest = rest[1..];
        if (!rest.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return null;
        rest = rest[name.Length..];
        if (rest.StartsWith('@'))
        {
            var end = rest.IndexOf(' ');
            rest = end < 0 ? string.Empty : rest[end..];
        }
        else if (rest.Length > 0 && rest[0] is not (' ' or '"')) return null; // Someone with a longer name.
        return rest.TrimStart('"', ' ').Trim();
    }
}
