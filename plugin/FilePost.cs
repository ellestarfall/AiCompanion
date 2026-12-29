using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace AiCompanion;

/// <summary>One modded file: what's in it, scrambled into a short number, and which of the game's files it stands in for.</summary>
public sealed record ModFile(string Hash, long Size, List<string> Paths)
{
    /// <summary>What it's kept as. Its kind stays, since Penumbra goes by that.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Name => Hash + Path.GetExtension(Paths[0]).ToLowerInvariant();
}

/// <summary>Everything that's modded about someone's companion right now.</summary>
/// <param name="Swaps">The game's own files that stand in for others.</param>
/// <param name="Meta">Penumbra's own notes, like changed body sizes.</param>
public sealed record ModSet(string Id, List<ModFile> Files, Dictionary<string, string> Swaps, string Meta)
{
    public const long BiggestFile = 200_000_000, MostTogether = 600_000_000;
    private const int MostFiles = 3000, MostPaths = 10_000;
    private static readonly HashSet<string> Kinds = [".mdl", ".tex", ".mtrl", ".tmb", ".pap", ".avfx", ".atex", ".sklb", ".eid", ".phyb", ".pbd", ".scd", ".skp", ".shpk", ".kdb"];

    /// <summary>The name of one of the game's own files, of a kind that has to do with how characters look and move.</summary>
    public static bool Fits(string? path) => path is { Length: > 4 and < 260 } && char.IsAsciiLetter(path[0]) && !path.Contains("..") && path.IndexOfAny([':', '\\', '|', '\0', '\n', '\r']) < 0
        && path.Contains('/') && Kinds.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static bool IsHash(string? hash) => Regex.IsMatch(hash ?? "", "^[0-9a-f]{64}\\z");

    /// <summary>What arrives comes from other people's PCs.</summary>
    public bool Sensible => Regex.IsMatch(Id ?? "", "^[0-9a-f]{16}\\z") && Files is { Count: <= MostFiles } && Swaps is { Count: <= MostPaths } && Meta is { Length: < 2_000_000 }
        && Files.All(f => f != null && IsHash(f.Hash) && f.Size is > 0 and <= BiggestFile && f.Paths is { Count: > 0 } && f.Paths.All(Fits) && f.Paths.Select(Path.GetExtension).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1)
        && Files.Sum(f => f.Size) <= MostTogether && Files.Sum(f => f.Paths.Count) <= MostPaths && Swaps.All(s => Fits(s.Key) && Fits(s.Value));

    /// <param name="files">Files on this PC with what's in them, their size, and what they stand in for.</param>
    /// <param name="left">How many didn't fit.</param>
    public static ModSet Make(IEnumerable<(string Hash, long Size, IEnumerable<string> Paths)> files, IReadOnlyDictionary<string, string> swaps, string meta, out int left)
    {
        left = 0;
        long total = 0;
        var kept = new List<ModFile>();
        // The same file under another kind of name counts as a different one.
        var sorted = files.SelectMany(f => f.Paths.Where(Fits).Select(p => (f.Hash, f.Size, Path: p.ToLowerInvariant()))).DistinctBy(f => f.Path)
            .GroupBy(f => (f.Hash, f.Size, Kind: Path.GetExtension(f.Path))).OrderBy(g => g.Key.Size).ThenBy(g => g.Key.Hash, StringComparer.Ordinal).ThenBy(g => g.Key.Kind, StringComparer.Ordinal);
        foreach (var g in sorted)
        {
            if (g.Key.Size is <= 0 or > BiggestFile || total + g.Key.Size > MostTogether || kept.Count >= MostFiles) { left++; continue; }
            total += g.Key.Size;
            kept.Add(new ModFile(g.Key.Hash, g.Key.Size, [.. g.Select(f => f.Path).Order(StringComparer.Ordinal)]));
        }
        var taken = kept.SelectMany(f => f.Paths).ToHashSet();
        var swapped = swaps.Select(s => (Key: s.Key.ToLowerInvariant(), Value: s.Value.ToLowerInvariant())).Where(s => Fits(s.Key) && Fits(s.Value) && s.Key != s.Value && !taken.Contains(s.Key))
            .DistinctBy(s => s.Key).OrderBy(s => s.Key, StringComparer.Ordinal).ToDictionary(s => s.Key, s => s.Value);
        var all = new StringBuilder(meta);
        foreach (var f in kept) all.Append('\n').Append(f.Hash).Append(' ').AppendJoin(' ', f.Paths);
        foreach (var s in swapped) all.Append('\n').Append(s.Key).Append('=').Append(s.Value);
        return new ModSet(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())))[..16].ToLowerInvariant(), kept, swapped, meta);
    }
}

/// <summary>
/// Passes modded files between friends, piece by piece. Whoever needs one asks for its pieces, a few at a time, so a slow
/// connection is never flooded. Files are checked when they're complete, and kept under a name made from what's in them.
/// Has no game code in it.
/// </summary>
/// <param name="folder">Where friends' files are kept.</param>
/// <param name="send">Sends bytes to one friend. False if there's no room right now.</param>
public sealed class FilePost(string folder, Func<string, byte[], bool> send)
{
    public const byte Mark = 0x11; // Never the start of a normal message.
    public const int Piece = 64 * 1024;
    private const int Head = 1 + 1 + 32 + 4;
    private const byte Want = (byte)'W', Here = (byte)'C', None = (byte)'N';

    /// <summary>How long to wait for a piece before asking again. Shorter in tests.</summary>
    public TimeSpan Patience = TimeSpan.FromSeconds(45);
    /// <summary>How long a file that couldn't be had is left alone.</summary>
    public TimeSpan Sulk = TimeSpan.FromMinutes(5);
    private const int MostAsked = 24;

    private sealed class Getting
    {
        public required string From, Hash, Name, Part;
        public required long Size;
        public SafeFileHandle? Handle;
        public readonly Queue<int> Todo = new();
        public readonly Dictionary<int, long> Asked = [];
        public int Left;
        public bool Checking;
        public long Done;
    }

    private readonly object gate = new();
    private readonly Dictionary<string, Getting> getting = [];
    private readonly Dictionary<string, long> failed = [];
    private readonly HashSet<string> had = [];
    private readonly Dictionary<string, string> twins = [];
    private bool looked;
    private readonly Dictionary<string, int> window = [];
    private Dictionary<string, string> offered = [], offeredBefore = [];

    public string Problem { get; private set; } = string.Empty;

    /// <summary>Throws away what nobody has needed for a while, then the oldest until it all fits.</summary>
    /// <param name="using_">What friends near you are wearing right now. That always stays.</param>
    public void Tidy(IEnumerable<ModSet> using_, TimeSpan unused, long most)
    {
        lock (gate)
        {
            var keep = using_.SelectMany(s => s.Files).Select(f => f.Name).ToHashSet();
            keep.UnionWith(getting.Values.Select(g => g.Name + ".part"));
            try
            {
                if (!Directory.Exists(folder)) return;
                var total = 0L;
                foreach (var f in new DirectoryInfo(folder).GetFiles().OrderByDescending(f => keep.Contains(f.Name)).ThenByDescending(f => f.LastWriteTimeUtc))
                {
                    // Only what was put here by this. Anything else isn't its business.
                    if (!Regex.IsMatch(f.Name, @"^[0-9a-f]{64}\.[a-z]{2,5}(\.part)?\z")) continue;
                    if (keep.Contains(f.Name))
                    {
                        total += f.Length;
                        if (f.Extension != ".part") File.SetLastWriteTimeUtc(f.FullName, DateTime.UtcNow);
                        continue;
                    }
                    if (f.Extension != ".part" && DateTime.UtcNow - f.LastWriteTimeUtc < unused && total + f.Length <= most) { total += f.Length; continue; }
                    had.Remove(f.Name);
                    // Still open somewhere? Then next time.
                    try { f.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The files friends may ask for. Nothing else on this PC can be had, whatever someone asks.</summary>
    public void Offer(Dictionary<string, string> files)
    {
        // The ones from just before still count, for whoever is in the middle of getting them.
        lock (gate) (offeredBefore, offered) = (offered, files);
    }

    private string Kept(string name) => Path.Combine(folder, name);

    private void Note(string name)
    {
        had.Add(name);
        twins[Path.GetFileNameWithoutExtension(name)] = name;
    }

    private bool Have(ModFile f)
    {
        if (!looked)
        {
            // Once is enough, after that it's kept track of.
            looked = true;
            try { if (Directory.Exists(folder)) foreach (var file in new DirectoryInfo(folder).EnumerateFiles()) if (file.Extension != ".part") Note(file.Name); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = e.Message; }
        }
        if (had.Contains(f.Name)) return true;
        // The same thing as another kind of file only has to be copied.
        if (!twins.TryGetValue(f.Hash, out var twin) || !had.Contains(twin)) return false;
        try { File.Copy(Kept(twin), Kept(f.Name), true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        Note(f.Name);
        return true;
    }

    /// <summary>Starts getting whatever is missing, and stops getting what's no longer needed. Fine to call again and again.</summary>
    /// <returns>True once there's nothing left to wait for.</returns>
    public bool Get(string from, ModSet set)
    {
        lock (gate)
        {
            var now = Environment.TickCount64;
            var needed = set.Files.Select(f => f.Hash).ToHashSet();
            foreach (var old in getting.Values.Where(g => g.From == from && !needed.Contains(g.Hash)).ToList()) Drop(old);
            var ready = true;
            foreach (var f in set.Files)
            {
                if (Have(f)) continue;
                if (failed.TryGetValue(f.Hash, out var when)) { if (now - when < Sulk.TotalMilliseconds) continue; failed.Remove(f.Hash); }
                ready = false;
                if (getting.ContainsKey(f.Hash)) continue;
                var g = new Getting { From = from, Hash = f.Hash, Name = f.Name, Part = Kept(f.Name) + ".part", Size = f.Size };
                g.Left = (int)((f.Size + Piece - 1) / Piece);
                for (var i = 0; i < g.Left; i++) g.Todo.Enqueue(i);
                getting[f.Hash] = g;
            }
            if (!ready) Ask(from);
            return ready;
        }
    }

    /// <summary>They left, or were removed.</summary>
    public void Forget(string from)
    {
        lock (gate)
        {
            foreach (var g in getting.Values.Where(g => g.From == from).ToList()) Drop(g);
            window.Remove(from);
        }
    }

    public void Stop()
    {
        lock (gate) foreach (var g in getting.Values.ToList()) Drop(g);
    }

    private void Drop(Getting g)
    {
        getting.Remove(g.Hash);
        if (g.Checking) return;
        g.Handle?.Dispose();
        try { File.Delete(g.Part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>How far along it is, from 0 to 1.</summary>
    public float Progress(ModSet set)
    {
        lock (gate)
        {
            double all = 0, done = 0;
            foreach (var f in set.Files)
            {
                all += f.Size;
                done += getting.TryGetValue(f.Hash, out var g) ? g.Done : Have(f) || failed.ContainsKey(f.Hash) ? f.Size : 0;
            }
            return all == 0 ? 1 : (float)(done / all);
        }
    }

    /// <summary>Which file on this PC goes where, for everything that arrived.</summary>
    public Dictionary<string, string> Places(ModSet set)
    {
        var places = new Dictionary<string, string>();
        lock (gate)
            foreach (var f in set.Files.Where(Have))
            {
                // Somebody may have emptied the folder.
                if (!File.Exists(Kept(f.Name))) { had.Remove(f.Name); continue; }
                foreach (var p in f.Paths) places[p] = Kept(f.Name);
            }
        foreach (var (at, use) in set.Swaps) places[at] = use;
        return places;
    }

    /// <summary>Asks for the next pieces, small files first.</summary>
    private void Ask(string from)
    {
        var now = Environment.TickCount64;
        var theirs = getting.Values.Where(g => g.From == from && !g.Checking).OrderBy(g => g.Size).ToList();
        foreach (var g in theirs)
            foreach (var late in g.Asked.Where(a => now - a.Value > Patience.TotalMilliseconds).Select(a => a.Key).ToList())
            {
                g.Asked.Remove(late);
                g.Todo.Enqueue(late);
                window[from] = 4;
            }
        var room = window.GetValueOrDefault(from, 4) - theirs.Sum(g => g.Asked.Count);
        foreach (var g in theirs)
            while (room > 0 && g.Todo.Count > 0)
            {
                var message = new byte[Head];
                Fill(message, Want, g.Hash, g.Todo.Peek());
                var next = g.Todo.Dequeue();
                g.Asked[next] = now;
                if (!send(from, message)) { g.Asked.Remove(next); g.Todo.Enqueue(next); return; }
                room--;
            }
    }

    private static void Fill(Span<byte> message, byte what, string hash, int piece)
    {
        message[0] = Mark;
        message[1] = what;
        Convert.FromHexString(hash).CopyTo(message[2..]);
        BinaryPrimitives.WriteInt32LittleEndian(message[34..], piece);
    }

    /// <summary>Something about files came in from a friend.</summary>
    public void Hear(string from, ReadOnlySpan<byte> message)
    {
        if (message.Length < Head || message[0] != Mark) return;
        var hash = Convert.ToHexString(message.Slice(2, 32)).ToLowerInvariant();
        var piece = BinaryPrimitives.ReadInt32LittleEndian(message[34..]);
        if (piece < 0) return;
        switch (message[1])
        {
            case Want: Give(from, hash, piece); break;
            case None:
                lock (gate)
                    if (getting.TryGetValue(hash, out var gone) && gone.From == from && !gone.Checking)
                    {
                        Drop(gone);
                        failed[hash] = Environment.TickCount64;
                        Ask(from);
                    }
                break;
            case Here: Take(from, hash, piece, message[Head..]); break;
        }
    }

    private void Give(string to, string hash, int piece)
    {
        string? path;
        lock (gate) if (!offered.TryGetValue(hash, out path)) offeredBefore.TryGetValue(hash, out path);
        byte[]? answer = null;
        if (path != null)
            try
            {
                using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete);
                var at = (long)piece * Piece;
                var length = (int)Math.Min(Piece, RandomAccess.GetLength(file) - at);
                if (length > 0)
                {
                    var plain = new byte[length];
                    if (RandomAccess.Read(file, plain, at) == length)
                    {
                        var small = new byte[length];
                        var packed = BrotliEncoder.TryCompress(plain, small, out var size, 1, 18) && size < length * 0.95;
                        answer = new byte[Head + 1 + (packed ? size : length)];
                        Fill(answer, Here, hash, piece);
                        answer[Head] = (byte)(packed ? 1 : 0);
                        (packed ? small.AsSpan(0, size) : plain).CopyTo(answer.AsSpan(Head + 1));
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (answer == null) Fill(answer = new byte[Head], None, hash, piece);
        send(to, answer);
    }

    private void Take(string from, string hash, int piece, ReadOnlySpan<byte> data)
    {
        lock (gate)
        {
            if (data.Length < 2 || !getting.TryGetValue(hash, out var g) || g.From != from || g.Checking || !g.Asked.Remove(piece)) return;
            var at = (long)piece * Piece;
            var length = (int)Math.Min(Piece, g.Size - at);
            var plain = new byte[length];
            var good = data[0] == 0 ? data.Length - 1 == length : BrotliDecoder.TryDecompress(data[1..], plain, out var size) && size == length;
            if (good && data[0] == 0) data[1..].CopyTo(plain);
            try
            {
                if (!good) throw new IOException("A piece of a file was damaged.");
                // Only opened once there's something to put in it.
                if (g.Handle == null)
                {
                    Directory.CreateDirectory(folder);
                    g.Handle = File.OpenHandle(g.Part, FileMode.Create, FileAccess.ReadWrite, System.IO.FileShare.None);
                }
                RandomAccess.Write(g.Handle, plain, at);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Problem = e.Message;
                Drop(g);
                failed[hash] = Environment.TickCount64;
                Ask(from);
                return;
            }
            g.Done += length;
            window[from] = Math.Min(MostAsked, window.GetValueOrDefault(from, 4) + 1);
            if (--g.Left == 0)
            {
                g.Checking = true;
                Task.Run(() => Check(g));
            }
            Ask(from);
        }
    }

    /// <summary>It has to be exactly the file that was promised.</summary>
    private void Check(Getting g)
    {
        var good = false;
        try
        {
            g.Handle?.Dispose();
            using (var file = File.OpenRead(g.Part)) good = Convert.ToHexString(SHA256.HashData(file)).Equals(g.Hash, StringComparison.OrdinalIgnoreCase);
            if (good) File.Move(g.Part, Kept(g.Name), true);
            else { Problem = "A file didn't arrive the way it was sent."; File.Delete(g.Part); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { good = false; Problem = e.Message; }
        lock (gate)
        {
            getting.Remove(g.Hash);
            if (good) Note(g.Name);
            else failed[g.Hash] = Environment.TickCount64;
        }
    }
}
