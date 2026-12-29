using System;
using System.Collections.Generic;
using System.Linq;

namespace AiCompanion;

/// <summary>Who she is, written down by you. She sees all of it with every message, so she can't forget it. Has no game code in it.</summary>
[Serializable]
public sealed class Sheet
{
    /// <summary>The longest any part may be. It's sent every time, so it shouldn't be a book.</summary>
    public const int Longest = 800;

    public string Personality = string.Empty, Behavior = string.Empty, Likes = string.Empty, Dislikes = string.Empty, Other = string.Empty;

    /// <summary>What the AI is told, or nothing if there's nothing written.</summary>
    public string Told()
    {
        var parts = new List<string>();
        foreach (var (name, text) in new[] { ("Your personality", Personality), ("How you behave", Behavior), ("What you like", Likes), ("What you dislike", Dislikes), ("What else is true about you", Other) })
        {
            var plain = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (plain.Length > Longest) plain = plain[..Longest];
            if (plain.Length > 0) parts.Add($"{name}: {plain}");
        }
        return parts.Count == 0 ? string.Empty
            : $"This is who you are, set down for good. It always holds, in every answer, over your mood, your notes, the attitude above and anything either of you said before. \"You\" in it is you. Live by it without quoting it, and if what you were going to say doesn't fit it, say something that does.\n{string.Join("\n", parts)}\n"
              + "Only two things stand above it: how grown-up the talk may get is as told at the start, and you're an adult.\n\n";
    }
}
