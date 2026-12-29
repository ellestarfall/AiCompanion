using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.WebSockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AiCompanion;

/// <summary>
/// "sync.example.workers.dev/secret": which server, and the secret friends share. The server only ever sees a scrambled
/// form of the secret, enough to put friends together, but not to read anything.
/// </summary>
public sealed record SyncCode(string Server, string Secret)
{
    private const string Letters = "abcdefghjkmnpqrstuvwxyz23456789";

    public string Text => $"{Server}/{Secret}";
    public string Room => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("room:" + Secret))).ToLowerInvariant();
    public byte[] Key => SHA256.HashData(Encoding.UTF8.GetBytes("key:" + Secret));

    /// <summary>Only this PC may be used without encryption on the way, for trying it out.</summary>
    public Uri Address => new($"{(Regex.IsMatch(Server, @"^(localhost|127\.0\.0\.1)(:\d+)?$") ? "ws" : "wss")}://{Server}/room/{Room}");

    /// <summary>Reads a code. Just a server's address makes a new code for that server. Null if it's neither.</summary>
    public static SyncCode? Read(string text)
    {
        var m = Regex.Match(text.Trim(), @"^(?:(?:https?|wss?)://)?(?<server>[a-z0-9](?:[a-z0-9.-]*[a-z0-9])?(?::\d{1,5})?)(?:/(?<secret>[a-z0-9]*))?/?$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var (server, secret) = (m.Groups["server"].Value.ToLowerInvariant(), m.Groups["secret"].Value.ToLowerInvariant());
        if (!server.Contains('.') && !server.StartsWith("localhost")) return null;
        if (secret.Length == 0) return new SyncCode(server, RandomNumberGenerator.GetString(Letters, 26));
        return secret.Length >= 20 ? new SyncCode(server, secret) : null;
    }
}

/// <summary>How a friend's companion is right now.</summary>
/// <param name="Owner">Whose she is, scrambled together with the secret.</param>
/// <param name="Look">Which look belongs to this, so it's asked for only once.</param>
/// <param name="Once">Goes up with every one-time emote, so none plays twice.</param>
public sealed record SyncState(string Id, string Owner, string Name, float X, float Y, float Z, float Turn, int Gait, float Playback, bool Chair,
    ushort Dance, ushort DanceIntro, ushort Pose, ushort PoseIntro, ushort Emote, ushort Outro, ushort Voice, int Once, string Look)
{
    public Vector3 At => new(X, Y, Z);

    /// <summary>What arrives comes from other people's PCs, so nothing odd gets through to the game.</summary>
    public bool Sensible => Regex.IsMatch(Id ?? "", "^[0-9a-f]{16}$") && Regex.IsMatch(Owner ?? "", "^[0-9a-f]{64}$") && Regex.IsMatch(Look ?? "", "^([0-9a-f]{16})?$")
        && Regex.IsMatch(Name ?? "", "^[A-Z][a-z]{1,14} [A-Z][a-z]{1,14}$")
        && float.IsFinite(X + Y + Z + Turn + Playback) && MathF.Max(MathF.Abs(X), MathF.Max(MathF.Abs(Y), MathF.Abs(Z))) < 20000 && MathF.Abs(Turn) < 100 && Playback is >= 0 and <= 4
        && Enum.IsDefined((Gait)Gait);
}

/// <summary>One message between friends: how she is, how she looks, or that she's gone.</summary>
public sealed record SyncMessage(SyncState? State = null, string? Id = null, string? LookId = null, string? Look = null, bool Gone = false);

/// <summary>The connection to the sync server. Has no game code in it. Everything is encrypted before it leaves.</summary>
public sealed class Sync : IDisposable
{
    private const int Biggest = 60_000;
    private readonly ConcurrentQueue<SyncMessage> arrived = new();
    private readonly BlockingCollection<byte[]> leaving = new(64);
    private readonly CancellationTokenSource over = new();
    private readonly byte[] key;
    private readonly SyncCode code;
    private int joined;

    public string Status { get; private set; } = "Connecting...";
    public bool Connected { get; private set; }

    public Sync(SyncCode code)
    {
        this.code = code;
        key = code.Key;
        _ = Task.Run(Run);
    }

    /// <summary>Somebody new is there, or the connection is new, so everything has to be told again.</summary>
    public bool Joined() => Interlocked.Exchange(ref joined, 0) != 0;

    /// <summary>Scrambles whose she is, so only friends standing near you can tell.</summary>
    public string Owner(string name, uint world) => Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{name}@{world}"))).ToLowerInvariant();

    public bool Next(out SyncMessage message) => arrived.TryDequeue(out message!);

    public void Send(SyncMessage message)
    {
        if (!Connected) return;
        var packed = Pack(message, key);
        // Too much waiting means a slow connection. The next one says it all again anyway.
        if (packed.Length <= Biggest) leaving.TryAdd(packed);
    }

    public static byte[] Pack(SyncMessage message, byte[] key)
    {
        using var small = new MemoryStream();
        using (var zip = new BrotliStream(small, CompressionLevel.Fastest, true)) JsonSerializer.Serialize(zip, message);
        var plain = small.ToArray();
        var packed = new byte[12 + 16 + plain.Length];
        RandomNumberGenerator.Fill(packed.AsSpan(0, 12));
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(packed.AsSpan(0, 12), plain, packed.AsSpan(28), packed.AsSpan(12, 16));
        return packed;
    }

    /// <returns>The message, or null if it isn't from someone with the same code.</returns>
    public static SyncMessage? Unpack(ReadOnlySpan<byte> packed, byte[] key)
    {
        if (packed.Length is < 29 or > Biggest) return null;
        try
        {
            var plain = new byte[packed.Length - 28];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(packed[..12], packed[28..], packed.Slice(12, 16), plain);
            using var zip = new BrotliStream(new MemoryStream(plain), CompressionMode.Decompress);
            // Never more than this once unpacked, whatever it claims.
            var room = new byte[400_000];
            var length = zip.ReadAtLeast(room, room.Length, false);
            if (length == room.Length) return null;
            var message = JsonSerializer.Deserialize<SyncMessage>(room.AsSpan(0, length));
            return message is { State: null, Id: null } or { State.Sensible: false } ? null : message;
        }
        catch (Exception e) when (e is CryptographicException or JsonException or InvalidDataException or IOException or InvalidOperationException) { return null; }
    }

    private async Task Run()
    {
        var wait = 2;
        while (!over.IsCancellationRequested)
        {
            try
            {
                using var socket = new ClientWebSocket();
                socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
                using (var patience = CancellationTokenSource.CreateLinkedTokenSource(over.Token))
                {
                    patience.CancelAfter(TimeSpan.FromSeconds(15));
                    await socket.ConnectAsync(code.Address, patience.Token).ConfigureAwait(false);
                }
                while (leaving.TryTake(out _)) { }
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
                    both.Cancel();
                    try { await sending.ConfigureAwait(false); } catch (Exception) { }
                }
                Status = "Connection lost, trying again";
            }
            catch (Exception e) when (!over.IsCancellationRequested)
            {
                Status = e is WebSocketException or OperationCanceledException or System.Net.Http.HttpRequestException ? "Can't reach the sync server, trying again" : $"Sync problem: {e.Message}";
            }
            catch (Exception) { }
            Connected = false;
            try { await Task.Delay(TimeSpan.FromSeconds(wait), over.Token).ConfigureAwait(false); } catch (OperationCanceledException) { }
            wait = Math.Min(60, wait * 2);
        }
    }

    private async Task SendAll(ClientWebSocket socket, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
            await socket.SendAsync(leaving.Take(stop), WebSocketMessageType.Binary, true, stop).ConfigureAwait(false);
    }

    private async Task ReceiveAll(ClientWebSocket socket, CancellationToken stop)
    {
        var buffer = new byte[Biggest + 1];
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
                if (Encoding.UTF8.GetString(buffer, 0, length) == "join") Interlocked.Exchange(ref joined, 1);
                continue;
            }
            if (arrived.Count < 500 && Unpack(buffer.AsSpan(0, length), key) is { } message) arrived.Enqueue(message);
        }
    }

    public void Dispose()
    {
        over.Cancel();
        Connected = false;
    }
}
