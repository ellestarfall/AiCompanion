using System;

namespace AiCompanion;

/// <summary>What it does to how she carries herself, whether she'd rather follow or lead: where she looks, how close she stays, how much she goes her own way. Has no game code in it.</summary>
public static class Bearing
{
    // From submissive to dominant, and in between it slides.
    private static float Slide(int lead, float follows, float leads, float even = 1f)
        => lead < 50 ? follows + (even - follows) * Math.Max(0, lead) / 50f : even + (leads - even) * (Math.Min(100, lead) - 50) / 50f;

    /// <summary>How often her eyes go to you.</summary>
    public static float Watches(int lead) => Slide(lead, 1.8f, 0.6f);
    /// <summary>How much she wants to be right next to you.</summary>
    public static float Clings(int lead) => Slide(lead, 2.4f, 0.7f);
    /// <summary>How much she goes off and does as she likes.</summary>
    public static float Roams(int lead) => Slide(lead, 0.4f, 1.8f);
    /// <summary>For how many seconds she waits for you before she finds something to do herself.</summary>
    public static float Waits(int lead) => Slide(lead, 260f, 70f, 120f);
    /// <summary>How long she lets you wait for an answer. Somebody eager types at once.</summary>
    public static float Takes(int lead) => Slide(lead, 0.8f, 1.25f);

    public static bool Leads(int lead) => lead >= 63;
    public static bool Follows(int lead) => lead < 38;

    /// <summary>Little gestures for when nothing's going on, and whether they're meant for you.</summary>
    public static (string[] Emotes, bool ToYou) Gestures(int lead, bool some)
        => some && Leads(lead) ? (["beckon", "smirk", "poke", "chuckle", "me", "nod", "at ease"], true)
         : some && Follows(lead) ? (["bow", "smile", "blow kiss", "happy", "blush", "dote", "wave"], true)
         : (["stretch", "look around", "lookout", "smile", "happy", "blow kiss", "chuckle"], false);

    /// <summary>What she writes about when she writes first.</summary>
    public static string[] Ideas(int lead)
        => Leads(lead) ? ["tell them you've waited long enough and want their attention now", "decide what you two are doing next and tell them", "ask what they're doing, and expect a proper answer", "tell them one thing you like about how they've been, as the one whose opinion counts", "say what you've decided about the place you're in or somebody you can see", "bring up something they said they'd do and ask if it's done, but only if there is something like that"]
         : Follows(lead) ? ["ask if there's anything you can do for them", "tell them you missed them, in a few shy words", "ask if they'd like some company", "ask what they'd like you two to do next", "show them something small you noticed and hope they like it", "ask if you've been good, half joking"]
         : [];
}
