using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AiCompanion;

/// <summary>What makes it look like glass: what's behind the window shows through blurred, edges catch the light at the top, and colored things shine.</summary>
internal static unsafe partial class Ui
{
    /// <summary>Blurs what's behind a part of the window. Without it, or if it doesn't work, the window is less see-through.</summary>
    public static Action<ImDrawListPtr, Vector2, Vector2, float>? Blur;

    /// <summary>Makes everything drawn since <paramref name="first"/> fade from one strength to another, from top to bottom.</summary>
    private static void Fade(ImDrawListPtr draw, int first, float top, float low, float from, float to)
    {
        var points = draw.Handle->VtxBuffer.Data;
        var high = MathF.Max(1f, low - top);
        for (var i = first; i < draw.Handle->VtxBuffer.Size; i++)
        {
            var part = Math.Clamp((points[i].Pos.Y - top) / high, 0f, 1f);
            var alpha = (points[i].Col >> 24) * (from + (to - from) * part);
            points[i].Col = points[i].Col & 0x00FFFFFF | (uint)Math.Clamp(alpha, 0f, 255f) << 24;
        }
    }

    /// <summary>A soft light, strongest in the middle.</summary>
    private static void Glow(ImDrawListPtr draw, Vector2 middle, float radius, Vector4 color)
    {
        const int around = 40;
        var uv = ImGui.GetFontTexUvWhitePixel();
        var (full, none) = (C(color), C(color with { W = 0f }));
        // Three rings, so it falls off softly and not like a cone.
        ReadOnlySpan<(float At, float Strength)> rings = [(0.35f, 0.78f), (0.7f, 0.26f), (1f, 0f)];
        draw.PrimReserve(around * 3 + around * 6 * 2, 1 + around * 3);
        var start = (ushort)draw.Handle->VtxCurrentIdx;
        draw.PrimWriteVtx(middle, uv, full);
        for (var r = 0; r < 3; r++)
            for (var i = 0; i < around; i++)
            {
                var (y, x) = MathF.SinCos(i * MathF.Tau / around);
                draw.PrimWriteVtx(middle + new Vector2(x, y) * radius * rings[r].At, uv, rings[r].Strength == 0 ? none : C(color, rings[r].Strength));
            }
        ushort At(int ring, int i) => (ushort)(start + 1 + ring * around + i % around);
        for (var i = 0; i < around; i++)
        {
            draw.PrimWriteIdx(start); draw.PrimWriteIdx(At(0, i)); draw.PrimWriteIdx(At(0, i + 1));
            for (var r = 0; r < 2; r++)
            {
                draw.PrimWriteIdx(At(r, i)); draw.PrimWriteIdx(At(r + 1, i)); draw.PrimWriteIdx(At(r + 1, i + 1));
                draw.PrimWriteIdx(At(r, i)); draw.PrimWriteIdx(At(r + 1, i + 1)); draw.PrimWriteIdx(At(r, i + 1));
            }
        }
    }

    /// <summary>The shine on the upper half of something, and light along its edge.</summary>
    private static void Gloss(ImDrawListPtr draw, Vector2 from, Vector2 to, float round, float strength = 1f)
    {
        if (strength <= 0.01f) return;
        var mid = from.Y + (to.Y - from.Y) * 0.52f;
        var first = Drawn(draw);
        draw.AddRectFilled(from, new Vector2(to.X, mid), C(White, 0.3f * strength), round, ImDrawFlags.RoundCornersTop);
        Fade(draw, first, from.Y, mid, 1f, 0.12f);
        Edge(draw, from, to, round, 0.55f * strength, 0.1f * strength);
    }

    private static void Edge(ImDrawListPtr draw, Vector2 from, Vector2 to, float round, float top, float low)
    {
        var first = Drawn(draw);
        draw.AddRect(from + new Vector2(0.5f), to - new Vector2(0.5f), C(White), round, ImDrawFlags.None, MathF.Max(1f, S(1f)));
        Fade(draw, first, from.Y, to.Y, top, low);
    }

    /// <summary>A pane of glass, for something that lies on the window.</summary>
    /// <param name="solid">Nothing may show through, as there's text below.</param>
    private static void Glass(ImDrawListPtr draw, Vector2 from, Vector2 to, float round, float strength = 1f, bool solid = false)
    {
        draw.AddRectFilled(from, to, C(solid ? T.Pop : T.Card, strength), round);
        // Light falls in from above.
        var first = Drawn(draw);
        var low = MathF.Min(to.Y, from.Y + S(120));
        draw.AddRectFilled(from, new Vector2(to.X, low), C(White, (Dark ? 0.055f : 0.5f) * strength), round, low >= to.Y ? ImDrawFlags.RoundCornersAll : ImDrawFlags.RoundCornersTop);
        Fade(draw, first, from.Y, low, 1f, 0f);
        if (!Dark) draw.AddRect(from, to, C(T.Line, strength), round);
        Edge(draw, from, to, round, (Dark ? 0.26f : 0.95f) * strength, (Dark ? 0.05f : 0.45f) * strength);
    }

    /// <summary>The window itself.</summary>
    private static void Paper(Vector2 at, Vector2 size)
    {
        var draw = ImGui.GetWindowDrawList();
        var end = at + size;
        ImGui.PushClipRect(at - new Vector2(S(40)), end + new Vector2(S(40)), false);
        Shadow(draw, at, end, S(18), S(22), Dark ? 1.1f : 1.5f);
        var blurred = Blur != null;
        if (Blur is { } blur) try { blur(draw, at, end, S(18)); } catch (Exception) { Blur = null; blurred = false; }
        var first = Drawn(draw);
        draw.AddRectFilled(at, end, C(White, blurred ? Dark ? 0.72f : 0.7f : 0.95f), S(18));
        Shade(draw, first, at, end, T.Top, T.Low);
        // Colors in the glass. They end before the round corners.
        var (wide, high) = (size.X, size.Y);
        ImGui.PushClipRect(at, end, true);
        var strength = Dark ? 0.3f : 0.26f;
        Glow(draw, at + new Vector2(wide * 0.36f, 0), wide * 0.35f, From with { W = strength * 0.8f });
        Glow(draw, at + new Vector2(wide * 0.62f, high), wide * 0.37f, To with { W = strength });
        if (high > S(200)) Glow(draw, at + new Vector2(wide, high * 0.4f), MathF.Min(wide, high) * 0.38f, H(0x4FA8FF, strength * 0.55f));
        ImGui.PopClipRect();
        if (!Dark) draw.AddRect(at, end, C(T.Line), S(18));
        Edge(draw, at, end, S(18), Dark ? 0.38f : 1f, Dark ? 0.1f : 0.6f);
        ImGui.PopClipRect();
    }
}
