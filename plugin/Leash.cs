using System;
using System.Numerics;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>
/// A leash from her hand to your neck. It's only a drawing: it hangs, swings and pulls tight, but it never moves you, and the game doesn't know about it.
/// Has no game code in it.
/// </summary>
public sealed class Leash
{
    public const int Points = 18;
    /// <summary>How long it is. Further apart than that it's tight, and it stretches so it never lets go by itself.</summary>
    public const float Length = 3f;

    private readonly Vector3[] now = new Vector3[Points], was = new Vector3[Points];
    private bool hangs;
    private float left;

    public ReadOnlySpan<Vector3> Rope => hangs ? now : [];
    public bool Tight { get; private set; }

    public void Drop() { hangs = false; Tight = false; }

    /// <param name="hand">Where she holds it.</param>
    /// <param name="neck">Where it's fastened.</param>
    /// <param name="floor">How high the ground is, so it lies on it.</param>
    public void Update(Vector3 hand, Vector3 neck, float floor, float dt)
    {
        var apart = Vector3.Distance(hand, neck);
        if (!float.IsFinite(apart) || apart > 30f) { Drop(); return; }
        // New, or one of you is suddenly somewhere else: it starts out straight.
        if (!hangs || Vector3.Distance(now[0], hand) > 4f || Vector3.Distance(now[^1], neck) > 4f)
        {
            for (var i = 0; i < Points; i++) now[i] = was[i] = Vector3.Lerp(hand, neck, i / (Points - 1f));
            (hangs, left) = (true, 0);
        }
        Tight = apart > Length * 0.97f;
        var piece = MathF.Max(Length, apart * 1.004f) / (Points - 1);
        // Always in steps of the same size, so it swings the same at any frame rate.
        const float step = 1f / 120f;
        left = MathF.Min(left + dt, 0.1f);
        while (left >= step)
        {
            left -= step;
            for (var i = 1; i < Points - 1; i++)
            {
                var speed = (now[i] - was[i]) * 0.985f;
                if (speed.Length() > 0.25f) speed *= 0.25f / speed.Length();
                was[i] = now[i];
                now[i] += speed + new Vector3(0, -9.8f * step * step, 0);
            }
            for (var again = 0; again < 14; again++)
            {
                (now[0], now[^1]) = (hand, neck);
                for (var i = 0; i < Points - 1; i++)
                {
                    var d = now[i + 1] - now[i];
                    var length = d.Length();
                    if (length < 0.0001f || length <= piece) continue;
                    var fix = d * ((length - piece) / length);
                    if (i == 0) now[1] -= fix;
                    else if (i == Points - 2) now[i] += fix;
                    else { now[i] += fix / 2f; now[i + 1] -= fix / 2f; }
                }
                for (var i = 1; i < Points - 1; i++) if (now[i].Y < floor + 0.02f) { now[i].Y = floor + 0.02f; was[i] = Vector3.Lerp(was[i], now[i], 0.3f); }
            }
        }
        (now[0], now[^1]) = (hand, neck);
    }

    /// <summary>"Put the leash on me", "leash me", "take it off me": on, off, or null if it's about something else.</summary>
    public static bool? Asked(string message)
    {
        const RegexOptions any = RegexOptions.IgnoreCase;
        if (Regex.IsMatch(message, @"\b(un ?leash|let) me\b.{0,12}$|\blet me off\b.{0,8}\bleash\b|\b(take|get|remove)\b.{0,6}\b(the|this|that|my|ur|your) (leash|lead)\b.{0,6}\boff\b|\b(take|get) off (the|this|that|my) (leash|lead)\b|\b(remove|unclip|undo|drop) (the|this|that|my) (leash|lead)\b|\boff (the|this|my) leash\b", any)
            && Regex.IsMatch(message, "leash|lead", any)) return Regex.IsMatch(message, @"\b(don'?t|do not|never|not)\b", any) ? null : false;
        if (Regex.IsMatch(message, @"\b(don'?t|do not|never|not|why|when|if|did|would|could you ever|what)\b", any)) return null;
        return Regex.IsMatch(message, @"\bleash me\b|\b(put|clip|get|hook|attach|keep)\b.{0,12}\b(leash|lead)\b.{0,6}\b(on|to) (me|my (neck|collar))\b|\b(put|get|keep|have) me (back )?on (a|the|my|ur|your) (leash|lead)\b", any) ? true : null;
    }
}
