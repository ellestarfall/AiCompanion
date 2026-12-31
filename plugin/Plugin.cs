using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Text;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace AiCompanion;

[Serializable]
/// <summary>One of your AI keys as it's kept: scrambled by Windows.</summary>
public sealed class SavedKey { public string Company = string.Empty, Key = string.Empty, Address = string.Empty, Model = string.Empty; }

public sealed class Config : IPluginConfiguration
{
    public int Version { get; set; } = 2;
    public string Name = "Companion";
    /// <summary>What you called the outfit she last changed into, and which clothes those are.</summary>
    /// <summary>She was told to talk out loud, in say chat, until told otherwise.</summary>
    public bool Aloud;
    /// <summary>When either of you last said something, and how often she's written since without hearing back.</summary>
    public DateTime LastWords;
    public int Unanswered;
    /// <summary>Who she is, as you wrote it down.</summary>
    public Sheet Self = new();
    /// <summary>Only read once, for who had her before there were two sliders.</summary>
    public int Bossy;
    /// <summary>Whom she has greeted, and when.</summary>
    public Dictionary<string, DateTime>? Greeted;
    /// <summary>When she last went through her notes for what makes her who she is.</summary>
    public DateTime CoreAt;
    /// <summary>What she does by herself when something happens, and when she last saw whoever they're about.</summary>
    public List<Rule> Rules = [];
    public Dictionary<string, DateTime> RulesSeen = [];
    /// <summary>What she said she'd get back to you about.</summary>
    public List<Promise> Promised = [];
    public string Outfit = string.Empty, OutfitPieces = string.Empty;
    /// <summary>What she's wearing because a mod shows on it.</summary>
    public List<Swapped> Swapped = [];
    /// <summary>Her voice, or zero to match how she looks.</summary>
    public ushort Voice;
    public string VoiceGroup = string.Empty;
    /// <summary>Your AI keys in the order they're used, scrambled by Windows. Without any she has simple built-in replies.</summary>
    public List<SavedKey> AiKeys = [];
    /// <summary>Where they were before there was a list.</summary>
    public string Key = string.Empty, GroqKey = string.Empty, MuseKey = string.Empty;
    /// <summary>Your own short code, which friends add.</summary>
    public string UserCode = string.Empty;
    /// <summary>What proves the code is yours, scrambled like the keys.</summary>
    public string UserKey = string.Empty;
    /// <summary>The codes of friends you added.</summary>
    public List<string> FriendCodes = [];
    /// <summary>What you call them, by their code. Only for you to see.</summary>
    public Dictionary<string, string> FriendNames = [];
    /// <summary>Nothing goes out to friends and nothing comes in, but they stay on the list.</summary>
    public bool SyncPaused;
    /// <summary>The list of friends is folded up, and the window is the tiny one.</summary>
    public bool FriendsHidden, SmallWindow;
    /// <summary>Her windows are dark instead of light.</summary>
    public bool DarkMode;
    public string SyncServer = string.Empty;
    /// <summary>Modded animations and effects of hers seen so far, by the game's own names.</summary>
    public List<string> SeenFiles = [];
    /// <summary>How she talks, from 0 (sweet) to 100 (bratty), and which of you leads, from 0 (submissive) to 100 (dominant).</summary>
    public int Bratty = 50, Lead = 45;
    /// <summary>How grown-up she talks, from 0 (clean) to 3.</summary>
    public int Open = Manners.Usual;
    /// <summary>Keep casual lowercase typing style and stripped trailing periods.</summary>
    public bool CasualTyping = true;
    /// <summary>0 = Auto, 1 = Normal chat only, 2 = Hybrid (always in character, asterisks only for actions), 3 = Full RP.</summary>
    public int RpMode;
    /// <summary>Use a smaller JSON response schema for smaller OpenRouter / AI Horde models.</summary>
    public bool SimpleJson;
    /// <summary>Where your hips are compared to the game's mark when you sit: up and forward. Learned by watching you.</summary>
    public float HipsUp = 0.1f, HipsForward;
    /// <summary>Where her feet go for that, from last time.</summary>
    /// <summary>She's in your party, as far as you and friends with the plugin can see.</summary>
    public bool InParty;
    /// <summary>The job she's listed with there.</summary>
    public int Job = Jobs.Usual;
    /// <summary>Spots you've given a name.</summary>
    public List<NamedSpot> Spots = [];
    /// <summary>What she's learned from being corrected.</summary>
    public List<Learned> Learned = [];
    /// <summary>What things look like on you, for when she checks whether you do what she says.</summary>
    public List<Meaning> Meanings = [];
    /// <summary>What you told her last about how to be. Moving the slider clears it.</summary>
    public string Attitude = string.Empty;
    /// <summary>What people go through in an area, like the water in a bath, by the area's number.</summary>
    public Dictionary<uint, float[][]> Through = [];
    /// <summary>From older versions. It's in the snapshot now.</summary>
    public Doing? Last;
    /// <summary>How far behind you she keeps, or zero for the usual.</summary>
    public float FollowGap;
    public float FitForward = 0.3f, FitUp = -0.45f;
    /// <summary>Which way seats face, in quarter turns. Learned the same way.</summary>
    public int SeatTurns;
    /// <summary>What she's taken off, so she can put it back on.</summary>
    public List<TakenOff> Off = [];
    /// <summary>She was told not to run.</summary>
    public bool WalkOnly;
    /// <summary>What she was wearing when she left.</summary>
    public List<LastLook> Looks = [];
    /// <summary>Penumbra mods she was asked to turn on or off.</summary>
    public List<ModChoice> Mods = [];
    /// <summary>Phrases you taught her.</summary>
    public List<Trick> Tricks = [];
    /// <summary>Things you say, and the exact words she answers with.</summary>
    public List<Trick> Answers = [];
}

public sealed unsafe class Plugin : IDalamudPlugin
{
    // Kneeling is /cpose 1 while sitting on the ground.
    private const int KneelPose = 1;
    private const string Command = "/aicompanion";
    private static readonly string Version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.72.2";

    [PluginService] private static IDalamudPluginInterface PluginInterface { get; set; } = null!;
    [PluginService] private static ICommandManager Commands { get; set; } = null!;
    [PluginService] private static IFramework Framework { get; set; } = null!;
    [PluginService] private static IObjectTable Objects { get; set; } = null!;
    [PluginService] private static IClientState ClientState { get; set; } = null!;
    [PluginService] private static ICondition Condition { get; set; } = null!;
    [PluginService] private static ITargetManager Targets { get; set; } = null!;
    [PluginService] private static IGameGui GameGui { get; set; } = null!;
    [PluginService] private static IContextMenu ContextMenu { get; set; } = null!;
    [PluginService] private static IGameInteropProvider Interop { get; set; } = null!;
    [PluginService] private static IDataManager Data { get; set; } = null!;
    [PluginService] private static IChatGui Chat { get; set; } = null!;
    [PluginService] private static IPartyList PartyMembers { get; set; } = null!;
    [PluginService] private static IAddonLifecycle Lifecycle { get; set; } = null!;
    [PluginService] private static IPluginLog Log { get; set; } = null!;

    // Situations where the companion steps out, then comes back by itself.
    private static readonly ConditionFlag[] HideDuring =
    [
        ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51,
        ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.WatchingCutscene, ConditionFlag.WatchingCutscene78,
        ConditionFlag.Mounted, ConditionFlag.RidingPillion, ConditionFlag.InFlight,
        ConditionFlag.Swimming, ConditionFlag.Diving,
    ];

    // These only matter while she's coming along with you. Told to wait, she's fine where she is.
    private static readonly ConditionFlag[] OnlyWithYou =
        [ConditionFlag.Mounted, ConditionFlag.RidingPillion, ConditionFlag.InFlight, ConditionFlag.Swimming, ConditionFlag.Diving];

    private readonly Config config;
    private readonly CompanionActor actor = new();
    private readonly Wardrobe wardrobe;
    private readonly Friends friends;
    private readonly ModShare share;
    private string friendInput = string.Empty, syncNote = string.Empty;
    private readonly Touches touches;
    private HashSet<string> herLabels = [];
    private float tellSlappy, quietTouch;
    private readonly Hold hold = new();
    private Shaper shaper = null!;
    // What your hands are at right now, and for how long at most, in case the end of it isn't told.
    private readonly Dictionary<Touch, float> hands = [];
    // The same for friends' companions.
    private readonly Dictionary<string, Dictionary<Touch, float>> gripping = [];
    private float emoteLook;
    private bool wasHeld, wasLed, wasTaken;
    private bool slappyKnows, embraced, felt;
    private readonly ModSwitch mods;
    private bool dressed, respawn, retarget;
    private float noteLook;
    private Doing? back;
    // Which area what she wants is about.
    private uint wantsIn;
    private Action? whenBack;
    private readonly HashSet<string> modsRestored = [], modsLoaded = [];
    private readonly GameWorld world;
    private readonly Follower follower;
    private readonly Clicker clicker;
    private readonly Reactions reactions;
    private readonly Voices voices;
    private readonly Idles idles = new();
    private readonly Talk talk = new();
    private readonly ChatLink chat;
    private readonly List<(float In, Action Do)> soon = [];
    private float noticeIn;
    private bool looksBack;
    private Voices.Group? herVoices;
    private readonly ConcurrentQueue<Action> later = new();
    private readonly Memory memory;
    private readonly Brain brain;
    /// <summary>What she hasn't answered yet, with where it was said. Each place gets its own answer.</summary>
    private readonly List<(string Text, Channel Where, Errand? Errand, bool Felt)> unread = [];
    private Names names = new(string.Empty);
    private Keys keys = new([]);
    private List<Access> keyRows = [];
    private string keyInput = string.Empty, keyAddress = string.Empty, keyCompany = string.Empty, keyProblem = string.Empty, aiStatus = string.Empty;
    private bool addingKey, keyFocus, keyDone;
    private List<OpenRouterModel> openRouterModels = [];
    private string openRouterSearch = string.Empty, openRouterError = string.Empty;
    private bool openRouterLoading, openRouterLoaded;
    /// <summary>What's known about each key, by its Id: whether it works, and what was said about it.</summary>
    private readonly Dictionary<string, (bool? Works, string Says)> keyStates = [];
    private bool thinking;

    private const string Short = "/aic";
    private readonly bool shortCommand;
    private readonly Dalamud.Interface.ManagedFontAtlas.IFontHandle heading, body;
    private bool windowOpen, wanted, present, overWindow;
    /// <summary>What she wants and does. Everything that has to do with where she is, whom she's turned to and what she's doing goes through this.</summary>
    private readonly Mind mind;
    // Out of sight, but still there, and where that is.
    private bool hidden, traveled;
    private uint hiddenIn;
    private string spawnedName = string.Empty, nameInput, status = "Not spawned";
    // How near she likes to be. It drifts a little, as it would with anyone.
    private float closeness = 2f, closenessFor;
    private float cooldown;
    private int failures;
    private float lookAround;
    private float historyTimer;
    private readonly Queue<string> history = new();
    private Vector2 viewport;

    public Plugin()
    {
        var saved = PluginInterface.GetPluginConfig() as Config;
        config = saved ?? new Config();
        // Learned in a corner between two seats, which put her too far back on every seat since.
        if (config.Version < 3) config.HipsForward = 0;
        // Whoever had her before this could be picked is used to her being open about it.
        // A sentence that was split in the wrong place once.
        config.Tricks.RemoveAll(t => config.Tricks.ToArray().Any(x => t.Phrase.StartsWith(x.Phrase + " you ", StringComparison.Ordinal)));
        if (saved is { Version: < 4 }) config.Open = Manners.Most;
        // Asked for by who had her before. For anyone new it's off until they turn it on.
        if (saved is { Version: < 5 }) config.Bossy = 2;
        // She looks again, now that more may go in there.
        if (saved is { Version: < 7 })
        {
            config.CoreAt = default;
            // Some of what she had put there was about you and not her. What you wrote or changed stays.
            config.Self?.Redo();
        }
        freePose = saved is { Version: < 8 };
        // One slider had both in it, and how often she gives orders was set by itself.
        if (saved is { Version: < 8 })
        {
            var was = Math.Clamp(config.Bratty, 0, 100);
            config.Lead = was < 15 ? 10 : config.Bossy switch { <= 0 => 45, 1 => 56, 2 => 72, _ => 92 };
            config.Bratty = was < 38 ? was * 14 / 38 : was;
        }
        if (saved is { Version: < 9 })
        {
            // They were scrambled the same way, so they only move.
            foreach (var (company, key) in new[] { ("meta", config.MuseKey), ("groq", config.GroqKey), ("google", config.Key) })
                if (!string.IsNullOrEmpty(key)) (config.AiKeys ??= []).Add(new SavedKey { Company = company, Key = key });
            config.Key = config.GroqKey = config.MuseKey = string.Empty;
        }
        config.Version = 9;
        nameInput = config.Name;
        memory = new Memory(Path.Combine(PluginInterface.GetPluginConfigDirectory(), "memory.json"));
        if (memory.Problem.Length > 0) Log.Warning($"Couldn't read her memory: {memory.Problem}");
        watchdog = new Watchdog(SaveProblem) { State = HowSheIs };
        checks = new Checks((kind, what) => { watchdog.Tell(kind, what); ChatLog($"{DateTime.Now:HH:mm:ss}   NOTICED: {what}\n"); });
        deeds.Ended = d => { if (d.How == Deeds.How.Failed) checks.Bad(Checks.Area.Orders, $"failed {d.What} {d.Why}", $"\"{d.What}\" didn't work: {d.Why}"); else checks.Fine(Checks.Area.Orders); };
        actor.Note = EmoteLog;
        faces = new Faces(Path.Combine(PluginInterface.GetPluginConfigDirectory(), "faces.json"));
        if (config.Greeted == null)
        {
            // From before this was kept: whoever she's been around today has had their hello.
            config.Greeted = [];
            foreach (var who in faces.Since(DateTime.Now.AddHours(-Moments.Again)))
                config.Greeted[who] = config.Greeted["near " + who] = DateTime.Now;
        }
        moments.Greeted = config.Greeted;
        brain = new Brain(memory);
        brain.Names = names = new Names(Path.Combine(PluginInterface.GetPluginConfigDirectory(), "names.json"));
        lately.Added = what => memory.Happened(what);
        brain.Wrote = line => ChatLog($"{DateTime.Now:HH:mm:ss}   {line}\n");
        ReadKeys();
        wardrobe = new Wardrobe(PluginInterface, Log, config.Off ??= [], config.Looks ??= [], item => item <= uint.MaxValue && Data.GetExcelSheet<Lumina.Excel.Sheets.Item>().TryGetRow((uint)item, out var row) && row.Name.ExtractText().Contains("Emperor's New"), () => PluginInterface.SavePluginConfig(config));
        mods = new ModSwitch(PluginInterface, Log, config.Mods ??= [], () => PluginInterface.SavePluginConfig(config));
        mods.Listen();
        mods.ReadAuthors(mods.All());
        Mods.Known = name => Mods.Find(mods.All(), name).Count > 0;
        touches = new Touches(Path.Combine(PluginInterface.ConfigDirectory.Parent!.FullName, "GrabbySlappy", "support_log"));
        Mods.TurnedOn = name => mods.IsOn(spawnedName, name);
        follower = new Follower(world = new GameWorld(PluginInterface));
        follower.SeatFit = (config.FitForward, config.FitUp);
        follower.WalkOnly = config.WalkOnly;
        reactions = new Reactions(Data);
        her = new HerBody(this);
        mind = new Mind(follower, her)
        {
            Log = line => ChatLog($"{DateTime.Now:HH:mm:ss}   {line}\n"), Began = Began, Ended = (step, worked, why) => { if (deeds.Current != null) deeds.End(worked, why); }, Off = (step, why) => deeds.Drop(why),
            Reached = _ => { if (hello.Prompt.Length > 0) SayHello(); }, Trouble = Trouble, Joins = JoinDance, Wrong = (kind, what) => checks.Bad(Checks.Area.Orders, kind, what),
        };
        (config.Learned ??= []).RemoveAll(l => !Lessons.Fits(l.Text));
        Talk.AllEmotes = () => reactions.Names;
        actor.Repeats = reactions.Repeats;
        share = new ModShare(PluginInterface, Log, config.SeenFiles ??= []);
        friends = new Friends(() => new Clicker(GameGui, Targets, Objects), Objects, Log, wardrobe, share, Path.Combine(PluginInterface.ConfigDirectory.FullName, "FriendFiles"), ChatLog, line => Chat.Print(line, "AI Companion"), reactions.Repeats, reactions.Exists);
        friends.Shaper = shaper = new Shaper(Interop, Log);
        (config.FriendCodes ??= []).RemoveAll(c => !SyncCode.Fits(c));
        config.FriendNames ??= [];
        me = new SyncCode(config.UserCode ?? string.Empty, Secret.Unlock(config.UserKey ?? string.Empty));
        if (!SyncCode.Fits(me.Code) || me.Key.Length != 64) NewCode();
        UseSync();
        if ((Snapshot.Load(NowPath) ?? (config.Last is { } older ? new Snapshot { When = older.When, Doing = older } : null)) is { } then)
        {
            // What happened stays true, however long it's been. The rest is only for a short break.
            lately.Load(then.Lately);
            deeds.Load(then.Deeds);
            demands.Load(DateTime.UtcNow - then.When < TimeSpan.FromMinutes(30) ? then.Wanted : null, then.Demands);
            (lastDance, didDance) = (then.LastDance ?? string.Empty, (then.DidDance ?? string.Empty, Environment.TickCount64));
            if (then.Doing is { } last)
            {
                wanted = true;
                // After a longer break she just comes out next to you.
                if (DateTime.UtcNow - last.When < TimeSpan.FromMinutes(30))
                {
                    back = last;
                    // Files from before this was kept: then she's only told to stay if she was.
                    if (then.Wants is { } wants) mind.Load(wants, then.Earlier);
                    else if (last is { Told: true, Stay: true }) mind.Load(new Mind.Life { Place = new Mind.Place { Kind = Mind.At.Spot, Here = last.At, Facing = last.Facing } }, null);
                    wantsIn = last.Zone;
                    askedToStay = then.AskedToStay ?? (last.Told && last.Stay ? "from before" : string.Empty);
                    if (then.NoDancing) mind.Floor.Told(true);
                    if (then.Joined) mind.Floor.Resume();
                    foreach (var scene in then.Scenes ?? []) if (Enum.TryParse<Channel>(scene, out var where)) Scenes(where).Resume();
                }
            }
            config.Last = null;
        }
        partyRows = new PartyRows(Lifecycle, GameGui, Log, Path.Combine(PluginInterface.AssemblyLocation.DirectoryName!, "party-log.txt"));
        friends.OnTouch = TouchedByFriend;
        friends.OnEmote = EmoteByFriend;
        friends.Own = () => present && actor.Settled ? (actor.ObjectIndex, actor.Address) : (-1, 0);
        friends.OnSay = (name, line) => Show(XivChatType.Party, name, line);
        friends.OnAloud = Aloud;
        friends.OnParty = (name, there) => Chat.Print(new XivChatEntry { Type = XivChatType.SystemMessage, Message = $"{name} {(there ? "joins" : "leaves")} the party." });
        sight = new Sight(Data);
        demands.Meanings = config.Meanings ??= [];
        demands.Log = what => ChatLog($"{DateTime.Now:HH:mm:ss}   order: {what}\n");
        demands.IsEmote = name => reactions.Knows(name);
        demands.HasMod = what => mods.YoursOn.Any(m => Demands.Named(m.Name, what));
        // Tens of thousands of names, so each word is only looked up once, and on the side.
        demands.IsWorn = what =>
        {
            if (wornWords.TryGetValue(what, out var known)) return known;
            if (sight.Wearables.Count == 0 || !wornWords.TryAdd(what, false)) return false;
            var names = sight.Wearables.Keys.ToList();
            System.Threading.Tasks.Task.Run(() => wornWords[what] = names.Any(n => Demands.Named(n, what)));
            return false;
        };
        demands.TrickMod = what => config.Tricks.Where(t => Demands.Alike(t.Phrase, what)).Select(t => Mods.In(t.Does, string.Empty) is { } mod && Mods.Find(mods.All(), mod.Emote) is [var only] ? only.Name : null).FirstOrDefault(n => n != null);
        voices = new Voices(Data, Interop);
        chat = new ChatLink(Interop, Log) { OnTell = message => Hear(message, true), OnSent = message => Hear(message, false), OnCommand = OnCommand, IsTarget = () => actor.Address != 0 && Targets.Target?.Address == actor.Address };
        clicker = new Clicker(GameGui, Targets, Objects);

        void Typed(string _, string args)
        {
            if (args.Trim().Equals("report", StringComparison.OrdinalIgnoreCase)) later.Enqueue(() => SaveReport());
            // Not mentioned anywhere on purpose.
            else if (args.Trim().Equals("mind", StringComparison.OrdinalIgnoreCase)) mindOpen = !mindOpen;
            // For what only you can see: "/aicompanion weird she's facing the wrong way".
            else if (args.Trim() is var said && said.StartsWith("weird", StringComparison.OrdinalIgnoreCase)) later.Enqueue(() =>
            {
                watchdog.Tell("you", $"You noticed something{(said.Length > 6 ? $": {said[5..].Trim()}" : string.Empty)}", true);
                Chat.Print("Noted, with what she was just doing.", "AI Companion");
            });
            else ToggleWindow();
        }
        Commands.AddHandler(Command, new CommandInfo(Typed) { HelpMessage = "Open the AI Companion window. /aic does the same." });
        // Some other plugin may have it already. Then it stays theirs.
        shortCommand = !Commands.Commands.ContainsKey(Short) && Commands.AddHandler(Short, new CommandInfo(Typed) { ShowInHelp = false });
        // The letters come with the plugin. Whatever isn't in there, like Japanese, is filled in from Dalamud's own.
        Dalamud.Interface.ManagedFontAtlas.IFontHandle Letters(string file, float times, bool all) => PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(kit =>
        {
            var size = Dalamud.Interface.UiBuilder.DefaultFontSizePx * times;
            if (typeof(Plugin).Assembly.GetManifestResourceStream($"AiCompanion.Fonts.{file}.ttf") is not { } stream) { kit.AddDalamudDefaultFont(size); return; }
            var font = kit.AddFontFromStream(stream, new Dalamud.Interface.ManagedFontAtlas.SafeFontConfig { SizePx = size, GlyphRanges = [0x20, 0x24F, 0x2010, 0x2044, 0x20AC, 0x20AC, 0x2122, 0x2122, 0x2190, 0x2193, 0x2212, 0x2212, 0] }, false, file);
            if (all) kit.AddDalamudAssetFont(Dalamud.DalamudAsset.NotoSansCjkMedium, new Dalamud.Interface.ManagedFontAtlas.SafeFontConfig { SizePx = size, MergeFont = font, GlyphRanges = [0x370, 0x4FF, 0x2045, 0x20AB, 0x2200, 0x27BF, 0x3000, 0x30FF, 0x4E00, 0x9FAF, 0xFF00, 0xFFEF, 0] });
            kit.Font = font;
        }));
        body = Letters("Body", 0.94f, true);
        heading = Letters("Heading", 1.22f, false);
        Ui.Dark = config.DarkMode;
        Ui.SwitchDark = () => { Ui.Dark = config.DarkMode = !config.DarkMode; PluginInterface.SavePluginConfig(config); };
        Ui.Body = () => body.Push();
        Ui.Icons = () => PluginInterface.UiBuilder.IconFontFixedWidthHandle.Push();
        Ui.Heading = () => heading.Push();
        PluginInterface.UiBuilder.Draw += Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleWindow;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleWindow;
        ContextMenu.OnMenuOpened += OnMenuOpened;
        Chat.ChatMessage += OnChat;
        Framework.Update += OnUpdate;
        Log.Information($"AI Companion {Version} loaded.");
    }

    private void ToggleWindow() => windowOpen = !windowOpen;

    /// <summary>
    /// Glamourer and Penumbra only recognise "First Last" names, each part capitalised.
    /// A single name gets "Companion" as a surname.
    /// </summary>
    internal static string FullName(string input, string player)
    {
        var parts = input.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => new string(p.Where(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z').ToArray()))
            .Where(p => p.Length >= 2)
            .Select(p => char.ToUpperInvariant(p[0]) + p[1..Math.Min(p.Length, 10)].ToLowerInvariant())
            .Take(2).ToList();
        if (parts.Count == 0) parts.Add("My");
        if (parts.Count == 1) parts = parts[0] == "Companion" ? ["My", "Companion"] : [parts[0], "Companion"];
        var name = string.Join(' ', parts);
        // Never share the player's name, or changes to her would apply to the player too.
        return name.Equals(player, StringComparison.OrdinalIgnoreCase) ? "My Companion" : name;
    }

    private void OnUpdate(IFramework framework)
    {
        try
        {
            while (later.TryDequeue(out var action)) action();
            // The game's own frame time. Dalamud's is rounded to whole milliseconds, which makes fast movement stutter.
            var game = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
            var dt = game != null && game->FrameDeltaTime > 0 ? game->FrameDeltaTime : (float)framework.UpdateDelta.TotalSeconds;
            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            parts.Clear();
            partFrom = began;
            Tick(dt);
            Part("the rest");
            RunSoon(dt);
            Part("something she put off for a moment");
            Watch(dt);
            Part("checking on her");
            KeepChat(dt);
            KeepCore(dt);
            Part("keeping notes");
        }
        catch (Exception e)
        {
            // Stop straight away rather than repeating the error every frame.
            Log.Error(e, "Companion stopped after an error.");
            watchdog.Tell("error", $"She stopped because of an error: {e}", true);
            wanted = false;
            Remove("Stopped after an error (see /xllog)");
        }
        try
        {
            // Friends' companions show up whether yours is out or not.
            if (Objects.LocalPlayer is { } you && !ClientState.IsPvP && !ClientState.IsGPosing && !Condition.Any(HideFriends)) friends.Show(you, overWindow, viewport, Math.Min(0.1f, (float)framework.UpdateDelta.TotalSeconds));
            else friends.Hide();
            Part("friends' companions");
            LookAtParty((float)framework.UpdateDelta.TotalSeconds);
            Part("the party list");
            Slappy(Math.Min(0.1f, (float)framework.UpdateDelta.TotalSeconds));
            Part("touches");
            watchdog.Took(parts.Sum(p => p.Took), parts);
            if (friends.Taken)
            {
                NewCode();
                UseSync();
                Chat.Print($"Your friend code was already in use, so you have a new one: {me.Code}. Friends who added the old one need this one instead.", "AI Companion");
            }
        }
        catch (Exception e)
        {
            Log.Error(e, "Sync stopped after an error.");
            watchdog.Tell("error", $"Syncing with friends stopped because of an error: {e}", true);
            friends.Stop();
            syncNote = "Stopped after an error (see /xllog)";
        }
    }

    // What the time of a frame goes into, so a hang can say where it came from.
    private readonly List<(string Part, double Took)> parts = [];
    private long partFrom;

    private void Part(string name)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        parts.Add((name, System.Diagnostics.Stopwatch.GetElapsedTime(partFrom, now).TotalMilliseconds));
        partFrom = now;
    }

    private static readonly ConditionFlag[] HideFriends = [ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.BoundByDuty, ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.WatchingCutscene, ConditionFlag.WatchingCutscene78];

    private Doing Now() => new()
    {
        When = DateTime.UtcNow, Zone = ClientState.TerritoryType, X = follower.Position.X, Y = follower.Position.Y, Z = follower.Position.Z, Facing = follower.Rotation, Stay = mind.Stays, Told = mind.ToldToStay,
        Sitting = follower.Seated && !follower.InChair, Turned = follower.Parked, Seat = follower.OnSeatNow is { } seat ? [seat.At.X, seat.At.Y, seat.At.Z, seat.Facing] : null,
        Posed = posedBy, HeldBy = heldBy, Loops = new(loops), Holds = idles.Hold != null, HoldsSeated = idles.Hold?.Seated ?? false, HoldsNumber = idles.Hold?.Number ?? 0, Through = GameWorld.Learned,
    };

    private void Tick(float dt)
    {
        if (!wanted)
        {
            if (present) { Remove("Not spawned"); SaveNow(); }
            if (hidden) { hidden = false; actor.Despawn(); }
            // Spawned again later, she starts out with you.
            askedToStay = string.Empty;
            mind.Clear();
            return;
        }

        var player = Objects.LocalPlayer;
        if (player == null || ClientState.IsPvP || ClientState.IsGPosing || (mind.ToldToStay && present ? Condition.Any(HideDuring.Except(OnlyWithYou).ToArray()) : Condition.Any(HideDuring)))
        {
            // Making her anew holds up the game for a moment. So as long as it's the same place, she's only out of sight.
            var away = player != null && !ClientState.IsPvP && !ClientState.IsGPosing && !Condition[ConditionFlag.BetweenAreas] && !Condition[ConditionFlag.BetweenAreas51];
            if (present) { traveled = true; Remove(string.Empty, away); }
            if (hidden && !(away && hiddenIn == ClientState.TerritoryType && actor.Hide())) { hidden = false; actor.Despawn(); }
            status = "Waiting (loading, mounted, swimming, PvP, cutscene or group pose)";
            cooldown = 1f;
            return;
        }

        var native = (Character*)player.Address;
        if (respawn)
        {
            respawn = false;
            // She was to be made anew anyway, so not just back in sight.
            if (hidden) { hidden = false; actor.Despawn(); }
            if (present)
            {
                // Gone and back on the same spot. It's the only thing that makes the game load her standing and walking animations again.
                back = Now();
                retarget = Targets.Target?.Address == actor.Address;
                Remove("Changing...");
                cooldown = 0.4f;
                return;
            }
        }
        if (!present)
        {
            cooldown -= dt;
            if (hidden && !(hiddenIn == ClientState.TerritoryType && actor.Hide())) { hidden = false; actor.Despawn(); }
            if (cooldown > 0) return;

            var called = FullName(config.Name, player.Name.TextValue);
            var returned = hidden && called == spawnedName && actor.Return(player.Position, player.Rotation);
            hidden = false;
            spawnedName = called;
            if (!returned && !actor.Spawn(native, player.Position, player.Rotation, spawnedName))
            {
                cooldown = 2f;
                Log.Warning("The game refused to create the character.");
                watchdog.Tell("refused", "The game refused to create her");
                if (++failures >= 3) { wanted = false; status = "Couldn't spawn: the game refused"; }
                return;
            }
            failures = 0;
            present = true;
            dressed = playSoon = false;
            // She never took anything off, so nothing has to be put right either.
            sinceDressed = returned ? 4f : 0;
            posedBy = string.Empty;
            looksBack = false;
            chat.Name = spawnedName;
            reactions.Reset();
            follower.Reset(player.Position, player.Rotation, player.Position);
            // Told to wait before a loading screen or the like? Back to that spot. In another area, she's come along.
            if (back is { } same && same.Zone == ClientState.TerritoryType && (Vector3.Distance(same.At, player.Position) < 25f || mind.ToldToStay))
            {
                // Before anything looks for the ground under her, or she'd end up on top of the water she was sitting in.
                if (watchedZone != ClientState.TerritoryType)
                {
                    watchedZone = ClientState.TerritoryType;
                    world.NewPlace();
                    foreach (var line in world.Remind(same.Through is { Length: > 0 } ? same.Through : config.Through?.GetValueOrDefault(ClientState.TerritoryType), same.Seat == null ? same.At : player.Position)) ChatLog($"   {line}\n");
                }
                follower.Reset(same.At, same.Facing, player.Position);
                follower.Resume(same.Seat is { Length: 4 } seat ? (new Vector3(seat[0], seat[1], seat[2]), seat[3]) : null, same.Sitting, false);
                // One got left over from a mod that's long off again.
                if (same.Holds && (same.HoldsSeated || !freePose || StandsBy().Count > 0)) idles.Hold = (same.HoldsSeated, same.HoldsNumber);
                foreach (var (loopName, loop) in same.Loops ?? []) loops[loopName] = loop;
                posedBy = same.Posed ?? string.Empty;
                heldBy = same.HeldBy ?? string.Empty;
                mind.Again();
            }
            // Told to stay somewhere, and it's still the same place: she never left.
            else if (mind.ToldToStay && wantsIn == ClientState.TerritoryType) { follower.Reset(mind.Stood, follower.Rotation, player.Position); mind.Again(); }
            else
            {
                mind.Clear();
                askedToStay = string.Empty;
                follower.CatchUp(closeness);
            }
            wantsIn = ClientState.TerritoryType;
            back = null;
            watchdog.Arrived(traveled);
            traveled = false;
            Part(returned ? "having her back in sight" : "making her");
            Log.Information($"Companion spawned as {spawnedName}.");
        }

        // Only changes while she's on the move, so it never makes her shuffle about.
        if ((closenessFor -= dt) <= 0 && follower.Gait is (Gait.Walk or Gait.Run))
        {
            closeness = config.FollowGap > 0 ? config.FollowGap + Chance() * 0.3f : 1.6f + Chance() * 0.9f;
            closenessFor = 20f + Chance() * 60f;
        }
        // Out of your way in a fight.
        actor.OutOfReach = Condition[ConditionFlag.InCombat];
        follower.PlayerFacing = player.Rotation;
        if ((lookAround -= dt) <= 0)
        {
            lookAround = 0.25f;
            follower.Others = Objects
                .Where(o => (o.ObjectKind is ObjectKind.Pc or ObjectKind.BattleNpc or ObjectKind.EventNpc)
                            && o.Address != player.Address && o.Address != actor.Address
                            && (Vector3.Distance(o.Position, player.Position) < 5f || Vector3.Distance(o.Position, follower.Position) < 5f))
                .Select(o => o.Position).ToList();
            if (watchedZone != ClientState.TerritoryType)
            {
                watchedZone = ClientState.TerritoryType;
                world.NewPlace();
                foreach (var line in world.Remind(config.Through?.GetValueOrDefault(ClientState.TerritoryType), player.Position)) ChatLog($"   {line}\n");
            }
            // You and other real people show her what can be walked through. Not someone on a chair or bed, or in the air.
            if (!Condition.Any(OnlyWithYou))
                foreach (var o in Objects.Where(o => o.ObjectKind == ObjectKind.Pc && o.ObjectIndex < 200 && Vector3.Distance(o.Position, player.Position) < 8f))
                    if (((Character*)o.Address)->Mode is CharacterModes.Normal or CharacterModes.EmoteLoop && !((Character*)o.Address)->IsJumping() && world.Watch(o.Address, o.Position, 0.25f) is { } passable) ChatLog($"   {passable}\n");
        }
        if (follower.GaveUp != gaveUp)
        {
            gaveUp = follower.GaveUp;
            watchdog.Tell("path", "She got stuck and gave up on finding a way");
            if (pathReports++ < 4) SaveReport("path-report.txt");
        }
        hold.Check(Vector3.Distance(follower.Position, player.Position), Vector3.Distance(follower.Position, player.Position) < 20f && actor.Led != null, dt);
        actor.Held = hold.Any;
        if (hold.Any != wasHeld)
        {
            wasHeld = hold.Any;
            // Not halfway to somewhere else, with a leash on.
            if (hold.Any && (follower.Wandering || follower.Gait is Gait.Walk or Gait.Run)) follower.Relax();
        }
        if (actor.Led is { } led)
        {
            if (!wasLed)
            {
                ChatLog($"{DateTime.Now:HH:mm:ss}   she's being led: {(hold.Any ? hold.Told : "by something")}\n");
                if (posedBy.Length == 0 || idles.Hold is { Seated: true }) idles.Hold = null;
            }
            follower.GoAlong(led.At, led.Facing, player.Position, dt);
        }
        else if (friends.HeldAt is { } taken && !hold.Any)
        {
            if (!wasTaken)
            {
                ChatLog($"{DateTime.Now:HH:mm:ss}   a friend has her\n");
                if (posedBy.Length == 0 || idles.Hold is { Seated: true }) idles.Hold = null;
            }
            heldByFriend = MathF.Max(heldByFriend, 0.5f);
            follower.GoAlong(taken.At, taken.Facing, player.Position, dt);
        }
        else follower.Update(player.Position, native->IsJumping(), Condition[ConditionFlag.InCombat] ? MathF.Max(closeness, 4f) : closeness, dt, mind.Stand || hold.Any);
        Part("walking and finding her way");
        if (wasLed && actor.Led == null) ChatLog($"{DateTime.Now:HH:mm:ss}   on her own feet again\n");
        wasLed = actor.Led != null;
        wasTaken = friends.HeldAt != null && !hold.Any;

        if ((historyTimer += dt) >= 0.1f)
        {
            historyTimer = 0;
            history.Enqueue($"{DateTime.Now:HH:mm:ss.f} you={player.Position:F2} facing={player.Rotation:F2} jump={native->IsJumping()} her={follower.Position:F2} {follower.Gait} {follower.Debug}");
            if (history.Count > 300) history.Dequeue();
        }

        // Target her and she targets you back, once she's noticed.
        reactions.Acting = actor.Acting;
        var targeted = actor.Address != 0 && Targets.Target?.Address == actor.Address;
        if (targeted == looksBack) noticeIn = targeted ? 1f + Chance() * 1.8f : 0.7f + Chance() * 1.3f;
        else if ((noticeIn -= dt) <= 0) looksBack = targeted;
        WatchWorld(player, dt);
        Part("looking at what's around");
        BackYouUp(player, dt);
        Notice(native, player, targeted);
        var moved = embraced || hold.Any || heldByFriend > 0 || actor.Led != null || friends.HeldAt != null;
        mind.NoParty = Condition[ConditionFlag.InCombat] || player is ICharacter { OnlineStatus.RowId: 17 };
        mind.Posed = posedBy.Length > 0 || idles.Hold is { Seated: false };
        try { mind.Update(Around(native, player, dt), moved, dt); }
        catch (Exception e) when (Environment.TickCount64 - tripped > 60000)
        {
            // Better a moment of confusion than her being gone. Twice within a minute, and it's something that needs looking at.
            tripped = Environment.TickCount64;
            Log.Error(e, "Her mind tripped over something.");
            watchdog.Tell("mind error", $"Her mind tripped and started over: {e}", true);
            mind.Clear();
            reactions.Release();
        }
        if (reactions.Held is { } goes && mind.Dancing) didDance = (goes.Name, Environment.TickCount64);
        Part("making up her mind");
        OnHerOwn(player, dt);
        Part("her own ideas");
        WatchOrders(player, dt);
        // However the mod went off, by her, by you or in Penumbra.
        if ((checkPose -= dt) <= 0) { checkPose = 5f; if (heldBy.Length > 0 && !playSoon && !respawn && !mods.TurnedOn(spawnedName).Any(m => Mods.Alike(m.Name, heldBy)) && !mods.Listing(actor.ObjectIndex).Any(m => m.On && Mods.Alike(m.Name, heldBy))) LetGoOfPose(); }
        Part("looking after her orders");
        if ((saveNow -= dt) <= 0) { saveNow = 10f; SaveNow(); }
        var emote = reactions.Update(follower, dt);
        LearnFromYou(dt);
        FitSeat(dt);
        idles.Chair = follower.InChair;
        Part("seats and places");
        if (actor.Settled && !dressed)
        {
            dressed = true;
            noteLook = 5f;
            checkClothes = 1f;
            clothesTried = false;
            unseen = 0;
            putBack = 0;
            lookForChanges = 0;
            Part("seats and places");
            mods.Prepare(mods.All().Where(m => Mods.Dances(m.Value)).Select(m => m.Key));
            Part("looking through your dances");
            ChatLog($"   back in what she had on: {wardrobe.WearLast(actor.ObjectIndex, spawnedName)}\n");
            Part("her clothes from last time");
            if (modsRestored.Add(spawnedName) && mods.Restore(actor.ObjectIndex, Others(), spawnedName)) Redraw();
            Part("turning on her mods");
            if (retarget && Targets.Target == null && Objects.FirstOrDefault(o => o.Address == actor.Address) is { } herself) Targets.Target = herself;
            retarget = false;
            if (!respawn && whenBack is { } then)
            {
                whenBack = null;
                playSoon = true;
                soon.Add((0.5f, () => { playSoon = false; then(); }));
            }
        }
        if (dressed && actor.Settled && !respawn && checkClothes > 0 && (checkClothes -= dt) <= 0) CheckClothes();
        if (dressed && actor.Settled && !respawn) NoticeChanges(dt);
        // The game can take her away without warning, so it's noted now and then as well.
        if (dressed && actor.Settled && (noteLook -= dt) <= 0)
        {
            noteLook = 4f;
            wardrobe.Remember(actor.ObjectIndex, spawnedName);
        }
        Part("checking her clothes");
        follower.Committed = mind.Committed || embraced || heldByFriend > 0;
        follower.Frozen = reactions.Held != null || reactions.Outro != 0;
        follower.Busy = reactions.Busy || reactions.Dance != 0;
        var fidget = idles.Update(follower.Still && !follower.Turning && (follower.Standing || follower.Seated), follower.Seated, dt, follower.Busy, follower.PlayerSettled);
        if (idles.Pose != posedAs) EmoteLog($"pose {posedAs} -> {idles.Pose}{(follower.Still ? string.Empty : ", moving")}{(follower.Turning ? ", turning" : string.Empty)}");
        posedAs = idles.Pose;
        if (emote == 0) emote = fidget;
        var live = actor.Live;
        herVoices = voices.For(live);
        var voice = voices.Choose(live, native, config.Voice, config.VoiceGroup);
        var act = new Act(reactions.Dance, idles.Pose, idles.Intro, emote, voice, reactions.Held?.Intro ?? 0, reactions.Outro);
        if (follower.NoRoom)
        {
            follower.NoRoom = false;
            deeds.Fail("people or things fill every free spot there");
            // Once is enough.
            if (Environment.TickCount64 - complained > 120000)
            {
                complained = Environment.TickCount64;
                var line = talk.NoRoom(spawnedName);
                brain.Said(line, "You tried to go where they asked, but people or things fill every free spot there.", Mark(answerIn));
                Say(line, 0.6f);
            }
        }
        var body = new Body(follower.Position, follower.Rotation, follower.Gait, follower.Playback, follower.InChair);
        Part("poses and voice");
        var drawnBefore = actor.Drawn;
        // Her eyes: on whoever has her attention, or on you once she's noticed that you're targeting her.
        var eyes = mind.Eyes is not 0 and var watched ? Objects.FirstOrDefault(o => o.GameObjectId == watched) : null;
        if (!actor.Update(body, eyes != null ? (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)eyes.Address : looksBack ? &native->GameObject : null, act))
        {
            present = false;
            cooldown = 1f;
            Log.Information("The game removed the companion; respawning.");
            return;
        }

        Part(!drawnBefore && actor.Drawn ? "the game building her with her mods" : "moving her");
        WatchMotion(live, dt);
        friends.Job = config.Job;
        if (actor.Drawn && dressed && !respawn) friends.Tell(actor, body, act, spawnedName, player, voice, config.InParty, dt);
        Part("telling friends about her");
        if (actor.Drawn && !actor.OutOfReach) clicker.Update(actor, follower.Position, overWindow, viewport, dt);
        status = !actor.Drawn ? "Loading model..." : mind.Stays ? "Staying put" : follower.Wandering ? "Wandering" : $"{follower.Gait}, {follower.Mode}";
    }

    private static float Chance() => Random.Shared.NextSingle();

    private void RunSoon(float dt)
    {
        for (var i = 0; i < soon.Count; i++)
        {
            var (left, action) = soon[i];
            soon[i] = (left - dt, action);
        }
        // Snapshot first: what runs may add more.
        var due = soon.Where(s => s.In <= 0).Select(s => s.Do).ToList();
        soon.RemoveAll(s => s.In <= 0);
        foreach (var action in due) action();
    }

    private static void Show(XivChatType type, string name, string text)
        => Chat.Print(new XivChatEntry { Type = type, Name = name, Message = text });

    // A real tell came in, so the reply key belongs to them again.
    private readonly Archive archive = new(Path.Combine(PluginInterface.GetPluginConfigDirectory(), "chats"));
    private ushort posedAs;
    private float saveChat = 20f;
    private int savingChat;

    /// <summary>What people say, not what the game itself reports.</summary>
    private static string? ChannelOf(XivChatType kind) => kind switch
    {
        XivChatType.Say => "say", XivChatType.Shout => "shout", XivChatType.Yell => "yell", XivChatType.Party or XivChatType.CrossParty => "party", XivChatType.Alliance => "alliance",
        XivChatType.FreeCompany => "free company", XivChatType.NoviceNetwork => "novice", XivChatType.TellIncoming or XivChatType.TellOutgoing => "tell", XivChatType.PvPTeam => "pvp team", XivChatType.CustomEmote => "emote",
        >= XivChatType.Ls1 and <= XivChatType.Ls8 => $"linkshell {kind - XivChatType.Ls1 + 1}",
        XivChatType.CrossLinkShell1 or XivChatType.CrossLinkShell2 or XivChatType.CrossLinkShell3 or XivChatType.CrossLinkShell4 or XivChatType.CrossLinkShell5 or XivChatType.CrossLinkShell6 or XivChatType.CrossLinkShell7 or XivChatType.CrossLinkShell8 => "crossworld linkshell",
        _ => null,
    };

    private void KeepChat(float dt)
    {
        if ((saveChat -= dt) > 0) return;
        saveChat = 20f;
        if (System.Threading.Interlocked.Exchange(ref savingChat, 1) == 1) return;
        System.Threading.Tasks.Task.Run(() =>
        {
            if (archive.Save() is { Length: > 0 } wrong) Log.Debug($"The chat couldn't be saved: {wrong}");
            System.Threading.Interlocked.Exchange(ref savingChat, 0);
        });
    }

    private void OnChat(IHandleableChatMessage message)
    {
        // Her own whispers are in her memory already.
        // Without an AI to ask there's nothing to look things up with, so nothing's kept then: someone may only have this to see a friend's companion.
        if (keys.Any && ChannelOf(message.LogKind) is { } channel && !(channel == "tell" && spawnedName.Length > 0 && message.Sender.TextValue.Contains(spawnedName)))
            archive.Add(DateTime.Now, channel, message.Sender.TextValue, message.Message.TextValue);
        if (message.LogKind is XivChatType.Say or XivChatType.Yell or XivChatType.Party or XivChatType.CrossParty or XivChatType.CustomEmote && Objects.LocalPlayer is { } self && !message.Sender.TextValue.Contains(self.Name.TextValue) && message.Sender.TextValue is { Length: > 0 } speaker && !speaker.Contains(spawnedName.Length > 0 ? spawnedName : "\0"))
            later.Enqueue(() => { if (People().FirstOrDefault(p => speaker.Contains(p.Name.TextValue)) is { } who && Vector3.Distance(who.Position, follower.Position) < (TieOf(who) == Tie.Stranger ? 5f : 15f)) reasons.Heard(who.GameObjectId); });
        if (message.LogKind == XivChatType.TellIncoming && spawnedName.Length > 0 && !message.Sender.TextValue.Contains(spawnedName))
            chat.SomeoneElseWrote();
        if (message.LogKind is not (XivChatType.Party or XivChatType.CrossParty) || !present || !config.InParty || Objects.LocalPlayer is not { } you) return;
        // Lines this plugin puts there have a plain name in front, hers or a friend's companion's.
        var from = message.Sender.TextValue;
        if (from == spawnedName) return;
        if (!from.Contains(you.Name.TextValue)) return;
        var text = message.Message.TextValue;
        if (text == ownLine.Text && Environment.TickCount64 - ownLine.At < 3000) { ownLine = default; return; }
        later.Enqueue(() => PartyLine(text));
    }

    /// <summary>Everything about this moment, in one file.</summary>
    private static string NowPath => Path.Combine(PluginInterface.GetPluginConfigDirectory(), "now.json");
    private float saveNow = 10f;
    private int savingNow;
    private readonly Deeds deeds = new();

    private void SaveNow(bool atOnce = false)
    {
        var doing = !wanted ? null : present ? Now() : mind.ToldToStay ? new Doing { When = DateTime.UtcNow, Zone = wantsIn, X = mind.Stood.X, Y = mind.Stood.Y, Z = mind.Stood.Z, Facing = mind.Wants.Place.Facing, Stay = true, Told = true } : new Doing();
        if (present && GameWorld.Learned is { Length: > 0 } floors) (config.Through ??= [])[ClientState.TerritoryType] = floors;
        var taken = DateTime.UtcNow;
        var all = new Snapshot
        {
            When = taken, Doing = doing, Wants = mind.Keeps, Earlier = mind.Earlier, Lately = [.. lately.All], Deeds = [.. deeds.All],
            Wanted = demands.Open, Demands = [.. demands.Past], LastDance = lastDance, DidDance = didDance.Name, NoDancing = mind.Floor.Refused, AskedToStay = askedToStay, Joined = mind.Floor.Joined, Scenes = [.. scenes.Where(s => s.Value.On).Select(s => s.Key.ToString())],
        };
        if (atOnce) { Snapshot.Save(NowPath, all.Text(), taken); return; }
        if (System.Threading.Interlocked.Exchange(ref savingNow, 1) == 1) return;
        System.Threading.Tasks.Task.Run(() => { Snapshot.Save(NowPath, all.Text(), taken); System.Threading.Interlocked.Exchange(ref savingNow, 0); });
    }

    // Each place has its own conversation, and its own scene.
    private readonly Dictionary<Channel, Roleplay> scenes = [];
    private Roleplay Scenes(Channel where) => scenes.TryGetValue(where, out var had) ? had : scenes[where] = new Roleplay();
    private static string? Mark(Channel where) => where switch { Channel.Party => "party", Channel.Say => "say", _ => null };

    private readonly PartyRows partyRows;
    // Your own line that was put in the chat from here. It isn't new when it comes by.
    private (string Text, long At) ownLine;
    // Where her next answer goes: wherever you last talked to her.
    private Channel answerIn;
    private enum Channel { Tell, Party, Say }
    private bool answerInParty => answerIn == Channel.Party;
    // Something you want said in the party that she's still thinking about.
    private Errand? errand;
    private List<(string Name, uint World)> party = [];
    private List<Pretend> pretends = [];
    private float lookParty;

    /// <summary>You said something in the party. She answers when you say her name or have her targeted.</summary>
    private void PartyLine(string text)
    {
        if (PartyTalk.ForHer(HerName(text), spawnedName, actor.Address != 0 && (Targets.Target?.Address == actor.Address || Targets.SoftTarget?.Address == actor.Address), [.. party.Select(m => m.Name).Where(n => n != Objects.LocalPlayer?.Name.TextValue), .. pretends.Select(x => x.Name).Where(n => n != spawnedName)]) is not { } hers) return;
        archive.ToHer(text);
        Hear(hers, false, true);
    }

    /// <summary>With nobody else in the party the game has no party chat, so that's done here. The same goes for inviting her.</summary>
    private bool OnCommand(string line, bool partyBox)
    {
        line = line.Trim();
        if (present && System.Text.RegularExpressions.Regex.IsMatch(line, @"^/(invite|pcmd add)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            && (line.Contains(spawnedName, StringComparison.OrdinalIgnoreCase) || line.EndsWith("<t>") && Targets.Target?.Address == actor.Address))
        {
            later.Enqueue(() => JoinParty(true));
            return true;
        }
        if (!present || !config.InParty || party.Count >= 2) return false;
        var said = System.Text.RegularExpressions.Regex.Match(line, @"^/(p|party) (?<text>.+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups["text"].Value : partyBox && line.Length > 0 && line[0] != '/' ? line : null;
        if (said == null || Objects.LocalPlayer is not { } you) return false;
        var name = you.Name.TextValue;
        later.Enqueue(() =>
        {
            ownLine = (said, Environment.TickCount64);
            Show(XivChatType.Party, name, said);
            PartyLine(said);
        });
        return true;
    }

    private void JoinParty(bool join)
    {
        if (config.InParty == join) return;
        config.InParty = join;
        PluginInterface.SavePluginConfig(config);
        Chat.Print(new XivChatEntry { Type = XivChatType.SystemMessage, Message = $"{spawnedName} {(join ? "joins" : "leaves")} the party." });
        lookParty = 0;
    }

    /// <summary>Who's in the party, a couple of times a second.</summary>
    private void LookAtParty(float dt)
    {
        if ((lookParty -= dt) > 0) return;
        lookParty = 0.2f;
        party = PartyPeople.Members(PartyMembers);
        pretends = friends.InParty(party);
        if (present && config.InParty) pretends.Insert(0, new Pretend(spawnedName, CompanionActor.HealthOf(spawnedName), (uint)config.Job, actor.Address));
        // A friend may have a newer game than this knows about.
        partyRows.Who = pretends = [.. pretends.Select(p => JobName((int)p.Job).Length > 0 ? p : p with { Job = Jobs.Usual })];
        partyRows.Target = Targets.Target?.Address ?? 0;
        partyRows.Refresh();
    }

    /// <param name="exact">Your own words, so they're left alone.</param>
    private void Say(string line, float after, bool exact = false)
    {
        var inParty = answerInParty && config.InParty;
        var loud = answerIn == Channel.Say;
        soon.Add((after, () =>
        {
            // Her ready-made lines too, but names of people keep their capitals.
            var typed = !exact && line.Length > 0 && char.IsUpper(line[0]) && !People().Any(p => line.StartsWith(p.Name.TextValue.Split(' ')[0])) ? Persona.Casual(line) : line;
            answered++;
            if (!exact) checks.Said(typed);
            ChatLog($"{DateTime.Now:HH:mm:ss} HER{(inParty ? " (party)" : loud ? " (say)" : string.Empty)}: {typed}\n");
            var sent = exact || loud ? [(typed, 0f)] : Typing.Send(typed, Random.Shared);
            if (inParty)
            {
                Show(XivChatType.Party, spawnedName, sent[0].Item1);
                friends.SayInParty(sent[0].Item1);
                var later = 0f;
                foreach (var (part, wait) in sent.Skip(1)) soon.Add((later += wait, () => { if (!config.InParty) return; Show(XivChatType.Party, spawnedName, part); friends.SayInParty(part); }));
                return;
            }
            if (loud)
            {
                Aloud(spawnedName, typed, actor);
                friends.SayAloud(typed);
                return;
            }
            Show(XivChatType.TellIncoming, spawnedName, sent[0].Item1);
            var then = 0f;
            foreach (var (part, wait) in sent.Skip(1)) soon.Add((then += wait, () => { if (wanted) Show(XivChatType.TellIncoming, spawnedName, part); }));
            if (herIdea)
            {
                herIdea = false;
                // So you notice. Only you hear it.
                try { FFXIVClientStructs.FFXIV.Client.UI.UIGlobals.PlayChatSoundEffect(1); } catch (Exception e) { Log.Debug(e, "No sound."); }
            }
            if (Objects.LocalPlayer is { } player) chat.SheWrote(player.HomeWorld.Value.Name.ExtractText(), (ushort)player.HomeWorld.RowId);
        }));
    }

    private bool bubbleBroken;

    /// <summary>A line in say chat and a bubble over her head, both only on this screen. The game never sends it anywhere.</summary>
    private void Aloud(string name, string line, CompanionActor who)
    {
        Show(XivChatType.Say, name, line);
        if (bubbleBroken) return;
        try { if (!who.Bubble(line)) ChatLog("   no bubble: she can't have one right now\n"); }
        catch (Exception e) { bubbleBroken = true; Log.Warning(e, "Bubbles don't work."); }
    }

    /// <summary>You sent her a tell. She reads it, types something back, and then does what you asked.</summary>
    /// <param name="show">Whether your line still needs to be put in the chat log.</param>
    private void Hear(string message, bool show, bool inParty = false)
    {
        answerIn = inParty ? Channel.Party : config.Aloud ? Channel.Say : Channel.Tell;
        errand = null;
        asking = message;
        // Told not to dance: no joining in by herself until everyone's done, unless she's told to after all.
        if (System.Text.RegularExpressions.Regex.IsMatch(message, @"\b(stop|quit|don'?t|do not|no more|enough)\b.{0,20}\bdanc", System.Text.RegularExpressions.RegexOptions.IgnoreCase) || reactions.Held is { } dances0 && reactions.IsDance(dances0.Name) && Talk.MeansStop(message)) mind.Floor.Told(true);
        else if (System.Text.RegularExpressions.Regex.IsMatch(message, @"\bdanc", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !message.Contains('?')) mind.Floor.Told(false);
        if (config.LastWords != default && DateTime.UtcNow - config.LastWords > TimeSpan.FromMinutes(10)) silence = (DateTime.UtcNow - config.LastWords, DateTime.UtcNow);
        (config.LastWords, config.Unanswered) = (DateTime.UtcNow, 0);
        reaching.Again();
        reasons.Talked();
        herIdea = false;
        (saidToHer, lastToHer) = (saidToHer + 1, message);
        // You may do it before she's even done telling you to.
        whenSaid = present && Demands.ForHer(message) != message.Trim() && Objects.LocalPlayer is { } asks ? (Seen(asks, false), Environment.TickCount64) : default;
        if (wanted && present)
        {
            var had = answered;
            checks.Expect(Checks.Area.Answers, "no answer", () => "You said something to her, and a minute later there's no answer", 60f, () => answered != had, () => !wanted);
        }
        if (show) Show(XivChatType.TellOutgoing, spawnedName, message);
        if (!wanted)
        {
            Chat.Print($"{spawnedName} isn't here right now.", "AI Companion");
            return;
        }
        var plainTalk = noRule;
        noRule = false;
        if (HearMeaning(message)) return;
        if (demands.Open != null && Demands.CallsOff(Roleplay.Spoken(message))) demands.Drop("they didn't want to, and that's fine");
        if (Promises.CallsOff(message) && config.Promised is { Count: > 0 } owed) { ChatLog($"   doesn't have to get back to you anymore: {string.Join(" / ", owed.Select(p => p.What))}\n"); owed.Clear(); PluginInterface.SavePluginConfig(config); }
        // "Let me know when Anna comes" is only for once, and "every time" is a rule.
        if (!plainTalk && !(Promises.Asks(message) && !System.Text.RegularExpressions.Regex.IsMatch(message, @"\b(?:whenever|every ?time|each time|always|any ?time)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) && HearRule(message)) return;
        if (!Rules.Maybe(message) && Talk.AsksWhoIsHere(message, People().Select(o => o.Name.TextValue).ToList()) is { } here)
        {
            // The plugin knows this for certain, so the AI doesn't get a say. It isn't told the names either.
            memory.Add(new Memory.Line(false, message, Place: Mark(answerIn)));
            brain.Said(here.Count == 0 ? "I don't see them." : "I can see them.", "You looked around and told them exactly who is near.");
            Respond(new Answer(WhoIsHere(here)), 0);
            return;
        }
        if (Lesson(message) is { } learned)
        {
            memory.Add(new Memory.Line(false, message, Place: Mark(answerIn)));
            brain.Said(learned, "They were teaching you phrases, or asking about the ones you know.");
            ChatLog($"{DateTime.Now:HH:mm:ss} you: {message}\n   tricks: {string.Join(" / ", config.Tricks.Select(t => $"{t.Phrase} -> {t.Does}"))}\n");
            Respond(new Answer(learned), 0);
            return;
        }
        if (!inParty && Errand.Voice(message) is { } aloud)
        {
            config.Aloud = aloud;
            PluginInterface.SavePluginConfig(config);
            answerIn = aloud ? Channel.Say : Channel.Tell;
            var reply = aloud ? "can u hear me now" : "back to whispering then";
            memory.Add(new Memory.Line(false, message, Place: Mark(answerIn)));
            brain.Said(reply, aloud ? "They told you to talk out loud in say chat from now on, so you do." : "They told you to go back to private messages, so you do.");
            ChatLog($"{DateTime.Now:HH:mm:ss} you: {message}\n   talks {(aloud ? "out loud" : "in tells")} from now on\n");
            Respond(new Answer(reply), 0);
            return;
        }
        if (Errand.In(message) is { } wants)
        {
            var before = memory.Recent(6).LastOrDefault(l => !l.Hers && !l.Own)?.Text;
            var exact = wants.Again ? (before != null ? Errand.Quoted(before) : null) ?? brain.LastSaid : wants.Line;
            if (!config.InParty && !wants.Loud)
            {
                Keep(message, "i'm not in the party, invite me first");
                Respond(new Answer("i'm not in the party, invite me first"), 0);
                return;
            }
            if (wants.Only && exact != null)
            {
                memory.Add(new Memory.Line(false, message, Place: Mark(answerIn)));
                brain.Said(exact, wants.Loud ? "They told you to say exactly this out loud, so you did." : "They told you to say exactly this in party chat, so you did.");
                ChatLog($"{DateTime.Now:HH:mm:ss} you: {message}\n   {(wants.Loud ? "said out loud" : "passed on to the party")}\n");
                var usual = answerIn;
                answerIn = wants.Loud ? Channel.Say : Channel.Party;
                Say(exact, 1f + MathF.Min(2.2f, exact.Length * 0.035f), true);
                answerIn = usual;
                return;
            }
            errand = wants with { Line = exact };
        }
        if (Tricks.Answer(Roleplay.Spoken(message), config.Answers ??= []) is { } taught)
        {
            memory.Add(new Memory.Line(false, message, Place: Mark(answerIn)));
            brain.Said(taught.Does, "They taught you to answer exactly this.");
            ChatLog($"{DateTime.Now:HH:mm:ss} you: {message}\n   a taught answer\n");
            Respond(new Answer(taught.Does), 0);
            return;
        }
        if (!keys.Any)
        {
            var simple = Local(message);
            if (Taught(message) is { } known) simple = Several(known, "Like this?");
            Keep(message, simple.Line);
            Respond(simple, 0);
            return;
        }
        // Something you taught her: she does it right away, and only what she says about it takes some thought.
        if (Taught(Demands.ForHer(Roleplay.Spoken(message))) is { } steps)
        {
            alreadyDoing = true;
            steps = Talk.Sensible(steps);
            ChatLog($"{DateTime.Now:HH:mm:ss} heard \"{message}\", does: {string.Join(", ", steps.Select(s => $"{s.Wish} {s.Emote}{s.Worn}".Trim()))}\n");
            soon.Add((0.35f, () =>
            {
                deeds.Plan(steps.Select(Worded));
                mind.Obey(steps, Focus.Layer.Order, DanceTalk(message));
            }));
        }
        unread.Add((message, answerIn, errand, false));
        if (!thinking) Think();
    }

    private bool alreadyDoing;
    private int room;

    /// <summary>What a request comes down to, or null if she can't do all of it.</summary>
    private List<Answer>? Understand(string wording) => Understand(wording, out _);

    private List<Answer>? Understand(string wording, out string unclear)
    {
        var steps = talk.Everything(wording, reactions.Knows, People().Select(o => o.Name.TextValue).ToList(), TargetedPlayer(), out unclear);
        // A mod has to be there, and it has to be clear which one.
        if (steps?.Where(s => Mods.Is(s.Wish) && Mods.Find(mods.All(), s.Emote).Count != 1).Select(s => s.Emote).FirstOrDefault() is not { } mod) return steps;
        unclear = $"the {mod} mod";
        return null;
    }

    /// <summary>Learning, forgetting and listing phrases. Returns what she says about it, or null if the message is about something else.</summary>
    private string? Lesson(string message)
    {
        var before = memory.Recent(12).LastOrDefault(l => !l.Hers && !l.Own && l.Text.TrimEnd().EndsWith('?'))?.Text ?? memory.Recent(4).LastOrDefault(l => !l.Hers && !l.Own)?.Text;
        if (Tricks.Reply(message, before) is { } answer)
        {
            (config.Answers ??= []).RemoveAll(a => a.Phrase == answer.Phrase);
            config.Answers.Add(new Trick { Phrase = answer.Phrase, Does = answer.Line });
            if (config.Answers.Count > 100) config.Answers.RemoveAt(0);
            PluginInterface.SavePluginConfig(config);
            return $"Got it, when you say \"{answer.Phrase}\" I'll say \"{answer.Line}\".";
        }
        if (Tricks.Teach(message, wording => Understand(Tricks.WithPose(Tricks.Onto(wording, null), shownPose), out var unclear) == null ? unclear : null) is { } lesson)
        {
            // Not an action, so it's about how she should be. That's for her to understand and remember.
            if (lesson.Does.Length == 0 && keys.Any && !System.Text.RegularExpressions.Regex.IsMatch(message, @"\b(mod|mods|emote|animation)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return null;
            if (lesson.Does.Length == 0) return $"I don't know how to do \"{lesson.Unclear}\". Say it like you'd normally tell me, with the exact mod name.";
            // "...go in front of me first" comes on top of what it meant already.
            var does = Tricks.WithPose(lesson.Does, shownPose);
            var whole = Tricks.Onto(does, config.Tricks.Find(t => t.Phrase == lesson.Phrase)?.Does);
            if (Understand(whole) == null) whole = Tricks.Onto(does, null);
            config.Tricks.RemoveAll(t => t.Phrase == lesson.Phrase);
            config.Tricks.Add(new Trick { Phrase = lesson.Phrase, Does = whole });
            // Your own words go before what she once made of them.
            config.Learned?.RemoveAll(l => Tricks.Understood(l.Text)?.Phrase == lesson.Phrase);
            PluginInterface.SavePluginConfig(config);
            return $"Got it, \"{lesson.Phrase}\" means {whole}.";
        }
        if (Tricks.Forget(message, config.Tricks) is { } gone)
        {
            config.Tricks.Remove(gone);
            PluginInterface.SavePluginConfig(config);
            return $"Okay, forgot \"{gone.Phrase}\".";
        }
        if (Tricks.Forget(message, config.Answers ??= []) is { } old)
        {
            config.Answers.Remove(old);
            PluginInterface.SavePluginConfig(config);
            return $"Okay, forgot what to say to \"{old.Phrase}\".";
        }
        if (Tricks.AsksForList(message)) return config.Tricks.Count == 0 ? "You haven't taught me any yet." : $"I know {string.Join(", ", config.Tricks.Take(12).Select(t => $"\"{t.Phrase}\""))}.";
        return null;
    }

    /// <summary>What you taught her to do when you say this, or null.</summary>
    private List<Answer>? Taught(string message)
    {
        if (Tricks.Heard(message, config.Tricks) is not { } trick) return null;
        var steps = Understand(trick.Does);
        // You corrected her since, and she got more out of that than she knew before.
        if (config.Learned?.OrderByDescending(l => l.When).Select(l => Tricks.Understood(l.Text)).FirstOrDefault(t => t?.Phrase == trick.Phrase) is { } better && better.Does != trick.Does && Understand(better.Does) is { } more && more.Count > (steps?.Count ?? 0))
        {
            ChatLog($"   \"{trick.Phrase}\" is \"{better.Does}\" since you corrected her, and not \"{trick.Does}\"\n");
            (trick.Does, steps) = (better.Does, more);
            PluginInterface.SavePluginConfig(config);
        }
        return steps == null ? null : Posed(steps);
    }

    /// <summary>The pose you last told her to take, for "the right pose".</summary>
    private (bool Seated, int Number)? shownPose;

    private List<Answer> Posed(List<Answer> steps) => steps.Any(s => s is { Wish: Wish.NextPose, Pose: >= 0 }) ? Steps.Posed(steps, name => Mods.Find(mods.All(), name) is [var only] && mods.Animations(only.Folder, null) is { } found
        ? [.. found.Keys.Select(Idles.PoseNamed).OfType<(bool Seated, bool Chair, int Number)>().Where(p => !p.Chair).Select(p => (p.Seated, p.Number)).Distinct()] : []) : steps;

    private Answer Several(List<Answer> steps, string line)
    {
        next = [.. steps.Skip(1)];
        return steps[0] with { Line = line };
    }

    /// <summary>Without the AI she still hears you, so it's kept for when the AI is back.</summary>
    private void Keep(string message, string reply)
    {
        memory.Add(new Memory.Line(false, message, Place: Mark(answerIn)));
        brain.Said(reply, "A quick reply while you were distracted.", Mark(answerIn));
    }

    /// <summary>Clears recent chat turns and the live scene snapshot while keeping her notes, diary, personality, rules, and learned phrases.</summary>
    private void ClearRecentChat()
    {
        unread.Clear();
        memory.ClearRecent();
        lately.Clear();
        moment = null;
        ChatLog($"{DateTime.Now:HH:mm:ss}   recent chat cleared (notes, diary, and settings kept)\n");
        Chat.Print("Cleared recent chat. Her notes, diary, and personality are still intact.", "AI Companion");
    }

    /// <summary>She starts over, with nothing in her head: neither what she learned nor what you wrote down about her. The game's chat that was kept stays, and so do her settings.</summary>
    private void WipeMemory()
    {
        // What you two said in party or say chat goes too. The rest of the game's chat stays.
        List<string> names = [spawnedName, config.Name, .. Sheet.Names(config.Self?.Her)];
        var yours = Objects.LocalPlayer?.Name.TextValue ?? string.Empty;
        System.Threading.Tasks.Task.Run(() => archive.ForgetHer([.. names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct()], yours)).ContinueWith(t => later.Enqueue(() => ChatLog($"{DateTime.Now:HH:mm:ss}   her memory was wiped, with {(t.IsCompletedSuccessfully ? t.Result : 0)} lines of the kept chat that were between you two\n")));
        unread.Clear();
        memory.Clear();
        faces.Forget();
        moments.Greeted.Clear();
        lately.Clear();
        this.names.Clear();
        deeds.Clear();
        demands.Load(null, null);
        if (posedBy.Length == 0 && idles.Hold is { Seated: false }) idles.Hold = null;
        config.Meanings?.Clear();
        demands.Meanings = config.Meanings ??= [];
        config.Learned?.Clear();
        config.Attitude = string.Empty;
        moment = null;
        config.Tricks.Clear();
        config.Rules?.Clear();
        config.Promised?.Clear();
        config.CoreAt = default;
        config.RulesSeen?.Clear();
        config.Spots?.Clear();
        // Her whole mind menu, your lines and hers.
        config.Self = new Sheet();
        brain.Self = config.Self;
        brain.Attitude = string.Empty;
        (mindLine, mindText, learnedOpen) = (-1, string.Empty, string.Empty);
        config.Answers?.Clear();
        PluginInterface.SavePluginConfig(config);
        // The plugin's own log has all you two whispered in it, so that goes too.
        try { File.Delete(ChatLogPath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warning(e, "Couldn't delete the chat log."); }
        chatLogOpen = false;
        loggedNotes = string.Empty;
        // Or a reload would bring back what happened lately.
        SaveNow(true);
        // An answer still on its way belongs to what she just forgot.
        asked++;
        thinking = false;
    }

    private Answer Local(string message) => reactions.Held != null && Talk.MeansStop(message) ? new Answer("Mm? Okay.", Wish.GetUp) : talk.Reply(message, spawnedName, reactions.Knows, People().Select(p => p.Name.TextValue).ToList(), TargetedPlayer());

    /// <summary>Other players close enough for her to wave at. Their names are only matched here, never sent anywhere.</summary>
    private IEnumerable<IGameObject> People()
        => Objects.LocalPlayer is not { } player ? [] : Objects.Where(o => o.ObjectKind == ObjectKind.Pc && o.Address != player.Address && o.Address != actor.Address
               && o.Name.TextValue.Length > 0 && Vector3.Distance(o.Position, player.Position) < 25f)
            .OrderBy(o => Vector3.Distance(o.Position, player.Position));

    private string? Targeted() => Targets.Target is { ObjectKind: ObjectKind.Pc } t && t.Address != actor.Address && t.Address != Objects.LocalPlayer?.Address ? t.Name.TextValue : null;

    private string lastPerson = string.Empty;

    /// <summary>Who "my friend" or "her" is: your target, otherwise whoever you last mentioned, otherwise the closest one.</summary>
    private string? TargetedPlayer()
        => Targeted() ?? People().FirstOrDefault(p => p.Name.TextValue == lastPerson)?.Name.TextValue ?? People().FirstOrDefault()?.Name.TextValue;

    /// <summary>The closest few, in order. The AI only hears where they are, as person 1, person 2 and so on.</summary>
    private List<string> seen = [];

    // Names you've typed yourself, so she can tell who you mean. Nobody else's name is passed on.
    private readonly HashSet<string> typed = new(StringComparer.OrdinalIgnoreCase);

    // Names Google's filter trips over. It gets "person 1" for these instead.
    private readonly HashSet<string> unsayable = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The same message with nearby people's names taken out. Null if there weren't any.</summary>
    private string? WithoutNames(string message)
    {
        var clean = message;
        for (var i = 0; i < seen.Count; i++)
            foreach (var part in seen[i].Split(' ').Where(n => n.Length > 1))
            {
                var without = System.Text.RegularExpressions.Regex.Replace(clean, $@"\b{System.Text.RegularExpressions.Regex.Escape(part)}\b", $"person {i + 1}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (without == clean) continue;
                clean = without;
                unsayable.Add(part);
                typed.Remove(part);
            }
        return clean == message ? null : clean;
    }

    private string WhoIsHere(List<string> names)
    {
        if (Objects.LocalPlayer is not { } player || names.Count == 0) return People().Any() ? "Nope, they're not around here." : "Nobody but you right now.";
        var first = names.Take(5).Select(n => n.Split(' ')[0]).ToList();
        if (names.Count == 1 && People().FirstOrDefault(p => p.Name.TextValue == names[0]) is { } one)
            return $"Yep, I see {first[0]}! {(Vector3.Distance(one.Position, player.Position) < 3f ? "Right next to you." : $"About {Vector3.Distance(one.Position, player.Position):F0} steps from you.")}";
        return $"I see {string.Join(", ", first.SkipLast(1))} and {first[^1]}{(names.Count > 5 ? $", plus {names.Count - 5} more" : "")}.";
    }

    private readonly Sight sight;

    // What you just said, so the things you mention come first.
    private string asking = string.Empty;

    /// <summary>Everything around that she can go to, the closest first, with your own names for spots before the rest.</summary>
    private long furnitureAt = -10000;
    private uint furnitureIn;
    private (string Area, List<(string Name, Vector3 At)> Furniture) furnitureHere = (string.Empty, []);

    private List<(string Name, Vector3 At, bool Yours)> Things()
    {
        if (Objects.LocalPlayer is not { } player) return [];
        // There can be hundreds, and they don't run away.
        if (Environment.TickCount64 - furnitureAt > 3000 || furnitureIn != ClientState.TerritoryType) (furnitureAt, furnitureIn, furnitureHere) = (Environment.TickCount64, ClientState.TerritoryType, Around(Data, ClientState.TerritoryType, player.CurrentWorld.RowId));
        var (area, furniture) = furnitureHere;
        return [.. (config.Spots ??= []).Where(s => s.Area == area).Select(s => (s.Name, At: new Vector3(s.X, s.Y, s.Z), Yours: true)).Concat(furniture.Select(f => (f.Name, f.At, Yours: false)))
            .Where(t => Vector3.Distance(t.At, player.Position) < (t.Yours ? 80f : 25f)).OrderByDescending(t => t.Yours).ThenBy(t => Vector3.Distance(t.At, player.Position) + MathF.Abs(t.At.Y - player.Position.Y) * 3f)];
    }

    /// <summary>Which house this is, and the furniture in it or in the yard.</summary>
    private static (string Area, List<(string Name, Vector3 At)> Furniture) Around(IDataManager data, uint zone, uint server)
    {
        var found = new List<(string, Vector3)>();
        var area = $"{zone}";
        var homes = FFXIVClientStructs.FFXIV.Client.Game.HousingManager.Instance();
        if (homes == null || homes->CurrentTerritory == null) return (area, found);
        FFXIVClientStructs.FFXIV.Client.Game.HousingFurnitureManager* all = null;
        var inside = (nint)homes->CurrentTerritory == (nint)homes->IndoorTerritory;
        if (inside)
        {
            all = &homes->IndoorTerritory->FurnitureManager;
            area = $"house {homes->IndoorTerritory->HouseId.Id:X}";
        }
        else if ((nint)homes->CurrentTerritory == (nint)homes->OutdoorTerritory)
        {
            all = &homes->OutdoorTerritory->FurnitureManager;
            area = $"{zone} ward {homes->GetCurrentWard()} on {server}";
        }
        if (all == null) return (area, found);
        foreach (var one in all->FurnitureVector)
        {
            var piece = one.Value;
            if (piece == null || piece->Id == 0) continue;
            var id = piece->Id & 0xFFFF;
            var item = inside
                ? data.GetExcelSheet<Lumina.Excel.Sheets.HousingFurniture>().TryGetRow(0x30000 | id, out var indoors) ? indoors.Item.ValueNullable : null
                : data.GetExcelSheet<Lumina.Excel.Sheets.HousingYardObject>().TryGetRow(0x20000 | id, out var outdoors) ? outdoors.Item.ValueNullable : null;
            if (item?.Name.ExtractText() is { Length: > 0 } name) found.Add((name, new Vector3(piece->Position.X, piece->Position.Y, piece->Position.Z)));
        }
        return (area, found);
    }

    private string DescribeThings(IGameObject player)
    {
        // One of each is enough. There can be hundreds.
        var all = Things().DistinctBy(t => t.Name.ToLowerInvariant()).ToList();
        if (all.Count == 0) return string.Empty;
        var near = all.Where(t => t.Yours).Concat(all.Where(t => !t.Yours && Places.Mentioned(t.Name, asking))).Concat(all.Where(t => !t.Yours && Vector3.Distance(t.At, player.Position) < 15f)).DistinctBy(t => t.Name).Take(32);
        return " Places and furniture around: " + string.Join("; ", near.Select(t =>
        {
            var d = t.At - player.Position;
            var side = Follower.WrapAngle(MathF.Atan2(d.X, d.Z) - player.Rotation) switch { > -0.6f and < 0.6f => "in front", >= 0.6f and < 2.4f => "left", <= -0.6f and > -2.4f => "right", _ => "behind" };
            return $"{t.Name} ({new Vector2(d.X, d.Z).Length():F0} m {side}{(d.Y > 2.5f ? ", upstairs" : d.Y < -2.5f ? ", downstairs" : "")}{(present ? $", {new Vector2(t.At.X - follower.Position.X, t.At.Z - follower.Position.Z).Length():F0} m from you" : "")})";
        })) + ".";
    }

    /// <summary>"Go in the cage": what that comes down to, or null if it's not about a place.</summary>
    /// <param name="unknown">What she was told to go to, if she has no idea what it is.</param>
    private Answer? ToPlace(string wording, out string unknown)
    {
        unknown = string.Empty;
        // The ones she has always known, like "sit on that seat", mean something else.
        if (Brain.Actions.Contains(wording.Trim(), StringComparer.OrdinalIgnoreCase) || wording.StartsWith("do ", StringComparison.OrdinalIgnoreCase) || Places.Read(wording) is not { } wants) return null;
        if (wants.How is Places.Name or Places.NameHers) return new Answer(string.Empty, Wish.Place, At: wants.Name, Worn: wants.How);
        if (People().Any(p => p.Name.TextValue.Split(' ').Append(p.Name.TextValue).Contains(wants.Name, StringComparer.OrdinalIgnoreCase))) return null;
        if (Places.Find(wants.Name, [.. Things().Select(t => t.Name)]) is { } name) return new Answer(string.Empty, Wish.Place, At: name, Worn: wants.How);
        // "Get on all fours" and the like aren't places.
        if (talk.Action(wording, reactions.Knows, reactions.Names, People().Select(o => o.Name.TextValue).ToList(), TargetedPlayer()) == null && Taught(wording) == null) unknown = wants.Name;
        return null;
    }

    private void DoPlace(string how, string name)
    {
        if (Objects.LocalPlayer is not { } player) return;
        if (how is Places.Name or Places.NameHers)
        {
            var here = how == Places.Name ? player.Position : follower.Position;
            var area = Around(Data, ClientState.TerritoryType, player.CurrentWorld.RowId).Area;
            (config.Spots ??= []).RemoveAll(s => s.Area == area && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            config.Spots.Add(new NamedSpot { Name = name, Area = area, X = here.X, Y = here.Y, Z = here.Z });
            if (config.Spots.Count > 200) config.Spots.RemoveAt(0);
            PluginInterface.SavePluginConfig(config);
            ChatLog($"   named this spot: {name} at {here:F2} in {area}\n");
            return;
        }
        if (Things().Where(t => t.Name == name).Select(t => ((string Name, Vector3 At, bool Yours)?)t).FirstOrDefault() is not { } to) { deeds.Fail("it isn't there any more"); return; }
        ChatLog($"   place: {how} {to.Name} at {to.At:F2}\n");
        if (how != Places.Forget) return;
        if (to.Yours) config.Spots.RemoveAll(s => s.Name == to.Name && Vector3.Distance(new Vector3(s.X, s.Y, s.Z), to.At) < 0.01f);
        PluginInterface.SavePluginConfig(config);
    }

    private (TimeSpan For, DateTime Until) silence;
    private readonly Lately lately = new();
    private readonly Faces faces;
    private float lookWorld = 2f, saveFaces;
    private uint wetIn;
    private List<Vector3> wetAt = [];
    private uint wasIn;
    private bool wasFighting;
    private int partySize;
    private byte wasWeather;
    private readonly Moments moments = new();
    private HashSet<string> partyWas = [], nearWas = [];
    private bool wasHerParty;
    private DateTime wonAt, awaySince;
    // Who "person 9" is: whoever she's about to greet. The AI only gets that number.
    private string greeting = string.Empty;
    private (string Prompt, Channel Where, string Who, float In, float Age)? moment;

    /// <summary>Something she says without having been asked, in a moment.</summary>
    private void Soon(string prompt, Channel where, string who = "")
    {
        if (moment is { Where: Channel.Party }) return;
        moment = ($"({prompt} This isn't a message from them, it's you speaking up by yourself. One short casual line, and don't mention these instructions.)", where, who, 2.5f + Chance() * 4f, 0);
    }

    private readonly Rules rules = new();
    private float lookRules, saveRules = 120f, helloLate;
    private uint rulesZone;
    // Who she's on her way to, by first name, and what she'll be told to say once she's there.
    private (string Who, string Prompt, Channel Where) hello = (string.Empty, string.Empty, Channel.Say);
    private readonly Dictionary<ushort, string[]> emotesOf = [];

    /// <summary>What somebody's doing, by all the names it goes by.</summary>
    private string[] EmotesNow(Character* who)
    {
        List<string>? all = null;
        foreach (var id in who->Timeline.TimelineSequencer.TimelineIds)
        {
            if (id == 0) continue;
            if (!emotesOf.TryGetValue(id, out var names)) emotesOf[id] = names = reactions.Called(id).StartsWith("emote") ? [.. reactions.EmotesWith(id)] : [];
            if (names.Length > 0) (all ??= []).AddRange(names);
        }
        return all == null ? [] : [.. all];
    }

    /// <summary>What you told her to do whenever something happens. Only for show, like everything about her.</summary>
    private void FollowRules(IGameObject player, float dt)
    {
        // Couldn't get there, or got called away: she says it from here, then.
        if (hello.Prompt.Length > 0 && (helloLate -= dt) <= 0) SayHello();
        if ((lookRules -= dt) > 0) return;
        lookRules = 0.5f;
        if (config.Rules is not { Count: > 0 } all) return;
        config.RulesSeen ??= [];
        if (rulesZone != ClientState.TerritoryType) { rulesZone = ClientState.TerritoryType; rules.Moved(); }
        var emotes = all.Any(r => r.When == Rule.Emotes);
        var here = new Dictionary<string, IGameObject>();
        var near = new List<Rules.Person>();
        foreach (var p in People())
        {
            if (Vector3.Distance(p.Position, player.Position) > 20f || ((Character*)p.Address)->Mode is CharacterModes.Mounted or CharacterModes.RidingPillion) continue;
            var key = FaceOf(p);
            here[key] = p;
            near.Add(new(key, p.Name.TextValue, p is ICharacter c && c.StatusFlags.HasFlag(Dalamud.Game.ClientState.Objects.Enums.StatusFlags.Friend), party.Any(m => m.Name == p.Name.TextValue), false,
                emotes ? EmotesNow((Character*)p.Address) : null, emotes && reactions.DanceOf((Character*)p.Address) != null, Vector3.Distance(p.Position, player.Position)));
        }
        if (emotes) near.Add(new("you", player.Name.TextValue, false, false, true, EmotesNow((Character*)player.Address), YourDance((Character*)player.Address) != null));
        var free = mind.Free && hello.Prompt.Length == 0 && !thinking && unread.Count == 0
                   && !Condition[ConditionFlag.InCombat] && !Condition[ConditionFlag.BoundByDuty];
        if ((saveRules -= 0.5f) <= 0) { saveRules = 120f; PluginInterface.SavePluginConfig(config); }
        if (rules.Update(all, near, config.RulesSeen, free, DateTime.UtcNow) is not { } now) return;
        PluginInterface.SavePluginConfig(config);
        var rule = now.Rule;
        var them = now.Key == "you" ? player : here.GetValueOrDefault(now.Key);
        var name = them?.Name.TextValue ?? now.Key.Split('@')[0];
        if (rule.When == Rule.Arrive)
        {
            // Said now, so not again as someone she happens to know.
            moments.Greets(now.Key, DateTime.Now);
            moments.Greets("near " + now.Key, DateTime.Now);
        }
        var about = now.Key == "you" ? "your owner" : "person 9";
        var happened = rule.When switch { Rule.Leave => $"{about} just left", Rule.Emotes => $"{about} is doing {(rule.Emote.Length > 0 ? $"the {rule.Emote} emote" : "a dance")}", _ => $"{about} is here{(rule.Hours >= 1 ? " again, after you haven't seen them in a while" : string.Empty)}" };
        ChatLog($"{DateTime.Now:HH:mm:ss}   a rule: {rule.Told()}\n");
        lately.Add($"something happened that you have a rule for, so you did what they told you: {rule.Told()}".Replace(rule.Who, now.Key == "you" ? rule.Who : "someone"));

        var steps = new List<Answer>();
        foreach (var does in rule.Does)
        {
            // Whoever left can't be hugged any more.
            var wording = rule.When == Rule.Leave ? System.Text.RegularExpressions.Regex.Replace(does, @"( at| to)? ?\{who\}", string.Empty) : does.Replace("{who}", now.Key == "you" ? "me" : name);
            if (Understand(wording) is { } more && more.All(MayRule)) steps.AddRange(more);
        }
        // Told to wait where she is, so no running off.
        if (mind.ToldToStay) steps = [.. steps.Where(s => s.Wish == Wish.Emote).Select(s => s with { At = string.Empty })];
        if (rule.Says.Length > 0)
        {
            var where = rule.Chat switch { "tell" => Channel.Tell, "party" when config.InParty => Channel.Party, _ => Channel.Say };
            hello = (now.Key == "you" ? string.Empty : name.Split(' ')[0], $"Your owner told you what to do when this happens: {happened}. {(steps.Count > 0 ? "You're doing it already. " : string.Empty)}Now say this, in your own words{(where == Channel.Tell ? string.Empty : $" and to {about}")}: {rule.Says}.{(now.Key == "you" ? string.Empty : " Write \"person 9\" for the name.")}", where);
            // On the way over she waits with that until she's there.
            helloLate = steps.Any(s => s.At.Length > 0) ? 25f : 0.8f;
        }
        if (steps.Count > 0) checks.Fine(Checks.Area.Rules);
        else if (rule.Does.Count > 0 && !mind.ToldToStay && rule.When != Rule.Leave) checks.Bad(Checks.Area.Rules, "rule not done", $"One of her rules came up, but she doesn't know how to do it: {string.Join(", ", rule.Does)}");
        if (steps.Count == 0) return;
        steps = WithModdedDance(steps, string.Join(' ', rule.Does));
        // Afterwards she goes on with what she was doing.
        deeds.Plan(steps.Select(Worded), more: true);
        mind.Obey(steps, Focus.Layer.Rule);
    }

    /// <summary>What she may do on her own by a rule: moves and emotes. Mods and clothes she only touches when you say so there and then.</summary>
    private static bool MayRule(Answer a) => a.Wish is Wish.Emote or Wish.Go or Wish.Sit or Wish.Jump or Wish.Spin or Wish.GetUp or Wish.Follow or Wish.Wait && !a.Missing;

    /// <summary>You're telling her about a rule: learns it, forgets it or lists them. True if that's what it was.</summary>
    private bool HearRule(string message)
    {
        var all = config.Rules ??= [];
        void Reply(string line, string why)
        {
            memory.Add(new Memory.Line(false, message, Place: Mark(answerIn)));
            brain.Said(line, why);
            ChatLog($"{DateTime.Now:HH:mm:ss} you: {message}\n   rules: {(all.Count == 0 ? "none" : string.Join(" / ", all.Select(r => r.Told())))}\n");
            Respond(new Answer(line), 0);
        }
        if (Rules.AsksForList(message) && !Rules.Maybe(message))
        {
            Reply(all.Count == 0 ? "you haven't given me any yet" : string.Join(". ", all.Take(8).Select(r => r.Told())), "They asked which rules you have, and you told them exactly.");
            return true;
        }
        if (Rules.Forget(message, all) is { Count: > 0 } gone)
        {
            all.RemoveAll(gone.Contains);
            PluginInterface.SavePluginConfig(config);
            Reply(gone.Count == 1 ? $"ok, forgot that one: {gone[0].Told()}" : $"ok, forgot {gone.Count} of them", "They told you to stop following a rule, so it's gone.");
            return true;
        }
        if (!Rules.Maybe(message)) return false;

        bool Take(string line)
        {
            // She has to know how, with a stand-in for whoever it is.
            bool Can(string does)
            {
                var people = People().Select(o => o.Name.TextValue).Append("Anna Bell").ToList();
                return talk.Everything(does.Replace("{who}", "Anna Bell"), reactions.Knows, people, TargetedPlayer(), out _) is { Count: > 0 } steps && steps.All(MayRule);
            }
            string? Known(string wanted) => new[] { wanted, System.Text.RegularExpressions.Regex.Replace(wanted.ToLowerInvariant(), "^the | emote$", string.Empty), wanted.ToLowerInvariant().TrimEnd('s') }.Select(w => w.ToLowerInvariant().Trim()).FirstOrDefault(reactions.Knows);
            if (Rules.Read(line, message, Can, Known, out var unclear) is not { } rule)
            {
                if (unclear.Length == 0) return false;
                Reply($"i don't know {unclear}, so i can't do that by myself", "They gave you a rule, but part of it isn't anything you can do.");
                return true;
            }
            all.RemoveAll(r => r.Who.Equals(rule.Who, StringComparison.OrdinalIgnoreCase) && r.When == rule.When && r.Emote == rule.Emote && r.Hours >= 1 == rule.Hours >= 1);
            all.Add(rule);
            if (all.Count > 40) all.RemoveAt(0);
            PluginInterface.SavePluginConfig(config);
            Reply($"ok got it, {rule.Told()}", "They gave you a rule to follow by yourself from now on, and you agreed.");
            return true;
        }

        if (Rules.Plain(message) is { } plain && Take(plain)) return true;
        if (!keys.Any) return false;
        var before = memory.Recent(6).LastOrDefault(l => !l.Hers && !l.Own)?.Text;
        var place = answerIn;
        var taking = brain.TakeApart(keys, message, before);
        taking.ContinueWith(t => later.Enqueue(() =>
        {
            if (!wanted) return;
            answerIn = place;
            var line = t.IsCompletedSuccessfully ? t.Result : null;
            ChatLog($"   is it a rule? {line ?? "no answer"}\n");
            // Something else after all: an ordinary message then.
            if (line == null || !Take(line)) { noRule = true; Hear(message, false, place == Channel.Party); }
        }));
        return true;
    }
    private bool noRule;

    private void SayHello()
    {
        var (who, prompt, where) = hello;
        hello = (string.Empty, string.Empty, Channel.Say);
        if (prompt.Length == 0) return;
        Soon(prompt, where, who);
        if (moment is { } now && now.Where == where) moment = now with { In = 0.3f };
    }

    // ---- Getting back to you ----

    private readonly Dictionary<Promise, DateTime> goneSince = [];
    private float lookPromised;
    // The one she's about to say. It only counts as kept once she's got round to it.
    private Promise? keeping;

    /// <summary>Writes down what she said she'd get back to you about.</summary>
    private void Promise(string message, Thought thought, bool byHerself)
    {
        // Only if you asked for it or she said so, or she'd write to you all the time.
        var asks = !byHerself && Promises.Asks(message);
        if (!asks && !Promises.Says(thought.Say!)) return;
        var all = config.Promised ??= [];
        var made = (thought.Later ?? []).Select(l => Promises.Read(l, byHerself ? thought.Say! : message, DateTime.Now)).OfType<Promise>().ToList();
        // She said yes, but didn't write it down.
        if (made.Count == 0 && asks) made.Add(Promises.From(message, DateTime.Now));
        foreach (var p in made)
        {
            Promises.Add(all, p);
            ChatLog($"   will get back to you {(p.Who.Length > 0 ? $"when {p.Who} {(p.Leaves ? "leaves" : "comes")}" : $"at {p.Due:HH:mm:ss}")}: {p.What}{(thought.Later is { Length: > 0 } ? string.Empty : " (worked out from what you said)")}\n");
        }
        if (made.Count > 0) PluginInterface.SavePluginConfig(config);
    }

    /// <summary>Looks whether it's time for something she promised, and then writes to you.</summary>
    private void KeepPromises(float dt)
    {
        if ((lookPromised -= dt) > 0) return;
        lookPromised = 1f;
        if (config.Promised is not { Count: > 0 } all) return;
        if (moment != null || thinking || unread.Count > 0 || !dressed || respawn || !keys.Any || Condition[ConditionFlag.InCombat]) return;
        if (Promises.Due(all, [.. People().Select(p => p.Name.TextValue)], DateTime.Now, goneSince) is not { } now) return;
        all.Remove(now);
        goneSince.Remove(now);
        PluginInterface.SavePluginConfig(config);
        ChatLog($"{DateTime.Now:HH:mm:ss}   gets back to you about: {now.What}\n");
        // Always in a whisper: it's between you two.
        Soon(names.Mask(Promises.Prompt(now, DateTime.Now)), Channel.Tell);
        keeping = now;
        if (moment is { } soon) moment = soon with { In = 0.5f };
    }

    private void SayMoment(float dt)
    {
        KeepPromises(dt);
        if (moment is not { } next) { keeping = null; return; }
        moment = next = next with { In = next.In - dt, Age = next.Age + dt };
        // Too late to still mention it.
        if (next.Age > 45f)
        {
            // A promise doesn't get lost over a fight or a loading screen.
            if (keeping is { } still && next.Prompt.Length > 0) { (config.Promised ??= []).Add(still); PluginInterface.SavePluginConfig(config); }
            (moment, keeping) = (null, null);
            return;
        }
        if (next.In > 0 || !dressed || respawn || thinking || unread.Count > 0 || Condition[ConditionFlag.InCombat]) return;
        moment = null;
        if (next.Where == Channel.Party && !config.InParty) return;
        if (next.Who.Length > 0 && Chance() < 0.7f)
            mind.Fancy([Chance() < 0.75f || !reactions.Knows("greeting") ? "wave" : "greeting"], People().FirstOrDefault(p => p.Name.TextValue.Split(' ')[0] == next.Who)?.GameObjectId ?? 0, Focus.Layer.Rule, "says hi");
        ChatLog($"{DateTime.Now:HH:mm:ss}   speaks up by herself: {(next.Prompt.Length > 0 ? next.Prompt : "says hi in the party")}\n");
        greeting = next.Who;
        // A hello in the party is just that: short and plain, with nothing for the AI to make up.
        if (!keys.Any || next.Prompt.Length == 0)
        {
            if (greeting.Length == 0) return;
            lately.Add("you said hi to someone you know");
            answerIn = next.Where;
            Say(moments.Plain(greeting), 0.5f, true);
            return;
        }
        answerIn = next.Where;
        errand = null;
        unread.Add((next.Prompt, answerIn, null, true));
        Think();
    }

    /// <summary>People she knows, places, you coming back: worth saying something about, sometimes.</summary>
    private void NoticeMoments(IGameObject player)
    {
        var now = DateTime.Now;
        // The party: hello to those she's met before. New ones only when they join while she's already in it.
        var others = party.Where(m => m.Name != player.Name.TextValue).Select(m => (m.Name, Key: $"{m.Name}@{m.World}")).ToList();
        if (config.InParty)
        {
            var fresh = others.Where(m => (!wasHerParty || !partyWas.Contains(m.Key)) && faces.Knows(m.Key, now).Length > 0 && moments.Greets(m.Key, now)).Take(3).ToList();
            if (fresh.Count > 0) PluginInterface.SavePluginConfig(config);
            if (fresh.Count > 0)
                moment = (string.Empty, Channel.Party, Moments.Names([.. fresh.Select(f => f.Name.Split(' ')[0])]), 2.5f + Chance() * 4f, 0);
        }
        wasHerParty = config.InParty;
        partyWas = [.. others.Select(m => m.Key)];

        var near = People().Where(p => Vector3.Distance(p.Position, player.Position) < 20f).ToDictionary(FaceOf, p => p);
        foreach (var (key, p) in near)
            if (!nearWas.Contains(key) && !partyWas.Contains(key) && faces.Knows(key, now).Contains("last ") && moments.Greets("near " + key, now) && moments.Remarks(IsClose(p) ? 0.8 : 0.3, now))
            {
                PluginInterface.SavePluginConfig(config);
                Soon($"You just noticed someone you know nearby: person 9. {char.ToUpper(faces.Knows(key, now)[0])}{faces.Knows(key, now)[1..]}. Point them out to your owner. Write \"person 9\" for the name.", Channel.Tell, CalledHere(p));
                remarked = (p.GameObjectId, Environment.TickCount64);
                break;
            }
        nearWas = [.. near.Keys];

        if (player is ICharacter { OnlineStatus.RowId: 17 }) { if (awaySince == default) awaySince = now; }
        else if (awaySince != default)
        {
            var away = now - awaySince;
            awaySince = default;
            if (away.TotalMinutes > 6 && moments.Remarks(0.8, now)) Soon($"They were away from the keyboard for {Math.Round(away.TotalMinutes)} minutes and are back just now. Say something about that.", Channel.Tell);
        }
    }

    /// <summary>Keeps track of what goes on, so she has more to go by than this very moment.</summary>
    private void WatchWorld(IGameObject player, float dt)
    {
        SayMoment(dt);
        FollowRules(player, dt);
        if ((lookWorld -= dt) > 0) return;
        lookWorld = 5f;
        // Ponds and pools get moved around too, but not often.
        var wet = Things().Where(t => !t.Yours && Places.Water(t.Name)).Select(t => t.At).Take(12).ToList();
        if (ClientState.TerritoryType != wetIn || !wet.SequenceEqual(wetAt))
        {
            (wetIn, wetAt) = (ClientState.TerritoryType, wet);
            ChatLog($"   water around here: {world.Waters(wet)} of {wet.Count}\n");
        }
        if (ClientState.TerritoryType != wasIn)
        {
            if (wasIn != 0)
            {
                lately.Add($"you two came to {PlaceName()}");
                reasons.Happened();
                (circleSeen, lookCircle) = (false, 3f);
                gone.Clear();
                if (!Condition[ConditionFlag.BoundByDuty] && moments.Remarks(0.2, DateTime.Now)) Soon($"You two just came to {PlaceName()}. Say something about being here: what you think of it, what you'd like to do here, or what it reminds you of.", Channel.Tell);
            }
            wasIn = ClientState.TerritoryType;
            wasWeather = 0;
        }
        var fighting = Condition[ConditionFlag.InCombat];
        if (wasFighting && !fighting) lately.Add("they finished a fight");
        wasFighting = fighting;
        if (party.Count != partySize)
        {
            if (party.Count > partySize && party.Count > 1) lately.Add("someone joined their party");
            else if (party.Count < partySize) lately.Add("someone left their party");
            partySize = party.Count;
        }
        var weather = Weather();
        if (wasWeather != 0 && weather.Id != 0 && weather.Id != wasWeather) {
            lately.Add($"the weather changed to {weather.Name}");
            if (moments.Remarks(0.12, DateTime.Now)) Soon($"The weather just changed to {weather.Name}. Make a small remark about it.", Channel.Tell);
        }
        if (weather.Id != 0) wasWeather = weather.Id;
        NoticeMoments(player);
        foreach (var p in People())
            if (Vector3.Distance(p.Position, player.Position) < 15f)
                faces.See(FaceOf(p), IsClose(p), 5 / 60.0, DateTime.Now);
        faces.See($"place:{PlaceName()}", true, 5 / 60.0, DateTime.Now);
        if ((saveFaces -= 5f) <= 0) { saveFaces = 120f; faces.Save(); }
    }

    private static string FaceOf(IGameObject p) => p is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter who ? $"{p.Name.TextValue}@{who.HomeWorld.RowId}" : p.Name.TextValue;

    private bool IsClose(IGameObject p) => party.Any(m => m.Name == p.Name.TextValue) || p is ICharacter c && c.StatusFlags.HasFlag(Dalamud.Game.ClientState.Objects.Enums.StatusFlags.Friend);

    private static string PlaceName()
    {
        var zone = Data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().TryGetRow(ClientState.TerritoryType, out var row) ? row.PlaceName.ValueNullable?.Name.ExtractText() : null;
        return string.IsNullOrEmpty(zone) ? "Eorzea" : zone;
    }

    private static (byte Id, string Name) Weather()
    {
        try
        {
            var manager = FFXIVClientStructs.FFXIV.Client.Game.WeatherManager.Instance();
            var id = manager == null ? (byte)0 : manager->GetCurrentWeather();
            return (id, id != 0 && Data.GetExcelSheet<Lumina.Excel.Sheets.Weather>().TryGetRow(id, out var row) ? row.Name.ExtractText().ToLowerInvariant() : string.Empty);
        }
        catch (Exception e) { Log.Debug(e, "No weather."); return default; }
    }

    /// <summary>The world she's standing in: which corner of it, what time it is there, the weather, and how busy it is.</summary>
    private string DescribeWorld(IGameObject player)
    {
        var text = new System.Text.StringBuilder();
        try
        {
            var info = FFXIVClientStructs.FFXIV.Client.Game.UI.TerritoryInfo.Instance();
            var spots = info == null ? [] : new[] { info->SubAreaPlaceNameId, info->AreaPlaceNameId }.Where(i => i != 0)
                .Select(i => Data.GetExcelSheet<Lumina.Excel.Sheets.PlaceName>().TryGetRow(i, out var n) ? n.Name.ExtractText() : string.Empty).Where(n => n.Length > 0 && n != PlaceName()).Distinct().ToArray();
            if (spots.Length > 0) text.Append($" More exactly, it's {string.Join(", in ", spots)}.");
            var game = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
            if (game != null)
            {
                var hour = (int)(game->ClientTime.EorzeaTime / 3600 % 24);
                text.Append($" In this world it's {hour switch { < 5 => "the middle of the night", < 8 => "early morning", < 12 => "morning", < 14 => "around noon", < 17 => "afternoon", < 20 => "evening", _ => "night" }}, {hour}:00");
                if (Weather().Name is { Length: > 0 } sky) text.Append($", and the weather is {sky}");
                text.Append('.');
            }
        }
        catch (Exception e) { Log.Debug(e, "Couldn't describe the surroundings."); }
        var all = Objects.Count(o => o.ObjectKind == ObjectKind.Pc && o.ObjectIndex < 200) - 1;
        text.Append(all <= 0 ? " Nobody else is around at all." : all < 8 ? $" It's quiet here, with {all} other player{(all == 1 ? "" : "s")} around." : all < 30 ? $" About {all} other players are around." : $" It's crowded, {all} players or more.");
        var npcs = Objects.Where(o => o.ObjectKind == ObjectKind.EventNpc && Vector3.Distance(o.Position, player.Position) < 12f && o.Name.TextValue.Length > 0).OrderBy(o => Vector3.Distance(o.Position, player.Position)).Select(o => o.Name.TextValue).Distinct().Take(5).ToArray();
        if (npcs.Length > 0) text.Append($" Locals close by, who work here and aren't players: {string.Join(", ", npcs)}. None of the players below has one of these names.");
        if (player is ICharacter me)
        {
            text.Append($" They're a level {me.Level} {JobName((int)me.ClassJob.RowId).ToLowerInvariant()}, and right now they're {WhatDoing(me)}.");
            if (Targets.Target is IBattleNpc { BattleNpcKind: Dalamud.Game.ClientState.Objects.Enums.BattleNpcSubKind.Combatant } foe && foe.MaxHp > 0) text.Append($" They're {(Condition[ConditionFlag.InCombat] ? "fighting" : "looking at")} {foe.Name.TextValue}, at {foe.CurrentHp * 100.0 / foe.MaxHp:F0}% health.");
        }
        text.Append(SeenOfYou());
        text.Append(Taste.Of(spawnedName, PlaceName(), faces.DaysWith($"place:{PlaceName()}")));
        text.Append(lately.Told());
        text.Append(Mood.Told(spawnedName, DateTime.Now, DateTime.UtcNow - silence.Until < TimeSpan.FromMinutes(5) ? silence.For : TimeSpan.Zero, DateTime.UtcNow - wonAt < TimeSpan.FromMinutes(10)));
        return text.ToString();
    }

    /// <summary>What somebody's up to, as anyone could see.</summary>
    private string WhatDoing(ICharacter who)
    {
        var chara = (Character*)who.Address;
        if (who.IsDead) return "knocked out on the ground";
        if (who.OnlineStatus.RowId == 17) return "away from the keyboard";
        if (who.ObjectIndex == 0 && reactions.DanceOf(chara) is not null && YourDance(chara) == null)
            return dancedAs.Mod.Length > 0 ? $"doing the animation of the mod \"{dancedAs.Mod}\", which isn't a dance" : "doing an animation";
        if (reactions.DanceOf(chara) is { } dance) return $"dancing ({dance})";
        foreach (var id in chara->Timeline.TimelineSequencer.TimelineIds)
            if (id != 0 && reactions.Called(id).StartsWith("emote") && reactions.EmotesWith(id).FirstOrDefault(e => e is not ("change pose" or "sit" or "sit on ground" or "stand up")) is { } emote) return $"doing the {emote} emote";
        return chara->Mode switch
        {
            CharacterModes.Mounted or CharacterModes.RidingPillion => "riding a mount",
            CharacterModes.Crafting => "crafting something",
            CharacterModes.Gathering => "gathering",
            CharacterModes.Performance => "playing music",
            CharacterModes.InPositionLoop => "sitting or lying down",
            _ when who.StatusFlags.HasFlag(Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) => "fighting",
            _ when who.StatusFlags.HasFlag(Dalamud.Game.ClientState.Objects.Enums.StatusFlags.WeaponOut) => "standing with their weapon out",
            _ => "standing around",
        };
    }

    /// <summary>How close somebody is to you two.</summary>
    private Tie TieOf(IGameObject p)
        => party.Any(m => m.Name == p.Name.TextValue) ? Tie.Party : p is ICharacter c && c.StatusFlags.HasFlag(Dalamud.Game.ClientState.Objects.Enums.StatusFlags.Friend) ? Tie.Friend : faces.Knows(FaceOf(p), DateTime.Now).Length > 0 ? Tie.Known : Tie.Stranger;

    private readonly Dictionary<ulong, float> gone = [];
    private bool circleSeen;
    private float lookCircle;

    /// <summary>Keeps up with who's with you: whoever you know that turns up, or leaves.</summary>
    private void KeepCircle(IGameObject player, float dt)
    {
        foreach (var id in gone.Keys.ToList()) gone[id] += dt;
        if ((lookCircle -= dt) > 0) return;
        lookCircle = 1f;
        foreach (var p in People().Where(p => Vector3.Distance(p.Position, player.Position) < 18f))
        {
            var tie = TieOf(p);
            if (tie == Tie.Stranger) continue;
            // Around the corner for a minute isn't turning up again.
            if ((!gone.TryGetValue(p.GameObjectId, out var away) || away > 180f) && circleSeen)
            {
                reasons.Arrived(p.GameObjectId, tie);
                if (tie >= Tie.Friend) lately.Add($"{names.Keep(p.Name.TextValue)}, a friend of theirs, turned up");
            }
            gone[p.GameObjectId] = 0;
        }
        circleSeen = true;
    }

    /// <summary>Who you're together with, in a sentence.</summary>
    private string Company(List<IGameObject> near)
    {
        var with = near.Select((p, i) => (P: p, I: i + 1)).Where(x => TieOf(x.P) >= Tie.Friend).Select(x => $"person {x.I}").ToList();
        var strangers = near.Count(p => TieOf(p) == Tie.Stranger);
        return (with.Count == 0 ? " None of their friends are here, it's just the two of you." : $" The ones who belong with you two are {string.Join(", ", with)}: friends or party members. Be as warm and cheeky with them as with friends.")
            + (strangers > 0 ? " Strangers just happen to be here. Leave them alone unless your owner brings them up, and don't act like you know them." : string.Empty);
    }

    /// <summary>Where she's standing herself, and what's around her from there. Everything else is told from where you are, and she'd take that for her own place.</summary>
    private string WhereSheIs(IGameObject player)
    {
        if (!present) return string.Empty;
        var d = follower.Position - player.Position;
        var away = new Vector2(d.X, d.Z).Length();
        var side = Follower.WrapAngle(MathF.Atan2(d.X, d.Z) - player.Rotation) switch { > -0.6f and < 0.6f => "in front of", >= 0.6f and < 2.4f => "to the left of", <= -0.6f and > -2.4f => "to the right of", _ => "behind" };
        var all = People().Append(player).ToList();
        var toward = follower.InChair ? null : all.Where(p => Vector3.Distance(p.Position, follower.Position) is > 0.2f and < 8f)
            .Select(p => (Who: p, Off: MathF.Abs(Follower.WrapAngle(MathF.Atan2(p.Position.X - follower.Position.X, p.Position.Z - follower.Position.Z) - follower.Rotation)))).Where(p => p.Off < 0.5f).OrderBy(p => p.Off + Vector3.Distance(p.Who.Position, follower.Position) * 0.05f).Select(p => p.Who).FirstOrDefault();
        var number = toward == null || toward == player ? -1 : People().Where(p => Vector3.Distance(p.Position, player.Position) < 25f).Take(8).Select(p => p.GameObjectId).ToList().IndexOf(toward.GameObjectId);
        var faces = toward == null ? "You're not turned to anyone in particular." : toward == player ? "You're turned towards them." : number >= 0 ? $"You're turned towards person {number + 1}, not towards them." : "You're turned towards somebody else, not towards them.";
        var close = all.Select(p => Vector3.Distance(p.Position, follower.Position)).ToList();
        var tight = close.Count(c => c < 1.5f);
        // How the group stands, and where in it she is.
        var group = around.Where(p => p.You || p.Tie >= Tie.Friend && Vector3.Distance(p.At, player.Position) < 6f).Select(p => new Dancer(p.At, p.Facing)).ToList();
        var shape = string.Empty;
        if (group.Count >= 3 && DanceSpot.Middle(group) is { } middle)
        {
            DanceSpot.Find(group, follower.Position, out _, out var how, out _);
            var from = Vector3.Distance(middle, follower.Position);
            var reach = group.Max(g => Vector3.Distance(g.At, middle));
            shape = $" They and {group.Count - 1} friends stand {(how switch { DanceSpot.Shape.Circle => "in a circle", DanceSpot.Shape.Line => "in a line", _ => "together in a group" })}, and you're {(from < MathF.Max(0.7f, reach * 0.45f) ? "in the middle of it" : from < reach + 0.7f ? "one of them" : $"outside of it, {from - reach:F0} m away from the nearest of them")}.";
        }
        var minds = Targets.Target?.Address == actor.Address ? " They have you targeted, so they're looking at you." : string.Empty;
        return $" Where you're standing: {(away < 1f ? "right next to" : $"{away:F0} m {side}")} them{(world.Wet(follower.Position) ? ", in the water" : string.Empty)}. {faces}{shape} {(tight == 0 ? $"There's plenty of room around you, the closest person is {close.Min():F0} m away" : tight < 3 ? "There's enough room around you" : $"It's tight around you, {tight} people within arm's reach")}.{minds}";
    }

    /// <summary>Which side of her something is on.</summary>
    private string HerSide(Vector3 at) => Follower.WrapAngle(MathF.Atan2(at.X - follower.Position.X, at.Z - follower.Position.Z) - follower.Rotation) switch { > -0.6f and < 0.6f => "in front of you", >= 0.6f and < 2.4f => "on your left", <= -0.6f and > -2.4f => "on your right", _ => "behind you" };


    private string DescribePeople(IGameObject player)
    {
        var near = People().Where(p => Vector3.Distance(p.Position, player.Position) < 25f).Take(8).ToList();
        seen = near.Select(p => p.Name.TextValue).ToList();
        if (near.Count == 0) return " No other players are close by.";
        var target = Targeted();
        // A name in her notes is one you told her, so she can tell that it's them.
        var told = memory.Notes.SelectMany(n => System.Text.RegularExpressions.Regex.Matches(this.names.Mask(n), @"[\p{L}'-]{3,}").Select(m => m.Value)).ToHashSet();
        return " Other players close by: " + string.Join("; ", near.Select((p, i) =>
        {
            var d = p.Position - player.Position;
            var side = Follower.WrapAngle(MathF.Atan2(d.X, d.Z) - player.Rotation) switch { > -0.6f and < 0.6f => "in front of", >= 0.6f and < 2.4f => "to the left of", <= -0.6f and > -2.4f => "to the right of", _ => "behind" };
            // Somebody she has a number for goes by that. The name itself is taken out before it leaves this PC.
            var called = this.names.Has(p.Name.TextValue) ? p.Name.TextValue : string.Join(" ", p.Name.TextValue.Split(' ').Where(n => typed.Contains(n) || told.Contains(n)));
            return $"person {i + 1}{(called.Length > 0 ? $" ({called})" : "")}{(p.GameObjectId == remarked.Who && Environment.TickCount64 - remarked.At < 900000 ? ", the one you two were just talking about," : "")}{(party.Any(m => m.Name == p.Name.TextValue) ? ", in their party," : p is ICharacter pal && pal.StatusFlags.HasFlag(Dalamud.Game.ClientState.Objects.Enums.StatusFlags.Friend) ? ", a friend of theirs," : TieOf(p) == Tie.Stranger ? ", a stranger," : "")} is {MathF.Max(1f, MathF.Round(d.Length())):F0} m {side} them{(p.Name.TextValue == target ? ", and is their target" : "")}{(present ? $", {MathF.Max(1f, MathF.Round(Vector3.Distance(p.Position, follower.Position))):F0} m from you, {HerSide(p.Position)}" : "")}{(p is ICharacter busy ? $", {WhatDoing(busy)}{(busy.TargetObjectId == player.GameObjectId ? ", looking at them" : "")}" : "")}{(faces.Knows(FaceOf(p), DateTime.Now) is { Length: > 0 } knows ? $", {knows}" : "")}{(d.Length() < 12f && sight.Describe((Character*)p.Address) is { } looks ? $" [{looks}]" : "")}";
        })) + "." + (remarked.Who != 0 && Environment.TickCount64 - remarked.At < 900000 && near.All(p => p.GameObjectId != remarked.Who) ? " The one you two were just talking about isn't close by any more, so it's none of these and nobody who lives here." : string.Empty) + Company(near);
    }

    /// <summary>Turns "person 1" back into a name, here on this PC.</summary>
    /// <summary>A nickname of hers at the start or the end of a message counts as calling her.</summary>
    private string HerName(string text)
    {
        foreach (var n in Sheet.Names(config.Self?.Her).Where(n => n.Length > 1).OrderByDescending(n => n.Length))
        {
            var called = System.Text.RegularExpressions.Regex.Replace(text, $@"^(\W*(?:(?:hey|hi|ok|okay) )?){System.Text.RegularExpressions.Regex.Escape(n)}(?=[\s,:!.-]|$)|(?<=[\s,]){System.Text.RegularExpressions.Regex.Escape(n)}(?=[.!?]*$)", m => m.Groups[1].Value + spawnedName.Split(' ')[0], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (called != text) return called;
        }
        return text;
    }

    /// <summary>What she calls somebody when it's only you who hears it: friends by their first name, and strangers by all of it, so you can find them.</summary>
    private string CalledHere(IGameObject who) => TieOf(who) >= Tie.Friend ? who.Name.TextValue.Split(' ')[0] : who.Name.TextValue;

    private string WithNames(string text, bool firstOnly, bool whole = false) => System.Text.RegularExpressions.Regex.Replace(text, @"\bperson (\d)\b", m =>
    {
        var i = m.Groups[1].Value[0] - '1';
        if (i == 8 && greeting.Length > 0) return greeting;
        return i < 0 || i >= seen.Count ? "them" : firstOnly && !(whole && People().FirstOrDefault(p => p.Name.TextValue == seen[i]) is { } one && TieOf(one) < Tie.Friend) ? seen[i].Split(' ')[0] : seen[i];
    }, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    // What she wanted to do, but isn't an action.
    private List<string> unknownToHer = [];

    /// <summary>She put down something she can't do as such. The AI gets one more go at it, with only the list to choose from, and she does that after the rest.</summary>
    private void Mend(string message, List<string> wrong, string known)
    {
        var what = string.Join("; ", wrong);
        brain.Mend(keys, message, what, known).ContinueWith(t => later.Enqueue(() =>
        {
            if (!wanted || !present) return;
            var people = People().Select(o => o.Name.TextValue).ToList();
            var steps = (t.IsCompletedSuccessfully ? t.Result ?? string.Empty : string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => WayBack.Returns(part) ? new Answer(string.Empty, Wish.Back) : talk.Action(WithNames(part, false), reactions.Knows, reactions.Names, people, TargetedPlayer())).OfType<Answer>().Where(a => !a.Missing && a.Wish != Wish.None).Take(5).ToList();
            ChatLog($"{DateTime.Now:HH:mm:ss}   \"{what}\" isn't an action, so instead: {(steps.Count == 0 ? "nothing" : t.Result)}\n");
            if (steps.Count == 0) { deeds.Never(what, "you don't know how to do that"); return; }
            deeds.Plan(steps.Select(Worded), more: true);
            mind.Obey(steps, Focus.Layer.Order, DanceTalk(message), more: true);
        }));
    }

    /// <summary>A step in words. Names she hasn't heard from you stay here.</summary>
    private string Worded(Answer a) => Deeds.Word(a, who => People().Any(p => p.Name.TextValue == who) ? names.Keep(who) : string.Join(' ', who.Split(' ').Where(typed.Contains)) is { Length: > 0 } heard ? heard : "someone");

    private (long At, float? Up) stance;

    /// <summary>The game says she's standing, but on the screen she's down low, since a mod changes how she stands. Then it's how upright she is, otherwise null.</summary>
    private float? Low()
    {
        if (!present || !actor.Settled || !follower.Standing || follower.UsingSeat || reactions.Busy || reactions.Held != null) return null;
        if (Environment.TickCount64 - stance.At > 300) stance = (Environment.TickCount64, CompanionActor.Upright(actor.Live));
        return stance.Up is < 0.72f ? stance.Up : null;
    }

    /// <summary>The mods she was told to turn on that change how she stands.</summary>
    private List<ModChoice> StandsBy() => [.. mods.TurnedOn(spawnedName).Where(m => mods.Animations(m.Folder, null)?.Keys.Any(k => k is "resident/idle" or "normal/idle") == true)];

    /// <summary>Told to get up, she has to be up on the screen as well. A mod that keeps her down goes off then.</summary>
    private void ReallyUp()
    {
        if (Low() is not { } low) return;
        // The next thing she's told may be just that.
        if (deeds.All.Any(d => d.How == Deeds.How.Waiting && d.What.Contains("mod", StringComparison.Ordinal))) return;
        idles.Hold = null;
        var by = StandsBy();
        ChatLog($"   still down ({low:F2} upright), by {(by.Count == 0 ? "no mod she turned on" : string.Join(", ", by.Select(m => m.Name)))}\n");
        if (by.Count == 0) { deeds.Fail("a mod that's on for you keeps you down low, and it isn't one you turned on yourself"); return; }
        foreach (var m in by) SwitchMod(new Answer(string.Empty, Wish.ModOff, Emote: m.Name));
    }

    /// <summary>She begins with something she was told, or that a rule says. What comes with it is seen to here: a new pose ends the old one, and she can't walk off with a pillory.</summary>
    private void Began(Answer step)
    {
        deeds.Start(Worded(step));
        carried++;
        // Only moving about while she dances on keeps what belongs to the dance.
        if ((step.Wish is Wish.GetUp or Wish.Follow or Wish.Wander || step.Wish is Wish.Go or Wish.Place && step.Worn is not (Places.Look or Places.Name or Places.NameHers or Places.Forget) && !(mind.Dancing && mind.Partying))) UndoMod(s => s.Prop);
        if (step.Wish == Wish.GetUp && mind.Applying == Focus.Layer.Order) soon.Add((follower.Standing && Low() != null ? 0.1f : 2.5f, ReallyUp));
        if (step.Wish is Wish.Go or Wish.Sit or Wish.GetUp or Wish.Follow or Wish.Jump or Wish.Spin or Wish.Seat or Wish.Wander or Wish.NextPose or Wish.Place or Wish.Floor || step is { Wish: Wish.Emote, At.Length: 0 } && reactions.Lasts(step.Emote))
            posedBy = string.Empty;
        // Kneeling lasts until she's asked for something else to do with her legs.
        if (step.Kneel) idles.Hold = (true, KneelPose);
        // "Get up" is up and about, whatever pose she was in.
        else if (step.Wish == Wish.GetUp && (heldBy.Length > 0 || Low() != null)) { idles.Hold = null; heldBy = string.Empty; }
        else if (step.Wish is Wish.Go or Wish.Sit or Wish.GetUp or Wish.Follow or Wish.Jump or Wish.Spin or Wish.Seat or Wish.Wander or Wish.Floor && idles.Hold is not { Seated: false }) idles.Hold = null;
        // Your word, written down apart from what she makes of it, so the two can be compared.
        if (mind.Applying == Focus.Layer.Order || mind.Applying == Focus.Layer.Rule && step.Wish == Wish.Wait)
            askedToStay = step.Wish switch
            {
                Wish.Wait or Wish.Sit or Wish.Seat or Wish.Back => Worded(step),
                Wish.Go when step.At.Length > 0 || step.Sit => Worded(step),
                Wish.Place when step.Worn is not (Places.Look or Places.Name or Places.NameHers or Places.Forget) => "go to a place",
                Wish.Go or Wish.Follow or Wish.GetUp or Wish.Wander or Wish.Floor => string.Empty,
                _ => askedToStay,
            };
        // Told to stay for good, or only until you go.
        if (mind.Applying == Focus.Layer.Order) askedFirm = step.Wish is Wish.Wait or Wish.Place || askedFirm && askedToStay.Length > 0 && step.Wish is not (Wish.Go or Wish.Sit or Wish.Seat or Wish.Back);
        if (mind.Applying == Focus.Layer.Order) HopeItShows(step);
    }

    private static bool DanceTalk(string message) => System.Text.RegularExpressions.Regex.IsMatch(Roleplay.Spoken(message), @"\bdanc", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private int asked;
    private readonly HashSet<string> warned = [];
    private string? emoteNames;
    private string lastDone = string.Empty;

    private int modTalk;

    /// <summary>Her look at your list of mods, when it's about those or was a moment ago.</summary>
    private string ModsForHer(string message)
    {
        if (!present) return string.Empty;
        var all = mods.Listing(actor.ObjectIndex);
        if (Mods.Concerns(message, all)) modTalk = 3;
        return modTalk-- > 0 ? Mods.List(all, message, changes: m => Mods.Changes(mods.Changed(m.Folder, m.Name), sight.Wearables.ContainsKey)) : string.Empty;
    }

    /// <summary>Asks the AI about everything you've sent since she last answered.</summary>
    /// <param name="again">What to ask once more, after Google refused it the first time.</param>
    private void Think(string? again = null)
    {
        if (Objects.LocalPlayer is not { } player) return;
        // One conversation at a time: everything from the place that's first, and only that.
        var batch = unread.Count > 0 && again == null ? unread.Where(u => u.Where == unread[0].Where && u.Felt == unread[0].Felt).ToList() : [];
        if (batch.Count > 0)
        {
            unread.RemoveAll(batch.Contains);
            (answerIn, errand, felt) = (batch[0].Where, batch.LastOrDefault(u => u.Errand != null).Errand, batch[0].Felt);
        }
        var message = again ?? string.Join("\n", batch.Select(u => u.Text));
        thinking = true;
        var (onlyFelt, onlyTalk) = (felt, alreadyDoing);
        felt = alreadyDoing = false;
        if (again == null) { var sc = Scenes(answerIn); sc.Mode = config.RpMode; room = sc.Room(message, onlyFelt); }
        // What you do yourself between asterisks isn't an order.
        // Nor is what she's to tell you to do.
        var order = Demands.ForHer(Roleplay.Spoken(message));
        asking = message;
        var turn = ++asked;
        // Where this answer belongs, even if you say something somewhere else before it's there.
        var (task, place) = (errand, answerIn);
        var started = DateTime.UtcNow;
        foreach (System.Text.RegularExpressions.Match word in System.Text.RegularExpressions.Regex.Matches(message, @"[\p{L}'-]{2,}")) if (!unsayable.Contains(word.Value)) typed.Add(word.Value.EndsWith("'s") ? word.Value[..^2] : word.Value);
        brain.Open = config.Open;
        brain.CasualTyping = config.CasualTyping;
        brain.RpMode = config.RpMode;
        brain.SimpleJson = config.SimpleJson;
        brain.Self = config.Self ??= new();
        brain.Lead = config.Lead;
        brain.Learned = config.Learned ??= [];
        brain.Attitude = config.Attitude ??= string.Empty;
        var listed = again == null && !onlyFelt ? ModsForHer(message) : string.Empty;
        var (scene, owner, wide, level) = (Scene() + listed, player.Name.TextValue.Split(' ')[0], room, config.Bratty);
        this.names.Heard(typed);
        // Only those standing close enough to be listed have a number, and 9 is whoever she's speaking up about.
        brain.People = [.. Enumerable.Range(0, 9).Select(i => i == 8 ? greeting.Length > 0 ? People().Select(p => p.Name.TextValue).FirstOrDefault(n => n == greeting || n.Split(' ')[0] == greeting) ?? string.Empty : string.Empty : i < seen.Count ? seen[i] : string.Empty)];
        var known = emoteNames ??= string.Join(", ", reactions.Names.Where(n => !n.StartsWith("change pose") && n is not ("sit" or "sit on ground" or "stand up" or "draw weapon" or "sheathe weapon")));
        // Only when you ask what somebody said, and only what fits that. Names you haven't used yourself stay here.
        var lookUp = !onlyFelt && errand == null && Archive.Asks(Demands.ForHer(message));
        var names = typed.Concat(memory.Notes.SelectMany(n => System.Text.RegularExpressions.Regex.Matches(this.names.Mask(n), @"[\p{L}'-]{3,}").Select(m => m.Value))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var you0 = player.Name.TextValue;
        string Called(string who) => who.Contains(you0) ? owner : string.Join(' ', System.Text.RegularExpressions.Regex.Matches(who, @"[\p{L}'-]{2,}").Select(m => m.Value).Where(names.Contains)) is { Length: > 0 } known0 ? known0 : "someone";
        // Looking through years of memories shouldn't hold up the game.
        var ask = System.Threading.Tasks.Task.Run(() => lookUp ? brain.AskAbout(archive, Called, found => later.Enqueue(() => ChatLog(found)), keys, spawnedName, owner, scene, level, message, known, wide, Mark(place))
            : brain.Ask(keys, spawnedName, owner, scene, level, message, room: wide, emotes: known, place: Mark(place)));
        // The answer arrives on another thread, so it's handed back to the game's own.
        var asked0 = $"{DateTime.Now:HH:mm:ss} you: {message}{(room > 0 ? $" (roleplay, up to {room})" : string.Empty)}\n   told her: {Scene()}{(listed.Length > 0 ? $" [and her list of mods, {listed.Length} letters: {(listed.Length > 300 ? listed[..300] + "..." : listed)}]" : string.Empty)}\n";
        ask.ContinueWith(t => later.Enqueue(() =>
        {
            if (t.IsCompletedSuccessfully) ChatLog(asked0 + $"   said: {t.Result.Say} | do: {t.Result.Do} | {t.Result.Problem} {t.Result.Detail}\n");
            if (turn != asked) return;
            thinking = false;
            foreach (var service in keys.All.Select(k => k.Name).Distinct())
                if (t.IsCompletedSuccessfully && t.Result.Say != null && t.Result.Detail.Contains($"{service} didn't accept the key") && warned.Add(service + keys.GetHashCode()))
                    Chat.Print($"{service} didn't accept your key, so she's using another one. Check it in her window.", "AI Companion");
            if (t.IsCompletedSuccessfully)
                foreach (var one in keys.All.GroupBy(k => k.Name).Where(g => g.Count() == 1).Select(g => g.First()))
                    if (t.Result.Detail.Contains($"{one.Name} didn't accept the key") || t.Result.Problem == $"{one.Name} didn't accept the key") keyStates[one.Id] = (false, $"{one.Name} didn't accept this key");
            // Some mods have names an AI won't read, so it's asked once more without them.
            if (listed.Length > 0 && wanted && t.IsCompletedSuccessfully && t.Result.Blocked) { Think(message); return; }
            if (again == null && wanted && t.IsCompletedSuccessfully && t.Result.Blocked && WithoutNames(message) is { } clean) { Think(clean); return; }
            var thought = t.IsCompletedSuccessfully ? t.Result : new Thought(null, string.Empty, "Something went wrong");
            var slowLimit = keys.All.Any(k => k.Vendor.How == Service.Horde || k.Company == "own") ? 150 : 20;
            if (t.Exception != null) { Log.Error(t.Exception, "The AI reply failed."); watchdog.Tell("ai error", $"Thinking of an answer failed: {t.Exception.InnerException ?? t.Exception}"); }
            else if ((DateTime.UtcNow - started).TotalSeconds > slowLimit) watchdog.Tell("ai slow", $"She took {(DateTime.UtcNow - started).TotalSeconds:F0} seconds to answer");
            if (thought.Problem.Length > 0 && thought.Problem != aiStatus) Chat.Print($"{thought.Problem}. Using simple replies for now.", "AI Companion");
            aiStatus = thought.Problem;
            if (wanted)
            {
                var people = People().Select(o => o.Name.TextValue).ToList();
                var answer = new Answer(string.Empty);
                if (thought.Say == null && onlyFelt)
                {
                    // Saying hello doesn't need much thought.
                    if (message.Contains("person 9") && place is (Channel.Party or Channel.Say) && greeting.Length > 0) answer = new Answer(moments.Plain(greeting));
                }
                else if (thought.Say == null)
                {
                    // Without the AI, the simple replies take over.
                    answer = Local(WithNames(message, false));
                    // Canned small talk mostly misses the point, so that's only for when there's no AI at all.
                    if (!answer.Missing && talk.Command(WithNames(message, false), reactions.Knows, people, TargetedPlayer()) == null && !(reactions.Held != null && Talk.MeansStop(message)))
                        answer = new Answer(talk.Missed(spawnedName));
                    if (onlyTalk) answer = new Answer("Like this?");
                    // Something Google won't read would only get the next message refused as well.
                    if (!thought.Blocked) Keep(message, answer.Line);
                }
                else
                {
                    // Her actions are worded like requests, so they go through the same rules as yours.
                    var steps = new List<Answer>();
                    var wrong = new List<string>();
                    var phraseToo = false;
                    lastDone = string.Empty;
                    foreach (var part in thought.Do.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (Mods.Exactly(part, n => mods.All().Values.Any(v => Mods.Alike(v, n))) is { } sure) { steps.Add(sure); continue; }
                        if (Demands.Teaches(part) is { } shown && part.StartsWith("name ", StringComparison.OrdinalIgnoreCase) | shown.Forget) { TakeMeaning(shown); continue; }
                        if (WayBack.Returns(part)) { steps.Add(new Answer(string.Empty, Wish.Back)); continue; }
                        if (ToPlace(part, out var unknown) is { } there) { steps.Add(there); continue; }
                        if (unknown.Length > 0) { lastDone = $" You don't know what or where \"{unknown}\" is, so you didn't go. They can stand there and tell you that's what it's called."; if (steps.Count == 0) thought = thought with { Say = $"where's the {unknown.ToLowerInvariant()}? stand there and tell me" }; continue; }
                        // One of the phrases you taught her. If it's the one you just said, she's at it already.
                        if (onlyTalk && Tricks.Heard(part, config.Tricks) is { } same && same == Tricks.Heard(order, config.Tricks)) { phraseToo = true; continue; }
                        // In the AI's own "do" list, "them" refers to the owner (you); other players are "person 1" or named.
                        var forAction = System.Text.RegularExpressions.Regex.Replace(part, @"\bthem\b", "me", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        forAction = System.Text.RegularExpressions.Regex.Replace(forAction, @"\btheir\b", "my", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (Tricks.Heard(part, config.Tricks) is { } trick && Understand(trick.Does) is { } taughtSteps) steps.AddRange(taughtSteps);
                        else if (talk.Action(WithNames(forAction, false), reactions.Knows, reactions.Names, people, TargetedPlayer()) is not { } step)
                        {
                            wrong.Add(part);
                            watchdog.Tell($"unknown {part}", $"She said she'd do something, but it isn't anything she can do: {part}");
                        }
                        else if (step.Missing)
                        {
                            lastDone = $" You couldn't do \"{part}\": nobody nearby has that name.";
                            thought = thought with { Say = step.Line };
                        }
                        else steps.Add(step);
                    }
                    // The AI decides what you meant. The word rules below only fill in what it left out, or how much of something it is, and never put something else in its place.
                    var decided = steps.Count > 0 && wrong.Count == 0;
                    var dancingNow = mind.Dancing;
                    if (talk.Command(order, reactions.Knows, people, TargetedPlayer()) is { Wish: Wish.NextPose, Pose: 0 or < 0 } pose && (steps.Count == 0 || steps.Any(s => s.Wish == Wish.NextPose))) steps = [.. steps.Where(s => s.Wish is not (Wish.NextPose or Wish.Wait or Wish.GetUp)), pose];
                    if (Talk.IsHalt(order) && steps.All(s => s.Wish is Wish.None or Wish.Pace or Wish.Target or Wish.Party or Wish.ModOn or Wish.ModOff or Wish.ModPlay or Wish.Undress or Wish.Dress or Wish.Outfit)) steps.Add(new Answer(string.Empty, Wish.Wait));
                    if (steps.Count == 0 && lastDone.Length == 0 && wrong.Count == 0 && !onlyTalk)
                    {
                        if (Talk.SoundsLikeOrder(order, reactions.Names) && ToPlace(WithNames(order, false), out _) is { } spot) steps.Add(spot);
                        else if (talk.Steps(order, reactions.Knows, people, TargetedPlayer()) is { } several) steps = several;
                        else if (talk.Command(order, reactions.Knows, people, TargetedPlayer()) is { } told) steps.Add(told);
                    }
                    // A better spot to dance is one among the dancers. Whatever piece of furniture she'd have gone to instead isn't.
                    if (!onlyTalk && !onlyFelt && DanceSpot.Asked(order, dancingNow))
                        steps = [new Answer(string.Empty, Wish.Floor, Near: DanceSpot.InMiddle(order)), .. steps.Where(s => s.Wish is not (Wish.Floor or Wish.Go or Wish.Place or Wish.Wander or Wish.Nudge or Wish.Follow or Wish.Back or Wish.Wait))];
                    // For "back up a bit" and the like, it matters how much.
                    var returns = WayBack.Returns(order);
                    if (returns) steps = WayBack.Settle(steps);
                    var little = returns || steps.Any(s => s.Wish == Wish.Place) ? null : Little.In(order, people, TargetedPlayer());
                    if (!returns && (!decided || steps.Any(s => Little.Is(s.Wish) || s.Wish == Wish.Go && s.At.Length == 0)) && steps.All(s => s.Wish != Wish.Place)) steps = Little.Settle(steps, talk.Everything(order, reactions.Knows, people, TargetedPlayer(), out _), little is { Missing: false } ? little : null);
                    if (steps.Any(t => Little.Is(t.Wish))) lastDone = string.Empty;
                    foreach (var n in Checks.Near(thought.Say!))
                        if (n >= 1 && n <= seen.Count && People().FirstOrDefault(p => p.Name.TextValue == seen[n - 1]) is { } claimed && Vector3.Distance(claimed.Position, follower.Position) is > 3.5f and var really)
                            checks.Bad(Checks.Area.Talking, "wrong about who's near", $"She talked as if someone was right next to her, but they're {really:F0} m away");
                    // Whoever it's about stays "her" or "that one" for the next messages, wherever they walk to.
                    if (System.Text.RegularExpressions.Regex.Matches($"{thought.Say} {thought.Do}", @"\bperson (\d)\b").Select(m => int.Parse(m.Groups[1].Value)).Distinct().ToList() is [var one1] && one1 >= 1 && one1 <= seen.Count && People().FirstOrDefault(p => p.Name.TextValue == seen[one1 - 1]) is { } spoken1)
                        remarked = (spoken1.GameObjectId, Environment.TickCount64);
                    thought = thought with { Say = WithNames(thought.Say!, true, place == Channel.Tell) };
                    // Speaking up about somebody, she says who.
                    if (greeting.Length > 0 && (message.StartsWith("(You were just looking at person 9") || message.StartsWith("(You just noticed someone"))) thought = thought with { Say = Persona.Named(thought.Say!, greeting) };
                    answer = new Answer(thought.Say);
                    // Just chatting while she dances or plays dead: a little gesture isn't worth breaking that off.
                    // Only the gesture is dropped then. Mods, clothes, going somewhere: she said she'd do it, so she does.
                    var steps0 = steps.Count;
                    var all0 = steps.ToList();
                    if (reactions.Held != null && !Talk.SoundsLikeOrder(message, reactions.Names)) steps.RemoveAll(s => Steps.Gesture(s.Wish) && s.Wish is not (Wish.LookAtMe or Wish.LookAway or Wish.SameWay or Wish.Turn));
                    // In a mod's pose, or about to be: an emote you didn't ask for would only end it.
                    if (posedBy.Length > 0 || reactions.Held is { } kept && !reactions.Knows(kept.Name)) steps.RemoveAll(s => s.Wish == Wish.Emote && !Steps.Asked(s.Emote, message) && !(follower.Seated && reactions.WorksSeated(s.Emote, follower.InChair)));
                    steps = Steps.AfterMod(steps, message);
                    foreach (var off in all0.Where(s => !steps.Contains(s))) deeds.Never(Worded(off), "you went on with what you were doing instead");
                    if (steps.Count < steps0) ChatLog($"   left out {steps0 - steps.Count}, so as not to end what she's doing ({(reactions.Held?.Name ?? (posedBy.Length > 0 ? posedBy : "a mod she's turning on"))})\n");
                    if (reactions.Held != null && Talk.MeansStop(message)) steps = [new Answer(string.Empty, Wish.GetUp)];
                    // About how fast she goes, not a request to go somewhere.
                    if (Talk.Pace(order) is { } pace) steps = [.. steps.Where(s => s.Wish is not (Wish.Pace or Wish.Wander or Wish.Wait)), pace];
                    // The name of a mod is taken from what you typed, in case the AI changed it.
                    // Unless the AI picked one from the list and what you typed could be several.
                    var picked = steps.Any(s => Mods.Is(s.Wish) && mods.All().Values.Any(v => Mods.Alike(v, s.Emote)));
                    if (!decided || steps.Any(s => Mods.Is(s.Wish))) steps = Mods.Settle(order, steps, name => Mods.Find(mods.All(), name) is var fit && (picked ? fit.Count == 1 : fit.Count > 0));
                    // Turning on a mod puts on what it shows on as well, so there's no outfit by that name to look for.
                    foreach (var modName in steps.Where(s => s.Wish is Wish.ModOn or Wish.ModPlay && s.Emote.Length > 0).Select(s => s.Emote).ToList())
                        steps.RemoveAll(s => s.Wish == Wish.Outfit && (Mods.Find([new(string.Empty, modName)], s.Emote).Count > 0 || Mods.Find(mods.All(), modName) is [var only] && Mods.ToWear(mods.Changed(only.Folder, only.Name), n => sight.Wearables.TryGetValue(n, out var w) ? (w.Place, w.Model) : null).Any(n => Clothes.Item([n], s.Emote) != null)));
                    // Being touched isn't an order, and something you taught her is already on its way.
                    // "Get on all fours and walk around": the first part is on its way already, and the rest comes after it.
                    var more = onlyTalk && phraseToo && steps.RemoveAll(t => t.Wish is Wish.GetUp or Wish.NextPose) >= 0 && steps.Count > 0;
                    if (more) addToWhatSheDoes = true;
                    else if (onlyFelt || onlyTalk) steps.Clear();
                    if (onlyTalk) lastDone = $" You just did what \"{message}\" means.";
                    // The AI left part of it out, and it's plain what was meant.
                    if (!onlyTalk && !onlyFelt && !returns && (!decided || thought.Asked > steps.Count) && steps.All(s => s.Wish != Wish.Place) && reactions.Held == null && System.Text.RegularExpressions.Regex.IsMatch(order, @"\b(and|then)\b|,", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !order.Contains('?')
                        && talk.Everything(order, reactions.Knows, people, TargetedPlayer(), out _) is { Count: > 1 } whole && whole.Count > steps.Count) steps = whole;
                    steps = Posed(Talk.Sensible(steps));
                    // She may do it without a word, that's an answer too.
                    answered++;
                    // Says she's coming, but there's nothing in it for her to do.
                    if (steps.Count == 0 && wrong.Count == 0 && !onlyFelt && !onlyTalk && room == 0 && Checks.Promises(thought.Say!) is var promise and not Wish.None)
                    {
                        var didSo = promise switch
                        {
                            Wish.Follow => !mind.Stays && Vector3.Distance(player.Position, follower.Position) < 6f, Wish.Sit => follower.Seated || follower.UsingSeat, Wish.GetUp => follower.Standing,
                            _ => mind.Stays || reactions.Held != null || Vector3.Distance(player.Position, follower.Position) < 6f,
                        };
                        if (didSo) checks.Fine(Checks.Area.Promises); else checks.Bad(Checks.Area.Promises, $"only said {promise}", $"She said she'd do something ({promise}), but only said it");
                    }
                    if (!onlyFelt && !onlyTalk) unknownToHer = wrong;
                    if (steps.Count > 0)
                    {
                        answer = steps[0] with { Line = thought.Say };
                        next = steps.Skip(1).ToList();
                    }
                }
                var tells = thought.Order ?? [];
                if (thought.Say != null && tells.Length > 0) answer = answer with { Line = TakeOrder(tells, answer.Line) };
                if (thought.Say != null && !onlyFelt && thought.Learned.Length > 0 && Lessons.Add(config.Learned ??= [], thought.Learned, DateTime.Now))
                {
                    PluginInterface.SavePluginConfig(config);
                    ChatLog($"   learned: {thought.Learned}\n");
                }
                if (thought.Say != null) Promise(message, thought, onlyFelt);
                if (thought.Say != null && !onlyFelt && thought.Attitude.Length is > 2 and < 160 && !System.Text.RegularExpressions.Regex.IsMatch(thought.Attitude, @"^\W*(none|empty|same|unchanged|no change)\b|[{}\[\]]", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                {
                    var nextAttitude = System.Text.RegularExpressions.Regex.IsMatch(thought.Attitude, @"^\W*(back to )?(normal|usual|default)\W*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? string.Empty : thought.Attitude;
                    if (!string.Equals(config.Attitude, nextAttitude, StringComparison.OrdinalIgnoreCase))
                    {
                        config.Attitude = nextAttitude;
                        PluginInterface.SavePluginConfig(config);
                        ChatLog($"   her attitude from now on: {(config.Attitude.Length > 0 ? config.Attitude : "back to normal")}\n");
                    }
                }
                // Only let the AI redirect a private Tell into Say/Party when the message actually asks for it.
                if (thought.Say != null && !onlyFelt && thought.Where.Length > 0)
                {
                    if (thought.Where == "whisper") { task = null; place = Channel.Tell; }
                    else if ((thought.Where == "party" ? Channel.Party : Channel.Say) is var there && (there != place || task != null) && (there == Channel.Say || config.InParty))
                    {
                        var askedLoud = task is { Loud: true } || Errand.Mentions(message) || Errand.In(message) is { Loud: true };
                        var askedParty = task is { Loud: false } || Errand.In(message) is { Loud: false };
                        if (place != Channel.Tell || (there == Channel.Say ? askedLoud : askedParty))
                        {
                            task = new Errand(task?.Line, false, Loud: there == Channel.Say);
                            answer = answer with { Line = Errand.Bare(answer.Line) };
                        }
                    }
                }
                // She got that it was meant for say chat, only the plugin didn't. Never in a whisper while claiming it was out loud.
                if (task == null && !onlyFelt && place == Channel.Tell && thought.Say != null && !message.Contains('?') && Errand.Mentions(message) && thought.Meant.Split(';').Any(m => Errand.In(m.Trim()) is { Loud: true }))
                {
                    task = new Errand(Errand.Quoted(message), false, Loud: true);
                    answer = answer with { Line = Errand.Bare(answer.Line) };
                    ChatLog("   out loud after all, going by what she understood\n");
                }
                // Only what you wanted said there goes to the party.
                var pass = task is { } job && thought.Say != null && (job.Loud || config.InParty);
                var latest = answerIn;
                answerIn = !pass ? place : task!.Value.Loud ? Channel.Say : Channel.Party;
                if (pass && task!.Value.Line is { } words)
                {
                    Say(words, 1.5f, true);
                    answer = answer with { Line = string.Empty };
                }
                Respond(answer, (float)(DateTime.UtcNow - started).TotalSeconds);
                answerIn = latest;
                if (errand == task) errand = null;
                if (unknownToHer.Count > 0) Mend(message, unknownToHer, known);
                unknownToHer = [];
            }
            if (unread.Count > 0 && wanted) Think(); else unread.Clear();
            reasons.Talked();
        }));
    }

    private readonly Support support = new();
    private readonly Reasons reasons = new();
    private readonly Reaching reaching = new();
    private long complained = -1000000;
    private bool herIdea;
    private readonly Orders orders = new();
    private readonly Demands demands = new();
    private string lastDance = string.Empty;

    /// <summary>Everyone she can see, as far as her mind needs to know them. Looked up about ten times a second, you every time.</summary>
    private List<Someone> Around(Character* you, IGameObject player, float dt)
    {
        if ((lookAround2 -= dt) <= 0 || around.Count == 0)
        {
            lookAround2 = 0.1f;
            around.Clear();
            around.Add(default);
            foreach (var p in People()) around.Add(new(p.GameObjectId, p.Name.TextValue, p.Position, p.Rotation, TieOf(p), Vector3.Distance(p.Position, player.Position) < 12f ? reactions.DanceOf((Character*)p.Address) : null));
            yourDance = YourDance(you);
        }
        around[0] = new(player.GameObjectId, player.Name.TextValue, player.Position, player.Rotation, Tie.Party, yourDance, true);
        return around;
    }
    private float lookAround2;
    private string? yourDance;
    private readonly List<Someone> around = [];

    /// <summary>What you do at her with an emote. She turns to you for it, whoever she was turned to.</summary>
    private void Notice(Character* you, IGameObject player, bool targeted)
    {
        var did = reactions.Notice(you, Vector3.Distance(player.Position, follower.Position), targeted, Targets.Target != null && !targeted, out var beckoned);
        if (did != 0) mind.React(player.GameObjectId, Reactions.As(reactions.AnswersTo(did), Leading), Focus.Layer.You, $"your {reactions.Called(did).Split('/')[^1]}", reactions.IsHug(did));
        if (!beckoned || reactions.Held is { Planted: true }) return;
        askedToStay = string.Empty;
        mind.Obey([new Answer(string.Empty, Wish.Go)], Focus.Layer.You);
    }

    /// <summary>Backs you up when you fight. Only for show.</summary>
    private void BackYouUp(IGameObject player, float dt)
    {
        var fighting = Condition[ConditionFlag.InCombat];
        if (ClientState.IsPvP) return;
        var idle = mind.Free && mind.Wants.Doing == null && !reactions.Busy && posedBy.Length == 0 && !thinking;
        switch (support.Update(fighting, fighting || Condition[ConditionFlag.BoundByDuty] ? Boss(player) : null, Condition[ConditionFlag.Unconscious], IsFighter(config.Job), idle && follower.Standing && follower.Still && Vector3.Distance(follower.Position, player.Position) < 25f, dt))
        {
            case Support.Act.Ability when Moves(config.Job) is { Length: > 0 } moves: mind.Fancy([$"#{moves[Random.Shared.Next(moves.Length)]}"], FightingWhat()?.GameObjectId ?? 0, Focus.Layer.Main, "backs you up", 0); break;
            case Support.Act.Ability or Support.Act.Cheer: if (support.Cheer(reactions.Names) is { } cheer) mind.Fancy([cheer], player.GameObjectId, Focus.Layer.Main, "cheers you on"); break;
            case Support.Act.Celebrate:
                ChatLog($"{DateTime.Now:HH:mm:ss}   a big one's down, she celebrates\n");
                lately.Add("they beat a big boss, and you cheered");
                wonAt = DateTime.UtcNow;
                mind.Obey([.. new[] { "clap", support.Cheer(reactions.Names, true) ?? "joy" }.Where(reactions.Knows).Select(e => new Answer(string.Empty, Wish.Emote, Emote: e, Near: true))], Focus.Layer.Main, more: true);
                if (!keys.Any || thinking || quietTouch > 0) break;
                quietTouch = 30f;
                unread.Add(("*the boss is down, you both won*", answerIn, null, true));
                felt = true;
                Think();
                break;
            case Support.Act.Comfort: mind.Fancy(["upset"], player.GameObjectId, Focus.Layer.Main, "you went down"); break;
        }
    }

    private long tripped = -100000;
    // For how long you haven't minded her.
    private float unminded;
    private readonly Queue<string> lookedAt = new();

    /// <summary>Something near you that she could have a look at, and hasn't just now.</summary>
    private (string Name, Vector3 At)? Curious(IGameObject player)
        => Things().Where(t => !t.Yours && !lookedAt.Contains(t.Name) && Vector3.Distance(t.At, player.Position) < 6f && Vector3.Distance(t.At, follower.Position) > 1.5f && MathF.Abs(t.At.Y - player.Position.Y) < 1.2f)
            .Select(t => ((string, Vector3)?)(t.Name, t.At)).FirstOrDefault();

    private string lastSky = string.Empty;
    private float reasonIn;
    private float groupIn = 12f;
    // The dance she did last, to go on with it.
    private (string Name, long At) didDance;

    /// <summary>You're standing around with friends: she joins the circle, instead of hanging behind you.</summary>
    private void StandWithThem(IGameObject player, float dt)
    {
        if ((groupIn -= dt) > 0) return;
        groupIn = 20f + Chance() * 25f;
        var group = around.Where(p => p.You || p.Tie >= Tie.Friend && Vector3.Distance(p.At, player.Position) < 4.5f).Select(p => new Dancer(p.At, p.Facing)).ToList();
        if (group.Count < 2 || follower.SpotAmong(group, out var middle, out var why) is not { } spot || Vector3.Distance(spot, follower.Position) is < 0.8f or > 8f) return;
        ChatLog($"{DateTime.Now:HH:mm:ss}   joins the {group.Count} of them, {why}\n");
        mind.StandAmong(spot, middle);
    }

    /// <summary>From submissive (0) to dominant (100), with what you told her counted in.</summary>
    private int Leading => Attitude.Of(config.Bratty, config.Lead, config.Self ??= new(), config.Attitude ??= string.Empty).Lead;

    /// <summary>What she does just because: looks at you or at people, takes a little walk, and writes to you when you've been quiet for long.</summary>
    private void OnHerOwn(IGameObject player, float dt)
    {
        var occupied = Condition[ConditionFlag.InCombat] || Condition[ConditionFlag.BoundByDuty] || mind.Floor.Joined;
        var calm = mind.Free && !thinking && !occupied && mind.Wants.Turn == null && !reactions.Busy && idles.Rested;
        {
            var onFeet = follower.Standing && !follower.UsingSeat && mind.Wants.Doing == null && posedBy.Length == 0;
            var near = People().Where(p => Vector3.Distance(p.Position, follower.Position) < 12f).ToList();
            // Clicking on her is attention. Leaving her targeted for half an hour isn't.
            targetedFor = Targets.Target?.Address == actor.Address ? targetedFor + dt : 0;
            unminded = reasons.Talking || targetedFor is > 0 and < 120 || thinking ? 0 : unminded + dt;
            if (mind.OnHerOwn && unminded == 0) mind.Attend();
            if (calm && onFeet && !mind.Stays && !follower.Wandering && idles.Hold == null && follower.PlayerSettled && follower.Still) StandWithThem(player, dt); else groupIn = MathF.Max(groupIn, 6f);
            KeepCircle(player, dt);
            idles.Attentive = reasons.Talking || reasons.Lively;
            var sky = Weather().Name;
            if (sky != lastSky) { if (lastSky.Length > 0) reasons.Happened(); lastSky = sky; }
            reasonIn += dt;
            var act = default(Reasons.Act);
            reasons.Lead = Leading;
            follower.Behind = Bearing.Trails(Leading);
            if (reasonIn >= 0.25f)
            {
                act = reasons.Update(new(calm && (follower.Still || follower.Wandering), onFeet && !mind.ToldToStay && !follower.Wandering && idles.Hold == null && follower.PlayerSettled && Vector3.Distance(player.Position, follower.Position) < 8f,
                player is ICharacter { OnlineStatus.RowId: 17 }, sky.Contains("snow") || sky.Contains("blizzard") || sky.Contains("rain") || sky.Contains("showers"), DateTime.Now.Hour is >= 1 and < 7,
                [.. near.Select(p => new Reasons.Person(p.GameObjectId, TieOf(p), ((Character*)p.Address)->Mode == CharacterModes.EmoteLoop || EmotesNow((Character*)p.Address).Length > 0))],
                unminded, Curious(player) != null, false), reasonIn);
                reasonIn = 0;
            }
            // Nothing but looking around for a long time, with nobody needing her: then something holds her back, and it's written down what.
            dull = act.What is not (Reasons.Whim.Nothing or Reasons.Whim.LookAtYou or Reasons.Whim.LookAtSomeone or Reasons.Whim.Greet) || unminded == 0 || mind.ToldToStay || occupied || mind.Wants.Doing != null || mind.OnHerOwn ? 0 : dull + dt;
            if (dull > 1200)
            {
                dull = 0;
                checks.Bad(Checks.Area.Moments, "no life of her own", $"Nobody has needed her for 20 minutes, and she only looked around. Free: {mind.Free}, on her feet: {onFeet}, pose held: {idles.Hold}, by a mod: {posedBy}, you're settled: {follower.PlayerSettled}, busy: {reactions.Busy}, turned: {mind.Wants.Turn != null}");
            }
            if (act.What != Reasons.Whim.Nothing) ChatLog($"{DateTime.Now:HH:mm:ss}   by herself: {act.What}, because {act.Why}\n");
            // Turning takes her out of the pose she's in, so not always.
            var turns = onFeet && !mind.ToldToStay && !follower.Wandering && idles.Pose == 0;
            void Eye(ulong who, float seconds, float turn, string[]? with = null)
            {
                if (turns && Chance() < turn) mind.Fancy(with ?? [], who, Focus.Layer.Own, act.Why); else mind.Glance(who, seconds);
            }
            switch (act.What)
            {
                case Reasons.Whim.LookAtYou: Eye(player.GameObjectId, reasons.Between(4f, 9f), 0.7f); break;
                case Reasons.Whim.LookAtSomeone or Reasons.Whim.Greet when near.FirstOrDefault(p => p.GameObjectId == act.Who) is { } who:
                    if (act.What == Reasons.Whim.LookAtSomeone && reasons.Bored > 75 && Vector3.Distance(who.Position, player.Position) < 12f && moments.Remarks(0.12, DateTime.Now) && sight.Describe((Character*)who.Address) is { } looks)
                    {
                        remarked = (who.GameObjectId, Environment.TickCount64);
                        Soon($"You were just looking at person 9, {(TieOf(who) >= Tie.Friend ? "a friend of your owner" : "someone nearby")} [{looks}]. They're {(who is ICharacter doing ? WhatDoing(doing) : "standing around")}. Whisper to your owner what you think of their look or what they're doing. Honest, but not mean. Write \"person 9\" where their name goes, like \"person 9 looks great in that\", and never \"that dancer\" or \"that lalafell\": it's swapped for the real name.", Channel.Tell, CalledHere(who));
                    }
                    Eye(who.GameObjectId, reasons.Between(5f, 12f), act.What == Reasons.Whim.Greet ? 1f : 0.6f, act.What == Reasons.Whim.Greet && Chance() < 0.7f ? ["wave"] : null);
                    break;
                case Reasons.Whim.Stroll: lately.Add($"you took a little walk by yourself, because {act.Why}"); mind.Roam(reasons.Between(18f, 45f)); break;
                case Reasons.Whim.Closer:
                    // Whoever leads steps in front of you, whoever follows comes to your side.
                    if (!Bearing.Leads(Leading) || !mind.Try(new Mind.Place { Kind = Mind.At.ByYou, Side = Spot.Front, You = player.Position }, new Mind.Turn(player.GameObjectId), null, false, reasons.Between(20f, 40f), [.. new[] { "beckon", "poke", "pet" }.Where(reactions.Knows).OrderBy(_ => Random.Shared.Next()).Take(1)], $"steps in front of you, because {act.Why}")) mind.ComeBeside();
                    break;
                case Reasons.Whim.Visit when near.FirstOrDefault(p => p.GameObjectId == act.Who) is { } pal && Vector3.Distance(pal.Position, player.Position) < 6f:
                    var hello0 = new[] { "wave", "poke", "chuckle", "blow kiss", "happy", "bow", "greeting", "joy" }.Where(reactions.Knows).ToArray();
                    if (mind.Try(new Mind.Place { Kind = Mind.At.By, Who = pal.GameObjectId, Side = Spot.Front }, new Mind.Turn(pal.GameObjectId), null, false, reasons.Between(20f, 45f), hello0.Length > 0 ? [hello0[Random.Shared.Next(hello0.Length)]] : [], $"visits a friend, because {act.Why}")) lately.Add($"by yourself you went over to {names.Keep(pal.Name.TextValue)}, a friend of theirs, for a bit, because {act.Why}");
                    break;
                case Reasons.Whim.Explore when Curious(player) is { } thing:
                    lookedAt.Enqueue(thing.Name);
                    while (lookedAt.Count > 6) lookedAt.Dequeue();
                    if (mind.Try(new Mind.Place { Kind = Mind.At.Spot, Here = thing.At, Inside = false, Look = thing.At }, null, null, false, reasons.Between(12f, 28f), [], $"has a look at {thing.Name}, because {act.Why}")) lately.Add($"by yourself you went to look at the {thing.Name}, because {act.Why}");
                    break;
                case Reasons.Whim.Rest:
                    if (mind.Try(Bearing.Follows(Leading) ? new Mind.Place { Kind = Mind.At.ByYou, Side = Spot.Beside, You = player.Position } : new Mind.Place { Kind = Mind.At.Spot, Here = follower.Position, Facing = follower.Rotation }, null, null, true, reasons.Between(50f, 120f), [], $"sits down for a while, because {act.Why}")) lately.Add($"you sat down for a while, because {act.Why}");
                    break;
                case Reasons.Whim.Dance:
                    if (mind.Try(new Mind.Place { Kind = Mind.At.Spot, Here = follower.Position, Facing = follower.Rotation }, null, new Mind.Deed("dance", false, false), false, reasons.Between(20f, 40f), [], $"dances a little by herself, because {act.Why}")) lately.Add($"you danced a little by yourself, because {act.Why}");
                    break;
                case Reasons.Whim.Gesture:
                    // It would cut off the pose she's in.
                    if (idles.Pose != 0) break;
                    var (gestures, toYou) = Bearing.Gestures(Leading, Chance() < 0.6f && player is not ICharacter { OnlineStatus.RowId: 17 });
                    toYou &= act.Mood is not ("tired" or "cold");
                    var small = (act.Mood switch { "tired" => new[] { "yawn", "stretch" }, "cold" => ["shiver", "huh", "upset"], _ => gestures }).Where(reactions.Knows).ToArray();
                    if (small.Length > 0) mind.Fancy([small[Random.Shared.Next(small.Length)]], toYou ? player.GameObjectId : 0, Focus.Layer.Own, act.Why);
                    break;
            }
        }

        if (config.LastWords == default) config.LastWords = DateTime.UtcNow;
        var quiet = DateTime.UtcNow - config.LastWords;
        var there = mind.Free && !thinking && !occupied && player is ICharacter { OnlineStatus.RowId: not 17 } && unread.Count == 0 && !reasons.Lively;
        if (!keys.Any) return;
        // One order at a time.
        if (demands.Open != null) there = false;
        var bosses = orders.Update(Orders.Often(Leading), quiet, config.Unanswered, there, dt);
        if (!bosses && !reaching.Update(quiet, config.Unanswered, there, dt, Leading)) return;
        reaching.Again();
        config.LastWords = DateTime.UtcNow;
        config.Unanswered++;
        PluginInterface.SavePluginConfig(config);
        ChatLog($"{DateTime.Now:HH:mm:ss}   {(bosses ? "gives an order" : "writes first")}, after {quiet.TotalMinutes:F0} minutes\n");
        answerIn = Channel.Tell;
        errand = null;
        // Only words, no actions, just like when she's touched. If the AI can't be reached she keeps quiet.
        herIdea = true;
        unread.Add((bosses ? orders.Prompt() : reaching.Prompt(quiet, Leading), Channel.Tell, null, true));
        mind.Glance(player.GameObjectId, 8f);
        Think();
    }

    private int saidToHer;
    // Only right after the update that needs it.
    private readonly bool freePose;
    private float targetedFor, dull;
    private (ulong Who, long At) remarked;
    private (YouNow? You, long At) whenSaid;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> wornWords = [];
    private string lastToHer = string.Empty;
    private (Vector3 At, long When, float Speed) youWere;
    private float lookOrder;
    private string lastLooks = string.Empty;
    private (Demands.News What, float Left) tell;

    /// <summary>All there is to see of you right now. Whatever she told you to do is checked against this.</summary>
    private YouNow Seen(IGameObject player, bool things = true)
    {
        var me = (Character*)player.Address;
        mods.LookAtYours();
        var playing = new List<string>();
        foreach (var id in me->Timeline.TimelineSequencer.TimelineIds) if (id != 0) playing.Add(reactions.Called(id));
        var controller = &me->EmoteController;
        var posture = controller->GetPosture() switch
        {
            FFXIVClientStructs.FFXIV.Client.Game.Control.EmoteController.Posture.SittingOnGround => "ground", FFXIVClientStructs.FFXIV.Client.Game.Control.EmoteController.Posture.SittingInChair => "chair",
            FFXIVClientStructs.FFXIV.Client.Game.Control.EmoteController.Posture.Dozing => "lying", FFXIVClientStructs.FFXIV.Client.Game.Control.EmoteController.Posture.Mounted => "riding",
            FFXIVClientStructs.FFXIV.Client.Game.Control.EmoteController.Posture.Swimming or FFXIVClientStructs.FFXIV.Client.Game.Control.EmoteController.Posture.Diving => "swimming", _ => "standing",
        };
        var pose = controller->CPoseState;
        var from = player.Position - follower.Position;
        var flat = new Vector2(from.X, from.Z).Length();
        var side = Follower.WrapAngle(MathF.Atan2(from.X, from.Z) - follower.Rotation) switch { > -0.8f and < 0.8f => "front", >= 0.8f and < 2.35f => "left", <= -0.8f and > -2.35f => "right", _ => "behind" };
        var turned = MathF.Abs(Follower.WrapAngle(MathF.Atan2(-from.X, -from.Z) - player.Rotation)) < 0.75f;
        List<(string, float)> near = [];
        if (things)
        {
            near.AddRange(Things().Select(t => (t.Name, Vector3.Distance(t.At, player.Position))));
            near.AddRange(People().Take(8).Select((p, i) => ($"person {i + 1}", Vector3.Distance(p.Position, player.Position))));
            near.AddRange(People().Where(p => names.Has(p.Name.TextValue)).Select(p => (p.Name.TextValue, Vector3.Distance(p.Position, player.Position))));
        }
        // Something like a pillory hangs on a piece of clothing or jewelry.
        List<string> props = [];
        if (demands.Open is { } open)
        {
            HashSet<(string, ushort)>? shapes = null;
            foreach (var m in mods.YoursOn.Where(m => open.Needs.Any(n => n.Of.Length > 0 && Demands.Named(m.Name, n.Of))).Take(6))
                if (mods.Changed(m.Folder, m.Name).Any(c => sight.Wearables.TryGetValue(c, out var item) && item.Model != 0 && (shapes ??= sight.Shapes(me)).Any(x => x.Item2 == item.Model && (x.Item1 == item.Place || item.Place.Contains("Finger") && x.Item1.Contains("Finger"))))) props.Add(m.Name);
        }
        return new YouNow
        {
            Props = [.. props],
            Emotes = [.. EmotesNow(me).Distinct()], Mods = mods.ShowsOnYou(playing), Posture = posture, Pose = pose, Kneeling = posture == "ground" && pose == KneelPose, Dancing = YourDance(me) != null,
            Away = flat, Side = side, Facing = turned || Targets.Target?.Address == actor.Address && actor.Address != 0, Moving = youWere.Speed > 0.4f, HerMoving = !follower.Still,
            Wears = sight.Wears(me) ?? [], Zone = PlaceName(), Near = [.. near], Job = player is ICharacter c ? JobName((int)c.ClassJob.RowId) : string.Empty, Said = saidToHer, LastSaid = lastToHer,
        };
    }

    private static string ModForHer(string name) => name;

    private string SeenOfYou()
    {
        if (!present || Objects.LocalPlayer is not { } player) return string.Empty;
        try
        {
            var now = Seen(player);
            return $" What you can see of them this very moment: they're {now.Told(ModForHer)}.{demands.Told(now, DateTime.UtcNow)}";
        }
        catch (Exception e) { Log.Debug(e, "Couldn't look at you."); return string.Empty; }
    }

    /// <summary>Looks whether you do what she told you, and has her say something about it when there's something to say.</summary>
    private void WatchOrders(IGameObject player, float dt)
    {
        if (Environment.TickCount64 - youWere.When is >= 200 and var since)
        {
            var moved = since > 1500 ? 0 : new Vector2(player.Position.X - youWere.At.X, player.Position.Z - youWere.At.Z).Length() * 1000f / since;
            youWere = (player.Position, Environment.TickCount64, moved > 30f ? 0 : youWere.Speed * 0.4f + moved * 0.6f);
        }
        if (tell.What == Demands.News.None && demands.Open == null) { lookOrder = 0; return; }
        lookOrder += dt;
        if (lookOrder < 0.2f) return;
        var passed = lookOrder;
        lookOrder = 0;
        var now = Seen(player, demands.Open?.Needs.Any(n => n.Is == Need.What.Go) == true);
        // Fighting, in a duty, loading or away: that goes before any order.
        var busy = !present || Condition[ConditionFlag.InCombat] || Condition[ConditionFlag.BoundByDuty] || Condition[ConditionFlag.BetweenAreas] || Condition[ConditionFlag.OccupiedInCutSceneEvent] || player is ICharacter { OnlineStatus.RowId: 17 };
        var looks = $"{now.Emote} {string.Join('+', now.Mods)} {string.Join('+', now.Props)} {now.Posture} {now.Pose}";
        if (looks != lastLooks) { lastLooks = looks; ChatLog($"{DateTime.Now:HH:mm:ss}   you now: {now.Told()}{(now.Props.Length > 0 ? $", wearing {string.Join(" + ", now.Props)}" : string.Empty)}{(busy ? " (busy)" : string.Empty)}\n"); }
        var news = demands.Update(now, busy, MathF.Min(passed, 1f));
        if (news != Demands.News.None)
        {
            ChatLog($"{DateTime.Now:HH:mm:ss}   order: {news} | sees you {now.Told()}, wears {string.Join(", ", now.Wears.Values.Where(w => w.Length > 0))}\n");
            tell = (news, 25f);
            if (news is Demands.News.Good or Demands.News.Did or Demands.News.Free) config.Unanswered = 0;
        }
        if (tell.What == Demands.News.None) return;
        if ((tell.Left -= passed) <= 0) { tell = default; return; }
        if (busy || thinking || unread.Count > 0 || !keys.Any || !wanted) return;
        var prompt = demands.Prompt(tell.What, now with { Mods = [.. now.Mods.Select(ModForHer)] });
        tell = default;
        if (prompt.Length == 0) return;
        (answerIn, errand) = (Channel.Tell, null);
        unread.Add((prompt, Channel.Tell, null, true));
        mind.Glance(player.GameObjectId, 6f);
        Think();
    }

    /// <summary>What came with her line: an order to keep an eye on, or something about the one that's still open.</summary>
    /// <returns>What she says, which is something else if it's an order she doesn't give.</returns>
    private string TakeOrder(string[] tells, string line)
    {
        if (Objects.LocalPlayer is not { } player) return line;
        var now = Seen(player);
        if (tells.Any(t => System.Text.RegularExpressions.Regex.IsMatch(t, @"^\W*(never ?mind|cancel|call it off|none|nothing)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))) { demands.Drop("you called it off"); return line; }
        if (tells.Any(t => t.Contains("that counts", StringComparison.OrdinalIgnoreCase)))
        {
            if (demands.Counts(now) is { }) PluginInterface.SavePluginConfig(config);
            return line;
        }
        // Who's nearest changes all the time, so the order is about somebody and not about a number.
        tells = [.. tells.Select(t => System.Text.RegularExpressions.Regex.Replace(t, @"\bperson \d\b", m => WithNames(m.Value, false) is var who && who != "them" ? names.Keep(who) : m.Value))];
        if (demands.Read(tells) is not { } order) { ChatLog($"   an order there's nothing to check about: {string.Join(" / ", tells)}\n"); return line; }
        demands.Give(order, now, DateTime.UtcNow, Environment.TickCount64 - whenSaid.At < 40000 ? whenSaid.You : null);
        whenSaid = default;
        tell = default;
        // To keep up with her she has to go somewhere.
        if (order.Needs.Any(n => n.Is == Need.What.Follow)) soon.Add((2f, () => { if (demands.Open == order) mind.Roam(Math.Clamp(order.Hold + 10f, 40f, 180f)); }));
        return line;
    }

    /// <summary>"What I'm doing now counts as beg", said to her outright.</summary>
    private bool HearMeaning(string message)
    {
        if (Demands.Teaches(message) is not { } lesson) return false;
        // "This means a lot" isn't one, and an emote or a mod has to be a real one.
        if (lesson.Emote.Length + lesson.Mod.Length > 0 ? !(lesson.Emote.Length > 0 && reactions.Knows(lesson.Emote.ToLowerInvariant()) || lesson.Mod.Length > 0 && Mods.Find(mods.All(), lesson.Mod).Count > 0) : !lesson.Forget && (Objects.LocalPlayer is not { } me || Seen(me, false).Plain)) return false;
        var line = TakeMeaning(lesson);
        memory.Add(new Memory.Line(false, message, Place: Mark(answerIn)));
        brain.Said(line, "They showed you what something looks like on them, so you can tell from now on.");
        ChatLog($"{DateTime.Now:HH:mm:ss} you: {message}\n");
        Respond(new Answer(line), 0);
        return true;
    }

    private string TakeMeaning(Demands.Lesson lesson)
    {
        if (Objects.LocalPlayer is not { } player) return "hm?";
        if (lesson.Forget) { var had = demands.Forget(lesson.Name); PluginInterface.SavePluginConfig(config); return had ? $"ok, forgot what {lesson.Name} looks like" : $"i never knew what {lesson.Name} looks like"; }
        Meaning? means;
        if (lesson.Emote.Length + lesson.Mod.Length == 0) means = Meaning.Of(lesson.Name, Seen(player, false));
        else
        {
            var found = lesson.Mod.Length > 0 ? Mods.Find(mods.All(), lesson.Mod) : [];
            // "My dog mod" is the one that's on, and that has to do with that emote.
            if (found.Count > 1 && found.Where(f => mods.YoursOn.Any(y => y.Folder == f.Folder)).ToList() is { Count: > 0 } used) found = used;
            if (found.Count > 1 && lesson.Emote.Length > 0 && found.Where(f => mods.Changed(f.Folder, f.Name).Contains("Emote: " + lesson.Emote, StringComparer.OrdinalIgnoreCase)).ToList() is { Count: > 0 } fits) found = fits;
            if (lesson.Mod.Length > 0 && found.Count != 1) { deeds.Never($"learn what {lesson.Name} looks like", found.Count == 0 ? "they have no mod by that name" : "more than one mod fits that name"); return found.Count == 0 ? "u don't have a mod called that" : "which mod? more than one fits that"; }
            means = new Meaning { Name = lesson.Name, Emote = lesson.Emote.ToLowerInvariant(), Mod = found.Count == 1 ? found[0].Name : string.Empty };
        }
        if (means == null) { deeds.Never($"learn what {lesson.Name} looks like", "they're only standing there, so there's nothing to tell it by. They have to be doing it, or say which emote or mod it is"); return "ur just standing there, show me and then say it again"; }
        demands.Learn(means);
        PluginInterface.SavePluginConfig(config);
        return $"got it, that's {lesson.Name}";
    }

    // Why she joined in, for when she's asked.
    private string dancedWith = "they're dancing";

    // The dance emote you did last, whether it's really a dance, and the mod that says so. Asked again now and then, since mods get switched.
    private (string Emote, bool Real, string Mod, long Until) dancedAs = (string.Empty, false, string.Empty, 0);

    /// <summary>The dance you're doing. A dance emote with a mod on it that makes it something else, like a pose, isn't one.</summary>
    private string? YourDance(Character* you)
    {
        if (reactions.DanceOf(you) is not { } emote) return null;
        if (dancedAs.Emote != emote || Environment.TickCount64 > dancedAs.Until)
        {
            var on = mods.Listing(0).Where(m => m.On && mods.Changed(m.Folder, m.Name).Any(c => c.Equals("Emote: " + emote, StringComparison.OrdinalIgnoreCase))).Select(m => m.Name).ToList();
            var real = Mods.StillDance(on);
            var mod = on.FirstOrDefault(n => real || !Mods.Dances(n)) ?? string.Empty;
            if (dancedAs.Emote != emote || dancedAs.Real != real) ChatLog($"{DateTime.Now:HH:mm:ss}   you: {emote}{(on.Count > 0 ? $" with {string.Join(" + ", on)}" : string.Empty)}, {(real ? "a dance" : "not a dance")}\n");
            dancedAs = (emote, real, mod, Environment.TickCount64 + 10000);
        }
        return dancedAs.Real ? emote : null;
    }

    /// <summary>The dances she can pick from that are mods.</summary>
    private List<(string Dance, string Mod, bool Hers)> ModdedDances()
    {
        var her = actor.ObjectIndex;
        var own = mods.Own(her, Others());
        var hers = mods.Listing(her).Where(m => m.On).Select(m => m.Folder).ToHashSet();
        var all = mods.All().Values.GroupBy(n => n).ToDictionary(g => g.Key, g => g.Count());
        var body = Race();
        var left = 0;
        List<(string, string, bool)> Among(Func<Mods.Entry, bool> which)
        {
            var found = new List<(string, string, bool)>();
            foreach (var m in mods.Listing(0).Where(which))
            {
                var isHers = hers.Contains(m.Folder);
                // She can only turn one on if that doesn't change yours, and if there's no mistaking which one it is.
                if (!isHers && (!own || all.GetValueOrDefault(m.Name) != 1) || !Mods.Dances(m.Name)) continue;
                if (mods.About(m.Folder) is null && !isHers && !m.On) continue;
                var moves = mods.Changed(m.Folder, m.Name).Where(c => c.StartsWith("Emote: ")).Select(c => c[7..].ToLowerInvariant()).Where(reactions.IsDance).ToList();
                if (moves.Count == 0) continue;
                // Made for other bodies: she'd just do the plain dance, or look odd.
                if (body != "?" && mods.Animations(m.Folder, null) is { Races.Count: > 0 } made && !made.Races.Contains(body) && !made.Races.Contains("c0101") && !made.Races.Contains("c0201")) { left++; continue; }
                foreach (var d in moves) found.Add((d, m.Name, isHers));
            }
            return found;
        }
        // What's on for you or for her comes first. The others only if there's nothing else, before she does a plain one.
        var dances = Among(m => m.On || hers.Contains(m.Folder));
        if (dances.Count == 0) dances = Among(m => !m.On && !hers.Contains(m.Folder));
        ChatLog($"   dance mods: {dances.Count} to choose from, {left} made for another body{(own ? string.Empty : ", and she shares a collection, so she can't turn any on")}\n");
        return dances;
    }

    /// <summary>Told to dance, but not which one: then it's a modded one.</summary>
    private List<Answer> WithModdedDance(List<Answer> steps, string message)
    {
        if (!present) return steps;
        // "Keep dancing" is the same dance, not another one.
        if (WayBack.Continues(message) && didDance.Name.Length > 0 && Environment.TickCount64 - didDance.At < 600000 && steps.FindLastIndex(s => s.At.Length == 0 && (s.Wish == Wish.Emote && reactions.IsDance(s.Emote) || s.Wish is Wish.ModOn or Wish.ModPlay)) is >= 0 and var same)
        {
            steps[same] = steps[same] with { Wish = reactions.Knows(didDance.Name) ? Wish.Emote : Wish.ModPlay, Emote = didDance.Name };
            return steps;
        }
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var free = step is { Wish: Wish.Emote, At.Length: 0 } && reactions.IsDance(step.Emote) && Mods.AnyDance(message, step.Emote);
            if (!free) continue;
            var (dance, mod) = mind.Floor.Pick(null, ModdedDances(), lastDance);
            if (mod == null) continue;
            var on = mods.Listing(actor.ObjectIndex).Any(m => m.On && m.Name == mod);
            steps[i] = on ? step with { Wish = Wish.Emote, Emote = dance } : step with { Wish = Wish.ModOn, Emote = mod };
            lastDance = mod;
            lately.Add($"you danced, with the dance from their mod \"{mod}\"");
            ChatLog($"{DateTime.Now:HH:mm:ss}   told to dance: {dance} with \"{mod}\"\n");
            break;
        }
        return steps;
    }

    /// <summary>She joins in: which dance that is, and what it takes. With one of your dance mods if there's one that works for her.</summary>
    private List<Answer> JoinDance(string? theirs)
    {
        if (posedBy.Length > 0) return [];
        var you = yourDance != null;
        var modded = ModdedDances();
        var (dance, mod) = mind.Floor.Pick(theirs, modded, lastDance);
        if (!reactions.Knows(dance)) dance = "dance";
        lastDance = mod ?? dance;
        dancedWith = you ? "they're dancing" : "most of their friends around them are dancing. Your owner wasn't dancing";
        lately.Add($"you joined in dancing with {(you ? "them" : "their friends")}{(mod != null ? $", with the dance from the mod \"{mod}\"" : string.Empty)}");
        ChatLog($"{DateTime.Now:HH:mm:ss}   joins in dancing: {dance}{(mod != null ? $" with \"{mod}\"" : string.Empty)} | {(you ? "you" : "friends")}: {theirs ?? "-"} | {modded.Count} modded dances to choose from\n");
        var on = modded.FirstOrDefault(m => m.Mod == mod && m.Dance == dance).Hers;
        return mod != null && !on && mods.All().Values.Count(n => n == mod) == 1 ? [new Answer(string.Empty, Wish.ModOn, Emote: mod)] : [new Answer(string.Empty, Wish.Emote, Emote: dance)];
    }

    /// <summary>Her body, the way animation files call it, or a question mark.</summary>
    private string Race()
        => actor.Live is var c && c != null && c->GameObject.DrawObject != null && c->GameObject.DrawObject->Object.GetObjectType() == FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase
           && ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)c->GameObject.DrawObject)->GetModelType() == FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase.ModelType.Human
            ? $"c{((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human*)c->GameObject.DrawObject)->RaceSexId:D4}" : "?";

    /// <summary>The biggest enemy around: its health now, and at its fullest. Only ones far tougher than you, so not every little thing gets applause.</summary>
    private static (uint Health, uint Most)? Boss(IGameObject you)
    {
        if (you is not ICharacter { MaxHp: > 0 } me) return null;
        (uint, uint)? found = null;
        foreach (var o in Objects)
            if (o is IBattleNpc { BattleNpcKind: Dalamud.Game.ClientState.Objects.Enums.BattleNpcSubKind.Combatant } foe && o.ObjectIndex < 200 && foe.MaxHp > me.MaxHp * 15ul && Vector3.Distance(o.Position, you.Position) < 60f && (found == null || foe.MaxHp > found.Value.Item2))
                found = (foe.CurrentHp, foe.MaxHp);
        return found;
    }

    private static IGameObject? FightingWhat() => Targets.Target is IBattleNpc { BattleNpcKind: Dalamud.Game.ClientState.Objects.Enums.BattleNpcSubKind.Combatant } foe ? foe : null;

    /// <summary>Not a crafter or a gatherer.</summary>
    private static bool IsFighter(int job) => job is > 0 and not (>= 8 and <= 18);

    private readonly Dictionary<int, ushort[]> movesOf = [];

    /// <summary>The animations of a job's own abilities. Just those: nothing is used, and the game's server never hears of it.</summary>
    private ushort[] Moves(int job)
    {
        if (movesOf.TryGetValue(job, out var known)) return known;
        var parent = Data.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow((uint)job, out var row) ? row.ClassJobParent.RowId : 0;
        return movesOf[job] = [.. Data.GetExcelSheet<Lumina.Excel.Sheets.Action>()
            .Where(a => a is { IsPlayerAction: true, IsPvP: false, ClassJobLevel: > 0 } && (a.ClassJob.RowId == (uint)job || a.ClassJob.RowId == parent && parent != 0) && a.AnimationEnd.RowId is > 0 and <= ushort.MaxValue)
            .Select(a => (ushort)a.AnimationEnd.RowId).Distinct().Where(id => reactions.Exists(id) && !reactions.Repeats(id))];
    }

    /// <summary>What's going on around her, for the AI. Other players only by number, and what their characters look like.</summary>
    private string Scene()
    {
        var place = Data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().TryGetRow(ClientState.TerritoryType, out var zone) ? zone.PlaceName.ValueNullable?.Name.ExtractText() : null;
        var doing = Doings();
        if (hold.Any) doing = $"{hold.Told}, {doing}";
        // Only just coming back? Then the record knows better than what's to be seen.
        var worn = dressed && !respawn && actor.Settled ? wardrobe.Wears(actor.ObjectIndex) : wardrobe.Recorded(spawnedName);
        if (worn != null && dressed && !respawn) wardrobe.Tidy(spawnedName, worn);
        var called = config.Outfit.Length > 0 && worn != null && Pieces(worn) == config.OutfitPieces ? $" That's the outfit they call \"{config.Outfit}\", so call it that. The names of its pieces may be wrong." : string.Empty;
        var bare = wardrobe.Off(spawnedName).Select(Clothes.Called).Distinct().ToArray();
        if (mind.Floor.Joined && mind.Dancing) doing += $". You joined in dancing by yourself, because {dancedWith}";
        if (Condition[ConditionFlag.InCombat]) doing += ". They're in a fight, and you're there to cheer them on";
        else if (Condition[ConditionFlag.BoundByDuty]) doing += ". You've come along into a duty with them, for moral support";
        if (config.InParty) doing += ", in a party with them";
        if (errand is { Loud: true }) doing += ". They want you to say something out loud, in say chat, and you can: this time \"say\" is what everyone around hears. So write exactly that line, to whoever it's meant for, and don't mention say chat or that you were told to";
        else if (errand != null && config.InParty) doing += ". They want you to say something in party chat, and you can: this time \"say\" goes there instead of to them. So write exactly the line everyone there should read, to whoever it's meant for, and don't mention party chat or that you were told to";
        else if (answerInParty && config.InParty && party.Count > 1) doing += ", and this is in party chat, where their friends read along";
        else if (answerIn == Channel.Say) doing += ", and you're talking out loud, so people around can hear you";
        if (follower.WalkOnly) doing += ", only walking and never running because they told you to";
        return $"you are in {(string.IsNullOrEmpty(place) ? "Eorzea" : place)}, {doing}. Your job is {JobName(config.Job).ToLowerInvariant()}.{(sight.Describe((Character*)Objects.LocalPlayer!.Address) is { } theirs ? $" What they look like: {theirs}." : string.Empty)}{(sight.Describe(actor.Live, worn) is { } mine ? $" What you look like yourself: {mine}. That's what you really have on right now, whatever was said before.{called}" : string.Empty)}{ShowsAs()}{(mods.TurnedOn(spawnedName) is { Count: > 0 } onNow ? $" Mods that are on for you because they told you to: {string.Join(", ", onNow.TakeLast(8).Select(o => $"\"{o.Name}\""))}." : string.Empty)}{names.Mask(Promises.Open(config.Promised ??= [], DateTime.Now))}{(bare.Length > 0 ? $" You've taken off your {string.Join(", ", bare)}." : string.Empty)}{(config.Tricks.Count > 0 ? $" Phrases they taught you: {string.Join(", ", config.Tricks.Take(30).Select(t => $"\"{t.Phrase}\""))}." : string.Empty)}{((config.Answers ??= []).Count > 0 ? $" Answers they taught you, to say word for word when they ask that in other words: {string.Join(", ", config.Answers.TakeLast(20).Select(a => $"\"{a.Phrase}\" is \"{a.Does}\""))}." : string.Empty)} Their local time is {DateTime.Now:dddd HH:mm}.{(Objects.LocalPlayer is { } you ? WhereSheIs(you) + DescribeWorld(you) + DescribePeople(you) + DescribeThings(you) : string.Empty)}{lastDone}{deeds.Told()}";
    }

    /// <summary>What she's doing, the way she'd know it herself.</summary>
    private string Doings()
    {
        var l = mind.Wants;
        string Who(ulong id) => Objects.LocalPlayer?.GameObjectId == id ? "them" : People().Where(p => Vector3.Distance(p.Position, Objects.LocalPlayer?.Position ?? default) < 25f).Take(8).Select(p => p.GameObjectId).ToList().IndexOf(id) is >= 0 and var at ? $"person {at + 1}" : "somebody";
        var does = l.Doing is { } d ? $"doing {(reactions.Knows(d.Name) ? $"the \"{d.Name}\" emote" : $"what the mod \"{d.Name}\" does")}{(d.Told ? " and keeping it up until they tell you to stop" : string.Empty)}"
            : follower.Wandering ? "wandering around nearby on your own" : follower.InChair ? "sitting on a seat" : follower.Seated && idles.Hold is (true, KneelPose) ? "kneeling on the ground"
            : posedBy.Length > 0 ? $"in the pose from the mod \"{posedBy}\"" : follower.Seated ? "sitting down" : string.Empty;
        // What's to be seen goes before what the game thinks.
        if (Low() != null) does += $"{(does.Length > 0 ? ", " : string.Empty)}down low like on all fours and not up on your feet{(StandsBy() is [var stands, ..] ? $", because the mod \"{ModForHer(stands.Name)}\" is on. \"stand up\" ends that" : string.Empty)}";
        var where = l.Place.Kind switch
        {
            Mind.At.By => $"staying {(l.Place.Side switch { Spot.Front => "in front of", Spot.Behind => "behind", Spot.Left or Spot.Right => $"to the {l.Place.Side.ToString().ToLowerInvariant()} of", _ => "with" })} {Who(l.Place.Who)}, because they sent you there",
            Mind.At.Spot when l.Place.Middle => "in the middle of the group, because they wanted you there", Mind.At.Spot when l.Place.Dance => "among the ones who are dancing",
            Mind.At.Spot when l.Place.Told => "staying at the spot they gave you", Mind.At.Spot => "standing with them and their friends", Mind.At.ByYou => "standing where they called you to", Mind.At.Wander or Mind.At.Seat => string.Empty, _ => "with them, following when they go",
        };
        var turned = l.Turn is { Who: not 0 } t ? $"turned to {Who(t.Who)} because they told you to" : string.Empty;
        return string.Join(", ", new[] { does, where, turned }.Where(x => x.Length > 0)) is { Length: > 0 } all ? all : "standing with them";
    }

    /// <summary>Things she's wearing that look like something else because of a mod.</summary>
    private string ShowsAs()
    {
        var all = mods.All();
        var odd = config.Swapped.Where(s => s.Who == spawnedName && all.ContainsKey(s.Mod) && s.Item <= uint.MaxValue)
            .Select(s => $"your {Clothes.Called(s.Place)} really look like what the mod \"{all[s.Mod]}\" is").Distinct().ToList();
        return odd.Count > 0 ? $" Because of a mod, {string.Join(", and ", odd)}." : string.Empty;
    }

    /// <param name="waited">Seconds already spent thinking, which count towards the time it takes her to type.</param>
    private void Respond(Answer answer, float waited)
    {
        var typing = 0.9f + MathF.Min(2.2f, answer.Line.Length * 0.035f) + Chance() * 0.8f;
        typing = MathF.Max(0.1f, typing * Bearing.Takes(Leading) - waited);
        // Sometimes she just does it, without a word.
        if (answer.Line.Length > 0) Say(answer.Line, typing);
        if (answer.Wish == Wish.None) return;
        List<Answer> all = [];
        foreach (var step in next.Prepend(answer))
        {
            if (step.Wish != Wish.Again) { for (var i = 0; i < Math.Max(1, step.Times); i++) all.Add(step with { Times = 1 }); continue; }
            // "A bit more" only goes for steps and turns, "again" for anything.
            all.AddRange(step.Near ? before.Where(s => s.Wish is Wish.Nudge or Wish.Turn) : before);
        }
        next = [];
        if (all.Count == 0) return;
        // Moving to a spot to dance means dancing there, even if she wasn't yet.
        var danceThere = DanceTalk(asking) && !mind.Floor.Refused;
        if (all.Any(s => s.Wish == Wish.Floor && (!s.Near || danceThere)) && !mind.Dancing && all.All(s => s.Wish is not (Wish.Emote or Wish.ModPlay or Wish.ModOn))) all.Add(new Answer(string.Empty, Wish.Emote, Emote: "dance"));
        all = WithModdedDance(all, Roleplay.Spoken(asking));
        before = [.. all.Take(8)];
        var extra = addToWhatSheDoes;
        addToWhatSheDoes = false;
        soon.Add((typing + 0.3f + Chance() * 0.6f, () =>
        {
            deeds.Plan(all.Select(Worded), extra);
            mind.Obey(all, Focus.Layer.Order, danceThere, extra);
        }));
    }

    private bool addToWhatSheDoes;

    private List<Answer> next = [], before = [];
    private bool playSoon;
    /// <summary>The mod whose way of sitting or standing she's keeping up, if any.</summary>
    private string posedBy = string.Empty;
    /// <summary>The mod she holds a pose for. It lasts as long as the mod's on, also while she walks, and no longer: left over, it would keep her from ever doing anything by herself.</summary>
    private string heldBy = string.Empty;
    private float checkPose;

    private void LetGoOfPose()
    {
        ChatLog($"{DateTime.Now:HH:mm:ss}   done holding the pose for {heldBy}\n");
        if (idles.Hold is { Seated: false }) idles.Hold = null;
        heldBy = string.Empty;
    }


    private readonly HerBody her;
    // Animations of mods that aren't emotes, by the mod's name, so she can start them again.
    private readonly Dictionary<string, ushort> loops = [];

    /// <summary>What her mind can do with her body, on the game's side.</summary>
    private sealed class HerBody(Plugin p) : IBody
    {
        public bool Knows(string emote) => emote.StartsWith('#') || p.reactions.Knows(emote) || p.loops.ContainsKey(emote);
        public bool Lasts(string emote) => p.reactions.Lasts(emote) || p.loops.ContainsKey(emote);
        public bool IsDance(string name) => p.reactions.IsDance(name) || Mods.Alike(name, p.lastDance) || p.loops.ContainsKey(name) && Mods.Dances(name);
        public string? Keeps => p.reactions.Held?.Name;
        public bool Planted => p.reactions.Held is { Planted: true };
        public bool Acting => p.reactions.Busy;
        public bool Ready => p.dressed && !p.respawn && p.whenBack == null && !p.playSoon && p.actor.Settled;
        public bool Start(string name, bool sitting, bool chair)
        {
            if (name.StartsWith('#')) return ushort.TryParse(name[1..], out var id) && p.reactions.Once(id, sitting, chair);
            if (p.loops.TryGetValue(name, out var loop)) { if (sitting) return false; p.reactions.PerformDirectly(loop, name); return true; }
            if (sitting && !p.reactions.WorksSeated(name, chair)) return false;
            p.reactions.Perform(name);
            return true;
        }
        public void Stop() => p.reactions.Release();
        public void Do(Answer step) => p.Extra(step);
        public (Vector3 At, float Facing)? Seat(Answer s)
        {
            if (s.Wish == Wish.Place) return p.Things().Where(t => t.Name == s.At).Select(t => (Vector3?)t.At).FirstOrDefault() is { } thing && p.TakeSeat(true, false, thing) ? p.follower.SeatGoal : null;
            // Beside you, while you're in a chair yourself: she takes one too.
            if (s.Wish is Wish.Go or Wish.Sit) return p.YouSit() && p.TakeSeat(true, false) ? p.follower.SeatGoal : null;
            return p.TakeSeat(s.Near, s.Other) ? p.follower.SeatGoal : null;
        }
        public (Vector3 At, bool Yours)? Thing(string name) => p.Things().Where(t => t.Name == name).Select(t => ((Vector3, bool)?)(t.At, t.Yours)).FirstOrDefault();
    }

    /// <summary>What doesn't change where she is or whom she's turned to: clothes, mods, poses, how she walks, the party.</summary>
    private void Extra(Answer answer)
    {
        if (!present) return;
        switch (answer.Wish)
        {
            case Wish.ModOn or Wish.ModOff or Wish.ModPlay: SwitchMod(answer); break;
            case Wish.Undress or Wish.Dress or Wish.Outfit: ChangeClothes(answer); break;
            case Wish.Pace:
                follower.WalkOnly = config.WalkOnly = !answer.Jog;
                PluginInterface.SavePluginConfig(config);
                ChatLog($"   pace: {(answer.Jog ? "may run" : "only walks")}\n");
                break;
            case Wish.NextPose:
                if (answer.Pose is < 0) idles.Hold = null;
                else if (answer.Pose is { } number)
                {
                    // A standing pose means standing, and a sitting one sitting.
                    if (answer.Up) { mind.Posture(false); idles.Hold = (false, number); }
                    else
                    {
                        // On her way down she isn't sitting yet, but it's still about that.
                        var sits = answer.Sit || follower.Seated || mind.Sits;
                        if (answer.Sit && !follower.Seated && !mind.Sits) mind.Posture(true);
                        else if (answer.Sit) mind.StopDoing("a pose instead");
                        idles.Hold = (sits, number);
                    }
                    if (mind.Applying == Focus.Layer.Order) shownPose = idles.Hold;
                    if (answer.Emote.Length > 0) posedBy = heldBy = answer.Emote;
                    ChatLog($"   holds pose {number}{(idles.Hold is { Seated: true } ? " sitting" : " standing")}{(answer.Emote.Length > 0 ? $", of {answer.Emote}" : string.Empty)}\n");
                }
                else idles.Next(follower.Seated);
                break;
            case Wish.Party: JoinParty(!answer.Other); break;
            case Wish.Keep:
                config.FollowGap = answer.For;
                closenessFor = 0;
                PluginInterface.SavePluginConfig(config);
                mind.Come("told how far to keep");
                break;
            case Wish.Place: DoPlace(answer.Worn, answer.At); break;
        }
    }

    /// <summary>Everybody else's slot in the object list, yours included.</summary>
    private List<int> Others() => [.. Objects.Where(o => o.ObjectKind == ObjectKind.Pc && o.Address != actor.Address).Select(o => (int)o.ObjectIndex)];

    /// <summary>
    /// Turns off what she had on before if it's of no use next to the new one: it's for the same item or the same animation, or it's something
    /// she was tied to. Only mods she was told to turn on. The ones you turned on yourself are left alone.
    /// </summary>
    /// <returns>Whether anything was turned off.</returns>
    private bool MakeRoom(int her, string folder, string name)
    {
        var any = false;
        var shows = mods.Changed(folder, name) is var changed ? Mods.ToWear(changed, n => sight.Wearables.TryGetValue(n, out var w) ? (w.Place, w.Model) : null) : [];
        var moves = mods.Animations(folder, null)?.Keys ?? [];
        foreach (var old in mods.TurnedOn(spawnedName).Where(o => o.Folder != folder))
        {
            var prop = config.Swapped.Any(s => s.Who == spawnedName && s.Mod == old.Folder && s.Prop);
            if (!prop && !Mods.Clash(shows, moves, mods.Changed(old.Folder, old.Name), mods.Animations(old.Folder, null)?.Keys ?? [])) continue;
            UndoMod(s => s.Mod == old.Folder);
            var off = mods.Set(her, Others(), spawnedName, old.Folder, old.Name, false);
            modsLoaded.Remove(old.Folder);
            modPlayed.Remove(old.Folder);
            ChatLog($"   mod: {old.Name} makes room for {name}: {off} {mods.Problem}\n");
            any |= off == ModSwitch.Result.Done || off == ModSwitch.Result.Already;
        }
        if (any) mind.StopDoing("another mod takes its place");
        return any;
    }

    /// <summary>Puts on what a mod shows on, like earrings that are really a pillory. What she had there goes back on afterwards.</summary>
    private void WearMod(string folder, string name)
    {
        // Something else she was tied to or holding goes first.
        UndoMod(s => s.Prop && s.Mod != folder);
        var all = sight.Wearables;
        var changed = mods.Changed(folder, name);
        var wear = Mods.ToWear(changed, n => all.TryGetValue(n, out var w) ? (w.Place, w.Model) : null);
        var worn = wardrobe.Wears(actor.ObjectIndex);
        List<string> on = [];
        foreach (var item in wear.Select(n => all[n]))
        {
            if (worn != null && worn.TryGetValue(item.Place, out var now) && now.Item == item.Id)
            {
                // Put on by itself just before, or left over from another mod. It still belongs to this one from now on, so it comes off with it.
                if (config.Swapped.FirstOrDefault(s => s.Who == spawnedName && s.Place == item.Place && s.Item == item.Id) is { } same) same.Mod = folder;
                else if (justPutOn is { } was && was.Place == item.Place && was.Item == item.Id) config.Swapped.Add(new Swapped { Who = spawnedName, Place = item.Place, Item = item.Id, Before = was.Before, Dyes = was.Dyes, Mod = folder });
                else if (item.Name.Contains("Emperor's New")) config.Swapped.Add(new Swapped { Who = spawnedName, Place = item.Place, Item = item.Id, Before = 0, Dyes = [0, 0], Mod = folder });
                on.Add($"{item.Name} already");
                continue;
            }
            if (wardrobe.PutOn(actor.ObjectIndex, spawnedName, item.Place, item.Id, folder) is not { } piece) { on.Add($"{item.Name} FAILED {wardrobe.Problem}"); continue; }
            // The other one of hers was from a mod too? Then what counts is what was there before that.
            if (config.Swapped.FirstOrDefault(s => s.Who == spawnedName && s.Place == item.Place && s.Item == piece.Before) is { } earlier) (piece.Before, piece.Dyes) = (earlier.Before, earlier.Dyes);
            config.Swapped.RemoveAll(s => s.Who == spawnedName && s.Place == item.Place);
            config.Swapped.Add(piece);
            on.Add(item.Name);
        }
        if (on.Count > 0) { RecordLook(); checkClothes = 1f; clothesTried = clothesRedrawn = false; PluginInterface.SavePluginConfig(config); }
        var things = changed.Where(all.ContainsKey).ToList();
        ChatLog($"   the mod shows on: {(on.Count > 0 ? string.Join(", ", on) : things.Count == 0 ? "nothing to wear" : "too many different things to choose from")} | {string.Join(", ", things.Take(12))}{(things.Count > 12 ? $" and {things.Count - 12} more" : string.Empty)}\n");
    }

    private Swapped? justPutOn;

    private void UndoMod(Func<Swapped, bool> which)
    {
        var gone = (config.Swapped ??= []).Where(s => s.Who == spawnedName && which(s)).ToList();
        if (gone.Count == 0 || actor.ObjectIndex < 0) return;
        foreach (var piece in gone) { wardrobe.Undo(actor.ObjectIndex, piece); config.Swapped.Remove(piece); }
        RecordLook();
        ChatLog($"   took off what a mod showed on: {string.Join(", ", gone.Select(g => g.Place))}\n");
        PluginInterface.SavePluginConfig(config);
    }

    private void SwitchMod(Answer answer)
    {
        if (actor.ObjectIndex is var her && her < 0) return;
        var on = answer.Wish == Wish.ModOn;
        var hits = Mods.Find(mods.All(), answer.Emote);
        // Names of mods are only shown here, they aren't sent to the AI.
        if (hits.Count == 0)
        {
            var (near, sure) = Mods.Close(mods.All(), answer.Emote);
            if (near.Count == 0) { Trouble("I can't find a mod called that.", "None of their Penumbra mods has that name."); return; }
            ChatLog($"   no mod \"{answer.Emote}\", closest: {string.Join(" / ", near.Select(n => n.Name))}{(sure ? ", so the first" : string.Empty)}\n");
            // Only a typo away, and nothing else comes near.
            if (sure) hits = [near[0]];
            else
            {
                // She has the list with your answer to that, so "the second one" will do.
                modTalk = 3;
                deeds.Fail("None of their mods has exactly that name.");
                var names = near.Select(n => n.Name).ToList();
                brain.Said($"idk that one, did u mean {string.Join(", ", near.Select(n => ModForHer(n.Name)))}?", $"No mod is called \"{ModForHer(answer.Emote)}\", so you asked which of the closest ones they meant.", Mark(answerIn));
                Say(near.Count == 1 ? $"idk that one, did u mean {names[0]}?" : $"idk that one, did u mean {string.Join(", ", names.Take(names.Count - 1))} or {names[^1]}?", 0.5f);
                return;
            }
        }
        if (hits.Count > 1)
        {
            brain.Said("Which one?", "More than one mod fits that name, so you asked which.");
            Say($"Which one? There's {string.Join(", ", hits.Take(5).Select(h => h.Name))}{(hits.Count > 5 ? $" and {hits.Count - 5} more" : string.Empty)}.", 0.5f);
            return;
        }
        if (answer.Wish == Wish.ModPlay)
        {
            mods.Look(her, hits[0].Folder, hits[0].Name);
            WearMod(hits[0].Folder, hits[0].Name);
            playsFor = mind.Applying == Focus.Layer.Order;
            PlayMod(hits[0].Folder, hits[0].Name);
            return;
        }
        if (!on)
        {
            UndoMod(s => s.Mod == hits[0].Folder);
            // Only if that's what she's doing. Turning off some other mod is no reason to stop.
            if (reactions.Held is { } doing && (Mods.Alike(doing.Name, hits[0].Name) || mods.Animations(hits[0].Folder, null)?.Keys.Any(k => reactions.Find(k) is var a && a != 0 && (a == doing.Loop || a == doing.Intro)) == true)) mind.StopDoing("its mod is off");
            if (posedBy.Length > 0 && Mods.Alike(posedBy, hits[0].Name)) { posedBy = string.Empty; idles.Hold = null; }
            if (heldBy.Length > 0 && Mods.Alike(heldBy, hits[0].Name)) LetGoOfPose();
            modsLoaded.Remove(hits[0].Folder);
        }
        var cleared = on && MakeRoom(her, hits[0].Folder, hits[0].Name);
        var result = mods.Set(her, Others(), spawnedName, hits[0].Folder, hits[0].Name, on);
        ChatLog($"   mod: {answer.Wish} \"{answer.Emote}\" -> {hits[0].Name}: {result} {mods.Problem}\n");
        switch (result)
        {
            case ModSwitch.Result.Already or ModSwitch.Result.Done when on:
                // Loads everything of hers again, or she might still have the old animation in memory.
                var (folder, name) = hits[0];
                playsFor = mind.Applying == Focus.Layer.Order;
                WearMod(folder, name);
                // Asked again so soon? Then it didn't work the first time, so everything's loaded afresh.
                var twice = modPlayed.TryGetValue(folder, out var when) && (DateTime.UtcNow - when).TotalSeconds is > 2 and < 90 && !answer.Still;
                var ready = result == ModSwitch.Result.Already && !modsLoaded.Add(folder) && !twice && !cleared;
                if (twice) modPlayed.Remove(folder); else modPlayed[folder] = DateTime.UtcNow;
                modsLoaded.Add(folder);
                if (answer.Still) { if (!ready) { whenBack = null; Redraw(); } ChatLog($"   \"{name}\" is only on, the pose comes after\n"); }
                else if (ready && !respawn) { playSoon = true; soon.Add((0.1f, () => { playSoon = false; PlayMod(folder, name); })); }
                else
                {
                    whenBack = () => PlayMod(folder, name);
                    Redraw();
                }
                break;
            case ModSwitch.Result.Done:
                // Off again: same thing, or she'd keep the modded animation.
                whenBack = null;
                Redraw();
                break;
            case ModSwitch.Result.Already: Trouble(on ? "That one's already on." : "That one's already off.", "The mod was already that way."); break;
            case ModSwitch.Result.Shared:
                Trouble("I can't, that would change yours too.", "You share a Penumbra collection with someone else, so changing a mod would change them as well.");
                Chat.Print($"{spawnedName} uses the same Penumbra collection as you or somebody nearby, so changing her mods would change theirs. Give her a collection of her own in Penumbra's Collections tab first.", "AI Companion");
                break;
            case ModSwitch.Result.Failed: Trouble("It won't let me.", "Penumbra didn't let you change that mod."); break;
        }
    }

    private static readonly string[] NotToPlay = ["change pose", "sit", "sit on ground", "stand up", "draw weapon", "sheathe weapon"];

    /// <summary>Does whatever a mod animates, since Penumbra only swaps the animation and doesn't start it.</summary>
    private readonly Dictionary<string, DateTime> modPlayed = [];
    // You asked for it, rather than her joining in.
    private bool playsFor;

    private void PlayMod(string folder, string name)
    {
        if (!present || mods.Animations(folder) is not { } found) return;
        var ids = found.Keys.Select(k => (Key: k, Id: reactions.Find(k))).ToList();
        var body = Race();
        var did = Start();
        // Only an emote is something she stops doing when she walks off.
        foreach (var s in config.Swapped.Where(s => s.Mod == folder)) s.Prop = did.StartsWith("emote ") || did.StartsWith("directly");
        ChatLog($"   plays mod \"{name}\": {did} | her body {body}, mod has {string.Join(",", found.Races.Order())} | {string.Join(", ", ids.Take(30).Select(i => $"{i.Key}={i.Id}"))}{(found.AllOff ? " | its options are all off" : "")}\n");
        if (found.AllOff)
        {
            Trouble("It's on, but none of its options are.", "The mod is on, but every option with an animation in it is off.");
            Chat.Print($"\"{name}\" is on, but no option with an animation is picked. Pick one for it in Penumbra, in {spawnedName}'s collection.", "AI Companion");
        }
        else if (found.Races.Count > 0 && body != "?" && !found.Races.Contains(body) && !found.Races.Contains("c0101") && !found.Races.Contains("c0201"))
            Chat.Print($"\"{name}\" may not show on {spawnedName}: it isn't made for her race.", "AI Companion");

        string Start()
        {
            if (ids.Count == 0) return "no animations in it";
            // The emote most of its files belong to.
            var emote = ids.Where(i => i.Id != 0).SelectMany(i => reactions.EmotesWith(i.Id)).Where(e => !NotToPlay.Contains(e)).GroupBy(e => e).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
            if (emote != null)
            {
                if (reactions.Lasts(emote)) mind.Plays(emote, reactions.IsDance(emote) || Mods.Dances(name), playsFor); else mind.Fancy([emote], 0, Focus.Layer.Order, $"the mod {name}");
                return $"emote {emote}";
            }
            foreach (var (key, id) in ids)
                if (((id != 0 ? Idles.PoseWith(id) : null) ?? (Idles.PoseNamed(key) is { Number: > 0 } named ? named : null)) is { Chair: false } pose)
                {
                    mind.StopDoing("a pose instead");
                    Extra(new Answer(string.Empty, Wish.NextPose, Sit: pose.Seated, Pose: pose.Number, Up: !pose.Seated));
                    posedBy = heldBy = name;
                    return $"pose {pose.Number}{(pose.Seated ? " sitting" : "")}";
                }
            if (ids.Any(i => i.Key.Contains("event_base_ground") || i.Key.Contains("jmn") || i.Id is 653 or 654)) { mind.Posture(true); posedBy = name; return "sitting on the ground"; }
            if (ids.Any(i => i.Id == 3 || i.Key.EndsWith("resident/idle") || i.Key == "resident/idle"))
            {
                mind.StopDoing("a pose instead");
                Extra(new Answer(string.Empty, Wish.NextPose, Pose: 0, Up: true));
                posedBy = heldBy = name;
                return "standing pose";
            }
            if (ids.Any(i => i.Id is 13 or 22 || i.Key.StartsWith("resident/move")))
            {
                mind.Obey([new Answer(string.Empty, Wish.Wander, For: 15f)], Focus.Layer.Order);
                return "walking";
            }
            if (ids.FirstOrDefault(i => i.Id != 0 && reactions.Repeats(i.Id)) is { Id: not 0 } loop) { loops[name] = loop.Id; mind.Plays(name, Mods.Dances(name), playsFor); return $"directly, {loop.Key}"; }
            if (ids.FirstOrDefault(i => i.Id != 0) is { Id: not 0 } once) { mind.Fancy([$"#{once.Id}"], 0, Focus.Layer.Order, $"the mod {name}"); return $"directly, {once.Key}"; }
            return "nothing she knows how to start";
        }
    }

    private float checkClothes;
    private bool clothesTried;

    private static string Pieces(Dictionary<string, (ulong Item, byte Dye)>? worn) => worn == null ? string.Empty : string.Join(',', new[] { "Head", "Body", "Hands", "Legs", "Feet" }.Select(p => worn.TryGetValue(p, out var w) ? w.Item : 0));

    /// <summary>Is she really wearing on the screen what she's supposed to? If not, it's put on piece by piece, and if that's no use she's drawn again.</summary>
    /// <summary>The record is what counts for how she looks. Every change she makes goes in there at once, so she can't come back in something older.</summary>
    private void RecordLook()
    {
        if (!dressed || respawn || !actor.Settled) return;
        wardrobe.Remember(actor.ObjectIndex, spawnedName);
        noteLook = 4f;
    }

    private int putBack;

    /// <summary>Just back, and something put her in other clothes than the record says, like an automation: the record wins. Later on, changes are yours, and go into the record.</summary>
    private void HoldToRecord()
    {
        if (putBack >= 3 || wardrobe.OffRecord(actor.ObjectIndex, spawnedName) is not { Count: > 0 } off) return;
        putBack++;
        if (putBack == 3) checks.Bad(Checks.Area.Looks, "changed back", $"Something keeps putting her in other clothes than she should have on ({string.Join(", ", off)})");
        ChatLog($"   not in what the record says ({string.Join(",", off)}): {wardrobe.WearLast(actor.ObjectIndex, spawnedName)}\n");
        checkClothes = 0.6f;
        (clothesTried, clothesRedrawn) = (false, false);
    }

    private void CheckClothes()
    {
        if (wardrobe.Wears(actor.ObjectIndex) is not { } worn) return;
        if (sight.Differs(actor.Live, worn) is not { } wrong)
        {
            // Not to be seen yet: modded clothes can take a while to load. So it's looked at again, instead of taking it for fine.
            if (++unseen <= 30) checkClothes = 0.4f;
            else { unseen = 0; ChatLog("   clothes: she couldn't be checked, she's not showing\n"); watchdog.Tell("clothes", "Her clothes couldn't be checked because she wasn't showing"); if (!clothesRedrawn) { clothesRedrawn = true; Redraw(); } }
            return;
        }
        unseen = 0;
        if (wrong.Length == 0) checks.Fine(Checks.Area.Looks);
        else if (clothesTried && clothesRedrawn) checks.Bad(Checks.Area.Looks, "wrong clothes", $"What's on the screen isn't what she should be wearing ({string.Join(", ", wrong)}), and putting it on again and drawing her again didn't help");
        if (wrong.Length == 0) { ChatLog($"   clothes checked: what's on the screen is what she's in{(clothesTried ? ", now" : string.Empty)}\n"); return; }
        ChatLog($"   clothes on the screen aren't what she's in: {string.Join(",", wrong)}{(!clothesTried ? ", putting them on again" : clothesRedrawn ? ", and drawing her again didn't help" : ", drawing her again")}\n");
        if (clothesTried) { if (!clothesRedrawn) { clothesRedrawn = true; Redraw(); } return; }
        clothesTried = true;
        wardrobe.Settle(actor.ObjectIndex);
        checkClothes = 1f;
    }

    private int unseen;
    private float sinceDressed;
    private float lookForChanges, modsChanged;
    private (string Clothes, string Body)? lookedLike;

    /// <summary>You can change her in Glamourer and Penumbra yourself as well. They'd draw her again for it, but that doesn't work on someone like her, so it's done here.</summary>
    private void NoticeChanges(float dt)
    {
        // Glamourer may still be at it when she's only just here, turning on mods that go with an outfit and all.
        // Drawing her again for that would set it off once more, and she'd never stop blinking.
        if ((sinceDressed += dt) < 4f)
        {
            mods.ChangedOutside(actor.ObjectIndex);
            modsChanged = 0;
            lookedLike = null;
            if (sinceDressed > 1f && (lookForChanges -= dt) <= 0) { lookForChanges = 1f; HoldToRecord(); }
            return;
        }
        if (modsChanged > 0 && (modsChanged -= dt) <= 0)
        {
            ChatLog("   her mods were changed in Penumbra: drawing her again\n");
            Redraw();
            return;
        }
        if ((lookForChanges -= dt) > 0) return;
        lookForChanges = 1f;
        // Waits until you're done clicking, or she'd blink for every single one.
        if (mods.ChangedOutside(actor.ObjectIndex)) modsChanged = 1.5f;
        if (wardrobe.Signature(actor.ObjectIndex) is not { } now) return;
        var was = lookedLike;
        lookedLike = now;
        if (was is not { } before || before == now) return;
        // Another face or body only shows when she's made anew.
        if (before.Body != now.Body) { ChatLog("   her body was changed: drawing her again\n"); Redraw(); }
        else if (checkClothes <= 0) { clothesTried = clothesRedrawn = false; checkClothes = 0.5f; }
    }

    // At most once until she changes again, or she might never stop blinking.
    private bool clothesRedrawn;

    private void ChangeClothes(Answer answer)
    {
        if (actor.ObjectIndex is var her && her < 0) return;
        clothesRedrawn = false;
        string[] places = answer.Worn.Split(',', StringSplitOptions.RemoveEmptyEntries);
        static string List(IEnumerable<string> p) => string.Join(" and ", p.Select(Clothes.Called).Distinct());
        List<string>? done;
        var worn0 = wardrobe.Wears(her);
        switch (answer.Wish)
        {
            case Wish.Undress:
                done = wardrobe.TakeOff(her, spawnedName, places);
                if (done is { Count: 0 } && places.Length < 4 && wardrobe.Problem.Length == 0) Trouble($"I'm not wearing any {List(places)}.", "Glamourer says there's nothing there to take off.");
                break;
            case Wish.Dress:
                done = wardrobe.PutBack(her, spawnedName, places);
                // Bare because of an outfit, or more is missing than what she took off herself: then what she had on when she was last dressed.
                if (done != null && wardrobe.Problem.Length == 0) done.AddRange(wardrobe.DressAgain(her, spawnedName, places));
                if (done is { Count: 0 } && wardrobe.Problem.Length == 0)
                {
                    if (worn0 != null && worn0.GetValueOrDefault("Body").Item != 0) Trouble("i've already got it on", "You're already dressed.");
                    else Trouble("i don't know what i had on before. which outfit?", "You're undressed, but you don't know what you wore before, so you asked which outfit.");
                }
                break;
            default:
                // One item, by its name in the game.
                if (answer.Emote.Length > 0 && Clothes.Item(sight.Wearables.Keys, answer.Emote) is { } single && Clothes.Match(wardrobe.Designs(), answer.Emote) == null)
                {
                    var item = sight.Wearables[single];
                    if (worn0 != null && worn0.TryGetValue(item.Place, out var has) && has.Item == item.Id) { done = [$"{item.Name} already"]; break; }
                    justPutOn = wardrobe.PutOn(her, spawnedName, item.Place, item.Id);
                    done = justPutOn != null ? [item.Name] : null;
                    config.Swapped.RemoveAll(s => s.Who == spawnedName && s.Place == item.Place);
                    break;
                }
                // "Put on your hat" when that's what she took off.
                if (places.Length > 0 && places.All(p => wardrobe.Off(spawnedName).Contains(p))) { done = wardrobe.PutBack(her, spawnedName, places); break; }
                var designs = wardrobe.Designs();
                done = null;
                if (wardrobe.Problem.Length > 0) break;
                if (answer.Emote.Length > 0 && Clothes.Match(designs, answer.Emote) is { } design) { if (wardrobe.Wear(her, spawnedName, design))
                    {
                        done = [];
                        (config.Outfit, config.OutfitPieces) = (answer.Emote, Pieces(wardrobe.Wears(her)));
                        // The mods that go with it only load when she's made anew.
                        if (wardrobe.WantsRedraw(design)) Redraw();
                    }
                    break;
                }
                done = [];
                // Only shown here. The names of saved designs aren't sent to the AI.
                if (designs.Count == 0) Trouble("I don't have any other outfits saved.", "There are no saved Glamourer designs.");
                else
                {
                    brain.Said("Which one?", "You couldn't tell which saved outfit they meant, so you asked for its name.");
                    Say($"{(answer.Emote.Length > 0 ? "I can't find that one. " : string.Empty)}Which one? There's {string.Join(", ", designs.Take(6).Select(d => d.Name))}{(designs.Count > 6 ? $" and {designs.Count - 6} more" : string.Empty)}.", 0.5f);
                }
                break;
        }
        RecordLook();
        checkClothes = 1f;
        clothesTried = false;
        ChatLog($"   clothes: {answer.Wish} {answer.Worn} {(respawn ? "drawing her again" : "")} {(done == null ? "FAILED" : string.Join(",", done))} {wardrobe.Problem}\n");
        if (done == null || wardrobe.Problem.Length > 0) Trouble("Something's stuck, I can't change right now.", "Glamourer didn't let you change your clothes.");
    }

    private ICallGateSubscriber<int[], object?>? guests;

    /// <summary>
    /// Works with Slappy and Grabby. It only lets you touch players you've paired with, and characters another plugin introduces as its own.
    /// So she's introduced, by her slot, again and again while she's here. That's how it asks for it. None of its settings are touched.
    /// </summary>
    private void Slappy(float dt)
    {
        if (heldByFriend > 0) heldByFriend -= dt;
        if ((tellSlappy -= dt) <= 0)
        {
            tellSlappy = 1f;
            var worked = false;
            // Yours and friends', all in one go. The range is the one it accepts.
            var slots = friends.Slots.Append(present && actor.Settled ? actor.ObjectIndex : -1).Where(s => s is >= 200 and <= 239).ToArray();
            if (slots.Length > 0 || introduced)
                try
                {
                    guests ??= PluginInterface.GetIpcSubscriber<int[], object?>("GrabbySlappy.Actors.Guests");
                    guests.InvokeAction(slots);
                    worked = true;
                }
                catch (Dalamud.Plugin.Ipc.Exceptions.IpcError) { }
            introduced = slots.Length > 0 && worked;
            if (slots.Length > 0 && (worked != slappyKnows || !slappyTold))
            {
                ChatLog($"   slappy: {(worked ? "knows them" : "not there, or too old")}, slots {string.Join(", ", slots)}\n");
                slappyTold = true;
            }
            if (!worked) { embraced = false; hold.Clear(); hands.Clear(); }
            slappyKnows = worked;
        }
        quietTouch -= dt;
        foreach (var (what, left) in hands.ToList()) if (left - dt <= 0) hands.Remove(what); else hands[what] = left - dt;
        if (Objects.LocalPlayer is { } me2) friends.TellHeld(present && actor.Settled && (hold.Any || embraced || hands.Count > 0), hold.By(Touch.Carry) || embraced, me2.Address, actor.Address, dt);
        if (Objects.LocalPlayer is { } holder)
            foreach (var (whose, on) in gripping.ToList())
            {
                foreach (var (what, left) in on.ToList()) if (left - dt <= 0) on.Remove(what); else on[what] = left - dt;
                friends.TellGrip(whose, on.Count > 0, on.ContainsKey(Touch.Carry) || on.ContainsKey(Touch.Hug) || on.ContainsKey(Touch.Kiss), holder.Address, dt);
                if (on.Count == 0) gripping.Remove(whose);
            }
        // An emote you do at a friend's companion: hers is on their PC, so that's where she has to hear of it.
        if ((emoteLook -= dt) <= 0 && Objects.LocalPlayer is { } doer)
        {
            emoteLook = 0.1f;
            if (reactions.Begun((Character*)doer.Address) is not 0 and var did && Targets.Target is { } at && friends.Whose(at.Address) is { } theirs && Vector3.Distance(at.Position, doer.Position) < 7f) friends.DidAt(theirs, did);
        }
        if (!slappyKnows) return;
        var news = touches.Update(dt);
        if (touches.Restarted) { touches.Restarted = false; hold.Clear(); hands.Clear(); foreach (var on in gripping.Values) on.Clear(); embraced = false; }
        foreach (var touch in news)
        {
            // Its log hides names. While you've got someone targeted it's them, and from then on it's known what it calls them.
            var target = Targets.Target;
            if (friends.Whose(target?.Address ?? 0) is { } friend) (friendLabels[touch.Whom], herLabels) = (friend, [.. herLabels.Where(l => l != touch.Whom)]);
            // Nobody targeted: then it's the companion right by you.
            else if (target == null && !friendLabels.ContainsKey(touch.Whom) && !herLabels.Contains(touch.Whom) && Objects.LocalPlayer is { } self
                     && friends.Nearest(self.Position, People().Select(p => Vector3.Distance(p.Position, self.Position)).Append(present ? Vector3.Distance(follower.Position, self.Position) : 99f).Min()) is { } nearest) friendLabels[touch.Whom] = nearest;
            if (friendLabels.TryGetValue(touch.Whom, out var whose) && (!present || target?.Address != actor.Address))
            {
                friends.Touched(whose, touch.What, touch.Over);
                if (!gripping.TryGetValue(whose, out var on)) gripping[whose] = on = [];
                if (touch.Over) on.Remove(touch.What); else on[touch.What] = touch.What == Touch.Slap ? 1.2f : 120f;
                ChatLog($"{DateTime.Now:HH:mm:ss}   slappy: {touch.What}{(touch.Over ? " over" : "")} on a friend's companion\n");
                continue;
            }
            if (!present) continue;
            if (target?.Address == actor.Address) { herLabels.Add(touch.Whom); friendLabels.Remove(touch.Whom); }
            else if (!herLabels.Contains(touch.Whom) && (target != null || !Closest())) continue;
            ChatLog($"{DateTime.Now:HH:mm:ss}   slappy: {touch.What}{(touch.Over ? " over" : "")} ({touch.Whom})\n");
            var close = touch.What is Touch.Hug or Touch.Kiss;
            if (close) embraced = !touch.Over;
            hold.Heard(touch.What, touch.Over);
            // Hugs and kisses pose her already, so she shows how she feels about it afterwards.
            if (close == touch.Over && Objects.LocalPlayer is { } hand)
            {
                var (from, by) = (hand.GameObjectId, touch.What);
                void Answers() => mind.React(from, Reactions.AnswersTo(by, Leading), Focus.Layer.You, $"your {by.ToString().ToLowerInvariant()}");
                // After a hug she's only just been let go of.
                if (close) soon.Add((0.35f, Answers)); else Answers();
            }
            if (touch.Over) hands.Remove(touch.What); else hands[touch.What] = touch.What == Touch.Slap ? 1.2f : 120f;
            if (touch.Over) continue;
            // She shows it, but doesn't say anything about it: not every touch needs an answer. She does know about it when you bring it up.
            lately.Add(touch.What switch
            {
                Touch.Slap => "they slapped you", Touch.Hand => "they took your hand", Touch.Ears => "they touched your ears", Touch.Tail => "they pulled your tail", Touch.Hair => "they played with your hair",
                Touch.Poke => "they poked your belly", Touch.Hug => "they hugged you", Touch.Kiss => "they kissed you", Touch.Leash => "they put you on a leash", _ => "they picked you up",
            });
        }
    }

    private bool slappyTold, introduced;
    private readonly Dictionary<string, string> friendLabels = [];
    private float heldByFriend;

    /// <summary>A friend did an emote at her, like petting or a hug. She turns to them and reacts the way she does with you.</summary>
    private void EmoteByFriend(ushort emote, IGameObject? who)
    {
        if (!present || !dressed || !reactions.Answerable(emote)) return;
        string Friend() => who != null ? $"{names.Keep(who.Name.TextValue)}, a friend of theirs," : "a friend of theirs";
        var hug = reactions.IsHug(emote);
        var reacts = who != null && mind.React(who.GameObjectId, reactions.AnswersTo(emote), Focus.Layer.Social, $"a friend's {reactions.Called(emote).Split('/')[^1]}", hug);
        ChatLog($"{DateTime.Now:HH:mm:ss}   a friend: {reactions.Called(emote)}{(reacts ? string.Empty : who == null ? ", but she can't tell who" : ", but she's busy")}\n");
        if (who == null) return;
        if (reacts) checks.Fine(Checks.Area.Reacting); else HopeForAnswer(emote, "a friend's", follower.Position);
        if (reacts && reactions.EmotesWith(emote).FirstOrDefault() is { } name) lately.Add(hug ? $"{Friend()} hugged you, and you hugged them back" : $"{Friend()} did the {name} emote at you, and you reacted");
    }


    private void TouchedByFriend(Touch what, bool over, IGameObject? who)
    {
        if (!present) return;
        ChatLog($"{DateTime.Now:HH:mm:ss}   a friend: {what}{(over ? " over" : "")}\n");
        var close = what is Touch.Hug or Touch.Kiss;
        // She stays put for it, but not forever, in case the end of it never arrives.
        if (close) heldByFriend = over ? 0 : 60f;
        // Not everyone's version says who it was. Then it's whichever friend is nearest.
        who ??= People().Where(p => TieOf(p) >= Tie.Friend).OrderBy(p => Vector3.Distance(p.Position, follower.Position)).FirstOrDefault();
        if (close == over && who?.GameObjectId is { } from)
        {
            void Answers() => mind.React(from, Reactions.AnswersTo(what), Focus.Layer.Social, $"a friend's {what.ToString().ToLowerInvariant()}");
            if (close) soon.Add((0.35f, Answers)); else Answers();
        }
        if (!over) lately.Add(what switch
        {
            Touch.Slap => "a friend of theirs slapped you", Touch.Hand => "a friend of theirs took your hand", Touch.Hug => "a friend of theirs hugged you", Touch.Kiss => "a friend of theirs kissed you",
            Touch.Leash => "a friend of theirs put you on a leash", Touch.Carry => "a friend of theirs picked you up", _ => "a friend of theirs petted you",
        });
    }


    /// <summary>Nobody else is nearer to you than she is.</summary>
    private bool Closest() => Objects.LocalPlayer is { } you && People().All(p => Vector3.Distance(p.Position, you.Position) > Vector3.Distance(follower.Position, you.Position));

    private void Trouble(string line, string why)
    {
        deeds.Fail(why);
        brain.Said(line, why, Mark(answerIn));
        Say(line, 0.5f);
    }

    private static readonly float[] SideAngles = [0f, -MathF.PI / 2f, MathF.PI, MathF.PI / 2f]; // Front, right, back, left.

    private bool YouSit() => Objects.LocalPlayer is { } player && ((Character*)player.Address)->EmoteController.GetPosture() == FFXIVClientStructs.FFXIV.Client.Game.Control.EmoteController.Posture.SittingInChair;

    /// <summary>Picks the free seat you most likely mean and sends her to it.</summary>
    /// <param name="near">Right by you, rather than the one you're looking at.</param>
    /// <param name="at">Only seats on this piece of furniture.</param>
    private bool TakeSeat(bool near, bool other, Vector3? at = null)
    {
        if (Objects.LocalPlayer is not { } player) return false;
        var log = new StringBuilder();
        log.AppendLine($"== {DateTime.Now:HH:mm:ss} zone {ClientState.TerritoryType} you={player.Position:F2} facing={player.Rotation:F2} her={follower.Position:F2} near={near} other={other}");
        var people = Objects.Where(o => o.ObjectKind is ObjectKind.Pc or ObjectKind.EventNpc && o.Address != actor.Address).Select(o => o.Position).ToList();
        var options = new List<(float Cost, Vector3 At, float Facing)>();
        foreach (var seat in GameWorld.Seats(at ?? player.Position, near ? 5f : 15f))
        {
            if (at is { } on && new Vector2(seat.At.X - on.X, seat.At.Z - on.Z).Length() > 1.6f) continue;
            var line = $"seat {seat.At:F2} facing={seat.Facing:F2} sides={seat.Sides:X} active={seat.Active}";
            if (other && follower.SeatAt is { } mine && Vector3.Distance(mine, seat.At) < 0.5f) { log.AppendLine(line + " hers already"); continue; }
            if (people.Any(p => new Vector2(p.X - seat.At.X, p.Z - seat.At.Z).Length() < 0.45f && MathF.Abs(p.Y - seat.At.Y) < 1.2f)) { log.AppendLine(line + " taken"); continue; }
            var to = seat.At - player.Position;
            var off = MathF.Abs(Follower.WrapAngle(MathF.Atan2(to.X, to.Z) - player.Rotation));
            var cost = to.Length() + (near ? 0f : off * 2.5f) + MathF.Abs(to.Y) * 2f;
            // The sides you're allowed to sit from. If one is up against something, the other ones are better.
            for (var side = 0; side < 4; side++)
            {
                if (seat.Sides != 0 && (seat.Sides & 1 << side) == 0 || seat.Sides == 0 && side != 0) continue;
                var facing = Follower.WrapAngle(seat.Facing + SideAngles[side] + config.SeatTurns * MathF.PI / 2f);
                var room = world.Legroom(seat.At, facing);
                var ahead = new Vector3(MathF.Sin(facing), 0, MathF.Cos(facing));
                var towards = Vector3.Dot(ahead, Vector3.Normalize(follower.Position - seat.At + new Vector3(0.001f, 0, 0)));
                options.Add((cost + (room ? 0f : 20f) - towards * 0.3f, seat.At, facing));
                line += $" [side {side} room={room}]";
            }
            log.AppendLine(line);
        }
        var sat = false;
        foreach (var o in options.OrderBy(o => o.Cost).Take(12))
        {
            if (!follower.SitOn(o.At, o.Facing)) continue;
            log.AppendLine($"chose {o.At:F2} facing={o.Facing:F2}");
            sat = true;
            break;
        }
        if (!sat) log.AppendLine("nothing suitable");
        SeatLog(log.ToString());
        return sat;
    }

    private float onSeat;
    private bool fitted;

    /// <summary>Once she's sitting, checks where her hips really are and settles them onto the seat.</summary>
    private void FitSeat(float dt)
    {
        if (!follower.InChair || !follower.Seated || actor.Acting) { onSeat = 0; if (!follower.InChair) fitted = false; return; }
        if ((onSeat += dt) < 0.3f || CompanionActor.Hips(actor.Live) is not { } hips) return;
        var want = (Forward: Math.Clamp(config.HipsForward - hips.Forward, -0.9f, 0.9f), Up: Math.Clamp(config.HipsUp - hips.Up, -1.3f, 0.4f));
        var now = follower.SeatFit;
        // Breathing moves her hips a little. That shouldn't move her.
        if (fitted && MathF.Abs(want.Forward - now.Forward) + MathF.Abs(want.Up - now.Up) < 0.06f) return;
        var step = 1f - MathF.Exp(-5f * dt);
        follower.SeatFit = (now.Forward + (want.Forward - now.Forward) * step, now.Up + (want.Up - now.Up) * step);
        if (MathF.Abs(want.Forward - now.Forward) + MathF.Abs(want.Up - now.Up) > 0.01f) { fitted = false; return; }
        if (!fitted) SeatLog($"   her hips: up={hips.Up:F3} forward={hips.Forward:F3}, so she sits at up={want.Up:F3} forward={want.Forward:F3}\n");
        fitted = true;
        (config.FitForward, config.FitUp) = want;
        PluginInterface.SavePluginConfig(config);
    }

    private float youSatFor;

    /// <summary>When you sit on a chair yourself, notes how the game placed you on it, so she sits exactly the same way.</summary>
    private void LearnFromYou(float dt)
    {
        var was = youSatFor;
        youSatFor = YouSit() ? youSatFor + dt : 0f;
        if (youSatFor < 2.5f || was >= 2.5f || Objects.LocalPlayer is not { } player) return;
        var seats = GameWorld.Seats(player.Position, 1.5f).OrderBy(s => Vector3.Distance(s.At, player.Position)).ToList();
        if (seats.Count == 0) { SeatLog($"== you sat at {player.Position:F2}, no marker near\n"); return; }
        var seat = seats[0];
        var d = player.Position - seat.At;
        var ahead = new Vector3(MathF.Sin(player.Rotation), 0, MathF.Cos(player.Rotation));
        var forward = Vector3.Dot(d, ahead);
        var turned = Follower.WrapAngle(player.Rotation - seat.Facing);
        SeatLog($"== you sat at {player.Position:F3} facing={player.Rotation:F2}; seat {seat.At:F3} facing={seat.Facing:F2} sides={seat.Sides:X}; up={d.Y:F3} forward={forward:F3} turned={turned:F2}\n");
        if (CompanionActor.Hips((Character*)player.Address) is { } hips)
        {
            var up = d.Y + hips.Up;
            // Along a corner the game puts you in between two seats, so how far you are from this one says nothing. On a seat itself you're right at it.
            var front = hips.Forward;
            SeatLog($"   your hips compared to the seat: up={up:F3} forward={front:F3}, {forward:F3} away from it\n");
            // Anything else means it matched the wrong seat.
            if (MathF.Abs(up) < 0.4f && MathF.Abs(front) < 0.4f) (config.HipsUp, config.HipsForward) = (up, front);
        }
        // Only a seat with a single side says for sure which way "front" is.
        var sides = Enumerable.Range(0, 4).Where(i => (seat.Sides & 1 << i) != 0).ToList();
        if (sides.Count == 1) config.SeatTurns = ((int)MathF.Round(Follower.WrapAngle(turned - SideAngles[sides[0]]) / (MathF.PI / 2f)) + 4) % 4;
        PluginInterface.SavePluginConfig(config);
    }

    private bool chatLogOpen;
    private string loggedNotes = string.Empty;
    private string ChatLogPath => Path.Combine(PluginInterface.AssemblyLocation.DirectoryName!, "chat-log.txt");

    private readonly ConcurrentQueue<string> chatLogQueue = new();
    private int chatLogWriting;

    /// <summary>What was said and what she had to go on, kept between sessions. Only on this PC. The oldest part goes once it gets big.</summary>
    private void ChatLog(string text)
    {
        var notes = string.Join(" / ", memory.Notes);
        if (notes != loggedNotes) chatLogQueue.Enqueue($"   her notes: {loggedNotes = notes}\n");
        chatLogQueue.Enqueue(text);
        if (Interlocked.CompareExchange(ref chatLogWriting, 1, 0) == 0)
            System.Threading.Tasks.Task.Run(FlushChatLog);
    }

    private void FlushChatLog()
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            while (chatLogQueue.TryDequeue(out var line)) sb.Append(line);
            if (sb.Length == 0) return;
            if (!chatLogOpen || new FileInfo(ChatLogPath) is { Exists: true, Length: > 1_000_000 })
            {
                if (File.Exists(ChatLogPath) && new FileInfo(ChatLogPath).Length > 500_000)
                {
                    var old = File.ReadAllText(ChatLogPath);
                    File.WriteAllText(ChatLogPath, old[Math.Min(old.Length, old.IndexOf('\n', Math.Max(0, old.Length - 250_000)) + 1)..]);
                }
                if (!chatLogOpen) File.AppendAllText(ChatLogPath, $"\n===== {DateTime.Now:yyyy-MM-dd HH:mm} version {Version} =====\n");
                chatLogOpen = true;
            }
            File.AppendAllText(ChatLogPath, sb.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warning(e, "Couldn't save the chat log."); }
        finally
        {
            Interlocked.Exchange(ref chatLogWriting, 0);
            if (!chatLogQueue.IsEmpty && Interlocked.CompareExchange(ref chatLogWriting, 1, 0) == 0)
                System.Threading.Tasks.Task.Run(FlushChatLog);
        }
    }

    private uint watchedZone;
    private int gaveUp, pathReports;
    private readonly Queue<(Vector3 Hips, float Turned, string Line)> motion = new();
    private float motionIn, motionQuiet, lastTurned;

    /// <summary>
    /// When she goes round and round without having been told to, notes what she was doing: whether it's her walking and
    /// turning, or the animation that's playing. Only on this PC.
    /// </summary>
    private void WatchMotion(Character* her, float dt)
    {
        motionQuiet -= dt;
        if ((motionIn -= dt) > 0 || !actor.Settled || her == null) return;
        motionIn = 0.1f;
        if (CompanionActor.Hips(her) is not { } hips) return;
        var drawn = her->GameObject.DrawObject;
        var (sin, cos) = MathF.SinCos(follower.Rotation);
        var at = follower.Position + new Vector3(sin * hips.Forward, 0, cos * hips.Forward) with { Y = hips.Up };
        var turned = MathF.Abs(Follower.WrapAngle(follower.Rotation - lastTurned));
        lastTurned = follower.Rotation;
        var ids = her->Timeline.TimelineSequencer.TimelineIds.ToArray();
        var playing = string.Join(",", Enumerable.Range(0, Math.Min(4, ids.Length)).Select(i => ids[i]).Where(i => i != 0).Select(i => $"{i} {reactions.Called(i)}"));
        motion.Enqueue((at, turned, $"{DateTime.Now:HH:mm:ss.f} her={follower.Position:F2} rot={follower.Rotation:F2} model={(Vector3)drawn->Object.Position:F2} hips={hips.Forward:F2},{hips.Up:F2} {follower.Gait} {follower.Debug} anims={playing} held={reactions.Held?.Name} pose={idles.Pose} friend={heldByFriend:F0} slappy={embraced}"));
        if (motion.Count > 60) motion.Dequeue();
        if (motionQuiet > 0 || motion.Count < 60 || follower.Gait is Gait.Run) return;
        var points = motion.ToArray();
        var path = 0f;
        for (var i = 1; i < points.Length; i++) path += Vector3.Distance(points[i].Hips with { Y = 0 }, points[i - 1].Hips with { Y = 0 });
        var gone = Vector3.Distance(points[0].Hips with { Y = 0 }, points[^1].Hips with { Y = 0 });
        // A long way without getting anywhere, or turning more than a full circle.
        if (points.Sum(p => p.Turned) < 7f && (path < 3f || gone > path * 0.4f)) return;
        motionQuiet = 60f;
        var file = Path.Combine(PluginInterface.AssemblyLocation.DirectoryName!, "motion-log.txt");
        try { File.AppendAllText(file, $"== {Version}: hips went {path:F1} m and ended {gone:F1} m away, turned {points.Sum(p => p.Turned):F1}, zone {ClientState.TerritoryType}, you={Objects.LocalPlayer?.Position:F2}\n{string.Join("\n", points.Where((_, i) => i % 3 == 0).Select(p => p.Line))}\n"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { motionQuiet = 3600f; }
    }

    private Watchdog watchdog = null!;
    private Checks checks = null!;
    // What you told her that has her stay somewhere. Kept apart from what she thinks, so the two can be compared.
    private string askedToStay = string.Empty;
    private bool askedFirm = true;
    private int carried, answered, oneShots;
    private HashSet<ushort> yourEmotes = [];
    private float lookEmotes, sayChecks = 1800f;

    private string HowSheIs()
    {
        if (!present || Objects.LocalPlayer is not { } you) return "not here";
        return $"{mind.State} | {Vector3.Distance(you.Position, follower.Position):F1} m from you, keeps={reactions.Held?.Name ?? "nothing"} acting={reactions.Busy} others dance={mind.Partying} joined={mind.Floor.Joined} you told her to stay: {(askedToStay.Length > 0 ? askedToStay : "no")}, held={hold.Any || embraced} by friend={heldByFriend:F0}, dressed={dressed} respawn={respawn} thinking={thinking} unread={unread.Count}, pose={idles.Pose} {posedBy}, last deeds: {string.Join("; ", deeds.All.TakeLast(3).Select(d => $"{d.What} {d.How}{(d.Why.Length > 0 ? $" ({d.Why})" : "")}"))}";
    }

    /// <summary>Compares what she does with what she should be doing.</summary>
    private void Check(IGameObject you, float dt)
    {
        if ((sayChecks -= dt) <= 0) { sayChecks = 1800f; ChatLog($"{DateTime.Now:HH:mm:ss}   checked on her: {checks.Told}\n"); }
        // An emote of yours at her, seen from here and not by the part of her that reacts to it.
        if ((lookEmotes -= dt) <= 0)
        {
            lookEmotes = 0.1f;
            var did = reactions.Begun((Character*)you.Address, ref yourEmotes);
            if (did != 0 && Targets.Target?.Address == actor.Address && Vector3.Distance(you.Position, follower.Position) < 6.5f) HopeForAnswer(did, "your", you.Position);
        }
        var away = Vector3.Distance(you.Position, follower.Position);
        var friendHas = heldByFriend > 0 || friends.HeldAt != null;
        checks.Update(new Facts
        {
            Away = away, Running = follower.Gait == Gait.Run, AskedToStay = askedToStay.Length > 0 && (askedFirm || away < 16f) || reactions.Held is { Planted: true }, ThinksToStay = mind.ToldToStay && !friendHas, Errand = follower.Visiting || mind.Waiting > 0 || mind.Running != null,
            Wanders = follower.Wandering, Fighting = Condition[ConditionFlag.InCombat] || Condition[ConditionFlag.BoundByDuty], Taken = friendHas, HeldByYou = hold.Any || embraced || actor.Led != null, Thinking = thinking, Unread = unread.Count > 0,
            Steps = mind.Waiting, Changing = respawn || playSoon || whenBack != null || !dressed, Dancing = mind.Dancing && reactions.Held != null, ToldToDance = mind.Wants.Doing is { Told: true },
            Party = mind.Partying, MayDance = mind.Free && !mind.Floor.Refused && follower.Standing && !mind.ToldToStay && mind.Wants.Place.Kind is Mind.At.With or Mind.At.ByYou && away < 20f && posedBy.Length == 0 && idles.Hold == null && !thinking,
            InWater = follower.Still && world.Wet(follower.Position) && !world.Wet(you.Position) && askedToStay.Length == 0 && !friendHas, Apart = mind.Dancers.Count > 0 && mind.Dancers.Min(d => Vector3.Distance(d.At, follower.Position)) > 4f,
            PutOff = mind.Running is Focus.Layer.Social or Focus.Layer.You or Focus.Layer.Own, CutOff = !config.SyncPaused && friends.Waits, RuleDue = config.Rules is { Count: > 0 } && !mind.ToldToStay ? rules.Due(DateTime.UtcNow) : 0,
        }, dt);
    }

    /// <summary>Somebody did an emote at her that she has an answer to. So there should be one.</summary>
    private void HopeForAnswer(ushort did, string whose, Vector3 at)
    {
        var what = reactions.Called(did);
        var before = oneShots;
        var asked = carried;
        checks.Expect(Checks.Area.Reacting, $"no answer to {whose} emote", () => $"She didn't react to {whose} emote ({what})", 7f, () => oneShots != before,
            () => !present || !dressed || respawn || carried != asked || reactions.Held is { Planted: true } || hold.Any || embraced || heldByFriend > 0 || actor.Led != null || Objects.LocalPlayer is not { } you || Vector3.Distance(you.Position, at) > 3f && whose == "your" || !follower.Standing);
    }

    /// <summary>Told to do something, and a moment later it should show.</summary>
    private void HopeItShows(Answer step)
    {
        var mine = carried;
        var from = Objects.LocalPlayer?.Position ?? default;
        Func<bool>? shows = step.Wish switch
        {
            Wish.Wait => () => mind.Stays || reactions.Held != null || follower.Seated,
            Wish.Follow => () => !mind.ToldToStay,
            Wish.Go when step.At.Length == 0 && !step.Sit => () => Vector3.Distance(Objects.LocalPlayer?.Position ?? default, follower.Position) < 4.5f,
            Wish.Sit or Wish.Seat => () => follower.Seated || follower.UsingSeat || follower.InChair,
            Wish.GetUp => () => follower.Standing && Low() == null,
            Wish.Emote when step.At.Length == 0 && reactions.Lasts(step.Emote) => () => reactions.Held is { } held && held.Name.Equals(step.Emote, StringComparison.OrdinalIgnoreCase),
            Wish.Party => () => config.InParty != step.Other,
            Wish.LookAtMe => () => follower.InChair || follower.Seated || posedBy.Length > 0 || Objects.LocalPlayer is { } me0 && FacesNow(me0.Position),
            Wish.Target when !step.Other => () => follower.InChair || follower.Seated || posedBy.Length > 0 || (step.At.Length == 0 ? Objects.LocalPlayer : People().FirstOrDefault(p => p.Name.TextValue == step.At)) is { } whom && FacesNow(whom.Position),
            Wish.Go when step.At.Length > 0 => () => People().FirstOrDefault(p => p.Name.TextValue == step.At) is not { } them || Vector3.Distance(them.Position, follower.Position) < 3f,
            Wish.Nudge when step.At.Length > 0 => () => People().FirstOrDefault(p => p.Name.TextValue == step.At) is not { } them || Vector3.Distance(them.Position, follower.Position) < 1.6f && FacesNow(them.Position),
            Wish.ModOn => () => mods.TurnedOn(spawnedName).Any(m => Mods.Find([new(string.Empty, m.Name)], step.Emote).Count > 0) || mods.Listing(actor.ObjectIndex).Any(m => m.On && Mods.Find([new(string.Empty, m.Name)], step.Emote).Count > 0),
            Wish.Floor when step.Near => () => DanceSpot.Middle(around.Where(p => p.You || p.Tie >= Tie.Friend && Vector3.Distance(p.At, around[0].At) < 7f).Select(p => new Dancer(p.At, p.Facing)).ToList()) is { } middle && Vector3.Distance(middle, follower.Position) < 1.3f,
            Wish.Floor => () => mind.Dancers.Count == 0 || mind.Dancers.Min(d => Vector3.Distance(d.At, follower.Position)) < 3f && !world.Wet(follower.Position),
            _ => null,
        };
        if (shows == null) return;
        var what = Worded(step);
        checks.Expect(Checks.Area.Orders, $"told to {what}", () => $"She was told to {what}, and it doesn't look like it", step.Wish is Wish.LookAtMe or Wish.Target ? 5f : 13f, shows,
            () => !present || carried != mine || mind.Waiting > 0 || mind.Running != null && mind.Running != Focus.Layer.Order || hold.Any || embraced || heldByFriend > 0 || Vector3.Distance(Objects.LocalPlayer?.Position ?? default, from) > 6f);
    }

    private bool FacesNow(Vector3 at) => Vector3.Distance(at, follower.Position) < 0.3f || MathF.Abs(Follower.WrapAngle(MathF.Atan2(at.X - follower.Position.X, at.Z - follower.Position.Z) - follower.Rotation)) < 0.45f;

    private float lookGround;
    private float? groundUnder;

    /// <summary>Has a look at how she's doing. If something's off, it goes in the problem report. That stays on this PC.</summary>
    private void Watch(float dt)
    {
        if (!present || Objects.LocalPlayer is not { } you) { watchdog.Clear(); return; }
        var her = actor.Live;
        var drawn = her == null ? null : her->GameObject.DrawObject;
        if ((lookGround -= dt) <= 0)
        {
            lookGround = 0.5f;
            groundUnder = follower.Standing && follower.Still && world.Ground(follower.Position, out var y) ? y : null;
        }
        var ids = her == null ? [] : her->Timeline.TimelineSequencer.TimelineIds;
        var animated = false;
        foreach (var id in ids) animated |= id != 0;
        var led = actor.Led != null || hold.Any || embraced || heldByFriend > 0;
        Check(you, dt);
        watchdog.Update(new Look
        {
            At = follower.Position, Turned = follower.Rotation, Gait = follower.Gait, You = you.Position, Led = led, Ready = actor.Settled && dressed, Ground = groundUnder, Animated = animated || drawn == null,
            Follows = !mind.Stays && !follower.Wandering && !follower.UsingSeat && !follower.Frozen && !follower.Committed && follower.Standing && mind.Free,
            Plain = follower.Standing && !follower.UsingSeat && reactions.Held == null && posedBy.Length == 0,
            DrawnOff = drawn == null ? 0 : new Vector2(drawn->Object.Position.X - follower.Position.X, drawn->Object.Position.Z - follower.Position.Z).Length(),
            Note = $"{follower.Debug}{(reactions.Held is { } held ? $" held={held.Name}" : string.Empty)} pose={idles.Pose}",
        }, dt);
    }

    private readonly Dictionary<string, string> openRouterBalances = [];
    private readonly HashSet<string> openRouterBalanceAsked = [];
    private readonly ConcurrentQueue<(string Path, string Text, bool Overwrite, long Cap)> sideLogs = new();
    private int sideLogWriting;

    private void EnqueueLog(string path, string text, bool overwrite = false, long cap = 0)
    {
        sideLogs.Enqueue((path, text, overwrite, cap));
        if (Interlocked.CompareExchange(ref sideLogWriting, 1, 0) == 0)
            System.Threading.Tasks.Task.Run(FlushSideLogs);
    }

    private void FlushSideLogs()
    {
        try
        {
            while (sideLogs.TryDequeue(out var item))
            {
                try
                {
                    if (item.Cap > 0 && new FileInfo(item.Path) is { Exists: true, Length: var len } && len > item.Cap)
                    {
                        var old = File.ReadAllText(item.Path);
                        var from = old.IndexOf("\n\n", old.Length / 2, StringComparison.Ordinal);
                        File.WriteAllText(item.Path, from < 0 ? string.Empty : old[(from + 2)..]);
                    }
                    if (item.Overwrite) File.WriteAllText(item.Path, item.Text);
                    else File.AppendAllText(item.Path, item.Text);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warning(e, "Couldn't write log {Path}.", item.Path); }
            }
        }
        finally
        {
            Interlocked.Exchange(ref sideLogWriting, 0);
            if (!sideLogs.IsEmpty && Interlocked.CompareExchange(ref sideLogWriting, 1, 0) == 0)
                System.Threading.Tasks.Task.Run(FlushSideLogs);
        }
    }

    private void SaveProblem(string text)
    {
        var path = Path.Combine(PluginInterface.AssemblyLocation.DirectoryName!, "problems.txt");
        EnqueueLog(path, $"[{Version}, zone {ClientState.TerritoryType}] {text}", cap: 600_000);
    }

    private int seatLogs;
    private int emoteLogs;

    /// <summary>Which emotes she did and how each one ended.</summary>
    private void EmoteLog(string text)
    {
        if (text.Contains(" started")) oneShots++;
        var emoteName = ushort.TryParse(text.Split(' ')[0], out var which) ? reactions.Called(which) : "Pose";
        if (mind.Running != null && (text.Contains("replaced by") || text.Contains("CUT by"))) watchdog.Event($"{emoteName}: {text}, for {mind.About}");
        else watchdog.Emote(emoteName, text);
        if (emoteLogs >= 400) return;
        var id = ushort.TryParse(text.Split(' ')[0], out var n) ? n : (ushort)0;
        var line = $"{DateTime.Now:HH:mm:ss.f} {reactions.Called(id)} {text} | {follower.Gait} you={Vector3.Distance(follower.Position, Objects.LocalPlayer?.Position ?? default):F1}m away{(reactions.Held is { } held ? $", keeping up {held.Name}" : "")}\n";
        var path = Path.Combine(PluginInterface.AssemblyLocation.DirectoryName!, "emote-log.txt");
        var first = emoteLogs++ == 0;
        EnqueueLog(path, first ? $"{Version}\n{line}" : line, overwrite: first);
    }

    private void SeatLog(string text)
    {
        if (seatLogs >= 40) return;
        var path = Path.Combine(PluginInterface.AssemblyLocation.DirectoryName!, "seat-log.txt");
        EnqueueLog(path, text, overwrite: seatLogs++ == 0);
    }

    /// <summary>She has to be made anew, for new clothes or mods. The place it's asked from is noted, in case it happens too often.</summary>
    private void Redraw([System.Runtime.CompilerServices.CallerMemberName] string by = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!respawn) watchdog.Event($"drawn again, by {by} {line}");
        respawn = true;
    }

    /// <param name="hide">She's only out of sight, and comes back in a moment.</param>
    private void Remove(string newStatus, bool hide = false)
    {
        watchdog.Event(hide ? "out of sight for now" : $"taken away: {newStatus}");
        voices.Speaker = 0;
        embraced = slappyTold = false;
        hold.Clear();
        hands.Clear();
        wasHeld = wasLed = false;
        heldByFriend = 0;
        herLabels.Clear();
        hello = (string.Empty, string.Empty, Channel.Say);
        if (present && dressed && actor.Settled && sinceDressed > 4f) wardrobe.Remember(actor.ObjectIndex, spawnedName);
        if (present) PluginInterface.SavePluginConfig(config);
        hidden = hide && actor.Hide();
        if (hidden) hiddenIn = ClientState.TerritoryType; else actor.Despawn();
        checks.Clear();
        if (!respawn && back == null) friends.Gone();
        present = false;
        status = newStatus;
    }

    /// <summary>Puts her Glamourer automation back on and redraws her, keeping manual Glamourer changes it doesn't cover.</summary>
    private void Refresh()
    {
        if (!present || !actor.Drawn || Objects.LocalPlayer is not { } player) return;
        // Both only ever address her: one by full name and world, the other by her own slot.
        if (!Commands.ProcessCommand($"/glamour reapplyautomation p|{spawnedName}@{player.HomeWorld.Value.Name}"))
            Log.Warning("Glamourer isn't loaded.");
        // Penumbra's own redraw doesn't do anything for her.
        soon.Add((0.3f, () => { if (present) Redraw(); }));
    }

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (args.Target is not MenuTargetDefault target) return;
        if (!present || target.TargetName != spawnedName)
        {
            // Trading with or inviting someone who isn't real wouldn't work.
            if (friends.MenuFor(target.TargetName)) ChatLink.TrimMenu((AgentContext*)args.AgentPtr);
            return;
        }
        clicker.NativeMenuOpened = true;
        if (!ChatLink.TrimMenu((AgentContext*)args.AgentPtr))
            args.AddMenuItem(new MenuItem { Name = "Send Tell", PrefixChar = 'C', Priority = -1, OnClicked = _ => later.Enqueue(StartTell) });
        foreach (var (label, action) in MenuActions())
            args.AddMenuItem(new MenuItem { Name = label, PrefixChar = 'C', OnClicked = _ => later.Enqueue(action) });
    }

    private void StartTell()
    {
        if (Objects.LocalPlayer is not { } player) return;
        chat.StartTell(player.HomeWorld.Value.Name.ExtractText(), (ushort)player.HomeWorld.RowId);
    }

    private IEnumerable<(string, Action)> MenuActions()
    {
        yield return (mind.Stays ? "Follow Me" : "Wait Here", () => mind.Obey([new Answer(string.Empty, mind.Stays ? Wish.Follow : Wish.Wait)], Focus.Layer.Order));
        yield return ("Look at Me", () => mind.Obey([new Answer(string.Empty, Wish.LookAtMe)], Focus.Layer.Order));
        yield return (follower.Standing ? "Sit Down" : "Get Up", () => mind.Obey([new Answer(string.Empty, follower.Standing ? Wish.Sit : Wish.GetUp, Ground: true)], Focus.Layer.Order));
        yield return (config.InParty ? "Leave Party" : "Invite to Party", () => JoinParty(!config.InParty));
        yield return ("Refresh", Refresh);
        yield return ("Dismiss", () => wanted = false);
    }

    private void Draw()
    {
        viewport = ImGui.GetMainViewport().Pos;
        overWindow = ImGui.GetIO().WantCaptureMouse;
        Ui.Scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        DrawMenu();
        DrawParty();
        if (windowOpen) DrawWindow();
        if (mindOpen) DrawMind();
    }

    private void DrawParty()
    {
        if (pretends.Count == 0 || Objects.LocalPlayer == null || GameGui.GameUiHidden) return;
        // In a fight you'd be clicking on your real party there.
        if (Condition[ConditionFlag.InCombat]) return;
        if (partyRows.Clicks() is not { Who: not 0 } click) return;
        later.Enqueue(() => { if (Objects.FirstOrDefault(o => o.Address == click.Who) is { } one) Targets.Target = one; });
        if (click.Menu && click.Who == actor.Address) clicker.OpenMenu = true;
    }

    private void DrawMenu()
    {
        if (clicker.OpenMenu)
        {
            clicker.OpenMenu = false;
            ImGui.OpenPopup("##companionMenu");
        }
        if (!ImGui.BeginPopup("##companionMenu")) return;
        ImGui.TextDisabled(spawnedName);
        ImGui.Separator();
        if (ImGui.MenuItem("Send Tell")) later.Enqueue(StartTell);
        foreach (var (label, action) in MenuActions())
            if (ImGui.MenuItem(label)) later.Enqueue(action);
        ImGui.EndPopup();
    }

    /// <summary>What the game calls a job, or nothing if there's no such job.</summary>
    private static string JobName(int job)
        => job > 0 && Data.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow((uint)job, out var row) && row.Name.ExtractText() is { Length: > 0 } name
            ? System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name) : string.Empty;

    private void DrawJobs()
    {
        if (!Ui.Combo("##job", JobName(config.Job), ImGuiComboFlags.HeightLarge)) return;
        foreach (var row in Data.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>())
        {
            var job = (int)row.RowId;
            if (JobName(job) is not { Length: > 0 } name || !ImGui.Selectable($"{name}##job{job}", config.Job == job)) continue;
            config.Job = job;
            PluginInterface.SavePluginConfig(config);
            lookParty = 0;
        }
        ImGui.EndCombo();
    }

    private void DrawVoices()
    {
        if (!Ui.Combo("##voice", config.Voice == 0 ? "Automatic" : voices.Describe(config.Voice, config.VoiceGroup), ImGuiComboFlags.HeightLarge)) return;
        VoiceOption("Automatic", 0, string.Empty);
        // Hers first, then everyone else's.
        if (present && herVoices is { } hers) VoiceGroup(hers);
        foreach (var group in voices.Groups)
            if (!present || group.Name != herVoices?.Name) VoiceGroup(group);
        ImGui.EndCombo();
    }

    private void VoiceGroup(Voices.Group group)
    {
        ImGui.Separator();
        for (var i = 0; i < group.Ids.Length; i++) VoiceOption($"{group.Name} {i + 1}", group.Ids[i], group.Name);
    }

    // The list stays open, so you can click through and listen.
    private void VoiceOption(string label, ushort id, string group)
    {
        if (!ImGui.Selectable(label, config.Voice == id && config.VoiceGroup == group, ImGuiSelectableFlags.DontClosePopups)) return;
        config.Voice = id;
        config.VoiceGroup = group;
        PluginInterface.SavePluginConfig(config);
        later.Enqueue(reactions.Laughing);
    }

    /// <summary>Writes the last 30 seconds of movement and the nearby collision next to the plugin file.</summary>
    /// <param name="quiet">Another file to add it to, without saying so.</param>
    private void SaveReport(string? quiet = null)
    {
        if (!present || Objects.LocalPlayer is not { } player) { Chat.Print("Spawn her first.", "AI Companion"); return; }
        var text = new StringBuilder();
        text.AppendLine($"AI Companion movement report, zone {ClientState.TerritoryType}, distance {closeness:F1}");
        text.AppendLine("== Sounds");
        lock (voices.Heard) foreach (var line in voices.Heard) text.AppendLine(line);
        text.AppendLine("== Movement");
        foreach (var line in history) text.AppendLine(line);
        GameWorld.Describe(text, "you", player.Position);
        GameWorld.Describe(text, "her", follower.Position);
        if (quiet != null)
        {
            var file = Path.Combine(PluginInterface.AssemblyLocation.DirectoryName!, quiet);
            try { if (pathReports <= 1) File.WriteAllText(file, text.ToString()); else File.AppendAllText(file, text.ToString()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warning(e, "Couldn't save the movement report."); }
            return;
        }
        var path = Path.Combine(PluginInterface.AssemblyLocation.DirectoryName!, "movement-report.txt");
        File.WriteAllText(path, text.ToString());
        Chat.Print("Movement report saved.", "AI Companion");
    }

    private bool mindOpen;

    /// <summary>Where you write down who she is. Opened with a command only.</summary>
    private void DrawMind()
    {
        var self = config.Self ??= new();
        string Count(char part) => self.Lines(part).Count is > 0 and var n ? $"{n}" : string.Empty;
        string Tip(char part) => Sheet.Parts.First(s => s.Letter == part).Tip;
        Ui.Window("Her Mind###AiCompanionMind3", new Vector2(700, 540), ref mindOpen, "Her Mind", spawnedName.Split(' ')[0],
        [
            new('W', Icon(FontAwesomeIcon.IdCard), "Profile", Tip: "Who you are, who she is, and what you are to each other"), new('P', Icon(FontAwesomeIcon.Heart), "Personality", Count('P'), Tip('P')),
            new('B', Icon(FontAwesomeIcon.Walking), "Behavior", Count('B'), Tip('B')), new('L', Icon(FontAwesomeIcon.ThumbsUp), "Likes", Count('L'), Tip('L')),
            new('D', Icon(FontAwesomeIcon.ThumbsDown), "Dislikes", Count('D'), Tip('D')), new('O', Icon(FontAwesomeIcon.EllipsisH), "Anything Else", Count('O'), Tip('O')),
            new('X', Icon(FontAwesomeIcon.GraduationCap), "Learned", config.Learned is { Count: > 0 } known ? $"{known.Count}" : string.Empty, "What she learned from being corrected"),
        ], ref mindPage, (string.Empty, Ui.Faint), page =>
        {
            if (mindPart != page) (mindPart, mindLine) = (page, -1);
            if (page == 'W') DrawProfile(self); else if (page == 'X') DrawLearned(); else DrawPart(self, page);
        });
        // Closed while a line was open: nothing's being typed any more.
        if (!mindOpen) mindLine = -1;
    }

    private void DrawLearned()
    {
        var all = config.Learned ??= [];
        if (all.Count == 0) { ImGui.TextDisabled("Nothing yet"); return; }
        foreach (var one in all.OrderByDescending(l => l.When).ToList())
        {
            ImGui.PushID(one.Text);
            if (learnedOpen == one.Text)
            {
                Ui.Card();
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Ui.Width);
                ImGui.TextUnformatted(one.Text);
                ImGui.PopTextWrapPos();
                if (Ui.Button(string.Empty, "Remove", Ui.Kind.Danger)) { all.Remove(one); PluginInterface.SavePluginConfig(config); }
                ImGui.SameLine();
                if (Ui.Button(string.Empty, "Cancel")) learnedOpen = string.Empty;
                Ui.EndCard();
            }
            else if (Ui.Line(one.Text, "##learned", true)) learnedOpen = one.Text;
            ImGui.PopID();
        }
    }
    private string learnedOpen = string.Empty;

    private void DrawProfile(Sheet self)
    {
        void Saves(string tip)
        {
            if (ImGui.IsItemDeactivatedAfterEdit()) PluginInterface.SavePluginConfig(config);
            if (tip.Length > 0 && ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
        }
        void Long(string title, string tip, ref string text, int rows)
        {
            text ??= string.Empty;
            Ui.Card(title);
            ImGui.InputTextMultiline($"##{title}", ref text, 1000, new Vector2(Ui.Width, rows * ImGui.GetTextLineHeight() + 14f * Ui.Scale));
            Saves(tip);
            Ui.EndCard();
        }
        self.You ??= string.Empty;
        self.Her ??= string.Empty;
        Ui.Card("Names");
        Ui.Row("You");
        ImGui.InputTextWithHint("##you", "Names, with commas in between", ref self.You, 200);
        Saves("Names, nicknames or code words that mean you, the player");
        Ui.Row("Her");
        ImGui.InputTextWithHint("##her", "Names, with commas in between", ref self.Her, 200);
        Saves("Other names and nicknames for her");
        Ui.EndCard();
        Long("About You", "Who you are", ref self.AboutYou, 4);
        Long("About Her", "Who she is: age, race, job, where she's from, her past", ref self.AboutHer, 6);
        Long("What You Are to Each Other", "Like: we're sisters, I'm the older one", ref self.Between, 4);
    }

    /// <summary>Every line is shown whole, and a click on it opens it for editing.</summary>
    private void DrawPart(Sheet self, char letter)
    {
        var lines = self.Lines(letter);
        for (var i = 0; i <= lines.Count; i++)
        {
            if (mindLine == i)
            {
                Ui.Card();
                var done = EditLine(self, letter, i, Ui.Width);
                Ui.EndCard();
                if (done) break;
            }
            else if (i == lines.Count)
            {
                if (i > 0) Ui.Gap(2);
                if (Ui.Button(Icon(FontAwesomeIcon.Plus), "Add")) (mindLine, mindText, mindFocus) = (i, string.Empty, true);
            }
            else
            {
                if (Ui.Line(lines[i], $"##line{i}", self.IsHers(lines[i]))) (mindLine, mindText, mindFocus) = (i, Wrapped(lines[i], ImGui.GetContentRegionAvail().X - 60f * Ui.Scale), true);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(self.IsHers(lines[i]) ? "She added this. Click to edit" : "Click to edit");
            }
        }
    }

    private void DrawWipe()
    {
        var sure = true;
        if (!ImGui.BeginPopupModal("Wipe her memory?", ref sure, ImGuiWindowFlags.AlwaysAutoResize)) return;
        ImGui.TextUnformatted("This can't be undone.");
        ImGui.Spacing();
        if (Ui.Button(string.Empty, "Yes", Ui.Kind.Danger))
        {
            later.Enqueue(WipeMemory);
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (Ui.Button(string.Empty, "No")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private void ReadKeys()
    {
        keyRows = [.. (config.AiKeys ??= []).Select(k => new Access(k.Company ?? string.Empty, Secret.Unlock(k.Key ?? string.Empty), k.Address ?? string.Empty, k.Model ?? string.Empty))];
        keys = new Keys(keyRows);
        aiStatus = string.Empty;
    }

    /// <summary>Puts a key on the list and sees if it works. It's sent to the company it's from and to nobody else.</summary>
    private void AddKey(Access a)
    {
        if (keyRows.Any(k => k.Id == a.Id)) { keyProblem = "That key is already on the list"; return; }
        config.AiKeys.Add(new SavedKey { Company = a.Company, Key = Secret.Lock(a.Key), Address = a.Address });
        PluginInterface.SavePluginConfig(config);
        ReadKeys();
        (addingKey, keyInput, keyAddress, keyCompany, keyProblem) = (false, string.Empty, string.Empty, string.Empty, string.Empty);
        keyStates[a.Id] = (null, "Checking...");
        brain.Try(a).ContinueWith(t => later.Enqueue(() => keyStates[a.Id] = t.IsCompletedSuccessfully ? t.Result : (null, "Couldn't be checked")));
    }

    /// <summary>A line for a new key. The company is found by itself where the key tells, and asked for where it doesn't.</summary>
    private void DrawNewKey()
    {
        ImGui.SetNextItemWidth(Ui.Width - 40 * Ui.Scale);
        if (keyFocus) { ImGui.SetKeyboardFocusHere(); keyFocus = false; }
        var had = keyInput.Length;
        // Done once it's pasted, or once you're out of the box. Not while it's still being typed.
        if (ImGui.InputTextWithHint("##newkey", "Paste a key", ref keyInput, 400, ImGuiInputTextFlags.Password)) (keyProblem, keyDone) = (string.Empty, keyInput.Length - had >= 12);
        if (ImGui.IsItemDeactivatedAfterEdit()) keyDone = true;
        Ui.ToRight();
        if (Ui.IconButton(Icon(FontAwesomeIcon.Times), "##nokey")) { (addingKey, keyInput, keyAddress, keyCompany, keyProblem) = (false, string.Empty, string.Empty, string.Empty, string.Empty); return; }

        if (!keyDone) return;
        var key = keyInput.Trim();
        // An AI on your own computer has an address and no key.
        if (key.Contains("://") && Vendors.Address(key) is { } home && Vendors.AtHome(home)) { AddKey(new Access("own", string.Empty, home)); return; }
        if (!Vendors.Fits(key))
        {
            if (key.Length > 0) ImGui.TextColored(Ui.Warn, keyProblem.Length > 0 ? keyProblem : "That doesn't look like a key");
            return;
        }
        if (Vendors.From(key) is { } sure) { if (keyProblem.Length == 0) AddKey(new Access(sure.Id, key)); }
        else
        {
            Ui.Row("Which company?");
            if (Ui.Combo("##company", keyCompany == "own" ? "Another one" : Vendors.Of(keyCompany)?.Name ?? "Choose"))
            {
                // The ones whose keys would have been recognised can't be it.
                foreach (var v in Vendors.All.Where(v => v.Starts.Length == 0 || v.Id == "openai" && key.StartsWith("sk-")))
                    if (ImGui.Selectable(v.Name, keyCompany == v.Id)) keyCompany = v.Id;
                if (ImGui.Selectable("Another one", keyCompany == "own")) keyCompany = "own";
                ImGui.EndCombo();
            }
            var address = string.Empty;
            if (keyCompany == "own")
            {
                Ui.Row("Address");
                ImGui.InputTextWithHint("##address", "https://", ref keyAddress, 300);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("The company's website has it, often called \"base URL\".\nOnly use one you trust: your key is sent there.");
                address = Vendors.Address(keyAddress) ?? string.Empty;
            }
            if (Ui.Button(Icon(FontAwesomeIcon.Check), "Add", Ui.Kind.Main, keyCompany.Length > 0 && (keyCompany != "own" || address.Length > 0))) { AddKey(new Access(keyCompany, key, address)); return; }
        }
        if (keyProblem.Length > 0) ImGui.TextColored(Ui.Warn, keyProblem);
    }

    private SyncCode me;
    private bool finding;
    private readonly CancellationTokenSource closing = new();

    private void NewCode()
    {
        me = SyncCode.New();
        (config.UserCode, config.UserKey) = (me.Code, Secret.Lock(me.Key));
        PluginInterface.SavePluginConfig(config);
    }

    /// <summary>Connects if you've added anyone, or tells the server who your friends are now.</summary>
    private void UseSync()
    {
        if (config.SyncPaused) { friends.Stop(); return; }
        friends.Use(me, config.SyncServer ??= string.Empty, config.FriendCodes);
        if (finding || config.FriendCodes.Count == 0) return;
        finding = true;
        _ = Task.Run(() => Sync.Find(found => later.Enqueue(() =>
        {
            if (found == config.SyncServer) return;
            config.SyncServer = found;
            PluginInterface.SavePluginConfig(config);
            if (config.SyncPaused) return;
            friends.Use(me, found, config.FriendCodes);
        }), closing.Token));
    }

    /// <summary>A drop-down with your code to give to friends, a box to add theirs, and the ones you've added.</summary>
    private void DrawFriends()
    {
        Ui.Card("Your Code");
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(me.Code);
        ImGui.SameLine();
        if (Ui.Button(Icon(FontAwesomeIcon.Copy), "Copy")) { ImGui.SetClipboardText(me.Code); syncNote = "Copied"; }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Give it to friends.\nYou see each other's companions once you've both added each other.");
        Ui.EndCard();

        Ui.Card("Friends");
        Ui.Row("Sync");
        var syncs = !config.SyncPaused;
        if (Ui.Toggle("##sync", ref syncs))
        {
            config.SyncPaused = !syncs;
            PluginInterface.SavePluginConfig(config);
            later.Enqueue(UseSync);
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(syncs ? "On. Click to pause it, your friends stay on the list" : "Paused. You and your friends don't see each other's companions");
        ImGui.SetNextItemWidth(Ui.Width - ImGui.CalcTextSize("Add").X - 46 * Ui.Scale);
        var entered = ImGui.InputTextWithHint("##friend", "Friend's code", ref friendInput, 20, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        entered |= Ui.Button(string.Empty, "Add");
        if (entered)
        {
            var code = SyncCode.Read(friendInput);
            syncNote = code == null ? "That isn't a friend code. It's 6 letters and numbers." : code == me.Code ? "That's your own code" : config.FriendCodes.Contains(code) ? "Already added" : config.FriendCodes.Count >= 30 ? "30 friends is the most" : string.Empty;
            if (syncNote.Length == 0)
            {
                friendInput = string.Empty;
                config.FriendCodes.Add(code!);
                config.FriendsHidden = false;
                PluginInterface.SavePluginConfig(config);
                later.Enqueue(UseSync);
            }
        }
        if (syncNote.Length > 0) ImGui.TextDisabled(syncNote);
        var showing = !config.FriendsHidden;
        if (config.FriendCodes.Count > 0 && Ui.Fold(config.FriendCodes.Count == 1 ? "1 friend" : $"{config.FriendCodes.Count} friends", config.SyncPaused ? "paused" : $"{config.FriendCodes.Count(friends.Online)} online", ref showing))
        {
            config.FriendsHidden = !showing;
            PluginInterface.SavePluginConfig(config);
        }
        if (showing) foreach (var code in config.FriendCodes.ToArray())
        {
            var called = config.FriendNames.GetValueOrDefault(code, string.Empty);
            ImGui.BeginGroup();
            Ui.Dot(called.Length > 0 ? called : code, friends.Online(code) ? Ui.Good : Ui.Faint);
            if (called.Length > 0) { ImGui.SameLine(); ImGui.TextColored(Ui.Faint, code); }
            ImGui.EndGroup();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{friends.About(code)}\nRight-click to {(called.Length > 0 ? "change the name" : "give them a name")}");
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) { friendName = called; ImGui.OpenPopup($"##call{code}"); }
            NameFriend(code);
            Ui.ToRight();
            if (Ui.IconButton(Icon(FontAwesomeIcon.Times), $"##remove{code}"))
            {
                config.FriendCodes.Remove(code);
                config.FriendNames.Remove(code);
                PluginInterface.SavePluginConfig(config);
                later.Enqueue(UseSync);
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remove");
        }
        Ui.EndCard();
    }

    private string friendName = string.Empty;
    private void NameFriend(string code)
    {
        if (!ImGui.BeginPopup($"##call{code}")) return;
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(180 * Ui.Scale);
        var done = ImGui.InputTextWithHint("##name", $"Name for {code}", ref friendName, 40, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        done |= Ui.Button(string.Empty, "Save", Ui.Kind.Main);
        if (done)
        {
            // Without a name it's the code again.
            if (friendName.Trim() is { Length: > 0 } name) config.FriendNames[code] = name; else config.FriendNames.Remove(code);
            PluginInterface.SavePluginConfig(config);
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private char mindPart = 'P';
    // The line that's being edited, by its place, or one past the end for a new one.
    private int mindLine = -1;
    private string mindText = string.Empty;
    private bool mindFocus;

    /// <returns>True once it's done.</returns>
    private bool EditLine(Sheet self, char part, int line, float width)
    {
        if (mindFocus) { ImGui.SetKeyboardFocusHere(); mindFocus = false; }
        var rows = Math.Clamp(mindText.Count(c => c == '\n') + 2, 3, 12);
        ImGui.InputTextMultiline("##edit", ref mindText, 1000, new Vector2(width, rows * ImGui.GetTextLineHeight() + 14f * Ui.Scale));
        var save = Ui.Button(string.Empty, "Save", Ui.Kind.Main);
        ImGui.SameLine();
        var cancel = Ui.Button(string.Empty, "Cancel");
        var remove = false;
        if (line < self.Lines(part).Count)
        {
            ImGui.SameLine();
            remove = Ui.Button(string.Empty, "Remove", Ui.Kind.Danger);
        }
        if (save || remove) Forget(self.Change(part, line, remove ? string.Empty : mindText));
        if (save || cancel || remove) mindLine = -1;
        return save || cancel || remove;
    }

    /// <summary>You changed something she had put there, so the notes behind it don't hold any more either.</summary>
    private void Forget(List<string> notes)
    {
        foreach (var n in notes) memory.Drop(n);
        PluginInterface.SavePluginConfig(config);
    }

    /// <summary>With line breaks where it would run out of the box. They're only for editing, and go again when it's saved.</summary>
    private static string Wrapped(string text, float width)
    {
        var rows = new List<string>();
        var row = string.Empty;
        foreach (var word in text.Split(' '))
        {
            if (row.Length > 0 && ImGui.CalcTextSize($"{row} {word}").X > width) { rows.Add(row); row = word; }
            else row = row.Length == 0 ? word : $"{row} {word}";
        }
        rows.Add(row);
        return string.Join('\n', rows);
    }

    private float coreIn = 60f;
    private bool coring;
    private int coreMissed;

    /// <summary>Now and then she goes through what she remembers and adds the few most important things to her mind. Without a word about it.</summary>
    private void KeepCore(float dt)
    {
        if ((coreIn -= dt) > 0) return;
        coreIn = 60f;
        if (keys.Any && !thinking && Objects.LocalPlayer is { } writes && !Condition[ConditionFlag.BetweenAreas])
        {
            brain.Open = config.Open;
            brain.SimpleJson = config.SimpleJson;
            brain.CasualTyping = config.CasualTyping;
            brain.RpMode = config.RpMode;
            (brain.Self, brain.Attitude) = (config.Self ??= new(), config.Attitude ??= string.Empty);
            var pen = spawnedName.Length > 0 ? spawnedName : config.Name.Length > 0 ? config.Name : "Tina";
            brain.KeepDiary(keys, pen.Split(' ')[0], writes.Name.TextValue.Split(' ')[0], config.Bratty, config.Lead, doingNow: present ? Scene() : string.Empty);
        }
        if (coring || !keys.Any || !present || thinking || mindLine >= 0) return;
        var self = config.Self ??= new();
        var (fresh, big) = memory.NewSince(config.CoreAt);
        if (fresh == 0 || Sheet.Parts.All(p => self.Room(p.Letter) == 0)) return;
        // The first time as soon as there's something to go by. After that when enough has come together, or something big.
        var since = DateTime.Now - config.CoreAt;
        if (config.CoreAt == default ? fresh < 5 : !(big && since.TotalMinutes > 10 || fresh >= 6 && since.TotalHours > 1 || since.TotalHours > 24 && fresh >= 2)) return;
        var notes = memory.Notes.Where(coreMissed > 0 ? Sheet.Tame : Sheet.Fits).TakeLast(150).ToList();
        config.CoreAt = DateTime.Now;
        if (notes.Count == 0) return;
        coring = true;
        var wipes = memory.Wipes;
        var (she, you) = (spawnedName.Split(' ')[0], Objects.LocalPlayer?.Name.TextValue.Split(' ')[0] ?? "them");
        brain.Core(keys, self.Question(she, you), [.. notes.Select(n => Sheet.Clear(self.Known(n, you), she, you))]).ContinueWith(t => later.Enqueue(() =>
        {
            coring = false;
            if (memory.Wipes != wipes) return;
            // Not while you're typing in there. Then it's for the next time.
            if (!t.IsCompletedSuccessfully || t.Result == null || mindLine >= 0) 
            {
                // Some AIs won't read certain things, so the next time it's without those. And less and less often if it keeps going wrong.
                if (mindLine < 0) coreMissed = Math.Min(coreMissed + 1, 6);
                config.CoreAt = default;
                coreIn = 60f * MathF.Pow(3f, coreMissed);
                return;
            }
            coreMissed = 0;
            var added = self.Add(t.Result, notes, she, you);
            PluginInterface.SavePluginConfig(config);
            ChatLog($"{DateTime.Now:HH:mm:ss}   her mind: {added} added\n");
        }));
    }

    private static string Icon(FontAwesomeIcon icon) => icon.ToIconString();
    private char mainPage = 'H', mindPage = 'W';

    private void DrawWindow()
    {
        var called = spawnedName.Length > 0 ? spawnedName.Split(' ')[0] : config.Name.Length > 0 ? config.Name.Split(' ')[0] : "AI Companion";
        if (config.SmallWindow) { Ui.Small("AI Companion###AiCompanionSmall", 250, ref windowOpen, called, DrawSmall, () => Resize(false)); return; }
        var online = config.FriendCodes.Count(friends.Online);
        Ui.Window("AI Companion###AiCompanionMain2", new Vector2(700, 545), ref windowOpen, called, Version,
        [
            new('H', Icon(FontAwesomeIcon.Home), "Home"), new('C', Icon(FontAwesomeIcon.User), "Character"),
            new('K', Icon(FontAwesomeIcon.Key), "AI"), new('F', Icon(FontAwesomeIcon.UserFriends), "Friends", config.SyncPaused ? "off" : online > 0 ? $"{online}" : string.Empty, config.SyncPaused ? "Paused" : online > 0 ? $"{online} online" : string.Empty),
            new('D', Icon(FontAwesomeIcon.Book), "Diary"),
        ], ref mainPage, (present ? "Here" : wanted ? "On her way" : "Away", present ? Ui.Good : wanted ? Ui.Warn : Ui.Faint), page =>
        {
            switch (page)
            {
                case 'C': DrawCharacter(); break;
                case 'K': DrawKeys(); break;
                case 'F': DrawFriends(); break;
                case 'D': DrawDiary(); break;
                default: DrawHome(); break;
            }
        }, () => Resize(true));

        void Resize(bool small) { config.SmallWindow = small; PluginInterface.SavePluginConfig(config); }
    }

    /// <summary>The home page, in the tiny window.</summary>
    private void DrawSmall()
    {
        var half = (Ui.Width - ImGui.GetStyle().ItemSpacing.X) / 2f;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Ui.Width);
        Ui.Dot(status, present ? Ui.Good : wanted ? Ui.Warn : Ui.Faint);
        ImGui.PopTextWrapPos();
        DrawSpawn(half);
        if (!keys.Any || aiStatus.Length > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Ui.Warn);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Ui.Width);
            ImGui.TextUnformatted(keys.Any ? aiStatus : "She needs an AI key to really talk.");
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
            if (Ui.Button(Icon(FontAwesomeIcon.Key), keys.Any ? "Open Keys" : "Add a Key", width: Ui.Width)) { mainPage = 'K'; config.SmallWindow = false; PluginInterface.SavePluginConfig(config); }
        }
        if (Ui.Button(Icon(FontAwesomeIcon.Broom), "Clear Recent Chat", width: Ui.Width)) ClearRecentChat();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Forgets recent chat messages and the live scene snapshot,\nbut keeps her notes, diary, personality, rules, and learned phrases.");
        if (Ui.Button(Icon(FontAwesomeIcon.Trash), "Wipe Memory", Ui.Kind.Danger, width: Ui.Width)) ImGui.OpenPopup("Wipe her memory?");
        DrawWipe();
    }

    /// <summary>The buttons that bring her, send her away and load her look again.</summary>
    private void DrawSpawn(float width)
    {
        if (Ui.Button(Icon(wanted ? FontAwesomeIcon.SignOutAlt : FontAwesomeIcon.Magic), wanted ? "Dismiss" : "Spawn", Ui.Kind.Main, width: width))
        {
            wanted = !wanted;
            failures = 0;
            cooldown = 0;
        }
        ImGui.SameLine();
        if (Ui.Button(Icon(FontAwesomeIcon.SyncAlt), "Refresh", enabled: present, width: width)) later.Enqueue(Refresh);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Loads her look again");
    }

    private void DrawHome()
    {
        // Says why, if she isn't showing up.
        Ui.Hero(status);
        DrawSpawn(0);
        Ui.EndCard();

        if (!keys.Any || aiStatus.Length > 0)
        {
            Ui.Card(mark: Ui.Warn);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Ui.Width);
            ImGui.TextUnformatted(keys.Any ? aiStatus : "She needs an AI key to really talk.");
            ImGui.PopTextWrapPos();
            if (Ui.Button(Icon(FontAwesomeIcon.Key), keys.Any ? "Open Keys" : "Add a Key")) mainPage = 'K';
            Ui.EndCard();
        }

        Ui.Card("Memory");
        if (Ui.Button(Icon(FontAwesomeIcon.Broom), "Clear Recent Chat")) ClearRecentChat();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Forgets recent chat messages and the live scene snapshot,\nbut keeps her notes, diary, personality, rules, and learned phrases.");
        ImGui.SameLine();
        if (Ui.Button(Icon(FontAwesomeIcon.Trash), "Wipe Memory", Ui.Kind.Danger)) ImGui.OpenPopup("Wipe her memory?");
        DrawWipe();
        Ui.EndCard();
    }

    private void DrawCharacter()
    {
        Ui.Card("Who She Is");
        Ui.Row("Name");
        ImGui.InputText("##name", ref nameInput, 21);
        if (ImGui.IsItemDeactivatedAfterEdit() && nameInput != config.Name)
        {
            config.Name = nameInput;
            PluginInterface.SavePluginConfig(config);
            later.Enqueue(() => { if (present) Remove("Changing name..."); cooldown = 0.5f; });
        }
        if (present && ImGui.IsItemHovered()) ImGui.SetTooltip($"Listed as {spawnedName} in Glamourer and Penumbra");
        Ui.Row("Voice");
        DrawVoices();
        Ui.Row("Job");
        DrawJobs();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("What she's listed as in the party");
        Ui.EndCard();

        Ui.Card("How She Talks");
        var now = Attitude.Of(config.Bratty, config.Lead, config.Self ??= new(), config.Attitude ??= string.Empty);
        if (Ui.Between("##personality", "Sweet", "Bratty", ref config.Bratty)) Moved(now.SassFrom);
        if (ImGui.IsItemHovered() && Why(now.SassFrom, Persona.Name(now.Sass)) is { Length: > 0 } why0) ImGui.SetTooltip(why0.TrimStart('\n'));
        if (Ui.Between("##role", "Submissive", "Dominant", ref config.Lead)) Moved(now.LeadFrom);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(Orders.Often(now.Lead) switch { 0 => "She doesn't give you orders by herself", 1 => "She rarely gives you an order by herself", 2 => "She sometimes gives you an order by herself", _ => "She often gives you orders by herself" } + Why(now.LeadFrom, Persona.LeadName(now.Lead)));

        // Your latest word on it, so it goes before what you told her earlier.
        void Moved(Attitude.From from)
        {
            if (from == Attitude.From.Told) config.Attitude = string.Empty;
            PluginInterface.SavePluginConfig(config);
        }
        string Why(Attitude.From from, string name) => from switch
        {
            Attitude.From.Told => $"\nShe's {name.ToLowerInvariant()} now, because you told her to be: {config.Attitude}\nMove the slider to take that back",
            Attitude.From.Page => $"\nWith what's in her mind menu she comes out {name.ToLowerInvariant()}",
            _ => string.Empty,
        };
        Ui.Gap(2);
        Ui.Row("Maturity");
        var open0 = (float)config.Open;
        if (Ui.Amount("##maturity", ref open0, 0, Manners.Most, 1, Manners.Name(config.Open))) PluginInterface.SavePluginConfig(config);
        config.Open = (int)open0;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(Manners.Tip(config.Open));
        Ui.Row("Chat style");
        string[] rpNames = ["Auto", "Normal chat", "Hybrid (actions in *)", "Full roleplay"];
        var curRp = Math.Clamp(config.RpMode, 0, rpNames.Length - 1);
        if (Ui.Combo("##rpmode", rpNames[curRp]))
        {
            for (var ri = 0; ri < rpNames.Length; ri++)
                if (ImGui.Selectable(rpNames[ri], curRp == ri)) { config.RpMode = ri; PluginInterface.SavePluginConfig(config); }
            ImGui.EndCombo();
        }
        Ui.Row("Casual lowercase");
        if (Ui.Toggle("##casualtype", ref config.CasualTyping)) PluginInterface.SavePluginConfig(config);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Lowercase typing and stripped trailing periods");
        Ui.Row("Simple JSON");
        if (Ui.Toggle("##simplejson", ref config.SimpleJson)) PluginInterface.SavePluginConfig(config);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Smaller JSON schema for smaller OpenRouter / AI Horde models (reduces looping)");
        if (!string.IsNullOrEmpty(config.Attitude))
        {
            Ui.Row("Active attitude");
            ImGui.TextColored(Ui.Faint, config.Attitude.Length > 42 ? config.Attitude[..42] + "..." : config.Attitude);
            ImGui.SameLine();
            if (Ui.Button(string.Empty, "Clear")) { config.Attitude = string.Empty; PluginInterface.SavePluginConfig(config); }
        }
        Ui.EndCard();
    }

    private List<Memory.Day> diaryPages = [];
    private (int, DateTime) diaryMark = (-1, default);
    // The day that's open, or nothing for the latest.
    private DateTime? diaryAt;

    /// <summary>Her diary, only to read.</summary>
    private DateTime? diaryEditDate;
    private string diaryEditText = string.Empty, diaryEditMood = string.Empty;

    /// <summary>Her diary, readable, editable, deletable, and rewritable.</summary>
    private void DrawDiary()
    {
        if (memory.DiaryMark is var mark && mark != diaryMark) (diaryMark, diaryPages) = (mark, memory.Diary());
        void TriggerDiary(bool rewrite, DateTime? date = null)
        {
            brain.Open = config.Open;
            brain.SimpleJson = config.SimpleJson;
            brain.CasualTyping = config.CasualTyping;
            brain.RpMode = config.RpMode;
            (brain.Self, brain.Attitude) = (config.Self ??= new(), config.Attitude ??= string.Empty);
            var pen = spawnedName.Length > 0 ? spawnedName : config.Name.Length > 0 ? config.Name : "Tina";
            var you = Objects.LocalPlayer?.Name.TextValue.Split(' ')[0] ?? "you";
            brain.KeepDiary(keys, pen.Split(' ')[0], you, config.Bratty, config.Lead, force: true, doingNow: present ? Scene() : string.Empty, rewriteDate: rewrite ? date : null);
        }
        if (diaryPages.Count == 0)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Ui.Width);
            ImGui.TextDisabled(keys.Any ? "She hasn't written anything yet. It updates automatically as you talk, or click below to write it now." : "She needs an AI key to write a diary.");
            ImGui.PopTextWrapPos();
            if (keys.Any)
            {
                Ui.Gap(6);
                ImGui.BeginDisabled(brain.WritingDiary);
                if (Ui.Button(Icon(FontAwesomeIcon.Sync), brain.WritingDiary ? "Writing..." : "Write Diary Now")) TriggerDiary(false);
                ImGui.EndDisabled();
            }
            return;
        }
        var at = diaryAt is { } open && diaryPages.FindIndex(d => d.Date == open) is >= 0 and var found ? found : diaryPages.Count - 1;
        var page = diaryPages[at];
        var english = System.Globalization.CultureInfo.InvariantCulture;
        Ui.Card();
        var turn = Ui.Flip(page.Date.ToString(page.Date.Year == DateTime.Now.Year ? "dddd, MMMM d" : "MMMM d, yyyy", english), page.Mood, at, diaryPages.Count);
        if (turn != 0)
        {
            diaryAt = at + turn == diaryPages.Count - 1 ? null : diaryPages[at + turn].Date;
            diaryEditDate = null;
        }
        if (diaryEditDate == page.Date)
        {
            Ui.Row("Mood");
            ImGui.InputText("##diarymood", ref diaryEditMood, 40);
            ImGui.InputTextMultiline("##diarytext", ref diaryEditText, 4000, new Vector2(ImGui.GetContentRegionAvail().X, 180 * Ui.Scale));
            Ui.Gap(4);
            if (Ui.Button(Icon(FontAwesomeIcon.Check), "Save", Ui.Kind.Main))
            {
                memory.WriteDay(new Memory.Day(page.Date, diaryEditText.Trim(), diaryEditMood.Trim(), page.Written, Memory.KindNow));
                diaryEditDate = null;
                diaryMark = (-1, default);
            }
            ImGui.SameLine();
            if (Ui.Button(string.Empty, "Cancel")) diaryEditDate = null;
        }
        else
        {
            Ui.Read(Persona.Paragraphs(page.Text));
            Ui.Gap(6);
            if (Ui.Button(Icon(FontAwesomeIcon.Edit), "Edit"))
            {
                diaryEditDate = page.Date;
                diaryEditText = page.Text;
                diaryEditMood = page.Mood;
            }
            ImGui.SameLine();
            if (Ui.Button(Icon(FontAwesomeIcon.Trash), "Delete", Ui.Kind.Danger))
            {
                memory.DeleteDay(page.Date);
                diaryEditDate = null;
                diaryAt = null;
                diaryMark = (-1, default);
            }
            if (keys.Any)
            {
                ImGui.SameLine();
                ImGui.BeginDisabled(brain.WritingDiary);
                if (Ui.Button(Icon(FontAwesomeIcon.Sync), brain.WritingDiary ? "Writing..." : "Rewrite"))
                {
                    memory.DeleteDay(page.Date);
                    diaryMark = (-1, default);
                    TriggerDiary(true, page.Date);
                }
                ImGui.EndDisabled();
            }
        }
        Ui.EndCard();
    }

    private void LoadOpenRouterModels(bool force = false)
    {
        if (openRouterLoading || !force && openRouterLoaded) return;
        openRouterLoading = true;
        openRouterError = string.Empty;
        brain.OpenRouterModels(closing.Token).ContinueWith(t => later.Enqueue(() =>
        {
            openRouterLoading = false;
            if (t.IsCompletedSuccessfully)
            {
                openRouterModels = t.Result;
                openRouterLoaded = true;
                openRouterError = openRouterModels.Count == 0 ? "No models returned" : string.Empty;
            }
            else
            {
                openRouterLoaded = true;
                openRouterError = "Couldn't load models";
            }
        }));
    }

    private void DrawOpenRouterModel(int index, Access row)
    {
        LoadOpenRouterModels();
        var picked = openRouterModels.FirstOrDefault(m => m.Id.Equals(row.Model, StringComparison.OrdinalIgnoreCase));
        var shown = row.Model.Length == 0 ? "Auto (free models)" : picked?.Label ?? row.Model;
        Ui.Row("Model");
        if (Ui.Combo($"##model{index}", shown, ImGuiComboFlags.HeightLarge))
        {
            ImGui.SetNextItemWidth(MathF.Max(120 * Ui.Scale, ImGui.GetContentRegionAvail().X - 36 * Ui.Scale));
            if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            ImGui.InputTextWithHint($"##msearch{index}", "Search name, id, or free/paid...", ref openRouterSearch, 120);
            ImGui.SameLine(0, 4 * Ui.Scale);
            if (Ui.IconButton(Icon(FontAwesomeIcon.Sync), $"##mrefresh{index}")) LoadOpenRouterModels(true);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Refresh OpenRouter model list");
            ImGui.Separator();
            if (ImGui.Selectable($"Auto (free models)##mauto{index}", row.Model.Length == 0))
            {
                config.AiKeys[index].Model = string.Empty;
                PluginInterface.SavePluginConfig(config);
                ReadKeys();
                ImGui.CloseCurrentPopup();
            }
            if (openRouterLoading) ImGui.TextColored(Ui.Faint, "Loading models from openrouter.ai...");
            else if (openRouterError.Length > 0) ImGui.TextColored(Ui.Warn, openRouterError);
            var q = openRouterSearch.Trim();
            var matches = q.Length == 0
                ? openRouterModels
                : [.. openRouterModels.Where(m =>
                    m.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || m.Id.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || q.Equals("free", StringComparison.OrdinalIgnoreCase) && m.Free
                    || q.Equals("paid", StringComparison.OrdinalIgnoreCase) && !m.Free)];
            if (ImGui.BeginChild($"##mlist{index}", new Vector2(MathF.Max(280 * Ui.Scale, ImGui.GetContentRegionAvail().X), 240 * Ui.Scale), false))
            {
                if (!openRouterLoading && matches.Count == 0 && openRouterModels.Count > 0)
                    ImGui.TextColored(Ui.Faint, "No matching models");
                foreach (var m in matches)
                {
                    var selected = row.Model.Equals(m.Id, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable($"{m.Label}##{m.Id}", selected))
                    {
                        config.AiKeys[index].Model = m.Id;
                        PluginInterface.SavePluginConfig(config);
                        ReadKeys();
                        ImGui.CloseCurrentPopup();
                    }
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{m.Id}\n{(m.Free ? "Free" : "Paid")}");
                }
            }
            ImGui.EndChild();
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered() && picked != null) ImGui.SetTooltip($"{picked.Id}\n{(picked.Free ? "Free" : "Paid")}");
        if (openRouterLoaded && openRouterError.Length == 0 && row.Model.Length > 0 && picked == null)
            ImGui.TextColored(Ui.Warn, "Selected model isn't in OpenRouter's current catalog");
    }

    private void DrawKeys()
    {
        Ui.Card("Keys");
        for (var i = 0; i < keyRows.Count; i++)
        {
            var row = keyRows[i];
            var (works, says) = keyStates.TryGetValue(row.Id, out var state) ? state : (null, string.Empty);
            if (!row.Usable) works = false;
            ImGui.BeginGroup();
            Ui.Dot(row.Name, works == false ? Ui.Warn : Ui.Good);
            ImGui.SameLine(170 * Ui.Scale);
            if (row.Company == "openrouter" && openRouterBalanceAsked.Add(row.Id))
                brain.OpenRouterBalance(row, closing.Token).ContinueWith(t => later.Enqueue(() => { if (t.IsCompletedSuccessfully && t.Result.Length > 0) openRouterBalances[row.Id] = t.Result; }));
            var bal = row.Company == "openrouter" && openRouterBalances.TryGetValue(row.Id, out var b) && b.Length > 0 ? $"  {b}" : string.Empty;
            ImGui.TextColored(Ui.Faint, row.Shown + bal);
            ImGui.EndGroup();
            if (ImGui.IsItemHovered())
            {
                var orPicked = row.Company == "openrouter" && row.Model.Length > 0 ? openRouterModels.FirstOrDefault(m => m.Id.Equals(row.Model, StringComparison.OrdinalIgnoreCase)) : null;
                var isPaid = orPicked != null ? !orPicked.Free : row.Paid;
                ImGui.SetTooltip((says.Length > 0 ? says + "\n" : string.Empty) + (isPaid ? row.Company == "openrouter" ? "Paid (uses OpenRouter credits)" : "Paid, so you can set a limit on their website" : "Free"));
            }
            Ui.ToRight();
            var rightPos = ImGui.GetCursorScreenPos();
            var btnY = rightPos.Y;
            ImGui.SetCursorScreenPos(new Vector2(rightPos.X - 68 * Ui.Scale, btnY));
            ImGui.BeginDisabled(i == 0);
            if (Ui.IconButton(Icon(FontAwesomeIcon.ArrowUp), $"##up{i}") && i > 0)
            {
                (config.AiKeys[i - 1], config.AiKeys[i]) = (config.AiKeys[i], config.AiKeys[i - 1]);
                PluginInterface.SavePluginConfig(config);
                ReadKeys();
                ImGui.EndDisabled();
                break;
            }
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && i > 0) ImGui.SetTooltip("Move up");
            ImGui.SetCursorScreenPos(new Vector2(rightPos.X - 34 * Ui.Scale, btnY));
            ImGui.BeginDisabled(i == keyRows.Count - 1);
            if (Ui.IconButton(Icon(FontAwesomeIcon.ArrowDown), $"##down{i}") && i < keyRows.Count - 1)
            {
                (config.AiKeys[i + 1], config.AiKeys[i]) = (config.AiKeys[i], config.AiKeys[i + 1]);
                PluginInterface.SavePluginConfig(config);
                ReadKeys();
                ImGui.EndDisabled();
                break;
            }
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && i < keyRows.Count - 1) ImGui.SetTooltip("Move down");
            ImGui.SetCursorScreenPos(new Vector2(rightPos.X, btnY));
            if (Ui.IconButton(Icon(FontAwesomeIcon.Times), $"##drop{i}"))
            {
                config.AiKeys.RemoveAt(i);
                PluginInterface.SavePluginConfig(config);
                ReadKeys();
                break;
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remove");
            if (works == false && says.Length > 0) ImGui.TextColored(Ui.Warn, says);
            if (row.Company == "openrouter") DrawOpenRouterModel(i, row);
        }
        if (addingKey) DrawNewKey();
        else
        {
            if (Ui.Button(Icon(FontAwesomeIcon.Plus), "Add a Key")) (addingKey, keyFocus, keyDone) = (true, true, false);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Works with most AI companies, free ones too.\nThe first one is used first. When it's used up, the next one takes over.");
        }
        Ui.EndCard();
    }

    public void Dispose()
    {
        Framework.Update -= OnUpdate;
        ContextMenu.OnMenuOpened -= OnMenuOpened;
        Chat.ChatMessage -= OnChat;
        PluginInterface.UiBuilder.Draw -= Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleWindow;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleWindow;
        Commands.RemoveHandler(Command);
        if (shortCommand) Commands.RemoveHandler(Short);
        (Ui.Icons, Ui.Heading, Ui.Body, Ui.SwitchDark) = (null, null, null, null);
        heading.Dispose();
        body.Dispose();
        try
        {
            void All()
            {
                // Turned off for an update, most likely. She picks up from here when it's back.
                SaveNow(true);
                PluginInterface.SavePluginConfig(config);
                partyRows.Dispose();
                ChatLog($"{DateTime.Now:HH:mm:ss}   checked on her: {checks.Told}\n");
                Remove("Unloaded"); friends.Stop();
                share.Dispose();
            }
            if (Framework.IsInFrameworkUpdateThread) All();
            else Framework.RunOnFrameworkThread(All).Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception e) { Log.Error(e, "Couldn't remove the companion while unloading."); }
        faces.Save();
        archive.Save();
        mods.StopListening();
        closing.Cancel();
        FlushChatLog();
        FlushSideLogs();
        closing.Dispose();
        brain.Dispose();
        chat.Dispose();
        voices.Dispose();
        shaper.Dispose();
    }
}
