using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;

namespace AiCompanion;

/// <summary>Everything about this very moment, in one place: what she's doing, what's been going on, and what was left open. So a reload is only a blink for her. Has no game code in it.</summary>
public sealed class Snapshot
{
    public DateTime When { get; set; }
    /// <summary>Where she is and what she's doing, or null if she isn't out.</summary>
    public Doing? Doing { get; set; }
    /// <summary>Where she's to be, whom she's turned to and what she does, and how that was before she was sent off.</summary>
    public Mind.Life? Wants { get; set; }
    public Mind.Life? Earlier { get; set; }
    public List<Lately.Entry> Lately { get; set; } = [];
    public List<Deeds.Deed> Deeds { get; set; } = [];
    /// <summary>What she's told you to do, and how that went before.</summary>
    public Demand? Wanted { get; set; }
    public List<Demand>? Demands { get; set; }
    public string LastDance { get; set; } = string.Empty;
    public string DidDance { get; set; } = string.Empty;
    public bool NoDancing { get; set; }
    /// <summary>What you told her that has her stay somewhere, or nothing. Null in files from before this was noted.</summary>
    public string? AskedToStay { get; set; }
    /// <summary>She had joined in with others dancing.</summary>
    public bool Joined { get; set; }
    /// <summary>Where you're in the middle of roleplaying.</summary>
    public List<string> Scenes { get; set; } = [];

    private static readonly JsonSerializerOptions Form = new() { IncludeFields = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public string Text() => JsonSerializer.Serialize(this, Form);

    public static Snapshot? Read(string text)
    {
        try { return JsonSerializer.Deserialize<Snapshot>(text, Form); }
        catch (Exception e) when (e is JsonException or NotSupportedException) { return null; }
    }

    public static Snapshot? Load(string path)
    {
        try { return File.Exists(path) ? Read(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static readonly object Gate = new();
    private static DateTime latest;

    /// <summary>Swapped in, so a crash can't leave half a file.</summary>
    /// <param name="when">When it was taken. An older one never replaces a newer one.</param>
    public static void Save(string path, string text, DateTime when = default)
    {
        lock (Gate)
        try
        {
            if (when < latest) return;
            latest = when;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".new", text);
            File.Move(path + ".new", path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Where she was and what she was doing, so she can carry on after going away for a moment.</summary>
[Serializable]
public sealed class Doing
{
    public DateTime When;
    public uint Zone;
    public float X, Y, Z, Facing;
    /// <summary>What she's keeping up is a mod's own animation instead of an emote: its number.</summary>
    public ushort Loop;
    /// <summary>The mod whose pose she's in.</summary>
    public string Posed = string.Empty;
    /// <summary>The mod she holds that standing pose for.</summary>
    public string HeldBy = string.Empty;
    public bool Stay, Sitting, Turned;
    /// <summary>She stays because she was told to, and not only for a dance or to stand with the others.</summary>
    public bool Told;
    /// <summary>Animations of mods that aren't emotes, by the mod's name.</summary>
    public Dictionary<string, ushort>? Loops;
    /// <summary>The seat she's on, and which way it faces.</summary>
    public float[]? Seat;
    /// <summary>A dance or the like that she's keeping up.</summary>
    public string Emote = string.Empty;
    public bool Holds, HoldsSeated;
    public int HoldsNumber;
    public ulong Aim;
    /// <summary>What she'd found out people go through there, like the water in a bath.</summary>
    public float[][]? Through;

    [System.Text.Json.Serialization.JsonIgnore] public List<Answer> Todo = [];
    [System.Text.Json.Serialization.JsonIgnore] public Vector3 At => new(X, Y, Z);
}
