using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Everything she can see of you at one moment. Whatever she tells you to do is held against this, and nothing else.</summary>
public sealed record YouNow
{
    /// <summary>What you're doing, by all the names it goes by.</summary>
    public string[] Emotes { get; init; } = [];
    /// <summary>Your mods whose animation is playing on you right now.</summary>
    public string[] Mods { get; init; } = [];
    /// <summary>Your mods that show on something you're wearing, as far as they have to do with what she asked for.</summary>
    public string[] Props { get; init; } = [];
    /// <summary>standing, ground, chair, lying, riding or swimming.</summary>
    public string Posture { get; init; } = "standing";
    public int Pose { get; init; }
    public bool Kneeling { get; init; }
    public bool Dancing { get; init; }
    /// <summary>How far you are from her, and where from her point of view: front, behind, left or right.</summary>
    public float Away { get; init; }
    public string Side { get; init; } = "front";
    public bool Moving { get; init; }
    public bool HerMoving { get; init; }
    /// <summary>Turned to her, or she's your target.</summary>
    public bool Facing { get; init; }
    /// <summary>What's on in each place, or nothing if that's bare. Places that can't be made out are missing.</summary>
    public IReadOnlyDictionary<string, string> Wears { get; init; } = new Dictionary<string, string>();
    public string Zone { get; init; } = string.Empty;
    /// <summary>Things, spots with a name and people, with how far you are from them.</summary>
    public (string Name, float Away)[] Near { get; init; } = [];
    public string Job { get; init; } = string.Empty;
    /// <summary>How often you've said something to her, and the last of it.</summary>
    public int Said { get; init; }
    public string LastSaid { get; init; } = string.Empty;

    private static readonly string[] Dull = ["change pose", "sit", "sit on ground", "stand up", "draw weapon", "sheathe weapon"];
    /// <summary>The emote that tells what you're doing, if there is one.</summary>
    public string Emote => Emotes.FirstOrDefault(e => !Dull.Contains(e)) ?? string.Empty;
    /// <summary>Just standing there, with nothing to tell it by.</summary>
    public bool Plain => Emote.Length == 0 && Mods.Length == 0 && Posture == "standing" && Pose == 0;

    /// <summary>In words, for her.</summary>
    public string Told(Func<string, string>? mod = null)
    {
        var body = Posture switch { "ground" => Kneeling ? "kneeling on the ground" : "sitting on the ground", "chair" => "sitting on a seat", "lying" => "lying down", "riding" => "riding", "swimming" => "swimming", _ => "standing" };
        var does = Emote.Length > 0 ? $"doing the \"{Emote}\" emote" : body + (Pose > 0 && Posture is "standing" or "ground" or "chair" or "lying" && Pose > 0 ? $" in pose {Pose}" : string.Empty);
        var looks = Mods.Length > 0 ? $", which looks like what the mod \"{(mod == null ? Mods[0] : mod(Mods[0]))}\" does" : string.Empty;
        var side = Side switch { "front" => "in front of you", "behind" => "behind you", _ => $"on your {Side}" };
        return $"{does}{looks}, {(Moving ? "moving" : "keeping still")}, {Away:F1} m away {side}, {(Facing ? "turned to you" : "not turned to you")}";
    }
}

/// <summary>What something looks like on you, like which emote with which mod is "beg".</summary>
[Serializable]
public sealed class Meaning
{
    public string Name = string.Empty, Emote = string.Empty, Mod = string.Empty, Posture = string.Empty;
    public int Pose;

    public static Meaning? Of(string name, YouNow now) => now.Plain ? null : new Meaning { Name = name, Emote = now.Emote, Mod = now.Mods.FirstOrDefault() ?? string.Empty, Posture = now.Emote.Length > 0 ? string.Empty : now.Posture, Pose = now.Emote.Length > 0 ? 0 : now.Pose };

    public bool Fits(YouNow now)
    {
        if (Mod.Length > 0 && !now.Mods.Contains(Mod, StringComparer.OrdinalIgnoreCase)) return false;
        if (Emote.Length > 0) return now.Emotes.Contains(Emote, StringComparer.OrdinalIgnoreCase);
        // A mod for how you stand shows while you walk as well.
        return Mod.Length > 0 ? Posture is "" or "standing" || Posture == now.Posture : Posture == now.Posture && Pose == now.Pose && now.Emote.Length == 0;
    }

    public string Told => Emote.Length > 0 ? $"the {Emote} emote{(Mod.Length > 0 ? $" with the mod \"{Mod}\"" : string.Empty)}" : Mod.Length > 0 ? $"the mod \"{Mod}\"" : $"{Posture}, pose {Pose}";
}

/// <summary>One thing she wants from you, in a form that can be checked.</summary>
public sealed class Need
{
    public enum What { Do, Near, Side, Away, Follow, Still, Look, Wear, Bare, Change, Go, Job, Say, Other }
    public What Is { get; set; }
    public string Of { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    /// <summary>It's been seen once, which is enough when nothing has to be kept up.</summary>
    public bool Seen { get; set; }
}

/// <summary>An order she's given you.</summary>
public sealed class Demand
{
    public enum How { Open, Holding, Done, Failed, Off }
    public List<Need> Needs { get; set; } = [];
    public How Now { get; set; }
    /// <summary>How many seconds you have to begin, and how many to keep it up.</summary>
    public float Within { get; set; } = 60f;
    public float Hold { get; set; }
    /// <summary>She said "until I say so", so she has to say so.</summary>
    public bool Until { get; set; }
    public float Age { get; set; }
    public float Held { get; set; }
    public int Breaks { get; set; }
    /// <summary>It was like that before she said it, so there was nothing to obey.</summary>
    public bool Already { get; set; }
    public bool Reminded { get; set; }
    public string Why { get; set; } = string.Empty;
    public DateTime When { get; set; }
    // How you were when she said it.
    public Dictionary<string, string> Wore { get; set; } = [];
    public string Was { get; set; } = string.Empty;
    public int Said { get; set; }
    public string Words => string.Join(", and ", Needs.Select(n => n.Text));
}

/// <summary>Her orders to you: what she asked for, whether you're doing it, and when she should say something about it. Has no game code in it.</summary>
public sealed class Demands
{
    public enum News { None, Already, Good, Did, Free, Late, Broke, Maybe, Gave }

    public Demand? Open { get; private set; }
    public List<Demand> Past { get; private set; } = [];
    public List<Meaning> Meanings { get; set; } = [];
    /// <summary>Is there an emote by that name, is something called that worn anywhere, and do you have a mod on that's named like it?</summary>
    public Func<string, bool> IsEmote = _ => false, IsWorn = _ => false, HasMod = _ => false;
    /// <summary>What a phrase you taught her does, when that's a mod: "get on all fours" is the same thing on you.</summary>
    public Func<string, string?> TrickMod = _ => null;
    public Action<string>? Log;
    private readonly Random random;
    public Demands(Random? dice = null) => random = dice ?? new Random();

    private const RegexOptions Any = RegexOptions.IgnoreCase;
    private string maybe = string.Empty;
    private float odd, off;

    // ---- What she may ask for ----

    /// <summary>Her orders never are about undressing.</summary>
    public static bool Strips(string text) => Regex.IsMatch(text, @"\b(nude|naked|strip|undress|topless|bottomless|unclothed|bare (?:chest|ass|butt|skin))\b|\b(take|taking|remove|lose|get|no|without|drop|wear|wearing)\b[^.,;!?]{0,18}\b(clothes|clothing|everything|nothing|pants|trousers|skirt|dress|shirt|top(?! of)|bottoms?|robe|underwear|panties|bra)\b(?<!\b(?:wear|wearing|get|drop|lose)\b[^.,;!?]{0,18}\b(?:clothes|clothing|pants|trousers|skirt|dress|shirt|top|bottoms?|robe))(?! on\b)", Any);

    /// <summary>Does a line of hers tell you to undress? Her talking about her own clothes, or what you did, isn't that.</summary>
    public static bool TellsToStrip(string line) => Regex.IsMatch(line, @"^\W*(?:(?:now|so|ok|okay|good|then|and|go|just|get over here and)\W+)*strip\b(?! ?(?:club|mall|poker|show|is|was))|\bstrip (?:now|for me|down|off|naked|then|loser|slave|right now)\b|(?<!\bi )\bget (?:naked|undressed|nude)\b|\b(?:take|get|rip) (?:off )?(?:all )?(?:of )?(?:ur|your|those|that|them)\b[^.,;!?]{0,20}\b(?:clothes|pants|top|shirt|skirt|dress|bottoms?|underwear|panties|bra|robe)(?: off)?\b(?<=\boff\b.*)|\boff with (?:everything|it all|(?:all )?(?:ur|your|the|those) (?:clothes|pants|top|shirt|skirt|dress|bottoms?|underwear))\b|\bout of (?:ur|your|those) (?:clothes|pants|dress)\b|\b(?:clothes|everything) off(?: now|,|$|\.|!)", Any);

    /// <summary>Her line without the part about undressing. Empty if nothing's left of it.</summary>
    public static string WithoutThat(string line)
    {
        if (!TellsToStrip(line)) return line;
        var kept = Regex.Split(line, @"(?<=[.!?,])\s+|\s+(?=and\b|then\b)", Any).Where(p => !TellsToStrip(p) && !Regex.IsMatch(p, @"\b(strip\w*|naked|undress\w*|clothes)\b", Any)).Select(p => Regex.Replace(p.Trim(), @"^(and|then)( then)? ", string.Empty, Any)).Where(p => p.Length > 0).ToList();
        var left = string.Join(' ', kept).Trim().TrimEnd(',');
        return left.Split(' ').Length < 2 || TellsToStrip(left) ? string.Empty : left;
    }

    /// <summary>What's left of a message for her to do herself. "Tell me to kneel" and "order me to beg" are about what she should tell you, and nothing for her to do.</summary>
    public static string ForHer(string message)
    {
        const string end = @"(?:(?![.!?\n]|,? (?:and |then |but )*(?:you|u|yourself)\b).)*";
        var s = Regex.Replace(message, @"\b(?:(?:i|you|u) (?:want|need|have|got|gotta|should|can|could|would|must|to|you|u|please|just|love|like|it|if|when|'d|\s)* )?(?:tell me (?:to|what to)|(?:order|command|instruct|boss|force) me|make me (?!a\b|an\b|some\b|the\b|happy|laugh|smile)|(?:give|gimme) ?(?:me )?(?:\w+ ){0,4}(?:orders?|commands?)|have me (?=\w))" + end, " ", Any);
        return Regex.Replace(s, @"\s+", " ").Trim(' ', ',');
    }

    /// <summary>Reads the list she writes down with an order. Null if there's nothing in it to look for.</summary>
    public Demand? Read(IEnumerable<string> lines)
    {
        var d = new Demand();
        bool timed = false, held = false;
        foreach (var raw in lines)
        {
            var s = Regex.Replace(raw.Trim().Trim('"', '.', '!'), @"\s+", " ");
            if (s.Length is 0 or > 120) continue;
            if (Strips(s)) continue;
            if (Regex.Match(s, @"^(?:hold(?: it)?|keep it up|keep doing it|stay)?(?: for)? ?(?<n>\d+(?:\.\d+)?|a|one|two|three|five|ten) (?<u>sec\w*|min\w*)$", Any) is { Success: true } h) { d.Hold = Time(h); held = true; continue; }
            if (Regex.Match(s, @"^within ?(?<n>\d+(?:\.\d+)?|a|one|two|three|five|ten) (?<u>sec\w*|min\w*)$", Any) is { Success: true } w) { d.Within = Math.Max(20f, Time(w)); timed = true; continue; }
            if (Regex.IsMatch(s, @"^(?:hold it |stay (?:there |like that )?|keep it up )?(?:un)?til (?:i|you|told)\b", Any)) { d.Until = held = true; d.Hold = 90f + random.NextSingle() * 120f; continue; }
            if (One(s) is { } need && d.Needs.All(n => n.Text != need.Text)) d.Needs.Add(need);
        }
        if (d.Needs.Count == 0) return null;
        d.Needs = [.. d.Needs.Take(4)];
        d.Hold = Math.Clamp(d.Hold, 0, 900f);
        if (!held && d.Needs.Any(n => n.Is is Need.What.Follow or Need.What.Still)) d.Hold = 30f;
        if (!timed) d.Within = d.Needs.Max(n => n.Is switch { Need.What.Go or Need.What.Wear or Need.What.Change or Need.What.Job or Need.What.Other => 300f, Need.What.Say or Need.What.Bare => 120f, _ => 60f });
        return d;

        static float Time(Match m) => (float)(m.Groups["n"].Value.ToLowerInvariant() switch { "a" or "one" => 1, "two" => 2, "three" => 3, "five" => 5, "ten" => 10, var n => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture) }) * (m.Groups["u"].Value.StartsWith('m') || m.Groups["u"].Value.StartsWith('M') ? 60f : 1f);
    }

    private static Need? One(string s)
    {
        Need Make(Need.What what, string of = "") => new() { Is = what, Of = of, Text = s };
        string? Rest(string pattern) => Regex.Match(s, pattern, Any) is { Success: true } m ? m.Groups["x"].Value.Trim() : null;
        if (Regex.IsMatch(s, @"^(follow|heel|keep up|stay with|walk with|come with)\b", Any)) return Make(Need.What.Follow);
        if (Regex.IsMatch(s, @"^(stand|stay|sit|hold|keep|be) (perfectly |completely )?still$|^(don'?t|do not|no) mov\w+$|^freeze$", Any)) return Make(Need.What.Still);
        if (Regex.IsMatch(s, @"^(look at|face|target|turn to(wards)?|watch) (me|you)$", Any)) return Make(Need.What.Look);
        if (Rest(@"^(?:be |stand |stay |come |get |go |sit |kneel )?(?<x>in front of|behind|(?:on|to|at) (?:my|your|the) (?:left|right)(?: side)?) ?(?:of )?(?:me|you)?$") is { } side) return Make(Need.What.Side, side.Contains("front", StringComparison.OrdinalIgnoreCase) ? "front" : side.Contains("behind", StringComparison.OrdinalIgnoreCase) ? "behind" : side.Contains("left", StringComparison.OrdinalIgnoreCase) ? "left" : "right");
        if (Regex.IsMatch(s, @"^(be |stand |stay |come |get |go )?(near|next to|beside|by|close to|closer to|over to|to|at my side|at your side|here|over here)( me| you)?$", Any)) return Make(Need.What.Near);
        if (Regex.IsMatch(s, @"^(be |stand |stay |go |get )?(far )?away( from (me|you))?$", Any)) return Make(Need.What.Away);
        if (Regex.IsMatch(s, @"^change (your )?(clothes|outfit|look|glamour)$|^wear something else$", Any)) return Make(Need.What.Change);
        if (Rest(@"^(?:take off|no|without|remove) (?:the |your |any )?(?<x>hat|headgear|helmet|mask|gloves|shoes|boots|earrings|necklace)$") is { } bare) return Make(Need.What.Bare, Place(bare));
        if (Rest(@"^(?:wear|put on|change into) (?<x>.+)$") is { } wear) return Make(Need.What.Wear, wear);
        if (Rest(@"^(?:job|switch to|change to|play as) (?<x>.+?)(?: job)?$") is { } job) return Make(Need.What.Job, job);
        if (Rest(@"^(?:answer|reply|say something|talk to)(?<x>)(?: me| you)?$") is not null) return Make(Need.What.Say);
        if (Rest(@"^(?:say|tell me|tell you) (?<x>.+)$") is { } say) return Make(Need.What.Say, say.Trim('"'));
        if (Rest(@"^(?:go|be|stand|get|come|travel|teleport) (?:over )?(?:to|at|in|by|near|next to|on|into) (?:the )?(?<x>.+)$") is { } go && !Regex.IsMatch(go, @"^(all fours|(your |their )?knees|(the )?(ground|floor))$", Any)) return Make(Need.What.Go, go);
        if (Rest(@"^other:? ?(?<x>.+)$") is { } other) return new Need { Is = Need.What.Other, Of = other, Text = other };
        if (Rest(@"^(?:do (?:the |a |an )?|be |get |go )?(?<x>.+?)(?: emote| pose)?(?: (?:at|for|to) (?:me|you))?$") is { Length: > 1 } act) return Make(Need.What.Do, act);
        return Make(Need.What.Other, s);
    }

    private static string Place(string word) => word.ToLowerInvariant() switch { "gloves" => "Hands", "shoes" or "boots" => "Feet", "earrings" => "Ears", "necklace" => "Neck", _ => "Head" };

    // ---- Whether you do it ----

    private static readonly HashSet<string> Small = ["the", "a", "an", "my", "your", "on", "get", "down", "up", "like", "dog", "cat", "pet", "emote", "pose", "for", "me", "you", "to", "do", "be", "mod", "with", "in", "of", "and"];
    private static string Stem(string w)
    {
        if (w.Length > 5 && w.EndsWith("ing")) { w = w[..^3]; if (w[^1] == w[^2] && w[^1] is not ('l' or 's')) w = w[..^1]; }
        else if (w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss")) w = w[..^1];
        return w;
    }
    private static string[] Words(string s) => [.. Regex.Matches(s.ToLowerInvariant().Replace("'", string.Empty), @"[\p{L}\p{N}]+").Select(m => Stem(m.Value))];
    private static string[] Core(string s) => Words(s) is var all && all.Where(w => !Small.Contains(w)).ToArray() is { Length: > 0 } core ? core : all;
    private static bool Same(string a, string b) => Core(a) is { Length: > 0 } x && x.SequenceEqual(Core(b));
    private static bool Has(string name, string what) => Core(what) is { Length: > 0 } w && Words(name) is var n && w.All(x => n.Any(y => y == x || x.Length > 3 && y.StartsWith(x)));

    /// <summary>Is something named after this, and do two phrases mean the same?</summary>
    public static bool Named(string name, string what) => Has(name, what);
    public static bool Alike(string a, string b) => Same(a, b);

    /// <summary>Are you doing what she means by that? Null if she can't know what it looks like on you.</summary>
    public bool? Doing(string what, YouNow now)
    {
        var known = Meanings.Where(m => Same(m.Name, what)).ToList();
        if (known.Any(m => m.Fits(now))) return true;
        if (now.Mods.Any(m => Has(m, what)) || now.Props.Any(m => Has(m, what)) || now.Emotes.Any(e => Same(e, what))) return true;
        if (TrickMod(what) is { Length: > 0 } trick && now.Mods.Any(m => m.Equals(trick, StringComparison.OrdinalIgnoreCase))) return true;
        if (known.Count > 0) return false;
        switch (string.Join(' ', Core(what)))
        {
            case "sit" or "sit ground" or "sit floor" or "seat" or "sit still": return now.Posture is "ground" or "chair" && !now.Kneeling;
            case "kneel" or "knee": return now.Kneeling || now.Emotes.Any(e => e.Contains("kneel"));
            case "lie" or "lay" or "sleep" or "nap" or "lie ground" or "lay ground" or "lie floor" or "lay floor" or "play dead": return now.Posture == "lying" || now.Emotes.Any(e => e is "play dead" or "sleep" or "doze");
            case "stand": return now.Posture == "standing";
            case "dance": return now.Dancing;
        }
        return IsEmote(string.Join(' ', what.ToLowerInvariant().Split(' ').Where(w => w is not ("the" or "a" or "an")))) || HasMod(what) || TrickMod(what) != null ? false : null;
    }

    /// <summary>Is one thing the way she wants it, and what there is to see of it?</summary>
    public (bool? Ok, string Sees) Check(Need n, Demand d, YouNow now)
    {
        var them = now.Emote.Length > 0 ? $"doing {now.Emote}" : now.Posture switch { "ground" => now.Kneeling ? "kneeling" : "sitting on the ground", "chair" => "sitting on a seat", "lying" => "lying down", var p => p };
        if (now.Mods.Length > 0) them += $" with the mod \"{now.Mods[0]}\"";
        switch (n.Is)
        {
            case Need.What.Do: return (Doing(n.Of, now), $"they're {them}");
            case Need.What.Near: return (now.Away <= 2.5f, $"they're {now.Away:F1} m away");
            case Need.What.Follow: return (now.Away <= 5f, $"they're {now.Away:F1} m away");
            case Need.What.Away: return (now.Away >= 5f, $"they're {now.Away:F1} m away");
            case Need.What.Side: return (now.Side == n.Of && now.Away <= 4f, $"they're {now.Away:F1} m away, {(now.Side is "front" ? "in front of you" : now.Side == "behind" ? "behind you" : $"on your {now.Side}")}");
            case Need.What.Still: return (!now.Moving, now.Moving ? "they're moving" : "they're keeping still");
            case Need.What.Look: return (now.Facing, now.Facing ? "they're turned to you" : "they're looking somewhere else");
            case Need.What.Change: return (Changed(d, now), Changed(d, now) ? "they've changed" : "they wear the same as before");
            case Need.What.Bare: return (now.Wears.TryGetValue(n.Of, out var on) ? on.Length == 0 : null, on is { Length: > 0 } ? $"they still wear {on}" : "it's off");
            case Need.What.Wear:
            {
                var fits = now.Wears.Where(w => w.Value.Length > 0 && Has(w.Value, n.Of)).Select(w => w.Value).FirstOrDefault();
                if (fits != null) return (true, $"they wear {fits}");
                if (now.Props.FirstOrDefault(m => Has(m, n.Of)) is { } prop) return (true, $"they wear what the mod \"{prop}\" shows");
                var place = Regex.Match(n.Of, @"^(?:a |an |your |some |the |any )?(?<x>hat|headgear|helmet|mask|gloves|shoes|boots|earrings|necklace)$", Any) is { Success: true } m ? Place(m.Groups["x"].Value) : string.Empty;
                if (place.Length > 0 && now.Wears.TryGetValue(place, out var there)) return (there.Length > 0, there.Length > 0 ? $"they wear {there}" : "there's nothing on there");
                return (IsWorn(n.Of) ? false : null, Changed(d, now) ? "they've put something else on" : "they wear the same as before");
            }
            case Need.What.Go:
            {
                if (now.Zone.Length > 0 && Has(now.Zone, n.Of)) return (true, $"they're in {now.Zone}");
                // "Get in the pillory" can be a mod or a pose as well as a place.
                var pose = Doing(n.Of, now);
                if (pose == true) return (true, $"they're {them}");
                if (Places.Find(n.Of, [.. now.Near.Select(x => x.Name)]) is { } name && now.Near.First(x => x.Name == name) is var at) return (at.Away <= 4f, $"they're {at.Away:F0} m from it");
                return (pose, pose == false ? $"they're {them}" : $"they're in {now.Zone}, {them}");
            }
            case Need.What.Job: return (Same(now.Job, n.Of), $"they're a {now.Job}");
            case Need.What.Say: return (now.Said > d.Said && (n.Of.Length == 0 || Core(n.Of).Count(w => Words(now.LastSaid).Contains(w)) * 3 >= Core(n.Of).Length * 2), now.Said > d.Said ? "they've said something" : "they haven't said anything since");
            default: return (null, "that's nothing you can see");
        }
    }

    private static bool Changed(Demand d, YouNow now) => now.Wears.Any(w => d.Wore.TryGetValue(w.Key, out var was) && was != w.Value);
    private static string Sign(YouNow now) => $"{now.Emote}|{string.Join('+', now.Mods)}|{now.Posture}|{now.Pose}|{now.Zone}|{string.Join('+', now.Wears.OrderBy(w => w.Key).Select(w => w.Value))}";

    // ---- What happens with it ----

    /// <param name="before">How you were when you asked for it, if you did. You may be quicker than she is.</param>
    public void Give(Demand d, YouNow now, DateTime when, YouNow? before = null)
    {
        if (Open is { } last) End(last, Demand.How.Off, "you wanted something else instead");
        (d.Wore, d.Was, d.Said, d.When) = (new(now.Wears), Sign(now), now.Said, when);
        d.Already = d.Hold <= 0 && d.Needs.All(n => Check(n, d, before ?? now).Ok == true);
        (Open, maybe, odd, off) = (d, before != null ? Sign(before) : d.Was, 0, 0);
        Log?.Invoke($"wants: {d.Words}{(d.Until ? ", until she says so" : d.Hold > 0 ? $", for {d.Hold:F0} s" : string.Empty)}, within {d.Within:F0} s | {string.Join("; ", d.Needs.Select(n => Check(n, d, now)).Select(c => $"{(c.Ok == null ? "can't tell" : c.Ok == true ? "yes" : "no")}, {c.Sees}"))}");
    }

    /// <summary>It's called off, by either of you.</summary>
    public void Drop(string why) { if (Open is { } d) End(d, Demand.How.Off, why); }

    /// <summary>She says that what you're doing is what she meant. Then she knows it from now on.</summary>
    /// <returns>What she learned, or null.</returns>
    public Meaning? Counts(YouNow now)
    {
        if (Open is not { } d) return null;
        // What's plain to see isn't up for discussion.
        if (d.Needs.Any(n => !n.Seen && Check(n, d, now).Ok == false)) { Log?.Invoke("she'd let it count, but it isn't so"); return null; }
        Meaning? learned = null;
        if (d.Needs.FirstOrDefault(n => (n.Is == Need.What.Do || n.Is == Need.What.Go && Regex.IsMatch(n.Text, @"^(?:get|be|go|stand) (?:in|into|on)\b", Any)) && !n.Seen && Doing(n.Of, now) == null) is { } unknown && Meaning.Of(unknown.Of, now) is { } means) { Learn(means); learned = means; }
        foreach (var n in d.Needs) n.Seen = true;
        if (d.Hold <= 0 || learned == null) End(d, Demand.How.Done, string.Empty);
        return learned;
    }

    public void Learn(Meaning m)
    {
        Meanings.RemoveAll(x => Same(x.Name, m.Name) && x.Emote == m.Emote && x.Mod == m.Mod);
        Meanings.Add(m);
        if (Meanings.Count > 100) Meanings.RemoveAt(0);
        Log?.Invoke($"knows now: {m.Name} is {m.Told}");
    }

    public bool Forget(string name) => Meanings.RemoveAll(m => Same(m.Name, name)) > 0;

    private void End(Demand d, Demand.How how, string why)
    {
        (d.Now, d.Why, Open) = (how, why, null);
        Past.Add(d);
        if (Past.Count > 12) Past.RemoveAt(0);
        Log?.Invoke($"order over: {how}{(why.Length > 0 ? $", {why}" : string.Empty)}");
    }

    /// <param name="busy">You're fighting, loading or away: the clock stands still.</param>
    public News Update(YouNow now, bool busy, float dt)
    {
        if (Open is not { } d || busy) return News.None;
        d.Age += dt;
        var all = d.Needs.Select(n => (N: n, Check(n, d, now).Ok)).ToList();
        foreach (var (n, ok) in all) if (ok == true && n.Is is not (Need.What.Follow or Need.What.Still)) n.Seen = true;
        var right = all.All(x => x.Ok == true);

        if (d.Hold <= 0)
        {
            // Where you are and which way you look has to be so when you do it. What you did, said or put on stays done.
            if (all.All(x => x.Ok == true || x.N.Seen && x.N.Is is Need.What.Do or Need.What.Say or Need.What.Go or Need.What.Look)) { End(d, Demand.How.Done, string.Empty); return d.Already ? News.Already : News.Did; }
        }
        else if (d.Now == Demand.How.Open)
        {
            if (right && (d.Held += dt) >= 1f) { (d.Now, off) = (Demand.How.Holding, 0); Log?.Invoke("does it, now to keep it up"); return News.Good; }
            else if (!right) d.Held = 0;
        }
        if (d.Now == Demand.How.Holding)
        {
            if (right)
            {
                off = 0;
                if ((d.Held += dt) < d.Hold) return News.None;
                End(d, Demand.How.Done, string.Empty);
                return News.Free;
            }
            // Anyone slips for a moment. Catching up with her takes a little longer.
            var slack = all.Any(x => x.Ok != true && x.N.Is == Need.What.Follow) ? 6f : 3.5f;
            off += dt;
            if (off >= slack && off - dt < slack)
            {
                if (++d.Breaks <= 2) return News.Broke;
                End(d, Demand.How.Failed, "they kept stopping");
                return News.Gave;
            }
            if (off < 60f) return News.None;
            End(d, Demand.How.Failed, "they stopped and didn't go on");
            return News.Gave;
        }

        // Something she can't tell by herself, but now there's something new to look at.
        if (all.All(x => x.Ok != false || x.N.Seen) && all.Any(x => x.Ok == null && x.N.Is != Need.What.Other) && Sign(now) is var sign && sign != maybe && !(now.Plain && all.All(x => x.Ok != null || x.N.Is == Need.What.Do)) && !now.Moving)
        {
            if ((odd += dt) >= 3f) { (maybe, odd) = (sign, 0); return News.Maybe; }
        }
        else odd = 0;
        if (!d.Reminded && d.Age >= d.Within) { d.Reminded = true; return News.Late; }
        if (d.Age < d.Within + Math.Max(75f, d.Within)) return News.None;
        End(d, Demand.How.Failed, all.Any(x => x.Ok == false) ? "they never did it" : "you never found out");
        return News.Gave;
    }

    // ---- In words, for the AI ----

    /// <summary>What she's told about her orders whenever she thinks.</summary>
    public string Told(YouNow now, DateTime at)
    {
        var text = string.Empty;
        if (Open is { } d)
        {
            var seen = d.Needs.Select(n => (n, Check(n, d, now))).Select(x => $"\"{x.n.Text}\": {(x.Item2.Ok == true ? "yes" : x.n.Seen && d.Hold <= 0 ? "yes, they did" : x.Item2.Ok == false ? "no" : "you can't tell by yourself")}, {x.Item2.Sees}");
            text = $" You gave them an order {Recall.Ago(TimeSpan.FromSeconds(d.Age))}: {d.Words}{(d.Until ? ", until you say so" : d.Hold > 0 ? $", for {Length(d.Hold)}" : string.Empty)}. You look whether they do it, and this is certain: {string.Join("; ", seen)}{(d.Now == Demand.How.Holding ? $". They've kept it up for {Length(d.Held)}" : string.Empty)}.";
        }
        var past = Past.Where(p => at - p.When < TimeSpan.FromMinutes(30)).TakeLast(3).Select(p => $"\"{p.Words}\" {p.Now switch { Demand.How.Done => "and they did it", Demand.How.Off => $"but it's off, because {p.Why}", _ => $"and they didn't, {p.Why}" }}").ToList();
        if (past.Count > 0) text += $" Orders you gave them before: {string.Join("; ", past)}.";
        if (Meanings.Count > 0) text += $" What things look like on them, so you can check: {string.Join("; ", Meanings.TakeLast(15).Select(m => $"{m.Name} is {m.Told}"))}.";
        return text;
    }

    private static string Length(float s) => s < 90 ? $"{s:F0} seconds" : $"{MathF.Round(s / 60f)} minutes";

    /// <summary>What she's asked to say when something came of it.</summary>
    public string Prompt(News news, YouNow now)
    {
        var d = Open ?? Past.LastOrDefault();
        if (d == null) return string.Empty;
        var what = news switch
        {
            News.Already => $"You told them: {d.Words}. Then you noticed that it was like that already, before you said it, so there was nothing to obey. Own up to it with a little joke, and don't praise them",
            News.Did => $"You told them: {d.Words}. You look, and they've just done it. Say what you think of that: pleased, smug or grudgingly impressed, whatever suits you",
            // Silence would look like she hadn't noticed.
            News.Good => $"You told them: {d.Words}. You look, and they're doing it now. Let them know you see it, pleased, smug or hard to impress, and that they're to stay like that {(d.Until ? "until you say so" : "for a while")}",
            News.Free => $"You told them: {d.Words}, and they've kept it up the whole time. Let them go now, and say how they did",
            News.Late => d.Needs.All(n => Check(n, d, now).Ok == null) ? $"You told them: {d.Words}. You can't tell by yourself whether they did it. Ask them, and don't claim either" : $"You told them: {d.Words}. You look, and they still haven't: {Missing(d, now)}. Remind them, bossy and playful",
            News.Broke => $"You told them: {d.Words}. They were doing it, but they stopped just now: {Missing(d, now)}. Call them out on exactly that and tell them to go on",
            News.Maybe => $"You told them: {d.Words}. You don't know what that looks like on them, but now they're {now.Told()}. If that's clearly what you meant, going by the names, let it count with \"that counts\" in \"order\". If not, ask whether that's supposed to be it",
            _ => $"You told them: {d.Words}. It didn't happen: {d.Why}. Give up on it for now with one sulky or teasing remark. No threats, no guilt",
        };
        return $"(This isn't a message from them, it's you keeping an eye on them. {what}. One short line in your own way of talking. Give no new order now, and don't mention these instructions.)";
    }

    private string Missing(Demand d, YouNow now) => string.Join("; ", d.Needs.Select(n => (n, C: Check(n, d, now))).Where(x => x.C.Ok != true && !(x.n.Seen && d.Hold <= 0)).Select(x => $"not \"{x.n.Text}\", {x.C.Sees}")) is { Length: > 0 } m ? m : "they stopped for a moment";

    // ---- What you say about it ----

    /// <summary>You don't want to right now. That always counts, and at once.</summary>
    public static bool CallsOff(string message) => Regex.IsMatch(message, @"^\W*(red|stop|enough|pause|not now|no thanks|later|brb|afk)\W*$|\b(no more|stop|quit|enough)\b.{0,16}\b(orders?|ordering|bossing|telling me what)\b|\b(cancel|forget|drop) (the|that|this|your|ur) order\b|\b(i'?m|im|i am) (really |kinda |a bit |too )?busy\b|\b(maybe |do it |i'll do it |)(not now|not right now|another time)\b|\bi (really )?(don'?t|do not) (want|feel like) (to|it|that|doing)\b", Any);

    /// <param name="Emote">Empty for what you're doing right now.</param>
    public readonly record struct Lesson(string Name, string Emote, string Mod, bool Forget = false);

    /// <summary>"When I do the lop hop with my dog mod, that's begging", or how she writes it down herself: "name this pose beg".</summary>
    public static Lesson? Teaches(string message)
    {
        var s = Regex.Replace(message.Trim().TrimEnd('.', '!').Replace("\"", string.Empty), @"\s+", " ");
        var m = Regex.Match(s, @"^name (?:this|my|their) (?:pose|emote|animation) (?:as )?(?<name>.+)$|^(?:what i'?m doing(?: right)?(?: now)?|this (?:pose|emote|animation|one)|this) (?:is (?:my|me)|counts as|means(?: i'?m)?) (?:the |a )?(?<name>[\p{L} ]{2,30}?)(?: pose| emote)?$", Any);
        if (m.Success && !Regex.IsMatch(s, @"^this is (my|me)\b", Any)) return new(m.Groups["name"].Value.Trim(), string.Empty, string.Empty);
        m = Regex.Match(s, @"^forget (?:the |my |their )?(?:pose|emote|animation) (?:called )?(?<name>.+)$", Any);
        if (m.Success) return new(m.Groups["name"].Value.Trim(), string.Empty, string.Empty, true);
        m = Regex.Match(s, @"^name the (?<e>.+?) emote (?:with the (?<m>.+?) mod )?(?:as )?(?<name>.+)$|^name the (?<m>.+?) mod (?:as )?(?<name>.+)$", Any);
        if (!m.Success) m = Regex.Match(s, @"^(?:ok(?:ay)?,? |so,? |hey,? |remember,? (?:that )?)*(?:when(?:ever)?|if) (?:i'?m |i am |i )(?:doing|do|using|use|play|playing)(?: the| my)? (?:(?<e>.+?)(?: emote| animation)? (?:with|using|and)(?: my| the)? (?<m>.+?) mod|(?<m>.+?) mod|(?<e>.+?)(?: emote| animation)?),? (?:then )?(?:that'?s|that is|it'?s|it is|that means|it means|that counts as|it counts as)(?: me| i'?m| my| a| the)? (?<name>[\p{L} ]{2,30})$", Any);
        return m.Success ? new(m.Groups["name"].Value.Trim(), m.Groups["e"].Value.Trim(), m.Groups["m"].Value.Trim()) : null;
    }

    public void Load(Demand? open, List<Demand>? past) => (Open, Past, maybe) = (open, past ?? [], open?.Was ?? string.Empty);
}
