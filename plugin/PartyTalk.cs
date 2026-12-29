using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Works out which of your party messages are for her: the ones with her name in them, or any while you're looking at her. Has no game code in it.</summary>
public static class PartyTalk
{
    /// <returns>What you said to her, without her name around it, or null if it's not for her.</returns>
    /// <param name="looking">You have her targeted.</param>
    public static string? ForHer(string message, string name, bool looking = false)
    {
        message = message.Trim();
        var first = Regex.Escape(name.Split(' ')[0]);
        if (message.Length == 0) return null;
        if (first.Length < 2 || !Regex.IsMatch(message, $@"\b{first}\b", RegexOptions.IgnoreCase)) return looking ? message : null;
        // "Tina, sit" and "sit tina": her name isn't part of the order.
        var last = name.Contains(' ') ? $"( {Regex.Escape(name.Split(' ')[^1])})?" : string.Empty;
        var bare = Regex.Replace(message, $@"^\W*((hey|hi|ok|okay) )?{first}{last}\b[\s,:!.-]+", string.Empty, RegexOptions.IgnoreCase);
        bare = Regex.Replace(bare, $@"[\s,]+{first}{last}([.!?]*)$", "$2", RegexOptions.IgnoreCase);
        if (!name.Contains(' ')) bare = Regex.Replace(bare, @"\$2$", string.Empty);
        return bare.Trim().Length > 0 ? bare.Trim() : message;
    }
}

/// <summary>How the game writes a row of the party list. Has no game code in it.</summary>
public static class PartyNames
{
    /// <summary>The little box with a number in it.</summary>
    public static string Slot(int number) => number is >= 1 and <= 8 ? ((char)(0xE08F + number)).ToString() : string.Empty;

    /// <summary>Her name, with the level in front if yours has one there, in the same lettering.</summary>
    /// <param name="yours">What it says in your own row.</param>
    public static string Row(string yours, string name)
    {
        // The game's own small "Lv", and its small digits from zero up.
        var level = Regex.Match(yours, @"^(?<lv>\s*(?:\uE06A|Lv\.?|LV\.?)\s*)(?<digits>[0-9\uE060-\uE069]+)(?<gap>\s*)");
        if (!level.Success) return name;
        var one = level.Groups["digits"].Value[0] >= 0xE060 ? "\uE061" : "1";
        return level.Groups["lv"].Value + one + level.Groups["gap"].Value + name;
    }
}
