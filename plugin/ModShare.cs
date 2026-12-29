using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace AiCompanion;

/// <summary>
/// Finds out which modded files your companion is really using, and puts friends' files on theirs. That's done in a
/// temporary collection of Penumbra's, which it never saves. Your own mods and collections aren't touched.
/// </summary>
internal sealed class ModShare : IDisposable
{
    private readonly IDalamudPluginInterface plugins;
    private readonly IPluginLog log;
    private readonly List<string> extras;
    private readonly ICallGateSubscriber<nint, string, string, object?> loaded;
    // Animations and effects only show up when they're played, so those are noted as they come by.
    private readonly ConcurrentDictionary<string, byte> seen = new();
    private readonly ConcurrentDictionary<string, (long Size, long Changed, string Hash)> hashes = new();
    private readonly CancellationTokenSource over = new();
    private Task<(ModSet Set, Dictionary<string, string> Files, int Left)>? working;
    private volatile int fresh;
    private nint her;

    /// <param name="extras">Animations and effects of hers seen before, kept in the settings.</param>
    public ModShare(IDalamudPluginInterface plugins, IPluginLog log, List<string> extras)
    {
        (this.plugins, this.log, this.extras) = (plugins, log, extras);
        foreach (var e in extras) seen[e] = 0;
        loaded = plugins.GetIpcSubscriber<nint, string, string, object?>("Penumbra.GameObjectResourcePathResolved");
        loaded.Subscribe(OnLoaded);
    }

    // Not always on the game's thread.
    private void OnLoaded(nint who, string game, string real)
    {
        if (who != her || who == 0 || game.Length == 0 || Plain(real).Equals(game, StringComparison.OrdinalIgnoreCase) || !ModSet.Fits(game)) return;
        if (Path.GetExtension(game) is ".mdl" or ".mtrl" or ".tex" || seen.Count > 1500 || !seen.TryAdd(game.ToLowerInvariant(), 0)) return;
        Interlocked.Increment(ref fresh);
    }

    /// <summary>Goes up when she uses something modded that wasn't known yet.</summary>
    public int Fresh => fresh;

    /// <summary>Penumbra sometimes puts a note in front of a path, between two bars.</summary>
    private static string Plain(string path) => path.StartsWith('|') && path.IndexOf('|', 1) is var end and > 0 ? path[(end + 1)..] : path;

    public void Watch(nint address) => her = address;

    public bool Working => working != null;

    /// <summary>Starts looking up what's modded about her. The answer comes from Ready, a moment later.</summary>
    public void Look(int index)
    {
        if (working != null) return;
        try
        {
            if (plugins.GetIpcSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5").InvokeFunc([(ushort)index]) is not [{ } used]) return;
            var meta = plugins.GetIpcSubscriber<int, string>("Penumbra.GetMetaManipulations.V5").InvokeFunc(index);
            var resolve = plugins.GetIpcSubscriber<string, int, string>("Penumbra.ResolveGameObjectPath");
            var pairs = new Dictionary<string, string>();
            foreach (var (real, games) in used)
                foreach (var g in games) pairs[g] = Plain(real);
            // What's noted is asked again, since the mod may be off by now.
            foreach (var g in seen.Keys) pairs.TryAdd(g, Plain(resolve.InvokeFunc(g, index)));
            extras.Clear();
            extras.AddRange(seen.Keys.Take(1500));
            working = Task.Run(() => Work(pairs, meta), over.Token);
        }
        catch (Exception e) { log.Debug(e, "Penumbra didn't say what she's using."); }
    }

    private (ModSet, Dictionary<string, string>, int) Work(Dictionary<string, string> pairs, string meta)
    {
        var files = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var swaps = new Dictionary<string, string>();
        foreach (var (game, real) in pairs)
        {
            if (real.Length == 0 || real.Replace('\\', '/').Equals(game, StringComparison.OrdinalIgnoreCase)) continue;
            if (!Path.IsPathRooted(real)) swaps[game] = real.Replace('\\', '/');
            else if (files.TryGetValue(real, out var games)) games.Add(game);
            else files[real] = [game];
        }
        var found = new List<(string, long, IEnumerable<string>)>();
        var where = new Dictionary<string, string>();
        foreach (var (path, games) in files)
        {
            over.Token.ThrowIfCancellationRequested();
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is 0 or > ModSet.BiggestFile) { if (info.Exists) found.Add((new string('0', 64), info.Length, games)); continue; }
            var changed = info.LastWriteTimeUtc.Ticks;
            if (!hashes.TryGetValue(path, out var known) || known.Size != info.Length || known.Changed != changed)
            {
                using var file = info.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                hashes[path] = known = (info.Length, changed, Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant());
            }
            found.Add((known.Hash, known.Size, games));
            where[known.Hash] = path;
        }
        var set = ModSet.Make(found, swaps, meta, out var left);
        return (set, set.Files.Select(f => f.Hash).Distinct().ToDictionary(h => h, h => where[h]), left);
    }

    /// <summary>What was found, once it's there.</summary>
    public (ModSet Set, Dictionary<string, string> Files, int Left)? Ready()
    {
        if (working is not { IsCompleted: true } done) return null;
        working = null;
        if (done.IsCompletedSuccessfully) return done.Result;
        if (done.Exception != null) log.Warning(done.Exception, "Couldn't read her mod files.");
        return null;
    }

    private readonly Dictionary<string, Guid> collections = [];

    /// <summary>Gives a friend's companion her own temporary collection with her files in it. She has to be made again after this.</summary>
    public bool Wear(string friend, int index, ModSet set, Dictionary<string, string> places)
    {
        try
        {
            if (!collections.TryGetValue(friend, out var id))
            {
                var (code, made) = plugins.GetIpcSubscriber<string, string, (int, Guid)>("Penumbra.CreateTemporaryCollection.V6").InvokeFunc("AiCompanion", $"AI Companion {friend}");
                if (code != 0) { log.Warning($"Penumbra made no collection for a friend's companion: {code}."); return false; }
                collections[friend] = id = made;
            }
            var assigned = plugins.GetIpcSubscriber<Guid, int, bool, int>("Penumbra.AssignTemporaryCollection.V5").InvokeFunc(id, index, true);
            var added = plugins.GetIpcSubscriber<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5").InvokeFunc("AI Companion", id, places, set.Meta, 0);
            if (assigned > 1 || added > 1) { log.Warning($"A friend's companion couldn't get her mods: {assigned}, {added}."); return false; }
            return true;
        }
        catch (Exception e) { log.Warning(e, "A friend's companion couldn't get her mods. Penumbra is needed for that."); return false; }
    }

    public void Forget(string friend)
    {
        if (!collections.Remove(friend, out var id)) return;
        try { plugins.GetIpcSubscriber<Guid, int>("Penumbra.DeleteTemporaryCollection.V5").InvokeFunc(id); }
        catch (Exception e) { log.Debug(e, "Penumbra didn't remove a temporary collection."); }
    }

    public void Dispose()
    {
        her = 0;
        loaded.Unsubscribe(OnLoaded);
        over.Cancel();
        foreach (var friend in collections.Keys.ToList()) Forget(friend);
    }
}
