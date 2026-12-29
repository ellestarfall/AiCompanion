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
    public ModFiles.Found? Animations(string folder)
    {
        try
        {
            var root = plugins.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc();
            var home = new System.IO.DirectoryInfo(System.IO.Path.Combine(root, folder));
            if (!home.Exists) return null;
            return ModFiles.Animations(home.EnumerateFiles("*.json").Where(f => f.Name is "meta.json" or "default_mod.json" || f.Name.StartsWith("group_")).OrderBy(f => f.Name).Select(f => System.IO.File.ReadAllText(f.FullName)), Chosen);
        }
        catch (Exception e) { log.Warning(e, "Couldn't read what the mod changes."); return null; }
    }

    /// <summary>Which options are picked, without changing anything.</summary>
    public void Look(int her, string folder, string name)
    {
        try { Chosen = plugins.GetIpcSubscriber<Guid, string, string, bool, (int, (bool, int, Dictionary<string, List<string>>, bool)?)>("Penumbra.GetCurrentModSettings.V5").InvokeFunc(Collection(her), folder, name, false).Item2?.Item3; }
        catch (Exception e) { Chosen = null; log.Warning(e, "Penumbra didn't say how the mod is set."); }
    }

    public string Problem { get; private set; } = string.Empty;

    /// <summary>Installed mods, folder and name. Only used on this PC.</summary>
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
