using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Understands "take off your hat", "put your shoes back on" and "change into ...". Has no game code in it.</summary>
public static class Clothes
{
    // What people call things, and the places they're worn.
    private static readonly (string Words, string[] Places)[] Pieces =
    [
        (@"hats?|helm(et)?s?|hood|headband|headpiece|headgear|crown|tiara|mask|cap|bonnet|circlet", ["Head"]),
        (@"tops?|shirts?|t-?shirt|coat|jacket|robes?|dress|blouse|vest|tunic|sweater|hoodie|chest ?(piece|plate)|armou?r|cardigan|corset", ["Body"]),
        (@"gloves?|gauntlets?|mittens", ["Hands"]),
        (@"pants|trousers|skirt|shorts|bottoms|leggings|jeans|tights", ["Legs"]),
        (@"shoes?|boots?|heels|sandals|socks|slippers|sneakers|footwear", ["Feet"]),
        (@"(ear-?rings?|ear ?cuffs?)", ["Ears"]),
        (@"necklace|choker|collar|scarf|pendant", ["Neck"]),
        (@"bracelets?|bangles?|wristbands?", ["Wrists"]),
        (@"rings?", ["RFinger", "LFinger"]),
        (@"glasses|spectacles|shades|goggles|eyepatch", ["Glasses"]),
        (@"jewel(le)?ry|accessories", ["Ears", "Neck", "Wrists", "RFinger", "LFinger"]),
        (@"clothes|clothing|outfit|gear|everything|it all|all of it", Main),
    ];

    private static string[] Main => ["Head", "Body", "Hands", "Legs", "Feet"];

    private static bool Has(string m, string pattern) => Regex.IsMatch(m, pattern, RegexOptions.IgnoreCase);

    private static string[] In(string m) => [.. Pieces.Where(p => Has(m, $@"\b({p.Words})\b")).SelectMany(p => p.Places).Distinct()];

    /// <summary>What a place is called when she talks about it.</summary>
    public static string Called(string place) => place switch
    {
        "Head" => "hat", "Body" => "top", "Hands" => "gloves", "Legs" => "bottoms", "Feet" => "shoes", "Ears" => "earrings", "Neck" => "necklace", "Wrists" => "bracelets", "Glasses" => "glasses", _ => "rings",
    };

    public static bool Is(Wish wish) => wish is Wish.Undress or Wish.Dress or Wish.Outfit;

    /// <summary>The request in a message, or null if it isn't about what she's wearing.</summary>
    public static Answer? In(string message, string line)
    {
        var m = Regex.Replace(message, @"[^\w\s'-]", " ").Trim();
        m = Regex.Replace(m, @"\s+", " ");
        // Theirs, or somebody else's.
        if (Has(m, @"\b(my|his|their|i|i'?m|i'?ll)\b") || Has(m, @"\b(don'?t|do not|never|did|didn'?t|why|what|should)\b")) return null;
        var pieces = In(m);
        const string please = @"^((ok(ay)?|now|please|can you|could you|will you|go|and|then|hey|you can|just|try) )*";
        if (Has(m, please + @"(strip|undress|get (undressed|naked|nude))\b")) return new Answer(line, Wish.Undress, Worn: string.Join(',', Main));
        if (Has(m, please + @"get dressed\b") || Has(m, @"\bput (it|them|that|those|everything|(all )?your (clothes|outfit|gear|stuff)|it all) (back )?on\b|\bput (back )?on (your clothes|everything)\b"))
            return new Answer(line, Wish.Dress);
        if (pieces.Length > 0 && (Has(m, @"\b(take|pull|slip|kick)\b.*\boff\b") || Has(m, please + @"(remove|lose|ditch|unequip)\b")))
            return new Answer(line, Wish.Undress, Worn: string.Join(',', pieces));
        if (pieces.Length > 0 && Has(m, @"\b(put|slip|throw|pull)\b.*\bback on\b|\bput back on\b|\bput (your|the) [\w -]+ on\b")) return new Answer(line, Wish.Dress, Worn: string.Join(',', pieces));
        if (Has(m, please + @"(change|switch|swap) ((your|the|into (some )?(other|different|new|something)) ?)?(clothes|outfits?|else|different|clothing)\b") || Has(m, please + @"get changed\W*$|" + please + @"(put on|wear) something (else|different)\b"))
            return new Answer(line, Wish.Outfit);
        var into = Regex.Match(m, please + @"(change into|switch into|switch to|get into|put on|wear) (your |the |that |a |an )?(?<name>.+?)( (outfit|design|look|glam|clothes))?( please| now| again| for me)*$", RegexOptions.IgnoreCase);
        // Which one is worked out from the saved Glamourer designs, here on this PC.
        return into.Success && !Has(into.Groups["name"].Value, @"^(it|them|on|off|some|music|a show)\b") && into.Groups["name"].Value.Split(' ').Length <= 6
            ? new Answer(line, Wish.Outfit, Emote: into.Groups["name"].Value, Worn: string.Join(',', pieces)) : null;
    }

    /// <summary>The single item that's meant, by its name in the game, or null. "Emperor's new earrings" is "The Emperor's New Earrings".</summary>
    public static string? Item(IEnumerable<string> names, string wanted)
    {
        static string Plain(string s) => Regex.Replace(Regex.Replace(s.ToLowerInvariant().Replace("'", string.Empty).Replace("’", string.Empty), @"[^\p{L}\p{N}]+", " ").Trim(), @"^(the|a|an|your|some) ", string.Empty);
        var want = Plain(wanted);
        if (want.Length < 3) return null;
        string? close = null;
        foreach (var name in names)
        {
            var plain = Plain(name);
            if (plain == want) return name;
            // Part of a name is only enough with two words or more, or "dress" would be any of hundreds.
            if (want.Contains(' ') && Regex.IsMatch(plain, $@"\b{Regex.Escape(want)}\b") && (close == null || name.Length < close.Length)) close = name;
        }
        return close;
    }

    /// <summary>The saved design that's meant, or null.</summary>
    public static T? Match<T>(IEnumerable<(T Id, string Name)> designs, string wanted) where T : struct
    {
        static string Plain(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^\w]+", " ").Trim();
        var want = Plain(wanted);
        if (want.Length < 2) return null;
        var all = designs.Select(d => (d.Id, Name: Plain(d.Name))).Where(d => d.Name.Length > 0).OrderBy(d => d.Name.Length).ToList();
        foreach (var (id, name) in all) if (name == want) return id;
        foreach (var (id, name) in all) if (Regex.IsMatch(name, $@"\b{Regex.Escape(want)}\b")) return id;
        foreach (var (id, name) in all) if (want.Split(' ').All(w => name.Contains(w))) return id;
        return null;
    }
}
