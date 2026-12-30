using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina.Excel.Sheets;

namespace AiCompanion;

/// <summary>
/// Notices the player's emotes by watching which animations the player's character plays,
/// and picks something fitting for her to do back. Nothing goes through the server.
/// </summary>
internal sealed unsafe class Reactions(IDataManager data)
{
    // Rows of the game's ActionTimeline sheet.
    private const ushort Blush = 693, Bow = 694, Cheer = 695, Clap = 696, Comfort = 698, Cry = 699, Goodbye = 705, Wave = 706,
        Huh = 707, Joy = 708, Happy = 709, Chuckle = 711, Laugh = 712, Yes = 739, Salute = 725, Shocked = 729, Shrug = 730,
        Soothe = 732, Upset = 737, Hug = 3753, FistBump = 3766, EasternBow = 4829, Greeting = 6222, HighFive = 7393, BlowKiss = 692;

    // Keyed by the animation's short name, so every height and posture variant counts.
    private static readonly Dictionary<string, ushort[]> Answers = new()
    {
        ["stroke_top"] = [Blush, Happy, Chuckle],        // Pet
        ["stroke_side"] = [Blush, Happy, Chuckle],
        ["goodbye_st"] = [Wave, Wave, Greeting],         // Wave
        ["goodbye"] = [Goodbye, Wave],
        ["act_emot14"] = [Greeting, Wave],               // Greeting
        ["welcome"] = [Happy, Wave],
        ["hug"] = [Hug],                                 // A hug gets a hug.
        ["wedding_hug"] = [Hug],                         // Embrace
        ["blowkiss"] = [Blush, BlowKiss],
        ["sp04"] = [Blush, Happy],                       // Dote
        ["sp04_no_target"] = [Blush, Happy],
        ["comfort"] = [Happy, Bow],
        ["soothe"] = [Happy, Chuckle],
        ["poke"] = [Huh, Chuckle, Shocked],
        ["hirate"] = [Shocked, Upset, Cry],              // Slap
        ["bow"] = [Bow],
        ["act_emot11"] = [EasternBow],
        ["salute"] = [Salute],
        ["clap"] = [Happy, Bow],
        ["praise"] = [Joy, Bow],                         // Congratulate
        ["cheer"] = [Cheer, Joy],
        ["yes_st"] = [Happy, Yes],                       // Thumbs Up
        ["joy"] = [Joy, Clap],
        ["joy_st"] = [Happy],
        ["laugh"] = [Chuckle],
        ["laugh_st"] = [Laugh, Chuckle],
        ["cry"] = [Comfort, Soothe],
        ["orz"] = [Comfort, Soothe],                     // Disappointed
        ["sulk"] = [Comfort, Soothe],
        ["angry"] = [Shocked, Shrug],
        ["angry_st"] = [Shocked, Upset],
        ["comeon"] = [Yes],                              // Beckon: a nod, then she waits for you to settle
        ["fistbump"] = [FistBump],
        ["act_emot22"] = [HighFive],
    };

    private readonly Random random = new();
    private readonly Dictionary<ushort, string> names = new();
    private HashSet<ushort> playing = [], before = [];
    private ushort next, lastLaugh;
    private bool answering;

    /// <summary>How many times she's answered an emote or a touch with one of her own.</summary>
    public int Answered { get; private set; }

    /// <summary>An emote with no end of its own, like playing dead or dancing: how it starts, goes on and stops.</summary>
    /// <param name="Planted">Lying down and the like: she stays that way even if you walk off.</param>
    public sealed record Lasting(string Name, ushort Loop, ushort Intro, ushort Outro, bool Planted);

    /// <summary>The one she's keeping up until she's told otherwise.</summary>
    public Lasting? Held { get; private set; }

    /// <summary>Set for one update when she stops: how to get out of it.</summary>
    public ushort Outro { get; private set; }
    private ushort leaving;
    private float wait, busy;
    private readonly Dictionary<(ushort, int), ushort> seated = new();

    /// <summary>Asked before a reaction cuts in on something: a dance, or being on her way somewhere. She goes back to that afterwards, so whoever answers yes sees to it.</summary>
    public Func<Focus.Layer, bool>? Breaks;

    /// <summary>Can she react right now? A dance is no reason to ignore somebody, but playing dead or sleeping is.</summary>
    /// <param name="still">She's standing still. If not, she may be on her way to something that can wait.</param>
    private bool Reacts(Focus.Layer by, bool still = true)
    {
        if (Held is { Planted: true }) return false;
        // Walking along with you isn't something to stop for, a dance or an errand is.
        if (Held == null && still && !Busy) return true;
        if (Breaks?.Invoke(by) != true) return false;
        var outro = Held?.Outro ?? 0;
        Held = null;
        leaving = outro;
        next = 0;
        // Stands still for it, instead of walking off in between.
        Committed = true;
        return true;
    }

    /// <summary>True while she's in the middle of an emote.</summary>
    public bool Busy => busy > 0 || next != 0 || Acting;

    /// <summary>Set from the character: an animation is still running, so nothing should cut it short.</summary>
    public bool Acting;
    private float patience;

    /// <summary>What she's keeping up right now, like a dance, or zero.</summary>
    public ushort Dance { get; private set; }

    public void Reset() { next = Dance = Outro = leaving = 0; Held = null; Committed = false; busy = 0; before.Clear(); }

    /// <summary>Has her laugh, so you can hear her voice.</summary>
    public void Laughing()
    {
        // Alternates, because the same emote twice in a row wouldn't start over.
        next = lastLaugh = lastLaugh == Laugh ? Chuckle : Laugh;
        wait = busy = 0;
    }

    /// <summary>Returns an animation to play right now, or zero.</summary>
    public ushort Update(Character* player, Vector3 at, bool targeted, bool targetsOther, Follower her, float dt, out bool beckoned)
    {
        busy = MathF.Max(0, busy - dt);
        if (!Busy) Committed = false;
        beckoned = false;
        (before, playing) = (playing, before);
        playing.Clear();
        var toHer = her.Position - at;
        toHer.Y = 0;
        var distance = toHer.Length();
        // Only what you do while she's your target is meant for her.
        var aimed = targeted && distance < 7f;

        foreach (var id in player->Timeline.TimelineSequencer.TimelineIds)
        {
            if (id == 0 || !playing.Add(id)) continue;
            var name = Name(id);
            // Beckoning works from across the room, as long as it isn't meant for someone else.
            if (name == "comeon" && !before.Contains(id) && (targeted || !targetsOther)) beckoned = true;
            if (before.Contains(id) || !aimed || !Answers.TryGetValue(name, out var options) || !Reacts(Focus.Layer.You, her.Still)) continue;
            next = options[random.Next(options.Length)];
            answering = true;
            patience = 2f;
            wait = 0.7f + random.NextSingle() * 0.9f;
            if (her.Standing) her.FacePlayer();
        }

        Dance = 0;
        Outro = leaving;
        leaving = 0;
        if (Held is { } held)
        {
            // Gets up first if she has to. If that doesn't work out, she forgets about it.
            if (her.Standing && her.Still) { Dance = held.Loop; patience = 1f; }
            else if ((patience -= dt) <= 0) Held = null;
        }

        if (next == 0) { answering = false; return 0; }
        // Something she was told to do waits until she's stopped walking. A reaction just doesn't happen.
        if (!her.Still || !her.Standing && !her.Seated)
        {
            if ((patience -= dt) <= 0) next = 0;
            return 0;
        }
        // Lets her finish turning to you first.
        if ((wait -= dt) > 0 || her.Turning && wait > -1.5f) return 0;
        var play = her.Seated ? SeatedVersion(next, her.InChair ? 3 : 2) : next;
        next = 0;
        if (play == 0) return 0;
        if (answering) { answering = false; Answered++; }
        Committed = true; // Finishes it before she follows you again.
        busy = 0.6f; // After that, Acting says when it's over.
        return play;
    }

    // Dances that don't say so in their name.
    private static readonly HashSet<string> AlsoDances = ["songbird", "moonlift", "bee's knees", "side step", "get fantasy", "lali-ho", "popoto step", "box step", "heel toe", "goobbue do", "crimson lotus", "ritual prayer", "senor sabotender", "lali hop", "flame dance", "hum", "little ladies' dance"];

    /// <summary>Is this emote a dance that goes on until you stop?</summary>
    public bool IsDance(string emote)
    {
        if (dances.TryGetValue(emote, out var known)) return known;
        return dances[emote] = ByName.TryGetValue(emote, out var id) && Repeats(id) && (emote.Contains("dance") || AlsoDances.Contains(emote) || Called(id).Contains("dance"));
    }
    private readonly Dictionary<string, bool> dances = [];
    private readonly Dictionary<ushort, string?> danceOf = [];

    /// <summary>The dance somebody's doing, by its name, or null. A modded one goes by the emote it's on.</summary>
    public string? DanceOf(Character* who)
    {
        if (who == null) return null;
        foreach (var id in who->Timeline.TimelineSequencer.TimelineIds)
        {
            if (id == 0) continue;
            if (!danceOf.TryGetValue(id, out var dance)) danceOf[id] = dance = Repeats(id) ? EmotesWith(id).FirstOrDefault(IsDance) : null;
            if (dance != null) return dance;
        }
        return null;
    }

    /// <summary>Every full-body emote in the game by its name, lowercase.</summary>
    private Dictionary<string, ushort> ByName => byName ??= LoadNames();
    private Dictionary<string, ushort>? byName;

    private Dictionary<string, ushort> LoadNames()
    {
        var found = new Dictionary<string, ushort>();
        foreach (var emote in data.GetExcelSheet<Emote>())
        {
            var name = emote.Name.ExtractText().ToLowerInvariant();
            var id = (ushort)emote.ActionTimeline[0].RowId;
            // Changing pose is something she does herself. As an emote it would make her stand up for it.
            if (name.Length > 0 && id != 0 && !name.StartsWith("change pose")) found.TryAdd(name, id);
        }
        return found;
    }

    public IEnumerable<string> Names => ByName.Keys;

    /// <summary>Still in the middle of something she was asked to do.</summary>
    public bool Performing => Busy;

    /// <summary>Doing something on purpose, so she stands still for it until it's done.</summary>
    public bool Committed { get; private set; }

    /// <summary>Ends a lasting emote the way the game does, getting up off the floor if that's where she is.</summary>
    public void Release()
    {
        if (Held is not { } held) return;
        Held = null;
        leaving = held.Outro;
        busy = 0.6f;
    }

    private Lasting? LastingOf(string name)
    {
        foreach (var emote in data.GetExcelSheet<Emote>())
        {
            if (!emote.Name.ExtractText().Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            // The game keeps the start of a lasting emote next to its loop. The others don't have one.
            var (loop, intro) = ((ushort)emote.ActionTimeline[0].RowId, (ushort)emote.ActionTimeline[1].RowId);
            // Some dances go straight into the loop, though. Others that repeat, like petting, are only meant to be done once.
            if (loop == 0 || intro == 0 && !(Repeats(loop) && Called(loop).Contains("dance"))) return null;
            ushort outro = 0;
            if (emote.EmoteMode.ValueNullable?.EndEmote.ValueNullable is { } end && end.RowId != 0)
                outro = (ushort)(end.ActionTimeline[0].RowId != 0 ? end.ActionTimeline[0].RowId : end.ActionTimeline[1].RowId);
            return new Lasting(name, loop, intro, outro, name is "play dead" or "sleep" or "slump" or "lean");
        }
        return null;
    }

    /// <summary>Whether this one works sitting down, or she has to get up for it.</summary>
    public bool WorksSeated(string emote, bool chair) => ByName.TryGetValue(emote, out var id) && SeatedVersion(id, chair ? 3 : 2) != 0;

    /// <summary>The game has an animation with this number.</summary>
    public bool Exists(ushort id) => data.GetExcelSheet<ActionTimeline>().GetRowOrDefault(id) is { } row && row.Key.ExtractText().Length > 0;

    /// <summary>The game starts this one over when it reaches the end, instead of stopping.</summary>
    public bool Repeats(ushort id) => data.GetExcelSheet<ActionTimeline>().GetRowOrDefault(id) is { IsLoop: true };

    /// <summary>An animation's name in the game's files, for the log.</summary>
    public string Called(ushort id) => data.GetExcelSheet<ActionTimeline>().GetRowOrDefault(id)?.Key.ExtractText() ?? "?";

    private Dictionary<string, ushort>? byKey;

    /// <summary>Finds an animation by the name of its file, or zero.</summary>
    public ushort Find(string key)
    {
        if (byKey == null)
        {
            byKey = [];
            foreach (var row in data.GetExcelSheet<ActionTimeline>())
                if (row.RowId is > 0 and <= ushort.MaxValue && row.Key.ExtractText() is { Length: > 0 } name) byKey.TryAdd(name.ToLowerInvariant(), (ushort)row.RowId);
        }
        return byKey.GetValueOrDefault(key);
    }

    /// <summary>The emotes that use an animation, whether as their start, their loop or sitting down.</summary>
    public IEnumerable<string> EmotesWith(ushort id)
        => data.GetExcelSheet<Emote>().Where(e => e.Name.ExtractText().Length > 0 && e.ActionTimeline.Any(t => t.RowId == id)).Select(e => e.Name.ExtractText().ToLowerInvariant()).Where(ByName.ContainsKey).Distinct();

    /// <summary>Plays an animation that isn't an emote. One that repeats goes on until she's told to stop.</summary>
    public void PerformDirectly(ushort id, string name)
    {
        next = 0;
        wait = busy = 0;
        patience = 8f;
        if (Repeats(id)) { Held = new Lasting(name, id, 0, 0, false); busy = 0.6f; }
        else { next = id; Committed = true; }
    }

    public bool Knows(string emote) => ByName.ContainsKey(emote);

    /// <summary>Does it go on until she's told to stop?</summary>
    public bool Lasts(string emote) => ByName.TryGetValue(emote, out _) && LastingOf(emote) != null;

    /// <summary>Does an emote by name. Ones that go on forever, like dances, run for a while.</summary>
    /// <returns>Roughly how long it takes.</returns>
    public float Perform(string emote)
    {
        if (!ByName.TryGetValue(emote, out var id)) return 0.5f;
        if (LastingOf(emote) is { } lasting)
        {
            Held = lasting;
            patience = 8f;
            next = 0;
            busy = 0.6f;
            return 8f;
        }
        next = id;
        Committed = true;
        patience = 8f;
        wait = busy = 0;
        return 0.8f; // The animation itself holds her there. This is just a beat afterwards.
    }

    /// <summary>Is this an emote she has an answer to?</summary>
    public bool Answerable(ushort id) => id != 0 && Answers.ContainsKey(Name(id));

    private HashSet<ushort> yourLast = [];

    /// <summary>The emote somebody has just begun, if it's one a companion would react to, or zero.</summary>
    public ushort Begun(Character* who) => Begun(who, ref yourLast);

    /// <param name="last">What they were doing before. Whoever asks keeps their own.</param>
    public ushort Begun(Character* who, ref HashSet<ushort> last)
    {
        var now = new HashSet<ushort>();
        ushort found = 0;
        foreach (var id in who->Timeline.TimelineSequencer.TimelineIds)
            if (id != 0 && now.Add(id) && !last.Contains(id) && Answerable(id)) found = id;
        last = now;
        return found;
    }

    /// <summary>A friend did an emote at her: the same answer you'd get.</summary>
    /// <returns>Whether she reacts to it.</returns>
    public bool Answer(ushort id, bool still = true)
    {
        if (!Answers.TryGetValue(Name(id), out var options) || !Reacts(Focus.Layer.Social, still)) return false;
        next = options[random.Next(options.Length)];
            answering = true;
        patience = 2f;
        wait = 0.6f + random.NextSingle() * 0.8f;
        return true;
    }

    /// <summary>Reacts to being touched, unless she's busy with something.</summary>
    public void Feel(Touch what)
    {
        ushort[] options = what switch
        {
            Touch.Slap => [Shocked, Upset, Huh],
            Touch.Ears or Touch.Poke => [Chuckle, Blush, Huh],
            Touch.Tail or Touch.Hair => [Shocked, Huh, Upset],
            Touch.Hug => [Hug],
            Touch.Kiss => [Blush, Happy],
            _ => [],
        };
        if (options.Length == 0 || !Reacts(Focus.Layer.Social)) return;
        next = options[random.Next(options.Length)];
            answering = true;
        patience = 2f;
        wait = 0.1f;
    }

    /// <summary>Has her do something for a request.</summary>
    public void Play(Wish wish)
    {
        next = wish switch
        {
            Wish.Wave => Wave, Wish.Hug => Hug, Wish.Laugh => Chuckle, Wish.Bow => Bow, Wish.Cheer => Cheer, Wish.Nod => Yes,
            Wish.Blush => Blush, Wish.Comfort => Comfort, _ => (ushort)0,
        };
        Committed = next != 0;
        patience = 8f;
        wait = busy = 0;
    }

    /// <summary>The game has separate versions of emotes for sitting on the ground and on chairs. Zero if this one doesn't.</summary>
    private ushort SeatedVersion(ushort standing, int kind)
    {
        if (seated.TryGetValue((standing, kind), out var known)) return known;
        ushort found = 0;
        foreach (var emote in data.GetExcelSheet<Emote>())
        {
            if (emote.ActionTimeline[0].RowId != standing) continue;
            found = (ushort)emote.ActionTimeline[kind].RowId;
            break;
        }
        return seated[(standing, kind)] = found;
    }

    /// <summary>"emote_ajust/u_stroke_side" becomes "stroke_side".</summary>
    private string Name(ushort id)
    {
        if (names.TryGetValue(id, out var known)) return known;
        var name = string.Empty;
        if (data.GetExcelSheet<ActionTimeline>().GetRowOrDefault(id) is { } row)
        {
            var key = row.Key.ExtractText();
            if (key.StartsWith("emote"))
            {
                name = key[(key.LastIndexOf('/') + 1)..];
                if (name.Length > 2 && name[1] == '_' && name[0] is ('u' or 'j' or 's')) name = name[2..];
                else if (name.StartsWith("add_")) name = name[4..];
            }
        }
        return names[id] = name;
    }
}
