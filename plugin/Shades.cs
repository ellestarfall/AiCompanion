using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AiCompanion;

/// <summary>Puts what someone looks like into words. Has no game code in it.</summary>
public static class Shades
{
    /// <summary>What a person would call a color.</summary>
    /// <param name="squared">Red, green and blue the way the game keeps them, squared.</param>
    public static string Name(Vector3 squared)
    {
        var c = new Vector3(MathF.Sqrt(Math.Clamp(squared.X, 0, 1)), MathF.Sqrt(Math.Clamp(squared.Y, 0, 1)), MathF.Sqrt(Math.Clamp(squared.Z, 0, 1)));
        var most = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        var range = most - MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        var strong = most <= 0 ? 0 : range / most;
        if (most < 0.17f) return "black";
        if (strong < 0.12f) return most switch { < 0.32f => "nearly black", < 0.6f => "gray", < 0.85f => "silver", _ => "white" };
        var hue = range <= 0 ? 0 : most == c.X ? (c.Y - c.Z) / range : most == c.Y ? 2 + (c.Z - c.X) / range : 4 + (c.X - c.Y) / range;
        hue = (hue * 60 + 360) % 360;
        var name = hue switch
        {
            < 14 or >= 345 => strong < 0.45f && most > 0.7f ? "pink" : most < 0.3f ? "dark reddish" : "red",
            < 45 => most < 0.3f ? "very dark brown" : most < 0.72f ? "brown" : strong < 0.5f ? "blonde" : "orange",
            < 68 => most < 0.55f ? "olive brown" : strong < 0.55f ? "blonde" : "yellow",
            < 160 => "green",
            < 195 => "teal",
            < 250 => "blue",
            < 290 => "purple",
            _ => most > 0.7f ? "pink" : "magenta",
        };
        if (name.Contains(' ') || name is "blonde" or "brown" or "pink") return name;
        return most < 0.4f ? $"dark {name}" : strong < 0.35f && most > 0.7f ? $"pale {name}" : name;
    }

    /// <summary>The same for skin, which mostly goes by how light it is.</summary>
    public static string Skin(Vector3 squared)
    {
        var name = Name(squared);
        var light = MathF.Sqrt(Math.Clamp((squared.X + squared.Y + squared.Z) / 3f, 0, 1));
        if (name.Contains("blue") || name.Contains("green") || name.Contains("purple") || name.Contains("teal") || name is "gray" or "silver") return name;
        return light switch { < 0.3f => "very dark", < 0.52f => "dark", < 0.68f => "tan", < 0.85f => "fair", _ => "pale" };
    }

    /// <summary>How tall for their own kind, or nothing if it's in between.</summary>
    /// <param name="height">From 0 to 100.</param>
    public static string Tall(int height) => height switch { <= 15 => "very short for one", <= 35 => "on the short side for one", >= 85 => "very tall for one", >= 65 => "on the tall side for one", _ => string.Empty };

    /// <summary>One line about somebody.</summary>
    /// <param name="bare">Parts of the body with nothing on.</param>
    public static string Line(string kind, int height, string skin, string hair, string streaks, string eyes, IEnumerable<string> wears, IReadOnlyList<string> bare)
    {
        var parts = new List<string> { kind };
        if (Tall(height) is { Length: > 0 } tall) parts.Add(tall);
        if (skin.Length > 0) parts.Add($"{skin} skin");
        if (hair.Length > 0) parts.Add(streaks.Length > 0 && streaks != hair ? $"{hair} hair with {streaks} highlights" : $"{hair} hair");
        if (eyes.Length > 0) parts.Add(eyes.Contains(" and ") ? eyes : $"{eyes} eyes");
        var on = wears.ToList();
        if (on.Count > 0) parts.Add($"wearing {string.Join(" + ", on)}");
        if (bare.Count > 0) parts.Add($"no {string.Join(" or ", bare)}");
        return string.Join(", ", parts);
    }
}
