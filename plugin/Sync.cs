using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.WebSockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AiCompanion;

/// <summary>Your own short code, and the key that proves it's yours. Friends add each other's codes. The key never leaves this PC except to the sync server.</summary>
public sealed record SyncCode(string Code, string Key)
{
    // No I, L, O, 0 or 1, since those get mixed up.
    private const string Letters = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static SyncCode New() => new(RandomNumberGenerator.GetString(Letters, 6), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant());

    public static bool Fits(string? code) => Regex.IsMatch(code ?? "", $"^[{Letters}]{{6}}\\z");

    /// <summary>A friend's code the way someone might type it, or null if it isn't one.</summary>
    public static string? Read(string text)
    {
        var code = Regex.Replace(text, @"[\s-]", string.Empty).ToUpperInvariant();
        return Fits(code) ? code : null;
    }

    /// <summary>Only this PC may be used without encryption on the way, for trying it out. Null if it isn't a server's address.</summary>
    public Uri? Address(string server)
    {
        var m = Regex.Match(server.Trim().ToLowerInvariant(), @"^(?:https?://)?(?<at>(?:localhost|[a-z0-9-]+(?:\.[a-z0-9-]+)+)(?::\d{1,5})?)/?\z");
        if (!m.Success) return null;
        var at = m.Groups["at"].Value;
        return new Uri($"{(Regex.IsMatch(at, @"^(localhost|127\.0\.0\.1)(:\d+)?\z") ? "ws" : "wss")}://{at}/sync?code={Code}");
    }
}

/// <summary>How a friend's companion is right now.</summary>
/// <param name="Id">Her owner's code.</param>
/// <param name="Owner">Her owner's name and world, scrambled.</param>
/// <param name="Look">Which look belongs to this, so it's asked for only once.</param>
/// <param name="Job">What she's listed as in the party.</param>
/// <param name="Once">Goes up with every one-time emote, so none plays twice.</param>
public sealed record SyncState(string Id, string Owner, string Name, float X, float Y, float Z, float Turn, int Gait, float Playback, bool Chair,
    ushort Dance, ushort DanceIntro, ushort Pose, ushort PoseIntro, ushort Emote, ushort Outro, ushort Voice, int Once, string Look, bool Party = false, int Job = Jobs.Usual)
{
    public Vector3 At => new(X, Y, Z);

    /// <summary>What arrives comes from other people's PCs, so nothing odd gets through to the game.</summary>
    public bool Sensible => SyncCode.Fits(Id) && Regex.IsMatch(Owner ?? "", "^[0-9a-f]{64}$") && Regex.IsMatch(Look ?? "", "^([0-9a-f]{16})?$")
        && Regex.IsMatch(Name ?? "", "^[A-Z][a-z]{1,14} [A-Z][a-z]{1,14}$")
        && float.IsFinite(X + Y + Z + Turn + Playback) && MathF.Max(MathF.Abs(X), MathF.Max(MathF.Abs(Y), MathF.Abs(Z))) < 20000 && MathF.Abs(Turn) < 100 && Playback is >= 0 and <= 4
        && Enum.IsDefined((Gait)Gait) && Job is > 0 and < 100;
}

/// <param name="Grip">How you're holding the companion of the friend in To.</param>
/// <param name="Who">You, scrambled together with your code, so your friends' plugins know who's holding or petting her.</param>
/// <param name="Did">An emote you did at her.</param>
/// <summary>One message between friends: how she is, how she looks, that she's gone, what she says in the party or out loud, how you're holding her, or that you touched someone's companion.</summary>
public sealed record SyncMessage(SyncState? State = null, string? Id = null, string? LookId = null, string? Look = null, bool Gone = false, ModSet? Mods = null, string? To = null, int? Touch = null, bool Over = false, string? Say = null, string? Aloud = null, string? Shape = null,
    string? Grip = null, string? Who = null, ushort Did = 0);

/// <summary>The connection to the sync server. Has no game code in it.</summary>
public sealed class Sync : IDisposable
{
    private const int Biggest = 500_000;
    private readonly ConcurrentQueue<SyncMessage> arrived = new();
    private readonly BlockingCollection<byte[]> leaving = new(64);
    private readonly CancellationTokenSource over = new();
    private readonly ConcurrentQueue<byte[]> pieces = new();
    private readonly BlockingCollection<string> telling = new(8);
    private readonly SyncCode code;
    private readonly string server;
    private volatile string[] friends;
    private volatile string[] here = [];
    private const int PerMillisecond = 3000;
    private int joined;

    public string Status { get; private set; } = "Connecting...";
    public bool Connected { get; private set; }

    /// <summary>The server says this code is someone else's.</summary>
    public bool Taken { get; private set; }

    /// <summary>Told when something about files comes in, with who it's from. Not on the game's thread.</summary>
    public Action<string, byte[]>? Files;

    /// <summary>Friends who are connected and have added you back.</summary>
    public IReadOnlyList<string> Here => here;

    public Sync(SyncCode code, string server, IEnumerable<string> friends)
    {
        (this.code, this.server, this.friends) = (code, server, [.. friends]);
        _ = Task.Run(Run);
    }

    /// <summary>You added or removed someone.</summary>
    public void Change(IEnumerable<string> now)
    {
        friends = [.. now];
        if (Connected) telling.TryAdd(Hello);
    }

    private const string Where = "https://raw.githubusercontent.com/ellestarfall/AiCompanion/main/server.txt";

    /// <summary>Looks up where the sync server is, so nobody has to type it in. Keeps trying until it's found or stopped.</summary>
    public static async Task Find(Action<string> found, CancellationToken stop)
    {
        using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 10_000 };
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var text = (await http.GetStringAsync(Where, stop).ConfigureAwait(false)).Trim();
                if (new SyncCode("AAAAAA", string.Empty).Address(text) != null) { found(text); return; }
            }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException) { }
            try { await Task.Delay(TimeSpan.FromMinutes(1), stop).ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
    }

    private string Hello => "friends " + string.Join(",", friends);

    /// <summary>Somebody new is there, or the connection is new, so everything has to be told again.</summary>
    public bool Joined() => Interlocked.Exchange(ref joined, 0) != 0;

    /// <summary>Whose she is, scrambled together with their code. Compared with the people standing near you.</summary>
    public static string Owner(string code, string name, uint world) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes($"{name}@{world}"))).ToLowerInvariant();

    public bool Next(out SyncMessage message) => arrived.TryDequeue(out message!);

    public void Send(SyncMessage message)
    {
        if (!Connected) return;
        var packed = Pack(message);
        // Too much waiting means a slow connection. The next one says it all again anyway.
        if (packed.Length <= Biggest) leaving.TryAdd(packed);
    }

    /// <summary>Something about files, for one friend. Goes out whenever there's nothing else to say.</summary>
    public bool SendTo(string friend, byte[] message)
    {
        if (!Connected || pieces.Count > 300) return false;
        var packed = new byte[7 + message.Length];
        packed[0] = FilePost.Mark;
        Encoding.ASCII.GetBytes(friend, packed.AsSpan(1));
        message.CopyTo(packed, 7);
        pieces.Enqueue(packed);
        return true;
    }

    public static byte[] Pack(SyncMessage message)
    {
        using var small = new MemoryStream();
        using (var zip = new BrotliStream(small, CompressionLevel.Fastest, true)) JsonSerializer.Serialize(zip, message);
        return small.ToArray();
    }

    /// <param name="signed">The sender's code, which the server puts in front, and then the message.</param>
    /// <returns>The message, or null if it's odd or not about the sender's own companion.</returns>
    public static SyncMessage? Unpack(ReadOnlySpan<byte> signed)
    {
        if (signed.Length is < 7 or > Biggest + 6) return null;
        try
        {
            var from = Encoding.ASCII.GetString(signed[..6]);
            using var zip = new BrotliStream(new MemoryStream(signed[6..].ToArray()), CompressionMode.Decompress);
            // Never more than this once unpacked, whatever it claims.
            var room = new byte[4_000_000];
            var length = zip.ReadAtLeast(room, room.Length, false);
            if (length == room.Length) return null;
            var message = JsonSerializer.Deserialize<SyncMessage>(room.AsSpan(0, length));
            return message == null || message.State is { Sensible: false } || message.Mods is { Sensible: false } || (message.State?.Id ?? message.Id) != from ? null : message;
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or IOException or InvalidOperationException) { return null; }
    }

    private async Task Run()
    {
        var wait = 2;
        if (code.Address(server) is not { } address) { Status = "The sync server isn't set up yet"; return; }
        while (!over.IsCancellationRequested)
        {
            using var socket = new ClientWebSocket();
            try
            {
                socket.Options.CollectHttpResponseDetails = true;
                socket.Options.SetRequestHeader("Authorization", code.Key);
                socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
                using (var patience = CancellationTokenSource.CreateLinkedTokenSource(over.Token))
                {
                    patience.CancelAfter(TimeSpan.FromSeconds(15));
                    await socket.ConnectAsync(address, patience.Token).ConfigureAwait(false);
                }
                while (leaving.TryTake(out _)) { }
                while (telling.TryTake(out _)) { }
                pieces.Clear();
                await socket.SendAsync(Encoding.UTF8.GetBytes(Hello), WebSocketMessageType.Text, true, over.Token).ConfigureAwait(false);
                wait = 2;
                Interlocked.Exchange(ref joined, 1);
                Connected = true;
                Status = "Connected";
                using var both = CancellationTokenSource.CreateLinkedTokenSource(over.Token);
                var sending = Task.Run(() => SendAll(socket, both.Token));
                try { await ReceiveAll(socket, both.Token).ConfigureAwait(false); }
                finally
                {
                    Connected = false;
                    here = [];
                    both.Cancel();
                    try { await sending.ConfigureAwait(false); } catch (Exception e) { System.Diagnostics.Debug.WriteLine($"Sync send ended: {e.Message}"); }
                }
                Status = "Connection lost, trying again";
            }
            catch (Exception e) when (!over.IsCancellationRequested)
            {
                if (socket.HttpStatusCode == System.Net.HttpStatusCode.Forbidden) { Taken = true; return; }
                Status = socket.HttpStatusCode == System.Net.HttpStatusCode.ServiceUnavailable ? "The sync server is full, trying again" : e is WebSocketException or OperationCanceledException or System.Net.Http.HttpRequestException ? "Can't reach the sync server, trying again" : $"Sync problem: {e.Message}";
            }
            catch (Exception e) { System.Diagnostics.Debug.WriteLine($"Sync loop stopped: {e.Message}"); }
            Connected = false;
            try { await Task.Delay(TimeSpan.FromSeconds(wait), over.Token).ConfigureAwait(false); } catch (OperationCanceledException) { }
            wait = Math.Min(60, wait * 2);
        }
    }

    private async Task SendAll(ClientWebSocket socket, CancellationToken stop)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double free = 0;
        while (!stop.IsCancellationRequested)
        {
            // Who your friends are goes before anything else.
            if (telling.TryTake(out var text)) await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, stop).ConfigureAwait(false);
            else if (leaving.TryTake(out var next, pieces.IsEmpty ? 50 : 0, stop)) await socket.SendAsync(next, WebSocketMessageType.Binary, true, stop).ConfigureAwait(false);
            else if (pieces.TryDequeue(out var piece))
            {
                // Not so fast that the game itself gets slow, and never faster than the server allows.
                while (clock.ElapsedMilliseconds < free) await Task.Delay(5, stop).ConfigureAwait(false);
                free = Math.Max(free, clock.ElapsedMilliseconds - 100) + piece.Length / (double)PerMillisecond + 2;
                await socket.SendAsync(piece, WebSocketMessageType.Binary, true, stop).ConfigureAwait(false);
            }
        }
    }

    private async Task ReceiveAll(ClientWebSocket socket, CancellationToken stop)
    {
        var buffer = new byte[Biggest + 7];
        while (socket.State == WebSocketState.Open)
        {
            var length = 0;
            ValueWebSocketReceiveResult part;
            do
            {
                if (length == buffer.Length) return;
                part = await socket.ReceiveAsync(buffer.AsMemory(length), stop).ConfigureAwait(false);
                length += part.Count;
            } while (!part.EndOfMessage);
            if (part.MessageType == WebSocketMessageType.Close) return;
            if (part.MessageType == WebSocketMessageType.Text)
            {
                var text = Encoding.UTF8.GetString(buffer, 0, length);
                if (text == "join") Interlocked.Exchange(ref joined, 1);
                else if (text.StartsWith("here ")) here = [.. text[5..].Split(',').Where(SyncCode.Fits)];
                continue;
            }
            if (length > 7 && buffer[6] == FilePost.Mark)
            {
                var from = Encoding.ASCII.GetString(buffer, 0, 6);
                if (SyncCode.Fits(from)) Files?.Invoke(from, buffer.AsSpan(6, length - 6).ToArray());
                continue;
            }
            if (arrived.Count < 500 && Unpack(buffer.AsSpan(0, length)) is { } message) arrived.Enqueue(message);
        }
    }

    public void Dispose()
    {
        over.Cancel();
        Connected = false;
    }
}

/// <summary>The job she's listed with in the party.</summary>
public static class Jobs
{
    /// <summary>A fisher, unless you pick something else.</summary>
    public const int Usual = 18;
}
