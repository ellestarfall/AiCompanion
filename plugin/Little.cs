using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Little orders: "back up a bit", "two steps to the left", "turn right a little", "target me", "again". Has no game code in it.</summary>
public static class Little
{
    private static bool Has(string m, string pattern) => Regex.IsMatch(m, pattern, RegexOptions.IgnoreCase);

    public static bool Is(Wish wish) => wish is Wish.Nudge or Wish.Turn or Wish.Target or Wish.Again or Wish.Keep or Wish.Party or Wish.Leash;

    private const string Tiny = @"\b(tiny|teeny|teensy|smidge|smidgen|inch|hair|touch|tad)\b";
    private const string Bit = @"\b(bit|little|lil|slightly|somewhat)\b";
    private const string Lot = @"\b(a lot|lots|way|much|far|further|farther|really far)\b";
    private const string Counts = "one|two|three|four|five|six|a couple( of)?|a few|a|an|\\d+";

    private static float Count(string word) => word.ToLowerInvariant() switch
    {
        "a" or "an" or "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6,
        var w when w.StartsWith("a couple") => 2, "a few" => 3, var w => int.TryParse(w, out var n) ? n : 1,
    };

    /// <summary>How far, in metres.</summary>
    private static float Far(string m, float usual)
    {
        if (Regex.Match(m, $@"\b({Counts}) (more )?(meters?|metres?|m|yalms?|yards?)\b", RegexOptions.IgnoreCase) is { Success: true } metres) return Math.Clamp(Count(metres.Groups[1].Value), 0.2f, 6f);
        if (Regex.Match(m, $@"\b({Counts}) (more )?(foot|feet|ft)\b", RegexOptions.IgnoreCase) is { Success: true } feet) return Math.Clamp(Count(feet.Groups[1].Value) * 0.3f, 0.2f, 6f);
        if (Regex.Match(m, $@"\b({Counts}) (more )?(?<small>(small|tiny|little|baby) )?(big )?steps?\b", RegexOptions.IgnoreCase) is { Success: true } steps) return Math.Clamp(Count(steps.Groups[1].Value) * (steps.Groups["small"].Success ? 0.3f : 0.6f), 0.2f, 6f);
        return Has(m, Tiny) ? 0.2f : Has(m, Bit) ? 0.35f : Has(m, Lot) ? 1.6f : usual;
    }

    /// <summary>What it comes to, or null if it isn't one of these.</summary>
    /// <param name="target">Who you're targeting.</param>
    public static Answer? In(string message, IReadOnlyList<string> nearby, string? target)
    {
        var m = Regex.Replace(message, @"[^\w\s'-]", " ").Replace('-', ' ');
        m = Regex.Replace(m, @"\s+", " ").Trim();
        if (m.Length == 0 || m.Split(' ').Length > 12) return null;
        if (Leash.Asked(message) is { } leash) return new Answer(string.Empty, Wish.Leash, Other: !leash);
        // Right onto your own spot.
        if (!Has(m, @"\b(don'?t|not|did|why|when|how|was|were)\b") && (Has(m, @"\b(stand|be|go|get|come|move|step) (exactly |right |directly |precisely )*(on|in|inside|into|where)( top of)? (exactly )?(i'?m( standing)?|im( standing)?|i stand|my (exact )?(spot|place|position))\b|\b(exactly|right) where (i am|i'?m|im|i stand)\b|\b(stand|get|come) (right |directly )?(inside|on top of) (of )?me\b")
            || Has(message, @"\bexactly where (i'?m|im|i am)\b"))) return new Answer(string.Empty, Wish.Nudge, Spot.Beside, Ground: true);

        if (Has(m, @"\b(did|didn'?t|were|was|why|when|how|if|you'?re|i'?m|i am|i'?ll|i feel|we|they|he|she|i (?!want|need|said|told))\b")) return null;
        if (Has(m, @"^((ok|okay|now|please|and|then) )*((do|say) )?((it|that|this) )?(again|once more|one more time|another one)( please)?$|^do (it|that|this) (again|one more time|once more|over)\b")) return new Answer(string.Empty, Wish.Again);
        if (Has(m, @"^((ok|okay|now|please|just|a|even|still) )*((tiny|little|lil|bit|teeny) )*more( please)?$")) return new Answer(string.Empty, Wish.Again, Near: true);

        if (Has(m, @"\b(leave|quit|get out of|drop out of) (my |the |our )?(party|group)\b")) return new Answer(string.Empty, Wish.Party, Other: true);
        if (!Has(m, @"\b(don'?t|not|later|going|went|a party)\b") && Has(m, @"\b(join|come (in)?to|get in|be in|hop in(to)?) (me in )?(my |the |our )?(party|group)\b|\bparty up\b|\bjoin party\b")) return new Answer(string.Empty, Wish.Party);

        // Who she looks at and targets.
        if (Has(m, @"\b(stop|quit|don'?t) (target(ing)?|star(e|ing) at|look(ing)? at|watch(ing)?)\b|\b(un ?target|clear (your )?target|target (nobody|no one|nothing|none))\b")) return new Answer(string.Empty, Wish.Target, Missing: false, Other: true);
        if (Has(m, @"\b(don'?t|do not|never|not)\b")) return null;
        if (Has(m, @"\b(target|focus|lock on(to)?|focus on) (on )?(me|your (owner|master|mistress))\b")) return new Answer(string.Empty, Wish.Target);
        if (Regex.Match(m, @"\b(?:target|focus on|focus|lock onto|lock on|look (?:over )?at|stare at|glare at|watch|face|turn to(?:wards?)?|face towards?)\b (?:my )?(?<whom>.+)$", RegexOptions.IgnoreCase) is { Success: true } look)
        {
            var whom = look.Groups["whom"].Value;
            var named = nearby.SelectMany(n => n.Split(' ').Append(n).Select(c => (Name: n, Called: c))).Where(c => c.Called.Length > 1).OrderByDescending(c => c.Called.Length)
                .FirstOrDefault(c => Has(whom, $@"^(at )?{Regex.Escape(c.Called)}\b")).Name;
            var pointed = Has(whom, @"^(them|him|her|target|friend|buddy|that (guy|girl|person|player|one))\b");
            if (named != null || pointed && target != null) return new Answer(string.Empty, Wish.Target, At: named ?? target!);
            if (pointed || Has(m, @"\btarget (?!me\b|practice\b|dummy\b)") && !Has(whom, @"^(the|a|an|this|that|it)\b")) return new Answer(string.Empty, Missing: true);
        }

        // How far behind she keeps when she follows.
        if (Has(m, @"\bfollow (me )?(a )?((bit|little|lot|much) )?(closer|closely|close)\b|\bstay (a )?((bit|little) )?closer (to me )?when\b")) return new Answer(string.Empty, Wish.Keep, For: 1.1f);
        if (Has(m, @"\bfollow (me )?(from )?(a )?((bit|little|lot|much) )?(further|farther|far)( (away|back|behind))?\b|\bfollow (me )?(from|at) a distance\b")) return new Answer(string.Empty, Wish.Keep, For: 3.2f);
        if (Has(m, @"\bfollow (me )?(normally|like (normal|usual|before))\b")) return new Answer(string.Empty, Wish.Keep);

        // Closer to somebody else. Without this it would be closer to you.
        if (Regex.Match(m, @"\b(?:closer|nearer|near|close|up)\b (?:up )?(?:to|towards?) (?:my )?(?<whom>.+)$|\b(?:step|scoot|move|inch|nudge)\b.{0,20}\btowards? (?:my )?(?<whom>.+)$", RegexOptions.IgnoreCase) is { Success: true } nearer && Has(m, @"\b(step|scoot|move|inch|nudge|get|go|come|closer|nearer|dance|stand|walk)\b"))
        {
            var whom = nearer.Groups["whom"].Value;
            if (nearby.SelectMany(n => n.Split(' ').Append(n).Select(c => (Name: n, Called: c))).Where(c => c.Called.Length > 1).OrderByDescending(c => c.Called.Length).FirstOrDefault(c => Has(whom, $@"^{Regex.Escape(c.Called)}\b")).Name is { } them)
                return new Answer(string.Empty, Wish.Nudge, Spot.Closer, At: them, For: Far(m, 0.5f));
        }

        // Turning on the spot. By default a quarter of a circle.
        if (Regex.Match(m, @"\b(turn|rotate|face|pivot)\b.*\b(?<side>left|right)\b", RegexOptions.IgnoreCase) is { Success: true } turn)
        {
            var by = Regex.Match(m, @"\b(\d{1,3}) ?(degrees?|deg)\b", RegexOptions.IgnoreCase) is { Success: true } d ? Math.Clamp(int.Parse(d.Groups[1].Value), 1, 360)
                : Has(m, Tiny) ? 15f : Has(m, Bit) ? 30f : 90f;
            // Your left is her right when she's facing you.
            return new Answer(string.Empty, Wish.Turn, turn.Groups["side"].Value.Equals("left", StringComparison.OrdinalIgnoreCase) ? Spot.Left : Spot.Right, Near: Has(m, @"\bmy (left|right)\b"), For: by);
        }

        // Steps in some direction. "On my left" and "to my left side" are places, not steps.
        if (Has(m, @"\b(around|jog|run|explore|wander)\b|\b(on|at) (my|the) (left|right)\b|\bside of\b|\b(left|right) side\b|\bsit\b|\bkneel\b|\bgive me\b|\bto (home|town|the (house|inn))\b|\bback (to|in|home|here|there)\b(?! (my|your|the) (left|right))")) return null;
        const string go = @"\b(step|steps|scoot|move|shift|slide|shuffle|go|walk|back|come|get|take|nudge|inch|hop over)\b";
        var small = Has(m, Tiny) || Has(m, Bit) || Has(m, $@"\b({Counts}) (more )?((small|tiny|little|baby|big) )*(steps?|meters?|metres?|m|yalms?|yards?|foot|feet|ft)\b");
        var bare = m.Split(' ').Length <= 5;
        if (Regex.Match(m, @"\b(?<side>left|right)(wards?)?\b", RegexOptions.IgnoreCase) is { Success: true } side && !Has(m, @"\b(right|just) (here|there|now|in front|behind|next|beside|up|away)\b") && (Has(m, go) && !(!small && Has(m, @"\b(over )?to my (left|right)$|\bmy (left|right)$")) || small && bare))
            return new Answer(string.Empty, Wish.Nudge, side.Groups["side"].Value.Equals("left", StringComparison.OrdinalIgnoreCase) ? Spot.Left : Spot.Right, Near: !Has(m, @"\byour (left|right)\b") && Has(m, @"\b(my|the) (left|right)\b"), For: Far(m, 0.6f));
        if (Has(m, @"\b(back up|step back|steps? back(wards?)?|move back|scoot back|go back(wards?)?|walk back(wards?)?|back away|shift back|slide back|inch back|get back|backwards?)\b") && !Has(m, @"\b(follow|come back|space|room)\b")
            || small && Has(m, @"(?<!\bcome )(?<!\bcoming )\bback\b|\b(further|farther) away\b|\baway from me\b") && (Has(m, go) || bare))
            return new Answer(string.Empty, Wish.Nudge, Spot.Back, For: Far(m, 1f));
        if (small && Has(m, @"\bcloser\b|\b(towards?|to) me\b") && (Has(m, go) || bare)) return new Answer(string.Empty, Wish.Nudge, Spot.Closer, For: Far(m, 0.35f));
        if (Has(m, @"\b(step|steps|move|scoot|walk|go|come|inch|shift|slide) ((a|an) )?((tiny|little|lil) )?(bit )?(forwards?|ahead)\b") || small && Has(m, @"\b(forwards?|ahead)\b"))
            return new Answer(string.Empty, Wish.Nudge, Spot.Front, For: Far(m, 0.6f));
        if (Has(m, @"\b(move|scoot|step|shift|slide) (over|aside|to the side)\b|\b(get|move) out of (the|my) way\b|\bstep aside\b")) return new Answer(string.Empty, Wish.Nudge, Spot.Behind, For: Has(m, Tiny) || Has(m, Bit) ? 0.4f : 0.8f);
        return null;
    }

    /// <summary>"Twice", "3 times".</summary>
    public static int Times(string m)
        => Has(m, @"\btwice\b") ? 2 : Has(m, @"\bthrice\b") ? 3
           : Regex.Match(m, @"\b(two|three|four|five|a couple( of)?|a few|\d+)( more)? times\b", RegexOptions.IgnoreCase) is { Success: true } t ? Math.Clamp((int)Count(t.Groups[1].Value), 1, 5) : 1;

    public static string WithoutTimes(string m) => Regex.Replace(m, @"\b(twice|thrice|(two|three|four|five|a couple( of)?|a few|\d+)( more)? times)\b", " ", RegexOptions.IgnoreCase);

    /// <summary>
    /// The AI gets the idea of a little order, but not how little. What you typed says exactly that, so it wins for those.
    /// </summary>
    /// <param name="told">What you typed, if all of it was understood.</param>
    /// <param name="one">The part of it that's a little order, otherwise.</param>
    public static List<Answer> Settle(List<Answer> steps, IReadOnlyList<Answer>? told, Answer? one)
    {
        if (told != null && told.Any(t => Is(t.Wish) || t.Times > 1)) return [.. told];
        if (one is not { } little || !Is(little.Wish)) return steps;
        var at = steps.FindIndex(Same);
        var kept = steps.Where(s => !Same(s)).ToList();
        kept.Insert(at < 0 ? kept.Count : Math.Min(at, kept.Count), little);
        return kept;

        bool Same(Answer s) => Is(s.Wish) || s.Wish is Wish.LookAtMe or Wish.LookAway or Wish.SameWay || s.Wish == Wish.Go && !s.Sit;
    }
}
