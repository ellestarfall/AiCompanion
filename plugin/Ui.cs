using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AiCompanion;

/// <summary>How her windows look: a column of pages on the left, and rounded cards on the right. Has no game code in it.</summary>
internal static class Ui
{
    public static readonly Vector4 Accent = new(0.95f, 0.62f, 0.72f, 1f), Text = new(0.95f, 0.92f, 0.94f, 1f), Faint = new(0.68f, 0.62f, 0.66f, 1f), Good = new(0.55f, 0.86f, 0.62f, 1f), Warn = new(0.98f, 0.76f, 0.38f, 1f);
    private static readonly Vector4 Back = new(0.075f, 0.06f, 0.07f, 0.97f), Side = new(0.105f, 0.082f, 0.096f, 1f), CardBack = new(0.13f, 0.103f, 0.118f, 1f), Edge = new(1f, 0.85f, 0.92f, 0.09f), Box = new(0.2f, 0.16f, 0.182f, 1f), OnAccent = new(0.17f, 0.07f, 0.11f, 1f);

    /// <summary>The game's interface scale, and the fonts for icons and headings. Set before drawing.</summary>
    public static float Scale = 1f;
    public static Func<IDisposable>? Icons, Heading;

    private static uint C(Vector4 color, float strength = 1f) => ImGui.GetColorU32(color with { W = color.W * strength });
    private static float S(float size) => size * Scale;
    /// <summary>Width that's left inside the card or page.</summary>
    public static float Width => ImGui.GetContentRegionAvail().X - (inCard ? S(Pad + 4) : 0);
    private const float Pad = 14f, SideWidth = 158f;

    private static int colors, styles;

    private static void Style()
    {
        void Color(ImGuiCol which, Vector4 color) { ImGui.PushStyleColor(which, color); colors++; }
        void Var(ImGuiStyleVar which, float value) { ImGui.PushStyleVar(which, value); styles++; }
        void Var2(ImGuiStyleVar which, Vector2 value) { ImGui.PushStyleVar(which, value); styles++; }
        colors = styles = 0;
        Color(ImGuiCol.WindowBg, Back); Color(ImGuiCol.ChildBg, Vector4.Zero); Color(ImGuiCol.PopupBg, Side with { W = 0.99f }); Color(ImGuiCol.Border, Edge); Color(ImGuiCol.Text, Text); Color(ImGuiCol.TextDisabled, Faint);
        Color(ImGuiCol.FrameBg, Box); Color(ImGuiCol.FrameBgHovered, Box * 1.2f); Color(ImGuiCol.FrameBgActive, Box * 1.3f);
        Color(ImGuiCol.Button, Box); Color(ImGuiCol.ButtonHovered, Box * 1.35f); Color(ImGuiCol.ButtonActive, Box * 1.6f);
        Color(ImGuiCol.Header, Accent with { W = 0.25f }); Color(ImGuiCol.HeaderHovered, Accent with { W = 0.18f }); Color(ImGuiCol.HeaderActive, Accent with { W = 0.32f });
        Color(ImGuiCol.SliderGrab, Accent); Color(ImGuiCol.SliderGrabActive, Text); Color(ImGuiCol.ScrollbarBg, Vector4.Zero); Color(ImGuiCol.ScrollbarGrab, Box); Color(ImGuiCol.TextSelectedBg, Accent with { W = 0.35f });
        Color(ImGuiCol.ResizeGrip, Vector4.Zero); Color(ImGuiCol.TitleBgActive, Side); Color(ImGuiCol.TitleBg, Side); Color(ImGuiCol.ModalWindowDimBg, new Vector4(0, 0, 0, 0.45f));
        Var(ImGuiStyleVar.WindowRounding, S(12)); Var(ImGuiStyleVar.ChildRounding, S(8)); Var(ImGuiStyleVar.FrameRounding, S(8)); Var(ImGuiStyleVar.PopupRounding, S(8)); Var(ImGuiStyleVar.GrabRounding, S(6)); Var(ImGuiStyleVar.ScrollbarRounding, S(6));
        Var(ImGuiStyleVar.ScrollbarSize, S(8)); Var(ImGuiStyleVar.GrabMinSize, S(12)); Var(ImGuiStyleVar.WindowBorderSize, 1f); Var(ImGuiStyleVar.FrameBorderSize, 0f);
        Var2(ImGuiStyleVar.FramePadding, new Vector2(S(10), S(6))); Var2(ImGuiStyleVar.ItemSpacing, new Vector2(S(8), S(9))); Var2(ImGuiStyleVar.WindowPadding, new Vector2(S(12), S(12)));
    }

    private static void Unstyle() { ImGui.PopStyleVar(styles); ImGui.PopStyleColor(colors); }

    private static void Icon(ImDrawListPtr draw, string icon, Vector2 middle, uint color)
    {
        using var font = Icons?.Invoke();
        var size = ImGui.CalcTextSize(icon);
        draw.AddText(middle - size / 2f, color, icon);
    }

    /// <param name="Id">What the page goes by in the code.</param>
    /// <param name="Note">Something small on the right, like how many lines there are.</param>
    public readonly record struct Page(char Id, string Icon, string Name, string Note = "", string Tip = "");

    /// <summary>A whole window. The content is drawn by the caller, for the page that's open.</summary>
    /// <param name="smaller">Called when it's to become the small one. Without it there's no button for that.</param>
    /// <param name="foot">What it says at the bottom of the column, with a dot in front, and in which color.</param>
    public static void Window(string id, Vector2 size, ref bool open, string name, string under, IReadOnlyList<Page> pages, ref char page, (string Text, Vector4 Color) foot, Action<char> content, Action? smaller = null)
    {
        Style();
        ImGui.SetNextWindowSize(size * Scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(480, 390) * Scale, new Vector2(1100, 1200) * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var shown = ImGui.Begin(id, ref open, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.PopStyleVar();
        if (shown)
        {
            var (at, whole) = (ImGui.GetWindowPos(), ImGui.GetWindowSize());
            // Back from being small: with the same corner, but all of it on the screen.
            if (smaller != null && corner is { } from0)
            {
                corner = null;
                var (screen, room) = (ImGui.GetMainViewport().Pos, ImGui.GetMainViewport().Size);
                at = Vector2.Max(screen, Vector2.Min(from0 - new Vector2(whole.X, 0), screen + room - whole));
                ImGui.SetWindowPos(at);
            }
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(at + Vector2.One, at + new Vector2(S(SideWidth), whole.Y - 1), C(Side), S(12), ImDrawFlags.RoundCornersLeft);
            draw.AddLine(at + new Vector2(S(SideWidth), 1), at + new Vector2(S(SideWidth), whole.Y - 1), C(Edge));
            Drag(at, new Vector2(whole.X - S(smaller != null ? 82 : 48), S(54)));

            // Her name at the top of the column.
            using (Heading?.Invoke()) draw.AddText(at + new Vector2(S(16), S(13)), C(Text), Short(name, S(SideWidth - 26)));
            using (Heading?.Invoke()) headingHeight = ImGui.GetTextLineHeight();
            draw.AddText(at + new Vector2(S(16), S(14) + headingHeight), C(Faint), under);

            var row = S(34);
            var y = S(68);
            foreach (var p in pages)
            {
                ImGui.SetCursorPos(new Vector2(S(8), y));
                if (ImGui.InvisibleButton($"##page{p.Id}", new Vector2(S(SideWidth - 16), row))) page = p.Id;
                var (from, to, over) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.IsItemHovered());
                if (over && p.Tip.Length > 0) ImGui.SetTooltip(p.Tip);
                var on = page == p.Id;
                if (on || over) draw.AddRectFilled(from, to, C(Accent, on ? 0.24f : 0.09f), S(17));
                var mid = (from.Y + to.Y) / 2f;
                Icon(draw, p.Icon, new Vector2(from.X + S(20), mid), C(on ? Accent : Faint));
                draw.AddText(new Vector2(from.X + S(38), mid - ImGui.GetTextLineHeight() / 2f), C(on ? Text : Text, on ? 1f : 0.82f), p.Name);
                if (p.Note.Length > 0) draw.AddText(new Vector2(to.X - S(12) - ImGui.CalcTextSize(p.Note).X, mid - ImGui.GetTextLineHeight() / 2f), C(Faint), p.Note);
                y += row + S(4);
            }
            if (foot.Text.Length > 0 && y < whole.Y - S(40))
            {
                var low = at + new Vector2(S(22), whole.Y - S(22));
                draw.AddCircleFilled(low, S(4), C(foot.Color));
                draw.AddText(low + new Vector2(S(12), -ImGui.GetTextLineHeight() / 2f), C(Faint), Short(foot.Text, S(SideWidth - 48)));
            }

            // The page's name, and the way out.
            var title = string.Empty;
            foreach (var p in pages) if (p.Id == page) title = p.Name;
            using (Heading?.Invoke()) draw.AddText(at + new Vector2(S(SideWidth + 18), S(16)), C(Text), title);
            if (Corner(draw, new Vector2(whole.X - S(42), S(12)), Sign.Close)) open = false;
            if (smaller != null && Corner(draw, new Vector2(whole.X - S(76), S(12)), Sign.Smaller)) { corner = at + new Vector2(whole.X, 0); smaller(); }

            ImGui.SetCursorPos(new Vector2(S(SideWidth + 16), S(54)));
            // Each page scrolls by itself, and starts at the top.
            if (ImGui.BeginChild($"##content{page}", new Vector2(whole.X - S(SideWidth + 24), whole.Y - S(66)))) { inCard = false; content(page); }
            ImGui.EndChild();
        }
        ImGui.End();
        Unstyle();
    }

    private static float headingHeight = 18f;
    // The upper right corner of the one that's just been swapped for the other, so the buttons stay under the mouse.
    private static Vector2? corner;
    private enum Sign { Close, Smaller, Bigger }

    /// <summary>A round button at the top right of a window.</summary>
    private static bool Corner(ImDrawListPtr draw, Vector2 at, Sign sign)
    {
        ImGui.SetCursorPos(at);
        var pressed = ImGui.InvisibleButton($"##{sign}", new Vector2(S(30), S(30)));
        var hot = ImGui.IsItemHovered();
        if (hot && sign != Sign.Close) ImGui.SetTooltip(sign == Sign.Smaller ? "Make it small" : "Make it big again");
        var mid = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2f;
        if (hot) draw.AddCircleFilled(mid, S(15), C(Accent, 0.2f));
        var (arm, color, thick) = (S(5), C(hot ? Text : Faint), S(1.8f));
        switch (sign)
        {
            case Sign.Close:
                draw.AddLine(mid - new Vector2(arm, arm), mid + new Vector2(arm, arm), color, thick);
                draw.AddLine(mid + new Vector2(-arm, arm), mid + new Vector2(arm, -arm), color, thick);
                break;
            case Sign.Smaller: draw.AddLine(mid - new Vector2(arm, 0), mid + new Vector2(arm, 0), color, thick); break;
            default: draw.AddRect(mid - new Vector2(arm, arm), mid + new Vector2(arm, arm), color, S(2), ImDrawFlags.None, thick); break;
        }
        return pressed;
    }

    /// <summary>The tiny version of a window: her name, and as much as the caller puts in it.</summary>
    public static void Small(string id, float width, ref bool open, string name, Action content, Action bigger)
    {
        Style();
        ImGui.SetNextWindowSizeConstraints(new Vector2(S(width), 0), new Vector2(S(width), S(600)));
        if (corner is { } to) { ImGui.SetNextWindowPos(to, ImGuiCond.Always, new Vector2(1, 0)); corner = null; }
        if (ImGui.Begin(id, ref open, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysAutoResize))
        {
            var at = ImGui.GetWindowPos();
            var draw = ImGui.GetWindowDrawList();
            Drag(at, new Vector2(S(width - 74), S(38)));
            using (Heading?.Invoke()) draw.AddText(at + new Vector2(S(12), S(7)), C(Text), Short(name, S(width - 90)));
            if (Corner(draw, new Vector2(S(width - 36), S(6)), Sign.Close)) open = false;
            if (Corner(draw, new Vector2(S(width - 68), S(6)), Sign.Bigger)) { corner = at + new Vector2(S(width), 0); bigger(); }
            ImGui.SetCursorPos(new Vector2(S(12), S(40)));
            inCard = false;
            content();
        }
        ImGui.End();
        Unstyle();
    }

    /// <summary>A line to click that shows or hides what's under it.</summary>
    /// <returns>True when it was just clicked.</returns>
    public static bool Fold(string label, string note, ref bool shown)
    {
        var pressed = ImGui.InvisibleButton($"##fold{label}", new Vector2(Width, S(30)));
        if (pressed) shown = !shown;
        var (from, to, over) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.IsItemHovered());
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(from, to, C(over ? Box * 1.25f : Box, 0.7f), S(8));
        var (mid, a) = (new Vector2(from.X + S(16), (from.Y + to.Y) / 2f), S(4));
        ReadOnlySpan<Vector2> way = shown ? [new(-a, -a / 2f), new(0, a / 2f), new(a, -a / 2f)] : [new(-a / 2f, -a), new(a / 2f, 0), new(-a / 2f, a)];
        draw.AddLine(mid + way[0], mid + way[1], C(over ? Text : Faint), S(1.8f));
        draw.AddLine(mid + way[1], mid + way[2], C(over ? Text : Faint), S(1.8f));
        var y = mid.Y - ImGui.GetTextLineHeight() / 2f;
        draw.AddText(new Vector2(from.X + S(30), y), C(Text), label);
        if (note.Length > 0) draw.AddText(new Vector2(to.X - S(12) - ImGui.CalcTextSize(note).X, y), C(Faint), note);
        return pressed;
    }

    /// <summary>The top of the window, to move it by.</summary>
    private static void Drag(Vector2 at, Vector2 size)
    {
        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.InvisibleButton("##drag", size);
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f)) ImGui.SetWindowPos(at + ImGui.GetIO().MouseDelta);
    }

    private static string Short(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        while (text.Length > 1 && ImGui.CalcTextSize(text + "...").X > width) text = text[..^1];
        return text + "...";
    }

    private static bool inCard;
    private static Vector2 cardAt;
    private static float cardWidth;

    /// <summary>A rounded box around whatever comes until <see cref="EndCard"/>.</summary>
    /// <param name="mark">A stripe down the left side, for something to pay attention to.</param>
    public static void Card(string title = "", Vector4? mark = null)
    {
        var draw = ImGui.GetWindowDrawList();
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);
        cardAt = ImGui.GetCursorScreenPos();
        cardWidth = ImGui.GetContentRegionAvail().X - S(4);
        cardMark = mark;
        ImGui.SetCursorScreenPos(cardAt + new Vector2(S(Pad), S(12)));
        ImGui.BeginGroup();
        inCard = true;
        if (title.Length > 0) ImGui.TextColored(Accent, title);
    }
    private static Vector4? cardMark;

    public static void EndCard()
    {
        ImGui.EndGroup();
        inCard = false;
        var draw = ImGui.GetWindowDrawList();
        var end = new Vector2(cardAt.X + cardWidth, ImGui.GetItemRectMax().Y + S(12));
        draw.ChannelsSetCurrent(0);
        var tint = cardMark is { } m ? Vector4.Lerp(CardBack, m, 0.16f) with { W = 1f } : CardBack;
        draw.AddRectFilled(cardAt, end, C(tint), S(10));
        draw.AddRect(cardAt, end, C(Edge), S(10));
        if (cardMark is { } color) draw.AddRectFilled(cardAt + new Vector2(0, S(9)), new Vector2(cardAt.X + S(3), end.Y - S(9)), C(color), S(2));
        draw.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(cardAt.X, end.Y + S(10)));
        ImGui.Dummy(Vector2.Zero);
        ImGui.SetCursorScreenPos(new Vector2(cardAt.X, end.Y + S(10)));
    }

    /// <summary>A setting: what it is on the left, and room for the control on the right.</summary>
    public static void Row(string label)
    {
        var x = ImGui.GetCursorPosX();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        ImGui.SameLine(x + S(132));
        ImGui.SetNextItemWidth(Width);
    }

    public enum Kind { Plain, Main, Danger }

    /// <summary>A button with round ends, as wide as it needs to be.</summary>
    public static bool Button(string icon, string label, Kind kind = Kind.Plain, bool enabled = true, float width = 0)
    {
        var text = label.Split("##")[0];
        var w = width > 0 ? width : ImGui.CalcTextSize(text).X + S(icon.Length > 0 ? 50 : 30);
        var size = new Vector2(w, S(32));
        if (!enabled) ImGui.BeginDisabled();
        var pressed = ImGui.InvisibleButton(label, size);
        if (!enabled) ImGui.EndDisabled();
        var (from, to, over, down) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), enabled && ImGui.IsItemHovered(), ImGui.IsItemActive());
        var draw = ImGui.GetWindowDrawList();
        var red = new Vector4(0.96f, 0.45f, 0.45f, 1f);
        var fade = enabled ? 1f : 0.4f;
        var (fill, ink) = kind switch { Kind.Main => (Accent, OnAccent), Kind.Danger => (red with { W = 0.16f }, red), _ => (Box, Text) };
        if (over) fill = kind == Kind.Danger ? red with { W = 0.28f } : Vector4.Lerp(fill, Vector4.One, down ? 0.22f : 0.12f);
        draw.AddRectFilled(from, to, C(fill, fade), S(16));
        var mid = (from.Y + to.Y) / 2f;
        var textWidth = ImGui.CalcTextSize(text).X;
        var x = from.X + (w - textWidth - (icon.Length > 0 ? S(20) : 0)) / 2f;
        if (icon.Length > 0) { Icon(draw, icon, new Vector2(x + S(6), mid), C(ink, fade)); x += S(20); }
        draw.AddText(new Vector2(x, mid - ImGui.GetTextLineHeight() / 2f), C(ink, fade), text);
        return pressed && enabled;
    }

    /// <summary>A switch.</summary>
    /// <returns>True when it was just clicked.</returns>
    public static bool Toggle(string id, ref bool on)
    {
        var size = new Vector2(S(42), S(22));
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (ImGui.GetFrameHeight() - size.Y) / 2f);
        var pressed = ImGui.InvisibleButton(id, size);
        if (pressed) on = !on;
        var (from, to) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(from, to, C(on ? Accent : ImGui.IsItemHovered() ? Box * 1.35f : Box), size.Y / 2f);
        draw.AddCircleFilled(new Vector2(on ? to.X - size.Y / 2f : from.X + size.Y / 2f, (from.Y + to.Y) / 2f), size.Y / 2f - S(3), C(on ? OnAccent : Faint));
        return pressed;
    }

    /// <summary>Only an icon, for small things in a row.</summary>
    public static bool IconButton(string icon, string id)
    {
        var side = ImGui.GetFrameHeight();
        var pressed = ImGui.InvisibleButton(id, new Vector2(side, side));
        var over = ImGui.IsItemHovered();
        var mid = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2f;
        var draw = ImGui.GetWindowDrawList();
        if (over) draw.AddCircleFilled(mid, side / 2f, C(Accent, 0.2f));
        Icon(draw, icon, mid, C(over ? Text : Faint));
        return pressed;
    }

    /// <summary>One line of text that can be clicked, shown whole however long it is.</summary>
    /// <param name="marked">With a stripe in front.</param>
    public static bool Line(string text, string id, bool marked)
    {
        var width = ImGui.GetContentRegionAvail().X - S(4);
        var wrap = width - S(28);
        var high = ImGui.CalcTextSize(text, false, wrap).Y + S(18);
        var pressed = ImGui.InvisibleButton(id, new Vector2(width, high));
        var (from, to, over) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.IsItemHovered());
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(from, to, C(over ? Vector4.Lerp(CardBack, Accent, 0.1f) : CardBack), S(9));
        draw.AddRect(from, to, C(Edge), S(9));
        if (marked) draw.AddRectFilled(from + new Vector2(0, S(8)), new Vector2(from.X + S(3), to.Y - S(8)), C(Accent), S(2));
        var after = ImGui.GetCursorPos();
        ImGui.SetCursorScreenPos(from + new Vector2(S(14), S(9)));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wrap);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.SetCursorPos(after - new Vector2(0, S(3)));
        ImGui.Dummy(Vector2.Zero);
        ImGui.SetCursorPos(after - new Vector2(0, S(3)));
        return pressed;
    }

    /// <summary>How much of something is used up.</summary>
    public static void Bar(float part, string tip)
    {
        var size = new Vector2(Width, S(8));
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##bar", size);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, C(Box), S(4));
        part = Math.Clamp(part, 0f, 1f);
        if (part > 0) draw.AddRectFilled(at, at + size with { X = MathF.Max(S(8), size.X * part) }, C(part > 0.9f ? Warn : Accent), S(4));
    }

    /// <summary>A dot and some text next to it.</summary>
    public static void Dot(string text, Vector4 color)
    {
        ImGui.AlignTextToFramePadding();
        var at = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddCircleFilled(at + new Vector2(S(5), ImGui.GetFrameHeight() / 2f), S(4), C(color));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + S(17));
        ImGui.TextUnformatted(text);
    }

    /// <summary>What comes next goes at the right end of the same line, as wide as an icon.</summary>
    public static void ToRight()
    {
        var end = cardAt.X + cardWidth - S(10) - ImGui.GetFrameHeight();
        ImGui.SameLine();
        ImGui.SetCursorScreenPos(ImGui.GetCursorScreenPos() with { X = end });
    }

    /// <summary>Some room in between.</summary>
    public static void Gap(float size) => ImGui.Dummy(new Vector2(0, S(size)));
}
