namespace AiCompanion;

/// <summary>Who goes first when several want something of her. Has no game code in it.</summary>
public static class Focus
{
    /// <summary>
    /// Who wants something of her, from what can wait to what can't. Whatever's higher cuts in, and she goes back to the rest afterwards:
    /// her own little ideas, what she's in the middle of, your standing rules, other people at her, you at her, and what you tell her.
    /// </summary>
    public enum Layer { Own, Main, Rule, Social, You, Order }

    /// <summary>May this cut in on what's going on?</summary>
    /// <param name="running">What she's busy with, or null.</param>
    /// <param name="planted">She's playing dead, asleep or the like, because you said so. Only you get her out of that.</param>
    public static bool Cuts(Layer by, Layer? running, bool planted = false)
        => by == Layer.Order || !(planted && by < Layer.Order) && (running is not { } now || by > now);
}
