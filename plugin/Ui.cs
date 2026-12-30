using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AiCompanion;

/// <summary>How her windows look: a dark column of pages on the left, and plain sections on the right with thin lines in between. One color, and only where it means something. Has no game code in it.</summary>
internal static class Ui
{
    public static readonly Vector4 Accent = new(0.945f, 0.6f, 0.7f, 1f), Text = new(0.925f, 0.925f, 0.94f, 1f), Faint = new(0.56f, 0.56f, 0.6f, 1f), Good = new(0.44f, 0.8f, 0.56f, 1f), Warn = new(0.95f, 0.73f, 0.36f, 1f);
    private static readonly Vector4 Back = new(0.082f, 0.082f, 0.094f, 0.985f), Side = new(0.055f, 0.055f, 0.064f, 1f), Edge = new(1f, 1f, 1f, 0.075f), Box = new(0.135f, 0.135f, 0.152f, 1f), Hover = new(1f, 1f, 1f, 0.045f), Label = new(0.74f, 0.74f, 0.77f, 1f), OnAccent = new(0.13f, 0.05f, 0.08f, 1f), Red = new(0.94f, 0.42f, 0.42f, 1f);

    /// <summary>The game's interface scale, and the fonts for icons and headings. Set before drawing.</summary>
    public static float Scale = 1f;
    public static Func<IDisposable>? Icons, Heading;

    private static uint C(Vector4 color, float strength = 1f) => ImGui.GetColorU32(color with { W = color.W * strength });
    private static float S(float size) => size * Scale;
    /// <summary>Width that's left inside the card or page.</summary>
    public static float Width => ImGui.GetContentRegionAvail().X - S(callout ? Pad + 4 : 4);
    private const float Pad = 14f, SideWidth = 152f, Round = 6f;

    private static int colors, styles;

    private static void Style()
    {
        void Color(ImGuiCol which, Vector4 color) { ImGui.PushStyleColor(which, color); colors++; }
        void Var(ImGuiStyleVar which, float value) { ImGui.PushStyleVar(which, value); styles++; }
        void Var2(ImGuiStyleVar which, Vector2 value) { ImGui.PushStyleVar(which, value); styles++; }
        colors = styles = 0;
        Color(ImGuiCol.WindowBg, Back); Color(ImGuiCol.ChildBg, Vector4.Zero); Color(ImGuiCol.PopupBg, new Vector4(0.105f, 0.105f, 0.12f, 0.995f)); Color(ImGuiCol.Border, Edge); Color(ImGuiCol.Text, Text); Color(ImGuiCol.TextDisabled, Faint);
        Color(ImGuiCol.FrameBg, Box); Color(ImGuiCol.FrameBgHovered, Box * 1.2f); Color(ImGuiCol.FrameBgActive, Box * 1.3f);
        Color(ImGuiCol.Button, Box); Color(ImGuiCol.ButtonHovered, Box * 1.35f); Color(ImGuiCol.ButtonActive, Box * 1.6f);
        Color(ImGuiCol.Header, Vector4.One with { W = 0.09f }); Color(ImGuiCol.HeaderHovered, Vector4.One with { W = 0.06f }); Color(ImGuiCol.HeaderActive, Vector4.One with { W = 0.12f });
        Color(ImGuiCol.SliderGrab, Accent); Color(ImGuiCol.SliderGrabActive, Text); Color(ImGuiCol.ScrollbarBg, Vector4.Zero); Color(ImGuiCol.ScrollbarGrab, Box); Color(ImGuiCol.TextSelectedBg, Accent with { W = 0.35f });
        Color(ImGuiCol.ResizeGrip, Vector4.Zero); Color(ImGuiCol.TitleBgActive, Side); Color(ImGuiCol.TitleBg, Side); Color(ImGuiCol.ModalWindowDimBg, new Vector4(0, 0, 0, 0.45f));
        Var(ImGuiStyleVar.WindowRounding, S(10)); Var(ImGuiStyleVar.ChildRounding, 0); Var(ImGuiStyleVar.FrameRounding, S(Round)); Var(ImGuiStyleVar.PopupRounding, S(Round)); Var(ImGuiStyleVar.GrabRounding, S(6)); Var(ImGuiStyleVar.ScrollbarRounding, S(6));
        Var(ImGuiStyleVar.ScrollbarSize, S(6)); Var(ImGuiStyleVar.GrabMinSize, S(12)); Var(ImGuiStyleVar.WindowBorderSize, 1f); Var(ImGuiStyleVar.FrameBorderSize, 0f);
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
            draw.AddRectFilled(at + Vector2.One, at + new Vector2(S(SideWidth), whole.Y - 1), C(Side), S(10), ImDrawFlags.RoundCornersLeft);
            Drag(at, new Vector2(whole.X - S(smaller != null ? 82 : 48), S(54)));

            // Her name at the top of the column, and how she is right under it.
            using (Heading?.Invoke()) { draw.AddText(at + new Vector2(S(18), S(15)), C(Text), Short(name, S(SideWidth - 28))); headingHeight = ImGui.GetTextLineHeight(); }
            var line = at + new Vector2(S(18), S(17) + headingHeight);
            var dot = foot.Text.Length > 0 ? S(13) : 0;
            if (dot > 0) draw.AddCircleFilled(line + new Vector2(S(3.5f), ImGui.GetTextLineHeight() / 2f + S(1)), S(3.5f), C(foot.Color));
            draw.AddText(line + new Vector2(dot, 0), C(Faint), Short(dot > 0 ? foot.Text : under, S(SideWidth - 28) - dot));

            var row = S(32);
            var y = S(78);
            foreach (var p in pages)
            {
                ImGui.SetCursorPos(new Vector2(S(8), y));
                if (ImGui.InvisibleButton($"##page{p.Id}", new Vector2(S(SideWidth - 16), row))) page = p.Id;
                var (from, to, over) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.IsItemHovered());
                if (over && p.Tip.Length > 0) ImGui.SetTooltip(p.Tip);
                var on = page == p.Id;
                if (on || over) draw.AddRectFilled(from, to, C(Vector4.One, on ? 0.07f : 0.035f), S(Round));
                var mid = (from.Y + to.Y) / 2f;
                if (on) draw.AddRectFilled(new Vector2(at.X + 1, mid - S(8)), new Vector2(at.X + 1 + S(3), mid + S(8)), C(Accent), S(2), ImDrawFlags.RoundCornersRight);
                Icon(draw, p.Icon, new Vector2(from.X + S(19), mid), C(on ? Accent : Faint));
                draw.AddText(new Vector2(from.X + S(37), mid - ImGui.GetTextLineHeight() / 2f), C(on ? Text : Label), p.Name);
                if (p.Note.Length > 0) draw.AddText(new Vector2(to.X - S(10) - ImGui.CalcTextSize(p.Note).X, mid - ImGui.GetTextLineHeight() / 2f), C(Faint), p.Note);
                y += row + S(2);
            }
            if (foot.Text.Length > 0 && y < whole.Y - S(40)) draw.AddText(at + new Vector2(S(18), whole.Y - S(16) - ImGui.GetTextLineHeight()), C(Faint, 0.6f), under);

            // The page's name, and the way out.
            var title = string.Empty;
            foreach (var p in pages) if (p.Id == page) title = p.Name;
            using (Heading?.Invoke()) draw.AddText(at + new Vector2(S(SideWidth + 24), S(15)), C(Text), title);
            if (Corner(draw, new Vector2(whole.X - S(42), S(12)), Sign.Close)) open = false;
            if (smaller != null && Corner(draw, new Vector2(whole.X - S(76), S(12)), Sign.Smaller)) { corner = at + new Vector2(whole.X, 0); smaller(); }

            ImGui.SetCursorPos(new Vector2(S(SideWidth + 24), S(58)));
            // Each page scrolls by itself, and starts at the top.
            if (ImGui.BeginChild($"##content{page}", new Vector2(whole.X - S(SideWidth + 38), whole.Y - S(68)))) { (callout, first) = (false, true); content(page); }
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
        if (hot) draw.AddRectFilled(mid - new Vector2(S(13), S(13)), mid + new Vector2(S(13), S(13)), C(Vector4.One, 0.08f), S(Round));
        var (arm, color, thick) = (S(4.5f), C(hot ? Text : Faint), S(1.5f));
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
            (callout, first) = (false, true);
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
        if (over) draw.AddRectFilled(from - new Vector2(S(8), 0), to + new Vector2(S(4), 0), C(Hover), S(Round));
        var (mid, a) = (new Vector2(from.X + S(5), (from.Y + to.Y) / 2f), S(4));
        ReadOnlySpan<Vector2> way = shown ? [new(-a, -a / 2f), new(0, a / 2f), new(a, -a / 2f)] : [new(-a / 2f, -a), new(a / 2f, 0), new(-a / 2f, a)];
        draw.AddLine(mid + way[0], mid + way[1], C(over ? Text : Faint), S(1.5f));
        draw.AddLine(mid + way[1], mid + way[2], C(over ? Text : Faint), S(1.5f));
        var y = mid.Y - ImGui.GetTextLineHeight() / 2f;
        draw.AddText(new Vector2(from.X + S(17), y), C(Text), label);
        if (note.Length > 0) draw.AddText(new Vector2(to.X - S(6) - ImGui.CalcTextSize(note).X, y), C(Faint), note);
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

    // The first section on a page has no line above it.
    private static bool callout, first = true;
    private static Vector2 cardAt;
    private static float cardWidth;
    private static Vector4 calloutColor;

    /// <summary>A section: its name, and whatever comes until <see cref="EndCard"/>.</summary>
    /// <param name="mark">Something to pay attention to: that gets a box in this color.</param>
    public static void Card(string title = "", Vector4? mark = null)
    {
        var draw = ImGui.GetWindowDrawList();
        cardWidth = ImGui.GetContentRegionAvail().X - S(4);
        if (mark is { } color)
        {
            draw.ChannelsSplit(2);
            draw.ChannelsSetCurrent(1);
            cardAt = ImGui.GetCursorScreenPos();
            (callout, calloutColor) = (true, color);
            ImGui.SetCursorScreenPos(cardAt + new Vector2(S(Pad), S(11)));
        }
        else if (!first)
        {
            var at = ImGui.GetCursorScreenPos() + new Vector2(0, S(7));
            draw.AddLine(at, at + new Vector2(cardWidth, 0), C(Edge));
            ImGui.SetCursorScreenPos(at + new Vector2(0, S(15)));
        }
        if (!callout) { cardAt = ImGui.GetCursorScreenPos(); first = false; }
        ImGui.BeginGroup();
        if (title.Length > 0) { ImGui.TextUnformatted(title); Gap(0); }
    }

    public static void EndCard()
    {
        ImGui.EndGroup();
        if (!callout) return;
        callout = false;
        var draw = ImGui.GetWindowDrawList();
        var end = new Vector2(cardAt.X + cardWidth, ImGui.GetItemRectMax().Y + S(11));
        draw.ChannelsSetCurrent(0);
        draw.AddRectFilled(cardAt, end, C(calloutColor, 0.1f), S(Round));
        draw.AddRect(cardAt, end, C(calloutColor, 0.28f), S(Round));
        draw.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(cardAt.X, end.Y + S(6)));
        ImGui.Dummy(Vector2.Zero);
    }

    /// <summary>A setting: what it is on the left, and room for the control on the right.</summary>
    public static void Row(string label)
    {
        var x = ImGui.GetCursorPosX();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Label, label);
        ImGui.SameLine(x + S(128));
        ImGui.SetNextItemWidth(Width);
    }

    private static string sliding = string.Empty;

    /// <summary>Drags a value along a thin line. The part that lights up starts at <paramref name="zero"/>.</summary>
    /// <returns>True once it's let go of.</returns>
    private static bool Track(string id, float width, ref float at, float zero, bool middle)
    {
        var size = new Vector2(width, ImGui.GetFrameHeight());
        ImGui.InvisibleButton(id, size);
        var (from, to, over, held) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.IsItemHovered(), ImGui.IsItemActive());
        var (left, right, y) = (from.X + S(8), to.X - S(8), (from.Y + to.Y) / 2f);
        if (held)
        {
            sliding = id;
            at = Math.Clamp((ImGui.GetIO().MousePos.X - left) / MathF.Max(1f, right - left), 0f, 1f);
        }
        var done = !held && sliding == id;
        if (done) sliding = string.Empty;
        var draw = ImGui.GetWindowDrawList();
        float X(float part) => left + (right - left) * part;
        var (knob, thin) = (new Vector2(X(at), y), S(1.5f));
        draw.AddRectFilled(new Vector2(left, y - thin), new Vector2(right, y + thin), C(Vector4.One, 0.13f), thin);
        if (middle) draw.AddRectFilled(new Vector2(X(0.5f) - S(0.75f), y - S(5)), new Vector2(X(0.5f) + S(0.75f), y + S(5)), C(Vector4.One, 0.2f), S(1));
        draw.AddRectFilled(new Vector2(MathF.Min(X(zero), knob.X), y - thin), new Vector2(MathF.Max(X(zero), knob.X), y + thin), C(Accent), thin);
        if (over || held) draw.AddCircleFilled(knob, S(held ? 13 : 11), C(Accent, 0.18f), 32);
        draw.AddCircleFilled(knob, S(7), C(held ? Accent : Text), 32);
        return done;
    }

    /// <summary>Somewhere between two opposites, each named at its own end. The nearer one lights up.</summary>
    /// <returns>True once it's let go of. The mouse being over it counts for all of it.</returns>
    public static bool Between(string id, string left, string right, ref int value)
    {
        var (start, whole, ends) = (ImGui.GetCursorPos(), Width, S(84));
        var at = Math.Clamp(value / 100f, 0f, 1f);
        ImGui.SetCursorPos(start + new Vector2(ends, 0));
        var done = Track(id, MathF.Max(S(60), whole - ends * 2), ref at, 0.5f, true);
        value = (int)MathF.Round(at * 100);
        // Right in the middle is easy to hit.
        if (value is > 47 and < 53) value = 50;
        var (from, to) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var draw = ImGui.GetWindowDrawList();
        var y = (from.Y + to.Y - ImGui.GetTextLineHeight()) / 2f;
        Vector4 Lit(float how) => Vector4.Lerp(Faint, Text, Math.Clamp(how * 1.6f, 0f, 1f));
        draw.AddText(new Vector2(from.X - ends, y), C(Lit(1 - at * 2 + 0.05f)), left);
        draw.AddText(new Vector2(to.X + ends - ImGui.CalcTextSize(right).X, y), C(Lit(at * 2 - 1 + 0.05f)), right);
        return done;
    }

    /// <summary>From little to much, with what it's at now written behind it.</summary>
    public static bool Amount(string id, ref float value, float least, float most, float step, string shown)
    {
        var words = S(74);
        var at = Math.Clamp((value - least) / (most - least), 0f, 1f);
        var done = Track(id, MathF.Max(S(60), Width - words), ref at, 0f, false);
        value = least + MathF.Round(at * (most - least) / step) * step;
        var to = ImGui.GetItemRectMax();
        ImGui.GetWindowDrawList().AddText(new Vector2(to.X + words - ImGui.CalcTextSize(shown).X, (ImGui.GetItemRectMin().Y + to.Y - ImGui.GetTextLineHeight()) / 2f), C(Label), shown);
        return done;
    }

    public enum Kind { Plain, Main, Danger }

    /// <summary>A button, as wide as it needs to be.</summary>
    public static bool Button(string icon, string label, Kind kind = Kind.Plain, bool enabled = true, float width = 0)
    {
        var text = label.Split("##")[0];
        var w = width > 0 ? width : ImGui.CalcTextSize(text).X + S(icon.Length > 0 ? 46 : 28);
        var size = new Vector2(w, S(30));
        if (!enabled) ImGui.BeginDisabled();
        var pressed = ImGui.InvisibleButton(label, size);
        if (!enabled) ImGui.EndDisabled();
        var (from, to, over, down) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), enabled && ImGui.IsItemHovered(), ImGui.IsItemActive());
        var draw = ImGui.GetWindowDrawList();
        var fade = enabled ? 1f : 0.4f;
        var (fill, ink) = kind switch { Kind.Main => (Accent, OnAccent), Kind.Danger => (Box, Red), _ => (Box, Text) };
        if (over) fill = kind == Kind.Danger ? Vector4.Lerp(Box, Red, down ? 0.3f : 0.18f) : Vector4.Lerp(fill, Vector4.One, down ? 0.16f : 0.08f);
        draw.AddRectFilled(from, to, C(fill, fade), S(Round));
        if (kind != Kind.Main) draw.AddRect(from, to, C(Edge, fade), S(Round));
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
        var size = new Vector2(S(36), S(20));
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
        if (over) draw.AddRectFilled(mid - new Vector2(side, side) / 2f, mid + new Vector2(side, side) / 2f, C(Vector4.One, 0.08f), S(Round));
        Icon(draw, icon, mid, C(over ? Text : Faint));
        return pressed;
    }

    /// <summary>One line of text that can be clicked, shown whole however long it is.</summary>
    /// <param name="marked">With a dot in front.</param>
    public static bool Line(string text, string id, bool marked)
    {
        var width = ImGui.GetContentRegionAvail().X - S(4);
        var wrap = width - S(24);
        var high = ImGui.CalcTextSize(text, false, wrap).Y + S(20);
        var pressed = ImGui.InvisibleButton(id, new Vector2(width, high));
        var (from, to, over) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.IsItemHovered());
        var draw = ImGui.GetWindowDrawList();
        if (over) draw.AddRectFilled(from - new Vector2(S(6), 0), to + new Vector2(S(2), -1), C(Hover), S(Round));
        draw.AddLine(new Vector2(from.X, to.Y), to, C(Edge));
        if (marked) draw.AddCircleFilled(new Vector2(from.X + S(4), from.Y + S(10) + ImGui.GetTextLineHeight() / 2f + S(1)), S(2.5f), C(Accent));
        // It has its own line at the bottom.
        first = true;
        var after = ImGui.GetCursorPos();
        ImGui.SetCursorScreenPos(from + new Vector2(S(marked ? 15 : 0), S(10)));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wrap);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.SetCursorPos(after - new Vector2(0, S(8)));
        ImGui.Dummy(Vector2.Zero);
        ImGui.SetCursorPos(after - new Vector2(0, S(8)));
        return pressed;
    }

    /// <summary>The top of something with pages: what this one is called, and arrows to turn them.</summary>
    /// <returns>Which way to go: -1, 0 or 1.</returns>
    public static int Flip(string title, string under, int at, int count)
    {
        var draw = ImGui.GetWindowDrawList();
        var (from, width, side, turn) = (ImGui.GetCursorScreenPos(), Width, S(28), 0);
        using (Heading?.Invoke()) { draw.AddText(from, C(Text), title); headingHeight = ImGui.GetTextLineHeight(); }
        if (under.Length > 0) draw.AddText(from + new Vector2(0, headingHeight + S(3)), C(Accent), under);
        var place = $"{at + 1} / {count}";
        var middle = MathF.Max(S(52), ImGui.CalcTextSize(place).X + S(14));
        bool Arrow(string id, float x, int way, bool can)
        {
            ImGui.SetCursorScreenPos(from + new Vector2(x, 0));
            if (!can) ImGui.BeginDisabled();
            var pressed = ImGui.InvisibleButton(id, new Vector2(side, side));
            if (!can) ImGui.EndDisabled();
            var over = can && ImGui.IsItemHovered();
            var mid = from + new Vector2(x + side / 2f, side / 2f);
            if (over) draw.AddRectFilled(mid - new Vector2(side, side) / 2f, mid + new Vector2(side, side) / 2f, C(Vector4.One, 0.08f), S(Round));
            var (a, ink) = (S(5), C(over ? Text : Label, can ? 1f : 0.3f));
            draw.AddLine(mid + new Vector2(-way * a / 2f, -a), mid + new Vector2(way * a / 2f, 0), ink, S(1.6f));
            draw.AddLine(mid + new Vector2(way * a / 2f, 0), mid + new Vector2(-way * a / 2f, a), ink, S(1.6f));
            return pressed && can;
        }
        if (Arrow("##back", width - side * 2 - middle, -1, at > 0)) turn = -1;
        if (Arrow("##on", width - side, 1, at < count - 1)) turn = 1;
        draw.AddText(from + new Vector2(width - side - middle / 2f - ImGui.CalcTextSize(place).X / 2f, (side - ImGui.GetTextLineHeight()) / 2f), C(Faint), place);
        var low = from.Y + headingHeight + S(under.Length > 0 ? 34 : 14);
        draw.AddLine(new Vector2(from.X, low), new Vector2(from.X + width, low), C(Edge));
        ImGui.SetCursorScreenPos(new Vector2(from.X, low + S(14)));
        return turn;
    }

    /// <summary>Something longer to read, with room between the lines.</summary>
    public static void Read(string text)
    {
        // Short lines are easier on the eyes than ones across a wide window.
        var wide = MathF.Min(Width, S(520));
        var draw = ImGui.GetWindowDrawList();
        var step = ImGui.GetTextLineHeight() * 1.45f;
        foreach (var part in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = ImGui.GetCursorScreenPos();
            var (line, y) = (string.Empty, 0f);
            foreach (var word in part.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Length > 0 && ImGui.CalcTextSize($"{line} {word}").X > wide) { draw.AddText(at + new Vector2(0, y), C(Text, 0.92f), line); (line, y) = (word, y + step); }
                else line = line.Length > 0 ? $"{line} {word}" : word;
            }
            draw.AddText(at + new Vector2(0, y), C(Text, 0.92f), line);
            ImGui.Dummy(new Vector2(wide, y + step + S(6)));
        }
    }

    /// <summary>How much of something is used up.</summary>
    public static void Bar(float part, string tip)
    {
        var size = new Vector2(Width, S(4));
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##bar", size);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, C(Vector4.One, 0.13f), S(2));
        part = Math.Clamp(part, 0f, 1f);
        if (part > 0) draw.AddRectFilled(at, at + size with { X = MathF.Max(S(4), size.X * part) }, C(part > 0.9f ? Warn : Accent), S(2));
    }

    /// <summary>A dot and some text next to it.</summary>
    public static void Dot(string text, Vector4 color)
    {
        ImGui.AlignTextToFramePadding();
        var at = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddCircleFilled(at + new Vector2(S(4), ImGui.GetFrameHeight() / 2f), S(3.5f), C(color));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + S(15));
        ImGui.TextUnformatted(text);
    }

    /// <summary>What comes next goes at the right end of the same line, as wide as an icon.</summary>
    public static void ToRight()
    {
        var end = cardAt.X + cardWidth - S(callout ? 10 : 0) - ImGui.GetFrameHeight();
        ImGui.SameLine();
        ImGui.SetCursorScreenPos(ImGui.GetCursorScreenPos() with { X = end });
    }

    /// <summary>Some room in between.</summary>
    public static void Gap(float size) => ImGui.Dummy(new Vector2(0, S(size)));
}
