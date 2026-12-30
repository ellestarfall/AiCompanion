using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Newtonsoft.Json.Linq;

namespace AiCompanion;

/// <summary>Something she took off, so it can go back on just as it was, dye included.</summary>
[Serializable]
public sealed class TakenOff
{
    public string Who = string.Empty, Place = string.Empty;
    public ulong Item;
    public List<byte> Dyes = [];
}

/// <summary>Something she put on because a mod shows on it, and what was there before.</summary>
[Serializable]
public sealed class Swapped
{
    public string Who = string.Empty, Place = string.Empty, Mod = string.Empty;
    public ulong Item, Before;
    public List<byte> Dyes = [];
    /// <summary>It goes with an emote, like something to be tied to. So it's of no use once she walks off.</summary>
    public bool Prop;
}

/// <summary>What she had on when she was last here.</summary>
[Serializable]
public sealed class LastLook
{
    public string Who = string.Empty, Look = string.Empty;
    /// <summary>The last one with clothes on, for when she's told to get dressed again.</summary>
    public string Clothed = string.Empty;
}

/// <summary>
/// Dresses her through Glamourer. Only ever by her own slot in the object list, so nobody else's look is touched,
/// and no saved design or setting is changed.
/// </summary>
internal sealed class Wardrobe(IDalamudPluginInterface plugins, IPluginLog log, List<TakenOff> off, List<LastLook> looks, Func<ulong, bool> unseen, Action save)
{
    private static readonly Dictionary<string, byte> Places = new()
    {
        ["Head"] = 3, ["Body"] = 4, ["Hands"] = 5, ["Legs"] = 7, ["Feet"] = 8, ["Ears"] = 9, ["Neck"] = 10, ["Wrists"] = 11, ["RFinger"] = 12, ["LFinger"] = 14,
    };
    private const ulong Once = 1, Equipment = 2, Customization = 4;
    private const byte GlassesSlot = 1;

    /// <summary>What went wrong last, for the log.</summary>
    public string Problem { get; private set; } = string.Empty;

    public string[] Off(string who) => [.. off.Where(o => o.Who == who).Select(o => o.Place)];

    // The top numbers are Glamourer's own for an empty place and for underwear.
    private static bool Nothing(ulong item) => item == 0 || item is >= uint.MaxValue - 400u and <= uint.MaxValue;

    /// <summary>What Glamourer has her in: the item and the first dye for each place, zero for nothing. Null if it didn't answer.</summary>
    public Dictionary<string, (ulong Item, byte Dye)>? Wears(int her)
    {
        try
        {
            if (her < 0 || Look(her)?["Equipment"] is not JObject worn) return null;
            var all = new Dictionary<string, (ulong, byte)>();
            foreach (var place in Places.Keys)
                if (worn[place] is { } piece && piece["ItemId"]?.Value<ulong>() is { } item) all[place] = (Nothing(item) ? 0 : item, piece["Stain"]?.Value<byte>() ?? 0);
            if (worn["Hat"]?["Show"]?.Value<bool>() == false) all.Remove("Head");
            return all;
        }
        catch (Exception e) { log.Debug(e, "Couldn't read what she's wearing."); return null; }
    }

    /// <summary>Forgets about pieces she took off if there's something else there by now, so she doesn't think she's still without.</summary>
    public void Tidy(string who, Dictionary<string, (ulong Item, byte Dye)> worn)
    {
        if (off.RemoveAll(o => o.Who == who && worn.TryGetValue(o.Place, out var now) && now.Item != 0) > 0) save();
    }

    /// <summary>
    /// Puts every piece on again, one by one. A design can ask for a full redraw instead of that, and that doesn't work on someone like her:
    /// Glamourer then thinks she's wearing it, and nothing changes.
    /// </summary>
    public void Settle(int her)
    {
        try
        {
            if (Look(her)?["Equipment"] is not JObject worn) return;
            foreach (var place in Places.Keys)
                if (worn[place] is { } piece && piece["ItemId"]?.Value<ulong>() is { } item)
                    Set(her, place, Nothing(item) ? 0 : item, [piece["Stain"]?.Value<byte>() ?? 0, piece["Stain2"]?.Value<byte>() ?? 0]);
        }
        catch (Exception e) { log.Warning(e, "Couldn't put her clothes on piece by piece."); }
    }

    /// <summary>Does this design come with mods, or want her drawn again? Yes if that can't be told.</summary>
    public bool WantsRedraw(Guid design)
    {
        try
        {
            var all = plugins.GetIpcSubscriber<Guid, JObject?>("Glamourer.GetDesignJObject").InvokeFunc(design);
            return all == null || all["ForcedRedraw"]?.Value<bool>() == true || all["Mods"] is JArray { Count: > 0 } || all["Links"] is JObject { HasValues: true };
        }
        catch (Exception e) { log.Debug(e, "Couldn't look into the design."); return true; }
    }

    private int Set(int her, string place, ulong item, IReadOnlyList<byte> dyes) => place == "Glasses"
        ? plugins.GetIpcSubscriber<int, byte, ulong, uint, ulong, int>("Glamourer.SetBonusItem").InvokeFunc(her, GlassesSlot, item, 0, Once)
        : plugins.GetIpcSubscriber<int, byte, ulong, IReadOnlyList<byte>, uint, ulong, int>("Glamourer.SetItem.V3").InvokeFunc(her, Places[place], item, dyes, 0, Once);

    private T Try<T>(Func<T> what, T otherwise)
    {
        Problem = string.Empty;
        try { return what(); }
        catch (Exception e)
        {
            Problem = e.Message;
            log.Warning(e, "Glamourer couldn't change her clothes.");
            return otherwise;
        }
    }

    private JObject? Look(int her) => plugins.GetIpcSubscriber<int, uint, (int, JObject?)>("Glamourer.GetState").InvokeFunc(her, 0).Item2;

    // What a look is made of. Anything else a design has in it, like links to your mods, stays here.
    private static readonly string[] Parts = ["FileVersion", "Equipment", "Bonus", "Customize", "Parameters", "Materials"];

    /// <summary>Her whole look, face and body too, for friends. Null if Glamourer didn't answer.</summary>
    public string? Share(int her)
    {
        try
        {
            if (Look(her) is not { } look || look["Equipment"] == null || look["Customize"] == null) return null;
            foreach (var extra in look.Properties().Where(p => !Parts.Contains(p.Name)).ToList()) extra.Remove();
            return look.ToString(Newtonsoft.Json.Formatting.None);
        }
        catch (Exception e) { log.Debug(e, "Couldn't read her look for friends."); return null; }
    }

    /// <summary>Puts a friend's companion in her own look.</summary>
    public void WearShared(int them, string look)
    {
        try
        {
            var result = plugins.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState").InvokeFunc(JObject.Parse(look), them, 0, Once | Equipment | Customization);
            if (result > 1) log.Warning($"A friend's companion couldn't be dressed: ApplyState said {result}.");
        }
        catch (Exception e) { log.Warning(e, "A friend's companion couldn't be dressed. Glamourer is needed for that."); }
    }

    /// <summary>Notes what she's wearing, for when she comes back.</summary>
    public void Remember(int her, string who)
    {
        try
        {
            if (Look(her) is not { } look || look["Equipment"] == null) return;
            var clothed = looks.FirstOrDefault(l => l.Who == who)?.Clothed ?? string.Empty;
            // A top, or a dress. Invisible clothes don't count as being dressed.
            if (look["Equipment"]?["Body"]?["ItemId"]?.Value<ulong>() is { } top && !Nothing(top) && !unseen(top)) clothed = look["Equipment"]!.ToString(Newtonsoft.Json.Formatting.None);
            looks.RemoveAll(l => l.Who == who);
            looks.Add(new LastLook { Who = who, Look = look.ToString(Newtonsoft.Json.Formatting.None), Clothed = clothed });
        }
        catch (Exception e) { log.Debug(e, "Couldn't note what she's wearing."); }
    }

    /// <summary>What's written down as her look: the same as <see cref="Wears"/>, but from the record. For while she's only just coming back.</summary>
    public Dictionary<string, (ulong Item, byte Dye)>? Recorded(string who)
    {
        try
        {
            if (looks.FirstOrDefault(l => l.Who == who) is not { } last || JObject.Parse(last.Look)["Equipment"] is not JObject worn) return null;
            var all = new Dictionary<string, (ulong, byte)>();
            foreach (var place in Places.Keys)
                if (worn[place] is { } piece && piece["ItemId"]?.Value<ulong>() is { } item) all[place] = (Nothing(item) ? 0 : item, piece["Stain"]?.Value<byte>() ?? 0);
            if (worn["Hat"]?["Show"]?.Value<bool>() == false) all.Remove("Head");
            return all;
        }
        catch (Exception e) { log.Debug(e, "Couldn't read the record of her look."); return null; }
    }

    /// <summary>Where Glamourer has her in something else than the record says. Null if there's nothing to compare.</summary>
    public List<string>? OffRecord(int her, string who)
    {
        try
        {
            if (looks.FirstOrDefault(l => l.Who == who) is not { } last || Look(her)?["Equipment"] is not JObject now || JObject.Parse(last.Look)["Equipment"] is not JObject then) return null;
            return [.. Places.Keys.Where(p => new[] { "ItemId", "Stain", "Stain2" }.Any(k => now[p]?[k]?.ToString() != then[p]?[k]?.ToString()))];
        }
        catch (Exception e) { log.Debug(e, "Couldn't compare her look to the record."); return null; }
    }

    /// <summary>Puts on what she had on last time. Only clothes: her face and body are left alone.</summary>
    /// <returns>What happened, for the log.</returns>
    public string WearLast(int her, string who) => Try(() =>
    {
        if (looks.FirstOrDefault(l => l.Who == who) is not { } last) return "nothing noted";
        var then = JObject.Parse(last.Look);
        if (Look(her) is { } now && JToken.DeepEquals(now["Equipment"], then["Equipment"]) && JToken.DeepEquals(now["Bonus"], then["Bonus"])) return "already wearing it";
        var result = plugins.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState").InvokeFunc(then, her, 0, Once | Equipment);
        return result <= 1 ? "put back on" : $"ApplyState said {result}";
    }, "failed");

    /// <summary>Puts on a single item.</summary>
    /// <returns>What was there before, or null if it didn't work.</returns>
    public Swapped? PutOn(int her, string who, string place, ulong item, string mod = "") => Try<Swapped?>(() =>
    {
        if (Look(her)?["Equipment"]?[place] is not { } worn) { Problem = $"nothing listed for {place}"; return null; }
        var before = worn["ItemId"]?.Value<ulong>() ?? 0;
        var old = new Swapped { Who = who, Place = place, Item = item, Before = Nothing(before) ? 0 : before, Dyes = [worn["Stain"]?.Value<byte>() ?? 0, worn["Stain2"]?.Value<byte>() ?? 0], Mod = mod };
        var result = Set(her, place, item, [0, 0]);
        if (result > 1) { Problem = $"SetItem {place} said {result}"; return null; }
        return old;
    }, null);

    /// <summary>Puts back what was there before a mod's item, unless she's wearing something else by now.</summary>
    public void Undo(int her, Swapped piece) => Try(() =>
    {
        if (Look(her)?["Equipment"]?[piece.Place]?["ItemId"]?.Value<ulong>() == piece.Item) Set(her, piece.Place, piece.Before, piece.Dyes);
        return true;
    }, false);

    /// <returns>What really came off, or null if Glamourer didn't answer.</returns>
    public List<string>? TakeOff(int her, string who, string[] places) => Try<List<string>?>(() =>
    {
        var (code, state) = plugins.GetIpcSubscriber<int, uint, (int, JObject?)>("Glamourer.GetState").InvokeFunc(her, 0);
        if (state == null) { Problem = $"GetState said {code}"; return null; }
        var done = new List<string>();
        foreach (var place in places)
        {
            var worn = place == "Glasses" ? state["Bonus"]?["Glasses"] : state["Equipment"]?[place];
            if (worn == null) { Problem = $"nothing listed for {place}"; continue; }
            var item = worn[place == "Glasses" ? "BonusId" : "ItemId"]?.Value<ulong>() ?? 0;
            // Glamourer's own number for an empty place.
            if (item == 0 || place != "Glasses" && item == uint.MaxValue - 128u - Places[place]) continue;
            var dyes = new[] { "Stain", "Stain2" }.Select(k => worn[k]?.Value<byte>() ?? 0).ToList();
            var result = Set(her, place, 0, [0, 0]);
            if (result > 1) { Problem = $"SetItem {place} said {result}"; continue; }
            off.RemoveAll(o => o.Who == who && o.Place == place);
            off.Add(new TakenOff { Who = who, Place = place, Item = item, Dyes = dyes });
            done.Add(place);
        }
        if (done.Count > 0) save();
        return done;
    }, null);

    /// <summary>
    /// Fills the places where she has nothing on with what she had there when she was last dressed. For when she's bare because
    /// of an outfit, so there's nothing she took off herself.
    /// </summary>
    public List<string> DressAgain(int her, string who, string[] places) => Try(() =>
    {
        var done = new List<string>();
        if (looks.FirstOrDefault(l => l.Who == who)?.Clothed is not { Length: > 0 } text || Look(her)?["Equipment"] is not JObject now) return done;
        var then = JObject.Parse(text);
        foreach (var place in new[] { "Head", "Body", "Hands", "Legs", "Feet" })
        {
            if (places.Length > 0 && !places.Contains(place)) continue;
            if (now[place]?["ItemId"]?.Value<ulong>() is not { } worn || !(Nothing(worn) || unseen(worn))) continue;
            if (then[place]?["ItemId"]?.Value<ulong>() is not { } item || Nothing(item)) continue;
            var result = Set(her, place, item, [then[place]!["Stain"]?.Value<byte>() ?? 0, then[place]!["Stain2"]?.Value<byte>() ?? 0]);
            if (result > 1) { Problem = $"SetItem {place} said {result}"; continue; }
            done.Add(place);
        }
        return done;
    }, []);

    /// <summary>Everything about her look in short: what she has on, and what her body is made of. To notice when it's changed from outside.</summary>
    public (string Clothes, string Body)? Signature(int her)
    {
        try
        {
            if (her < 0 || Look(her) is not { } look || look["Equipment"] is not JObject worn) return null;
            var body = look["Customize"] is JObject c ? string.Join(',', new[] { "Race", "Clan", "Gender", "BodyType", "Face" }.Select(k => c[k]?["Value"]?.ToString() ?? "-")) + (look["Customize"]?["ModelId"]?.ToString() ?? string.Empty) : string.Empty;
            return (string.Join(',', Places.Keys.Select(p => $"{worn[p]?["ItemId"]}/{worn[p]?["Stain"]}/{worn[p]?["Stain2"]}")) + look["Bonus"]?.ToString(Newtonsoft.Json.Formatting.None) + worn["Hat"]?["Show"], body);
        }
        catch (Exception e) { log.Debug(e, "Couldn't look at her for changes."); return null; }
    }

    /// <summary>Puts back what she took off: some places, or everything if none are named.</summary>
    public List<string>? PutBack(int her, string who, string[] places) => Try<List<string>?>(() =>
    {
        var done = new List<string>();
        foreach (var piece in off.Where(o => o.Who == who && (places.Length == 0 || places.Contains(o.Place))).ToList())
        {
            var result = Set(her, piece.Place, piece.Item, piece.Dyes);
            if (result > 1) { Problem = $"SetItem {piece.Place} said {result}"; continue; }
            off.Remove(piece);
            done.Add(piece.Place);
        }
        if (done.Count > 0) save();
        return done;
    }, null);

    public List<(Guid Id, string Name)> Designs() => Try(() => plugins.GetIpcSubscriber<Dictionary<Guid, string>>("Glamourer.GetDesignList.V2").InvokeFunc().Select(d => (d.Key, d.Value)).OrderBy(d => d.Value).ToList(), []);

    /// <summary>Puts on the clothes from a saved design. Her face and body stay as they are.</summary>
    public bool Wear(int her, string who, Guid design) => Try(() =>
    {
        var result = plugins.GetIpcSubscriber<Guid, int, uint, ulong, int>("Glamourer.ApplyDesign").InvokeFunc(design, her, 0, Once | Equipment);
        if (result > 1) { Problem = $"ApplyDesign said {result}"; return false; }
        Settle(her);
        off.RemoveAll(o => o.Who == who);
        save();
        return true;
    }, false);
}
