using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AiCompanion;

/// <summary>A mod she was asked to turn on or off, so it can be done again after a restart.</summary>
[Serializable]
public sealed class ModChoice
{
    public string Who = string.Empty, Folder = string.Empty, Name = string.Empty;
    public bool On;
}

/// <summary>
/// Turns Penumbra mods on and off for her. Uses Penumbra's temporary settings, which it never saves, and only in a
/// collection that nobody else here is using. So your own mods and settings stay as they are.
/// </summary>
internal sealed class ModSwitch(IDalamudPluginInterface plugins, IPluginLog log, List<ModChoice> choices, Action save)
{
    public enum Result { Done, Already, Shared, Failed }

    private const string Source = "AI Companion";
    private Dictionary<string, string> known = [];
    private long knownAt = -100000;

    /// <summary>The options that are picked in the mod that was switched last. Null for its defaults.</summary>
    public Dictionary<string, List<string>>? Chosen { get; private set; }

    public bool IsOn(string who, string said) => choices.Any(c => c.Who == who && c.On && Mods.Names(c.Name, said));

    /// <summary>What a mod animates, read from its folder.</summary>
    public ModFiles.Found? Animations(string folder) => Animations(folder, Chosen);

    /// <summary>The mods she was told to turn on. Never the ones you turned on for her in Penumbra yourself.</summary>
    public List<ModChoice> TurnedOn(string who) => [.. choices.Where(c => c.Who == who && c.On)];

    // Your own mods with animations that are on, and what each one animates, the ones that go before others first.
    private volatile List<(string Name, int Before, HashSet<string> Keys)> yours = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<string>> yoursRead = [];
    private System.Threading.Tasks.Task? readingYours;
    private long yoursAt = -1000000;

    /// <summary>Sees which of your mods are on and what they animate, the way they're set. Only reads, and most of it on the side.</summary>
    public void LookAtYours()
    {
        if (Environment.TickCount64 - yoursAt < 15000 || readingYours is { IsCompleted: false }) return;
        yoursAt = Environment.TickCount64;
        try
        {
            var set = plugins.GetIpcSubscriber<Guid, bool, bool, int, (int, Dictionary<string, (bool On, int Before, Dictionary<string, List<string>> Chosen, bool, bool)>?)>("Penumbra.GetAllModSettings").InvokeFunc(Collection(0), false, false, 0).Item2;
            if (set == null) return;
            var names = All();
            var root = plugins.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc();
            var on = set.Where(s => s.Value.On && names.ContainsKey(s.Key)).Select(s => (Folder: s.Key, Name: names[s.Key], s.Value.Before, s.Value.Chosen)).ToList();
            yoursNames = [.. on.Select(o => (o.Folder, o.Name))];
            readingYours = System.Threading.Tasks.Task.Run(() =>
            {
                var found = new List<(string, int, HashSet<string>)>();
                foreach (var m in on)
                {
                    // Set another way, it may animate something else.
                    var key = $"{m.Folder}|{string.Join('|', m.Chosen.OrderBy(c => c.Key).Select(c => $"{c.Key}={string.Join(',', c.Value)}"))}";
                    if (!yoursRead.TryGetValue(key, out var keys))
                    {
                        try { keys = [.. Read(root, m.Folder, m.Chosen)?.Keys ?? []]; } catch (Exception) { keys = []; }
                        yoursRead[key] = keys;
                    }
                    if (keys.Count > 0) found.Add((m.Name, m.Before, keys));
                }
                yours = [.. found.OrderByDescending(f => f.Item2)];
            });
        }
        catch (Exception e) { log.Debug(e, "Penumbra didn't say which of your mods are on."); }
    }

    /// <summary>Which of your mods is what's playing on you. Where two change the same, it's the one that goes first.</summary>
    /// <param name="playing">The game's names for the animations.</param>
    public string[] ShowsOnYou(IEnumerable<string> playing)
    {
        var all = yours;
        return [.. playing.SelectMany(p => ModFiles.Files(p)).Select(p => all.FirstOrDefault(m => m.Keys.Any(k => ModFiles.Same(k, p))).Name).Where(n => n != null).Distinct()];
    }

    private List<(string Folder, string Name)> yoursNames = [];
    /// <summary>All of your mods that are on.</summary>
    public IReadOnlyList<(string Folder, string Name)> YoursOn => yoursNames;

    /// <summary>The options picked for a mod, or null for its defaults.</summary>
    public ModFiles.Found? Animations(string folder, Dictionary<string, List<string>>? chosen)
    {
        if (chosen == null && read.TryGetValue(folder, out var had)) return had;
        try
        {
            var found = Read(plugins.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc(), folder, chosen);
            if (chosen == null) read[folder] = found;
            return found;
        }
        catch (Exception e) { log.Warning(e, "Couldn't read what the mod changes."); return null; }
    }

    // What mods animate with their usual options. Reading that takes a moment, so it's done once.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ModFiles.Found?> read = [];

    /// <summary>Reads these on the side already, so the game doesn't hang when they're needed.</summary>
    public void Prepare(IEnumerable<string> folders)
    {
        var todo = folders.Where(f => !read.ContainsKey(f)).ToList();
        if (todo.Count == 0) return;
        string root;
        try { root = plugins.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc(); }
        catch (Exception) { return; }
        System.Threading.Tasks.Task.Run(() => { foreach (var f in todo) try { read[f] = Read(root, f, null); } catch (Exception e) { log.Debug(e, "Couldn't pre-read mod animations for {Folder}.", f); } });
    }

    private static ModFiles.Found? Read(string root, string folder, Dictionary<string, List<string>>? chosen)
    {
        var home = new System.IO.DirectoryInfo(System.IO.Path.Combine(root, folder));
        return !home.Exists ? null : ModFiles.Animations(home.EnumerateFiles("*.json").Where(f => f.Name is "meta.json" or "default_mod.json" || f.Name.StartsWith("group_")).OrderBy(f => f.Name).Select(f => System.IO.File.ReadAllText(f.FullName)), chosen);
    }

    /// <summary>Which options are picked, without changing anything.</summary>
    public void Look(int her, string folder, string name)
    {
        try { Chosen = plugins.GetIpcSubscriber<Guid, string, string, bool, (int, (bool, int, Dictionary<string, List<string>>, bool)?)>("Penumbra.GetCurrentModSettings.V5").InvokeFunc(Collection(her), folder, name, false).Item2?.Item3; }
        catch (Exception e) { Chosen = null; log.Warning(e, "Penumbra didn't say how the mod is set."); }
    }

    public string Problem { get; private set; } = string.Empty;

    private Action<int, Guid, string, bool>? heard;
    private long changedByHer;
    private volatile bool touched;
    private Guid hersNow;

    /// <summary>Starts listening for mods being changed in Penumbra itself. Only listens, nothing is changed.</summary>
    public void Listen()
    {
        // Comes for every collection there is. The first number says what kind of change it was.
        heard = (_, collection, _, _) => { if (collection == hersNow && Environment.TickCount64 - changedByHer > 1500) touched = true; };
        try { plugins.GetIpcSubscriber<int, Guid, string, bool, object?>("Penumbra.ModSettingChanged").Subscribe(heard); }
        catch (Exception e) { heard = null; log.Warning(e, "Can't tell when mods are changed in Penumbra."); }
    }

    public void StopListening()
    {
        if (heard == null) return;
        try { plugins.GetIpcSubscriber<int, Guid, string, bool, object?>("Penumbra.ModSettingChanged").Unsubscribe(heard); } catch (Exception e) { log.Debug(e, "Couldn't stop listening to Penumbra."); }
        heard = null;
    }

    /// <summary>Somebody changed a mod of hers in Penumbra since this was last asked.</summary>
    public bool ChangedOutside(int her)
    {
        try { hersNow = Collection(her); } catch (Exception) { hersNow = Guid.Empty; }
        var was = touched;
        touched = false;
        return was && hersNow != Guid.Empty;
    }

    /// <summary>She has a collection to herself, so her mods can be changed without changing anyone else's.</summary>
    public bool Own(int her, IEnumerable<int> others)
    {
        try { return Collection(her) is var hers && hers != Guid.Empty && others.All(o => Collection(o) != hers); }
        catch (Exception) { return false; }
    }

    private volatile Dictionary<string, string> authors = [], abouts = [];

    /// <summary>What a mod's maker wrote about it, with its tags. Null while that isn't known yet.</summary>
    public string? About(string folder) => abouts.GetValueOrDefault(folder);

    /// <summary>Is the way it's set for someone an adult one? Some dances have that as an option.</summary>
    public bool SetForAdults(int who, string folder, string name)
    {
        try { return plugins.GetIpcSubscriber<Guid, string, string, bool, (int, (bool, int, Dictionary<string, List<string>>, bool)?)>("Penumbra.GetCurrentModSettings.V5").InvokeFunc(Collection(who), folder, name, false).Item2?.Item3 is { } set && set.Any(g => g.Value.Any(o => Mods.Adult(o) || Mods.Adult(g.Key) && !System.Text.RegularExpressions.Regex.IsMatch(o, @"^\W*(off|none|no|disabled?|sfw)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))); }
        catch (Exception e) { log.Debug(e, "Penumbra didn't say how the mod is set."); return false; }
    }

    private System.Threading.Tasks.Task? reading;

    /// <summary>All installed mods, with who made them and whether they're on for her.</summary>
    /// <param name="her">Her slot in the object list.</param>
    public List<Mods.Entry> Listing(int her)
    {
        var all = All();
        ReadAuthors(all);
        HashSet<string> on = [];
        try
        {
            var set = plugins.GetIpcSubscriber<Guid, bool, bool, int, (int, Dictionary<string, (bool On, int, Dictionary<string, List<string>>, bool, bool)>?)>("Penumbra.GetAllModSettings").InvokeFunc(Collection(her), false, false, 0).Item2;
            if (set != null) on = [.. set.Where(s => s.Value.On).Select(s => s.Key)];
        }
        catch (Exception e) { log.Debug(e, "Penumbra didn't say which mods are on."); }
        return [.. all.Select(m => new Mods.Entry(m.Value, authors.GetValueOrDefault(m.Key, string.Empty), on.Contains(m.Key), m.Key))];
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> changed = [];

    /// <summary>The items, emotes and other things a mod changes, the way Penumbra lists them.</summary>
    public string[] Changed(string folder, string name)
    {
        if (changed.TryGetValue(folder, out var had)) return had;
        try { return changed[folder] = [.. plugins.GetIpcSubscriber<string, string, Dictionary<string, object?>>("Penumbra.GetChangedItems.V5").InvokeFunc(folder, name).Keys]; }
        catch (Exception e) { log.Warning(e, "Penumbra didn't say what the mod changes."); return []; }
    }

    /// <summary>Who made a mod is only in its folder. There can be hundreds, so that's done on the side, and only read.</summary>
    public void ReadAuthors(Dictionary<string, string> all)
    {
        if (reading is { IsCompleted: false } || all.Keys.All(authors.ContainsKey)) return;
        string root;
        try { root = plugins.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc(); }
        catch (Exception) { return; }
        var had = authors;
        var hadAbout = abouts;
        reading = System.Threading.Tasks.Task.Run(() =>
        {
            var found = new Dictionary<string, string>(had);
            var said = new Dictionary<string, string>(hadAbout);
            foreach (var folder in all.Keys.Where(k => !had.ContainsKey(k)))
            {
                found[folder] = string.Empty;
                try
                {
                    using var meta = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(root, folder, "meta.json")).TrimStart('\uFEFF'));
                    if (meta.RootElement.TryGetProperty("Author", out var by) && by.ValueKind == System.Text.Json.JsonValueKind.String) found[folder] = by.GetString()!.Trim();
                    var about = meta.RootElement.TryGetProperty("Description", out var words) && words.ValueKind == System.Text.Json.JsonValueKind.String ? words.GetString()! : string.Empty;
                    if (meta.RootElement.TryGetProperty("ModTags", out var tags) && tags.ValueKind == System.Text.Json.JsonValueKind.Array) about += " " + string.Join(", ", tags.EnumerateArray().Select(t => t.ToString()));
                    said[folder] = about;
                }
                catch (Exception e) { log.Debug(e, "Couldn't read meta.json for {Folder}.", folder); }
            }
            abouts = said;
            authors = found;
        });
    }

    /// <summary>Installed mods, folder and name. The names go to the AI when it's about mods, see <see cref="Mods.List"/>.</summary>
    public Dictionary<string, string> All()
    {
        if (Environment.TickCount64 - knownAt < 10000) return known;
        knownAt = Environment.TickCount64;
        try { known = plugins.GetIpcSubscriber<Dictionary<string, string>>("Penumbra.GetModList").InvokeFunc(); }
        catch (Exception e) { known = []; log.Warning(e, "Penumbra didn't give its list of mods."); }
        return known;
    }

    private Guid Collection(int index) => plugins.GetIpcSubscriber<int, (bool Valid, bool Own, (Guid Id, string Name) Used)>("Penumbra.GetCollectionForObject.V5").InvokeFunc(index) is { Valid: true } c ? c.Used.Id : Guid.Empty;

    /// <param name="others">Everybody else around, you first, by their slot in the object list.</param>
    public Result Set(int her, IEnumerable<int> others, string who, string folder, string name, bool on, bool remember = true)
    {
        Problem = string.Empty;
        changedByHer = Environment.TickCount64;
        try
        {
            var hers = Collection(her);
            if (hers == Guid.Empty || others.Any(o => Collection(o) == hers)) return Result.Shared;
            // How it's set without anything temporary on top.
            var (code, saved) = plugins.GetIpcSubscriber<Guid, string, string, bool, (int, (bool, int, Dictionary<string, List<string>>, bool)?)>("Penumbra.GetCurrentModSettings.V5").InvokeFunc(hers, folder, name, false);
            if (code != 0) { Problem = $"GetCurrentModSettings said {code}"; return Result.Failed; }
            Chosen = saved?.Item3;
            var had = choices.FirstOrDefault(c => c.Who == who && c.Folder == folder);
            var isOn = had?.On ?? saved is { Item1: true };
            int result;
            if ((saved is { Item1: true }) == on)
            {
                result = plugins.GetIpcSubscriber<Guid, string, string, int, int>("Penumbra.RemoveTemporaryModSettings.V5").InvokeFunc(hers, folder, name, 0);
                if (remember) choices.RemoveAll(c => c.Who == who && c.Folder == folder);
            }
            else
            {
                IReadOnlyDictionary<string, IReadOnlyList<string>> options = (saved?.Item3 ?? []).ToDictionary(o => o.Key, o => (IReadOnlyList<string>)o.Value);
                result = plugins.GetIpcSubscriber<Guid, string, string, (bool, bool, int, IReadOnlyDictionary<string, IReadOnlyList<string>>), string, int, int>("Penumbra.SetTemporaryModSettings.V5")
                    .InvokeFunc(hers, folder, name, (false, on, saved?.Item2 ?? 0, options), Source, 0);
                if (result <= 1 && remember)
                {
                    choices.RemoveAll(c => c.Who == who && c.Folder == folder);
                    choices.Add(new ModChoice { Who = who, Folder = folder, Name = name, On = on });
                }
            }
            if (result > 1) { Problem = $"Penumbra said {result}"; return Result.Failed; }
            if (remember) save();
            if (isOn == on && remember) return Result.Already;
            return Result.Done;
        }
        catch (Exception e)
        {
            Problem = e.Message;
            log.Warning(e, "Penumbra couldn't change her mods.");
            return Result.Failed;
        }
    }

    /// <summary>Temporary settings are gone after a restart, so what she was asked for is done again.</summary>
    /// <returns>Whether anything changed, so she has to be loaded again.</returns>
    public bool Restore(int her, IReadOnlyList<int> others, string who)
    {
        var changed = false;
        foreach (var c in choices.Where(c => c.Who == who).ToList()) changed |= Set(her, others, who, c.Folder, c.Name, c.On, false) == Result.Done;
        return changed;
    }
}
