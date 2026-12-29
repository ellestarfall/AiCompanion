using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace AiCompanion;

/// <summary>Tells friends how your companion is doing, and shows theirs. One is only shown while the friend she belongs to is near you.</summary>
internal sealed unsafe class Friends(IObjectTable objects, IPluginLog log, Wardrobe wardrobe, Func<ushort, bool> repeats, Func<ushort, bool> exists)
{
    private const int Most = 8;

    private sealed class Friend
    {
        public required SyncState State;
        public readonly CompanionActor Actor = new() { Untouchable = true };
        public string? Look, LookId, Worn;
        public float Silent, Retry;
        public int Played;
        public bool Placed;
        public Vector3 At;
        public float Turn;
        public Queue<(ushort Emote, ushort Outro)> Once = new();
    }

    private readonly Dictionary<string, Friend> friends = [];
    private readonly Dictionary<nint, string> owners = [];
    // New each time, so it says nothing about you.
    private readonly string id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
    private Sync? sync;
    private SyncState? told;
    private float sinceTold, sinceLook, lookAround;
    private string look = string.Empty, lookId = string.Empty;
    private int once;
    private bool sendLook;

    public string Status => sync == null ? "Off" : sync.Connected ? friends.Count switch { 0 => "Connected, no friends' companions right now", 1 => "Connected, 1 friend's companion", var n => $"Connected, {n} friends' companions" } : sync.Status;

    public void Use(SyncCode? code)
    {
        Stop();
        if (code != null) sync = new Sync(code);
    }

    public void Stop()
    {
        Gone();
        sync?.Dispose();
        sync = null;
        Hide();
        friends.Clear();
    }

    /// <summary>Takes friends' companions off your screen, without forgetting them.</summary>
    public void Hide()
    {
        foreach (var f in friends.Values)
        {
            f.Actor.Despawn();
            (f.Placed, f.Worn) = (false, null);
        }
    }

    /// <summary>Yours was sent away.</summary>
    public void Gone()
    {
        if (told == null) return;
        told = null;
        sync?.Send(new SyncMessage(Id: id, Gone: true));
    }

    public void Tell(CompanionActor actor, in Body body, in Act act, string name, IPlayerCharacter owner, ushort voice, float dt)
    {
        if (sync is not { Connected: true }) return;
        sinceTold += dt;
        if ((sinceLook -= dt) <= 0 && actor.Settled)
        {
            sinceLook = 2f;
            if (wardrobe.Share(actor.ObjectIndex) is { } now && now != look)
            {
                look = now;
                lookId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(now)))[..16].ToLowerInvariant();
                sendLook = true;
            }
        }
        if (sync.Joined()) { sendLook = look.Length > 0; told = null; }
        var single = act.Emote != 0 || act.Outro != 0;
        if (single) once++;
        var state = new SyncState(id, sync.Owner(owner.Name.TextValue, owner.HomeWorld.RowId), name, MathF.Round(body.Position.X, 3), MathF.Round(body.Position.Y, 3), MathF.Round(body.Position.Z, 3), MathF.Round(body.Rotation, 3),
            (int)body.Gait, MathF.Round(body.Playback, 2), body.InChair, act.Dance, act.DanceIntro, act.Pose, act.PoseIntro, act.Emote, act.Outro, voice, once, lookId);
        // Right away for anything new, a few times a second while moving, and now and then so they know she's still here.
        var changed = told == null || single || state.Gait != told.Gait || state.Dance != told.Dance || state.Pose != told.Pose || state.Look != told.Look || state.Voice != told.Voice;
        var moved = told != null && (Vector3.DistanceSquared(state.At, told.At) > 0.0001f || MathF.Abs(state.Turn - told.Turn) > 0.01f);
        if (!changed && !(moved && sinceTold >= 0.12f) && sinceTold < 3f) return;
        if (sendLook)
        {
            sync.Send(new SyncMessage(Id: id, LookId: lookId, Look: look));
            sendLook = false;
        }
        sync.Send(new SyncMessage(state));
        told = state;
        sinceTold = 0;
    }

    public void Show(IPlayerCharacter you, float dt)
    {
        if (sync == null) return;
        while (sync.Next(out var m)) Hear(m);

        // Whose is whose. Names are scrambled, so everyone nearby is scrambled the same way and compared.
        if ((lookAround -= dt) <= 0)
        {
            lookAround = 0.5f;
            owners.Clear();
            foreach (var o in objects)
                if (o is IPlayerCharacter p && o.ObjectIndex < 200 && o.Address != you.Address) owners[o.Address] = sync.Owner(p.Name.TextValue, p.HomeWorld.RowId);
        }

        foreach (var (key, f) in friends.ToList())
        {
            // She's told of every three seconds at least.
            if ((f.Silent += dt) > 12f)
            {
                f.Actor.Despawn();
                friends.Remove(key);
                continue;
            }
            var owner = objects.FirstOrDefault(o => o.ObjectIndex < 200 && owners.TryGetValue(o.Address, out var who) && who == f.State.Owner);
            if (owner == null || Vector3.Distance(f.State.At, you.Position) > 120f)
            {
                f.Actor.Despawn();
                (f.Placed, f.Worn) = (false, null);
                continue;
            }
            Place(f, (Character*)owner.Address, dt);
        }
    }

    private void Hear(SyncMessage m)
    {
        if (m.State is { } s)
        {
            if (s.Id == id) return;
            if (!friends.TryGetValue(s.Id, out var f))
            {
                if (friends.Count >= Most) return;
                friends[s.Id] = f = new Friend { State = s, Played = s.Once };
                f.Actor.Repeats = repeats;
            }
            if (f.State.Name != s.Name) { f.Actor.Despawn(); (f.Placed, f.Worn) = (false, null); }
            f.Silent = 0;
            f.State = s;
            if (s.Once == f.Played) return;
            f.Played = s.Once;
            if (f.Once.Count < 3) f.Once.Enqueue((Known(s.Emote), Known(s.Outro)));
        }
        else if (m.Id != null && friends.TryGetValue(m.Id, out var f))
        {
            if (m.Gone) { f.Actor.Despawn(); friends.Remove(m.Id); }
            else if (m.Look is { Length: < 200_000 }) (f.Look, f.LookId) = (m.Look, m.LookId);
        }
        // Her look usually comes first, before there's anyone to put it on.
        else if (m is { Id: { } early, Look: { Length: < 200_000 } first } && looks.Count < 32) looks[early] = (first, m.LookId);
    }

    private readonly Dictionary<string, (string Look, string? Id)> looks = [];

    /// <summary>Only animations the game really has.</summary>
    private ushort Known(ushort id) => id != 0 && exists(id) ? id : (ushort)0;

    private void Place(Friend f, Character* owner, float dt)
    {
        var s = f.State;
        if (looks.Remove(s.Id, out var early)) (f.Look, f.LookId) = early;
        if (!f.Placed)
        {
            if ((f.Retry -= dt) > 0) return;
            f.Retry = 3f;
            // Starts as a copy of her owner, until her own look is on.
            if (!f.Actor.Spawn(owner, s.At, s.Turn, s.Name)) { log.Warning("The game refused to create a friend's companion."); return; }
            (f.Placed, f.Worn, f.At, f.Turn) = (true, null, s.At, s.Turn);
        }
        // Glides to where she is by now, since it's only told a few times a second.
        if (Vector3.Distance(f.At, s.At) > 6f) f.At = s.At;
        f.At = Vector3.Lerp(f.At, s.At, 1f - MathF.Exp(-10f * dt));
        f.Turn = Follower.WrapAngle(f.Turn + Follower.WrapAngle(s.Turn - f.Turn) * (1f - MathF.Exp(-12f * dt)));
        var (emote, outro) = f.Once.Count > 0 && f.Actor.Settled ? f.Once.Dequeue() : default;
        var body = new Body(f.At, f.Turn, (Gait)s.Gait, s.Playback, s.Chair);
        if (!f.Actor.Update(body, null, new Act(Known(s.Dance), Known(s.Pose), Known(s.PoseIntro), emote, s.Voice, Known(s.DanceIntro), outro)))
        {
            f.Placed = false;
            return;
        }
        if (f.Actor.Settled && f.Look != null && f.Worn != f.LookId)
        {
            f.Worn = f.LookId;
            wardrobe.WearShared(f.Actor.ObjectIndex, f.Look);
        }
    }
}
