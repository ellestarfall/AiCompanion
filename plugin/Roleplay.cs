using System;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Notices when you're roleplaying, and gives her more room to write then. Has no game code in it.</summary>
public sealed class Roleplay
{
    private const RegexOptions Any = RegexOptions.IgnoreCase;
    private const string Rp = @"(rp|role[ -]?play)";
    // Something like *pats your head*. A lone star, or 2*3*4, isn't.
    private static readonly Regex Action = new(@"(?<![\w*])\*(?=[^\s*])[^*]*[^\s*]\*(?![\w*])");

    /// <summary>You asked for it, so it goes on until you say stop.</summary>
    public bool On { get; private set; }

    /// <summary>From before a reload.</summary>
    public void Resume() => On = true;

    /// <summary>What you typed without the actions, so what you do yourself isn't taken as an order.</summary>
    public static string Spoken(string message) => Regex.Replace(Action.Replace(message, " "), @"\s+", " ").Trim();

    /// <summary>Her own line for normal chat: without the actions, or without just the stars if that's all it was.</summary>
    public static string Plain(string say)
    {
        var rest = Regex.Replace(Spoken(say), @"^[\s,.!?…]+(?=\w)", string.Empty);
        return Regex.IsMatch(rest, @"\w") ? rest : say.Replace("*", string.Empty).Trim();
    }

    /// <summary>What it comes to once she has answered.</summary>
    /// <param name="judged">What she made of it, or null if she didn't say.</param>
    public static int Settle(int room, bool? judged, string say) => room >= 0 ? room : judged ?? Action.IsMatch(say) ? -room : 0;

    /// <param name="touched">It's from Slappy and Grabby, not something you wrote.</param>
    /// <returns>How many letters she may use, zero if this is normal chat, or below zero if she should judge that herself, with that many letters if it is.</returns>
    public int Room(string message, bool touched)
    {
        if (touched) return On ? 220 : 0;
        if (Regex.IsMatch(message, $@"\b(stop|end|quit|no more|enough|done with|pause) (the |this |our )?{Rp}(ing)?\b(?! ?walk)|^\W*(\(\()?ooc\b|\bout of character\b", Any))
        {
            On = false;
            return 0;
        }
        if (Regex.IsMatch(message, $@"\b(let'?s|lets|wanna|want to|want you to|start|begin|can we|can you|we should|time to|now|do some|continue|keep) (do |a |an |the |some |to )*{Rp}(ing)?\b(?! ?walk)|\b{Rp} (with me|mode|time|as|that|a scene|this)\b|^\W*{Rp}\W*$", Any)
            && !Regex.IsMatch(message, @"\b(don'?t|do not|never)\b", Any)) On = true;
        // The more you write, the more she does.
        var most = Math.Clamp(170 + message.Length, 220, 450);
        // You said so, or it has an action in it. Anything else depends on what it means, and that's for her to tell.
        return On || Action.IsMatch(message) ? most : -most;
    }
}
