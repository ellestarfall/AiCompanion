using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AiCompanion;

/// <summary>What makes it look like glass: cards are clear panes on a plain window, edges catch the light at the top, and colored things shine.</summary>
internal static unsafe partial class Ui
{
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
        draw.AddRectFilled(at, end, C(T.Top with { W = 1f }), S(18));
        if (!Dark) draw.AddRect(at, end, C(T.Line), S(18));
        Edge(draw, at, end, S(18), Dark ? 0.38f : 1f, Dark ? 0.1f : 0.6f);
        ImGui.PopClipRect();
    }
}
