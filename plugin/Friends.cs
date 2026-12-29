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
internal sealed unsafe class Friends(Func<Clicker> clicker, IObjectTable objects, IPluginLog log, Wardrobe wardrobe, ModShare mods, string folder, Action<string> note, Action<string> warn, Func<ushort, bool> repeats, Func<ushort, bool> exists)
{
    private const int Most = 8;

    private sealed class Friend
    {
        public required SyncState State;
        public readonly CompanionActor Actor = new();
        public Clicker? Clicker;
        public string? Worn;
        public nint Owner;
        public bool InParty;
        public float Silent, Retry;
        public int Played;
        public bool Placed;
        public Vector3 At;
        public float Turn;
        public Queue<(ushort Emote, ushort Outro)> Once = new();
        /// <summary>How she's being held: what was told last, how far it's shown, and how long ago it was told.</summary>
        public Shape? To;
        public Shaper.Held? Held;
        public float ShapeAge;
    }

    /// <summary>What a friend's companion looks like. Kept even while she's away, so it only has to come once.</summary>
    private sealed class Kit
    {
        public string? Look, LookId;
        public ModSet? Mods;
        /// <summary>Which mods she was given, and as whom.</summary>
        public string? Given;
        public float Check;
    }

    // Friends' files are thrown away after a day without use, and never take up more than this.
    private static readonly TimeSpan Unused = TimeSpan.FromDays(1);
    private const long MostKept = 2_000_000_000;

    private readonly Dictionary<string, Friend> friends = [];
    private readonly Dictionary<string, Kit> kits = [];
    private FilePost? post;
    private ModSet? myMods;
    private (string Name, uint World) mine;
    private nint herself;
    private float sinceMods = 60f, settleMods, tidy = 5f;
    private int freshMods;
    private bool sendMods, warned;
    private string id = string.Empty;
    private Sync? sync;
    private SyncState? told;
    private float sinceTold, sinceLook, lookAround;
    private string look = string.Empty, lookId = string.Empty;
    private int once;
    private bool sendLook;

    /// <summary>Shows how friends hold theirs, and reads how you hold yours.</summary>
    public Shaper? Shaper;
    private float sinceShape;
    private bool shaped;

    /// <summary>You're holding yours, or not any more. Friends see the two of you the way you do.</summary>
    /// <param name="whole">All of her is held, like when she's carried.</param>
    public void TellHeld(bool holding, bool whole, nint you, nint her, float dt)
    {
        sinceShape += dt;
        if (sync is not { Connected: true } || sync.Here.Count == 0) { shaped = false; return; }
        if (!holding)
        {
            if (shaped) sync.Send(new SyncMessage(Id: id, Shape: "-"));
            shaped = false;
            return;
        }
        if (sinceShape < 0.075f || Shaper == null) return;
        if (Shaper.Take((Character*)you, (Character*)her, whole) is not { } now) return;
        sinceShape = 0;
        if (!shaped) note($"   friends are shown how she's held ({(whole ? "all of her" : "from the waist up")})\n");
        shaped = true;
        sync.Send(new SyncMessage(Id: id, Shape: now.Pack()));
    }

    /// <summary>Works out how a friend's companion is held in the coming frame.</summary>
    private void Hold(Friend f, Character* owner, float dt)
    {
        f.ShapeAge += dt;
        // Not told for a moment: let go of, or the connection's gone.
        if (f.ShapeAge > 1f) f.To = null;
        if (f.To == null && f.Held == null) return;
        if (Shaper == null || !f.Actor.Settled) { f.Held = null; return; }
        if (f.To is { } to)
        {
            if (f.Held == null) Shaper.Ready();
            f.Held ??= new Shaper.Held { Now = to.Copy() };
            f.Held.Now.Towards(to, 1f - MathF.Exp(-16f * dt));
        }
        // Into it and out of it over a moment.
        f.Held!.Share = Math.Clamp(f.Held.Share + (f.To != null ? dt : -dt) / 0.3f, 0f, 1f);
        if (f.To == null && f.Held.Share <= 0) { f.Held = null; return; }
        (f.Held.Her, f.Held.HerAddress, f.Held.Owner, f.Held.OwnerAddress) = (f.Actor.ObjectIndex, f.Actor.Address, owner->GameObject.ObjectIndex, (nint)owner);
        Shaper.Frame.Add(f.Held);
    }

    public string Status => sync == null ? "Off" : sync.Status;
    public bool Taken => sync is { Taken: true };

    /// <summary>How it is with one friend, in a few words.</summary>
    public string About(string code) => sync is not { Connected: true } ? Status
        : friends.TryGetValue(code, out var f) ? kits.GetValueOrDefault(code) is { Mods: { } set } k && k.Given != Tag(set, f.State) && f.Placed ? $"Online, getting {f.State.Name}'s mods: {(post?.Progress(set) ?? 0) * 100:F0}%"
            : f.Placed ? $"Online, {f.State.Name} is here" : $"Online, {f.State.Name} shows up when you're near each other"
        : sync.Here.Contains(code) ? "Online" : "Offline, or hasn't added your code yet";

    public bool Online(string code) => sync?.Here.Contains(code) == true;

    /// <param name="server">The sync server's address.</param>
    /// <param name="codes">The friends you added. Nobody added means there's nothing to connect for.</param>
    public void Use(SyncCode code, string server, IReadOnlyCollection<string> codes)
    {
        if (codes.Count > 0 && server.Length > 0 && sync is { Taken: false } && id == code.Code && at == server)
        {
            sync.Change(codes);
            foreach (var left in friends.Keys.Union(kits.Keys).Except(codes).ToList())
            {
                if (friends.Remove(left, out var f)) f.Actor.Despawn();
                kits.Remove(left);
                mods.Forget(left);
                post?.Forget(left);
            }
            return;
        }
        Stop();
        (id, at) = (code.Code, server);
        post ??= new FilePost(folder, (to, message) => sync?.SendTo(to, message) == true);
        if (codes.Count > 0 && server.Length > 0) sync = new Sync(code, server, codes) { Files = (from, message) => post.Hear(from, message) };
    }

    private string at = string.Empty;

    public void Stop()
    {
        Gone();
        sync?.Dispose();
        sync = null;
        Hide();
        friends.Clear();
        foreach (var k in kits.Keys) mods.Forget(k);
        kits.Clear();
        post?.Stop();
    }

    /// <summary>Takes friends' companions off your screen, without forgetting them.</summary>
    public void Hide()
    {
        Shaper?.Frame.Clear();
        foreach (var f in friends.Values)
        {
            f.Actor.Despawn();
            (f.Placed, f.Worn, f.Held) = (false, null, null);
        }
    }

    /// <summary>Yours was sent away.</summary>
    public void Gone()
    {
        mods.Watch(herself = 0);
        if (told == null) return;
        told = null;
        sync?.Send(new SyncMessage(Id: id, Gone: true));
    }

    public void Tell(CompanionActor actor, in Body body, in Act act, string name, IPlayerCharacter owner, ushort voice, bool party, float dt)
    {
        mine = (name, owner.HomeWorld.RowId);
        if (herself != actor.Address) { mods.Watch(herself = actor.Address); settleMods = 2f; }
        if (sync is not { Connected: true }) return;
        TellMods(actor, dt);
        sinceTold += dt;
        if ((sinceLook -= dt) <= 0 && actor.Settled)
        {
            sinceLook = 2f;
            if (wardrobe.Share(actor.ObjectIndex) is { } now && now != look)
            {
                look = now;
                lookId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(now)))[..16].ToLowerInvariant();
                sendLook = true;
                settleMods = 2f;
            }
        }
        if (sync.Joined()) { sendLook = look.Length > 0; sendMods = myMods != null; told = null; }
        var single = act.Emote != 0 || act.Outro != 0;
        if (single) once++;
        var state = new SyncState(id, Sync.Owner(id, owner.Name.TextValue, owner.HomeWorld.RowId), name, MathF.Round(body.Position.X, 3), MathF.Round(body.Position.Y, 3), MathF.Round(body.Position.Z, 3), MathF.Round(body.Rotation, 3),
            (int)body.Gait, MathF.Round(body.Playback, 2), body.InChair, act.Dance, act.DanceIntro, act.Pose, act.PoseIntro, act.Emote, act.Outro, voice, once, lookId, party, Job);
        // Right away for anything new, a few times a second while moving, and now and then so they know she's still here.
        var changed = told == null || single || state.Gait != told.Gait || state.Dance != told.Dance || state.Pose != told.Pose || state.Look != told.Look || state.Voice != told.Voice || state.Party != told.Party || state.Job != told.Job;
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

    /// <summary>Looks up her mods whenever something about her changed, once it has settled, and now and then. Only while a friend is there.</summary>
    private void TellMods(CompanionActor actor, float dt)
    {
        if (mods.Ready() is { } found)
        {
            if (found.Set.Id != myMods?.Id)
            {
                myMods = found.Set;
                post?.Offer(found.Files);
                sendMods = true;
                note($"   sharing: {found.Set.Files.Count} files, {found.Set.Files.Sum(f => f.Size) / 1e6:F0} MB, {found.Set.Swaps.Count} swaps, {found.Left} left out\n");
                if (found.Left > 0 && !warned)
                {
                    warned = true;
                    warn($"{found.Left} of her mod files are too big to send, so friends may not see everything.");
                }
            }
        }
        if (sendMods && myMods != null)
        {
            sendMods = false;
            sync!.Send(new SyncMessage(Id: id, Mods: myMods));
        }
        sinceMods += dt;
        if (freshMods != mods.Fresh) (freshMods, settleMods) = (mods.Fresh, 2f);
        if (settleMods > 0) { settleMods -= dt; if (settleMods <= 0) sinceMods = 60f; }
        if (settleMods > 0 || sinceMods < 60f || mods.Working || sync!.Here.Count == 0 || !actor.Settled) return;
        sinceMods = 0;
        mods.Look(actor.ObjectIndex);
    }

    /// <summary>A friend touched your companion with Slappy and Grabby.</summary>
    public Action<Touch, bool>? OnTouch;

    /// <summary>A friend's companion said something in the party you're both in.</summary>
    public Action<string, string>? OnSay;
    /// <summary>One joined the party you're in, or left it.</summary>
    public Action<string, bool>? OnParty;

    /// <summary>A friend's companion says something out loud: her name, the line, and who she is.</summary>
    public Action<string, string, CompanionActor>? OnAloud;

    /// <summary>For friends who are near enough to see her.</summary>
    public void SayAloud(string line) => sync?.Send(new SyncMessage(Id: id, Aloud: line));

    public void SayInParty(string line) => sync?.Send(new SyncMessage(Id: id, Say: line));

    /// <summary>What yours is listed as.</summary>
    public int Job { get; set; } = Jobs.Usual;

    /// <summary>Friends' companions in your party. Theirs only counts if the friend is really in it.</summary>
    public List<Pretend> InParty(IReadOnlyList<(string Name, uint World)> members)
    {
        var found = new List<Pretend>();
        foreach (var f in friends.Values)
        {
            var now = f.State.Party && members.Any(m => Sync.Owner(f.State.Id, m.Name, m.World) == f.State.Owner);
            if (now != f.InParty) OnParty?.Invoke(f.State.Name, f.InParty = now);
            if (now) found.Add(new Pretend(f.State.Name, CompanionActor.HealthOf(f.State.Name), (uint)f.State.Job, f.Placed ? f.Actor.Address : 0));
        }
        return found;
    }

    /// <summary>The slots of friends' companions on your screen.</summary>
    public IEnumerable<int> Slots => friends.Values.Where(f => f.Placed && f.Actor.Settled).Select(f => f.Actor.ObjectIndex);

    /// <summary>Whose companion this is, if it's a friend's.</summary>
    public string? Whose(nint address) => address == 0 ? null : friends.Values.FirstOrDefault(f => f.Placed && f.Actor.Address == address)?.State.Id;

    /// <summary>Tells a friend that you touched theirs, so she can react.</summary>
    public void Touched(string friend, Touch what, bool over) => sync?.Send(new SyncMessage(Id: id, To: friend, Touch: (int)what, Over: over));

    /// <summary>The right-click menu is opening for one of friends' companions.</summary>
    public bool MenuFor(string name)
    {
        if (friends.Values.FirstOrDefault(f => f.Placed && f.State.Name == name) is not { } one) return false;
        if (one.Clicker != null) one.Clicker.NativeMenuOpened = true;
        return true;
    }

    public void Show(IPlayerCharacter you, bool overWindow, Vector2 viewport, float dt)
    {
        if ((tidy -= dt) <= 0)
        {
            tidy = 600f;
            var used = friends.Keys.Select(k => kits.GetValueOrDefault(k)?.Mods).OfType<ModSet>().ToList();
            var keeper = post ??= new FilePost(folder, (to, message) => sync?.SendTo(to, message) == true);
            System.Threading.Tasks.Task.Run(() => keeper.Tidy(used, Unused, MostKept));
        }
        Shaper?.Frame.Clear();
        if (sync == null) return;
        while (sync.Next(out var m)) Hear(m);

        // Whose is whose. Names are scrambled, so everyone nearby is scrambled the same way and compared.
        if ((lookAround -= dt) <= 0)
        {
            lookAround = 0.5f;
            var near = objects.Where(o => o.ObjectIndex < 200 && o.Address != you.Address).OfType<IPlayerCharacter>().ToList();
            foreach (var f in friends.Values)
                f.Owner = near.FirstOrDefault(p => Sync.Owner(f.State.Id, p.Name.TextValue, p.HomeWorld.RowId) == f.State.Owner)?.Address ?? 0;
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
            var owner = f.Owner == 0 ? null : objects.FirstOrDefault(o => o.ObjectIndex < 200 && o.Address == f.Owner);
            if (owner == null || Vector3.Distance(f.State.At, you.Position) > 120f)
            {
                f.Actor.Despawn();
                (f.Placed, f.Worn) = (false, null);
                continue;
            }
            Place(f, (Character*)owner.Address, overWindow, viewport, dt);
        }
    }

    private void Hear(SyncMessage m)
    {
        if (m.State is { } s)
        {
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
        else if (m is { Gone: true, Id: { } left }) { if (friends.Remove(left, out var f)) f.Actor.Despawn(); }
        else if (m is { Say: { Length: > 0 and < 600 } line, Id: { } speaker })
        {
            if (friends.TryGetValue(speaker, out var f) && f.InParty) OnSay?.Invoke(f.State.Name, System.Text.RegularExpressions.Regex.Replace(line, @"[\p{C}\uE000-\uF8FF]+", " ").Trim());
        }
        else if (m is { Aloud: { Length: > 0 and < 600 } loud, Id: { } who2 })
        {
            if (friends.TryGetValue(who2, out var f) && f.Placed) OnAloud?.Invoke(f.State.Name, System.Text.RegularExpressions.Regex.Replace(loud, @"[\p{C}\uE000-\uF8FF]+", " ").Trim(), f.Actor);
        }
        else if (m is { Shape: { } shape, Id: { } holder })
        {
            if (friends.TryGetValue(holder, out var f)) (f.To, f.ShapeAge) = (Shape.Unpack(shape), 0);
        }
        else if (m.Touch is { } touch)
        {
            if (m.To == id && Enum.IsDefined((Touch)touch)) OnTouch?.Invoke((Touch)touch, m.Over);
        }
        else if (m.Id is { } who)
        {
            if (!kits.TryGetValue(who, out var kit)) kits[who] = kit = new Kit();
            if (m.Look is { Length: < 200_000 }) (kit.Look, kit.LookId) = (m.Look, m.LookId);
            if (m.Mods is { } set) (kit.Mods, kit.Check) = (set, 0);
        }
    }

    private static string Tag(ModSet set, SyncState s) => $"{set.Id} {s.Name} {s.Owner}";

    /// <summary>Only animations the game really has.</summary>
    private ushort Known(ushort id) => id != 0 && exists(id) ? id : (ushort)0;

    private void Place(Friend f, Character* owner, bool overWindow, Vector2 viewport, float dt)
    {
        var s = f.State;
        var kit = kits.GetValueOrDefault(s.Id);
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
            (f.Placed, f.Held) = (false, null);
            return;
        }
        Hold(f, owner, dt);
        if (f.Actor.Drawn)
        {
            // Clicking her targets her, the same way as with your own.
            (f.Clicker ??= clicker()).Update(f.Actor, f.At, overWindow, viewport, dt);
            f.Clicker.OpenMenu = false;
        }
        if (kit == null || !f.Actor.Settled) return;
        // Penumbra and Glamourer tell people apart by name and world. One with the same as yours, or as another friend's, stays plain, or it would change both.
        var world = (uint)owner->HomeWorld;
        if (mine == (s.Name, world) || friends.Values.Any(o => o != f && o.Placed && o.State.Name == s.Name && string.CompareOrdinal(o.State.Id, s.Id) < 0)) return;
        if (kit.Mods is { } set && kit.Given != Tag(set, s) && post != null && (kit.Check -= dt) <= 0)
        {
            kit.Check = 1f;
            if (post.Get(s.Id, set))
            {
                kit.Given = Tag(set, s);
                var places = post.Places(set);
                var worked = mods.Wear(s.Id, f.Actor.ObjectIndex, set, places);
                note($"   {s.Name}'s mods: {places.Count} of {set.Files.Sum(x => x.Paths.Count) + set.Swaps.Count} in place, {(worked ? "on" : "not on")} {post.Problem}\n");
                // Made anew, so everything is loaded from her own files.
                f.Actor.Despawn();
                (f.Placed, f.Retry) = (false, 0.1f);
                return;
            }
        }
        if (kit.Look != null && f.Worn != kit.LookId)
        {
            f.Worn = kit.LookId;
            wardrobe.WearShared(f.Actor.ObjectIndex, kit.Look);
        }
    }
}
