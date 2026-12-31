using System;
using System.Linq;

namespace AiCompanion;

/// <summary>Keeps her from standing like a statue: shifts pose now and then, with little fidgets in between.</summary>
public sealed class Idles(int seed = 0)
{
    private readonly Random random = seed == 0 ? new Random() : new Random(seed);

    // Lead-in and loop of the game's own idle poses (the ones players cycle with /cpose).
    private static readonly (ushort Intro, ushort Loop)[] Standing = [(3123, 3124), (3125, 3126), (3181, 3182), (3183, 3184), (7404, 7405), (7406, 7407)];
    private static readonly (ushort Intro, ushort Loop)[] Seated = [(3135, 3136), (3137, 3138), (3770, 3771)];
    private static readonly (ushort Intro, ushort Loop)[] InChair = [(3131, 3132), (3133, 3134), (8001, 8002), (8003, 8004)];

    /// <summary>She's on furniture, which has its own set of seated poses.</summary>
    public bool Chair;
    private (ushort Intro, ushort Loop)[] Poses(bool seated) => seated ? Chair ? InChair : Seated : Standing;

    // Stretching and looking around. The game's own idle fidgets (4 to 6) get cut off at once, so not those.
    // Checking her outfit and thinking (714, 736) go round and round, so they could only be broken off in the middle: not those either.
    private static readonly ushort[] Fidgets = [734, 713];

    // How long one thing gets before the next: getting into a pose takes a few seconds, and nobody goes straight on to something else.
    private const float Rest = 12f;
    private float since = 100f;

    /// <summary>She isn't in the middle of getting into or out of a pose, so something else won't interrupt it.</summary>
    public bool Rested => since >= Rest;


    /// <summary>
    /// A pose to keep instead of shifting around, or null. Numbered like /cpose and /dpose: 0 is the plain one.
    /// Only applies while she's sitting or standing, whichever it was meant for.
    /// </summary>
    public (bool Seated, int Number)? Hold;

    /// <summary>Which pose an animation belongs to, numbered the same way.</summary>
    public static (bool Seated, bool Chair, int Number)? PoseWith(ushort id)
    {
        foreach (var (poses, seated, chair) in new[] { (Standing, false, false), (Seated, true, false), (InChair, true, true) })
            if (Array.FindIndex(poses, p => p.Loop == id || p.Intro == id) is var at and >= 0) return (seated, chair, at + 1);
        return null;
    }

    /// <summary>The same, by the name of its file. Some are listed twice in the game, and then the number can be the other one.</summary>
    public static (bool Seated, bool Chair, int Number)? PoseNamed(string key)
    {
        if (System.Text.RegularExpressions.Regex.Match(key, @"(?:^|/)(?<how>[jsl]_)?pose(?<n>\d\d)_(?:start|loop)$") is { Success: true } named)
            return named.Groups["how"].Value switch { "" => (false, false, int.Parse(named.Groups["n"].Value)), "j_" => (true, false, int.Parse(named.Groups["n"].Value)), "s_" => (true, true, int.Parse(named.Groups["n"].Value)), _ => null };
        return key == "resident/idle" || key.EndsWith("/resident/idle") ? (false, false, 0) : key.Contains("event_base_ground") || key.Contains("jmn") ? (true, false, 0) : null;
    }

    private (ushort Intro, ushort Loop) Numbered(bool seated, int number)
    {
        var poses = Poses(seated);
        number %= poses.Length + 1;
        return number == 0 ? default : poses[number - 1];
    }

    /// <summary>Something's going on, like a talk. Nobody stretches in the middle of that.</summary>
    public bool Attentive;

    /// <summary>Changes pose right now.</summary>
    public void Next(bool seated)
    {
        var poses = Poses(seated);
        var at = Array.FindIndex(poses, p => p.Loop == Pose);
        (Intro, Pose) = poses[(at + 1) % poses.Length];
        // If she was asked to keep a pose, she keeps the new one.
        if (Hold is { } hold && hold.Seated == seated) Hold = (seated, (at + 1) % poses.Length + 1);
        until = 25f + random.NextSingle() * 20f;
        since = 0;
    }

    private float until, fidgetIn = 60f;
    private bool wasSeated;
    private ushort lastFidget;

    public ushort Pose { get => pose; private set { if (pose != value) since = 0; pose = value; } }
    private ushort pose;
    public ushort Intro { get; private set; }

    /// <summary>Returns a fidget to play now, or zero.</summary>
    /// <param name="starts">May begin something new. If not, she keeps the pose she's in: you taking a step is no reason to drop it.</param>
    public ushort Update(bool free, bool seated, float dt, bool busy = false, bool starts = true)
    {
        since += dt;
        // Goes on whatever she's doing, so walking about in between doesn't start it over.
        fidgetIn -= dt;
        // In the middle of an emote: leave her pose alone, or it would be cut off.
        if (busy && seated == wasSeated)
        {
            // And not straight on to the next thing when it's over.
            until = MathF.Max(until, Rest);
            return 0;
        }
        if (!free || seated != wasSeated)
        {
            wasSeated = seated;
            Pose = Intro = 0;
            until = 15f + random.NextSingle() * 20f;
            return 0;
        }
        if (Hold is { } keep && keep.Seated == seated)
        {
            (Intro, Pose) = Numbered(seated, keep.Number);
            return 0;
        }
        if ((until -= dt) > 0 || !starts || !Rested) return 0;
        until = 40f + random.NextSingle() * 50f;

        var roll = random.NextSingle();
        // A stretch or a look around is nice once in a while, not every half minute.
        if (!seated && fidgetIn <= 0 && !Attentive)
        {
            // Out of the pose first, then a moment of just standing there.
            if (Pose != 0)
            {
                Pose = Intro = 0;
                until = Rest;
                return 0;
            }
            fidgetIn = 180f + random.NextSingle() * 180f;
            var options = Fidgets.Where(f => f != lastFidget).ToArray();
            return lastFidget = options[random.Next(options.Length)];
        }
        if (Pose != 0 && roll < 0.65f)
        {
            Pose = Intro = 0;
            return 0;
        }
        var poses = Poses(seated).Where(p => p.Loop != Pose).ToArray();
        (Intro, Pose) = poses[random.Next(poses.Length)];
        return 0;
    }
}
