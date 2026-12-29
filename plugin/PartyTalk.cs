using System;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Works out which of your party messages are for her. Has no game code in it.</summary>
public sealed class PartyTalk
{
    private DateTime herTurn;

    /// <summary>She just said something in the party.</summary>
    public void SheSpoke(DateTime now) => herTurn = now;

    /// <summary>Somebody else did, so what you say next may well be for them.</summary>
    public void OthersSpoke() => herTurn = default;

    /// <returns>What you said to her, without her name around it, or null if it's not for her.</returns>
    /// <param name="alone">There's nobody else in the party.</param>
    public string? ForHer(string message, string name, bool targeted, bool alone, DateTime now)
    {
        message = message.Trim();
        if (message.Length == 0) return null;
        var first = Regex.Escape(name.Split(' ')[0]);
        var called = first.Length > 1 && Regex.IsMatch(message, $@"\b{first}\b", RegexOptions.IgnoreCase);
        if (!called && !targeted && !alone && now - herTurn > TimeSpan.FromSeconds(90)) return null;
        if (!called) return message;
        // "Tina, sit" and "sit tina": her name isn't part of the order.
        var last = name.Contains(' ') ? $"( {Regex.Escape(name.Split(' ')[^1])})?" : string.Empty;
        var bare = Regex.Replace(message, $@"^\W*((hey|hi|ok|okay) )?{first}{last}\b[\s,:!.-]+", string.Empty, RegexOptions.IgnoreCase);
        bare = Regex.Replace(bare, $@"[\s,]+{first}{last}([.!?]*)$", "$2", RegexOptions.IgnoreCase);
        if (!name.Contains(' ')) bare = Regex.Replace(bare, @"\$2$", string.Empty);
        return bare.Trim().Length > 0 ? bare.Trim() : message;
    }
}
