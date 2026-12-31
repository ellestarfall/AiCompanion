using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AiCompanion;

/// <summary>How her windows look: a soft background with the pages on the left, and cards with a little shadow on the right. Light or dark. Has no game code in it.</summary>
internal static unsafe partial class Ui
{
    private sealed record Theme(Vector4 Top, Vector4 Low, Vector4 Card, Vector4 Box, Vector4 Text, Vector4 Label, Vector4 Faint, Vector4 Edge, Vector4 Shadow, Vector4 Good, Vector4 Warn, Vector4 Red, Vector4 Groove, Vector4 Pop, Vector4 Line);

    private static Vector4 H(uint rgb, float a = 1f) => new((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, a);
    // Cards and boxes are see-through, so they take on the colors behind them. Only what opens on top of something else isn't.
    private static readonly Theme Day = new(H(0xEEF1FF), H(0xFBEFF8), H(0xFFFFFF, 0.58f), H(0x5B5596, 0.09f), H(0x1E1C33), H(0x55536F), H(0x827F9B), H(0x2A2560, 0.1f), H(0x3A2F78, 0.13f), H(0x12915E), H(0xB96B00), H(0xD5304A), H(0x4A4580, 0.18f), H(0xFCFBFF, 0.98f), H(0x2A2560, 0.1f));
    private static readonly Theme Night = new(H(0x171627), H(0x221731), H(0xFFFFFF, 0.06f), H(0xFFFFFF, 0.075f), H(0xF6F5FC), H(0xC4C2D6), H(0x9896AE), H(0xFFFFFF, 0.1f), H(0x000000, 0.26f), H(0x4FDDA2), H(0xF7BC60), H(0xFF8294), H(0xFFFFFF, 0.15f), H(0x252337, 0.98f), H(0x000000, 0.3f));

    /// <summary>Which of the two looks she has on.</summary>
    public static bool Dark;
    /// <summary>What the button for it at the top right does.</summary>
    public static Action? SwitchDark;
    private static Theme T => Dark ? Night : Day;
    // The one bit of color, from pink to violet.
    private static readonly Vector4 From = H(0xFF6A98), To = H(0x8A5CF6);
    private static readonly Vector4 White = Vector4.One;

    public static Vector4 Text => T.Text;
    public static Vector4 Faint => T.Faint;
    public static Vector4 Good => T.Good;
    public static Vector4 Warn => T.Warn;

    /// <summary>The game's interface scale, and the fonts. Set before drawing.</summary>
    public static float Scale = 1f;
    public static Func<IDisposable>? Icons, Heading, Body;

    private static uint C(Vector4 color, float strength = 1f) => ImGui.GetColorU32(color with { W = color.W * strength });
    private static float S(float size) => size * Scale;
    /// <summary>Width that's left inside the card or page.</summary>
    public static float Width => ImGui.GetContentRegionAvail().X - (inCard ? S(Pad) : 0);
    private const float Pad = 18f, SideWidth = 188f, Round = 10f, CardRound = 16f;

    private static int colors, styles;
    private static IDisposable? font;

    private static void Style()
    {
        font = Body?.Invoke();
        void Color(ImGuiCol which, Vector4 color) { ImGui.PushStyleColor(which, color); colors++; }
        void Var(ImGuiStyleVar which, float value) { ImGui.PushStyleVar(which, value); styles++; }
        void Var2(ImGuiStyleVar which, Vector2 value) { ImGui.PushStyleVar(which, value); styles++; }
        colors = styles = 0;
        var t = T;
        var over = Vector4.Lerp(t.Box, To, 0.08f);
        // The background is drawn by hand, for the shadow around it and the soft change of color.
        Color(ImGuiCol.WindowBg, Vector4.Zero); Color(ImGuiCol.ChildBg, Vector4.Zero); Color(ImGuiCol.PopupBg, t.Pop); Color(ImGuiCol.Border, t.Edge); Color(ImGuiCol.Text, t.Text); Color(ImGuiCol.TextDisabled, t.Faint);
        Color(ImGuiCol.FrameBg, t.Box); Color(ImGuiCol.FrameBgHovered, over); Color(ImGuiCol.FrameBgActive, over);
        Color(ImGuiCol.Button, t.Box); Color(ImGuiCol.ButtonHovered, over); Color(ImGuiCol.ButtonActive, over);
        Color(ImGuiCol.Header, To with { W = 0.16f }); Color(ImGuiCol.HeaderHovered, To with { W = 0.1f }); Color(ImGuiCol.HeaderActive, To with { W = 0.2f });
        Color(ImGuiCol.ScrollbarBg, Vector4.Zero); Color(ImGuiCol.ScrollbarGrab, t.Faint with { W = 0.35f }); Color(ImGuiCol.ScrollbarGrabHovered, t.Faint with { W = 0.55f }); Color(ImGuiCol.ScrollbarGrabActive, t.Faint with { W = 0.7f }); Color(ImGuiCol.TextSelectedBg, To with { W = 0.25f });
        Color(ImGuiCol.ResizeGrip, Vector4.Zero); Color(ImGuiCol.ResizeGripHovered, To with { W = 0.3f }); Color(ImGuiCol.ResizeGripActive, To with { W = 0.5f }); Color(ImGuiCol.TitleBgActive, t.Pop); Color(ImGuiCol.TitleBg, t.Pop); Color(ImGuiCol.ModalWindowDimBg, new Vector4(0.1f, 0.08f, 0.2f, 0.3f));
        Var(ImGuiStyleVar.WindowRounding, S(18)); Var(ImGuiStyleVar.ChildRounding, 0); Var(ImGuiStyleVar.FrameRounding, S(Round)); Var(ImGuiStyleVar.PopupRounding, S(12)); Var(ImGuiStyleVar.GrabRounding, S(6)); Var(ImGuiStyleVar.ScrollbarRounding, S(6));
        Var(ImGuiStyleVar.ScrollbarSize, S(7)); Var(ImGuiStyleVar.WindowBorderSize, 0f); Var(ImGuiStyleVar.PopupBorderSize, 1f); Var(ImGuiStyleVar.FrameBorderSize, 1f);
        Var2(ImGuiStyleVar.FramePadding, new Vector2(S(12), S(9))); Var2(ImGuiStyleVar.ItemSpacing, new Vector2(S(8), S(10))); Var2(ImGuiStyleVar.WindowPadding, new Vector2(S(14), S(14)));
    }

    private static void Unstyle()
    {
        ImGui.PopStyleVar(styles);
        ImGui.PopStyleColor(colors);
        font?.Dispose();
        font = null;
    }

    // ---- Painting ----

    /// <summary>Gives everything drawn since <paramref name="first"/> a change of color from one corner to the other.</summary>
    private static void Shade(ImDrawListPtr draw, int first, Vector2 a, Vector2 b, Vector4 from, Vector4 to)
    {
        var way = b - a;
        var length = MathF.Max(1f, way.LengthSquared());
        var points = draw.Handle->VtxBuffer.Data;
        for (var i = first; i < draw.Handle->VtxBuffer.Size; i++)
        {
            var mix = Vector4.Lerp(from, to, Math.Clamp(Vector2.Dot(points[i].Pos - a, way) / length, 0f, 1f));
            points[i].Col = points[i].Col & 0xFF000000 | (uint)(mix.Z * 255) << 16 | (uint)(mix.Y * 255) << 8 | (uint)(mix.X * 255);
        }
    }

    private static int Drawn(ImDrawListPtr draw) => draw.Handle->VtxBuffer.Size;

    /// <summary>A filled shape going from pink to violet.</summary>
    /// <param name="over">Where the change of color goes from and to, if that's more than the shape.</param>
    private static void Gradient(ImDrawListPtr draw, Vector2 from, Vector2 to, float round, float strength = 1f, (Vector2 A, Vector2 B)? over = null)
    {
        var first = Drawn(draw);
        draw.AddRectFilled(from, to, C(White, strength), round);
        var (a, b) = over ?? (from, to);
        Shade(draw, first, a, b, From, To);
    }

    /// <summary>A soft shadow around something. Only around it, as it would show through the glass otherwise.</summary>
    private static void Shadow(ImDrawListPtr draw, Vector2 from, Vector2 to, float round, float size, float strength = 1f, Vector4? color = null)
    {
        const int layers = 10;
        var each = size / layers;
        for (var i = 0; i < layers; i++)
        {
            var part = (i + 0.5f) / layers;
            var (grow, down) = (new Vector2(size * part), new Vector2(0, size * 0.35f * part));
            draw.AddRect(from - grow + down, to + grow + down, C(color ?? T.Shadow, 0.95f * strength * (1f - part) * (1f - part)), round + grow.X, ImDrawFlags.None, each);
        }
    }

    private static void Tile(ImDrawListPtr draw, Vector2 from, Vector2 to, float round, float shadow = 10f, bool solid = false)
    {
        Shadow(draw, from, to, round, S(shadow));
        Glass(draw, from, to, round, 1f, solid);
    }

    private static void Icon(ImDrawListPtr draw, string icon, Vector2 middle, uint color)
    {
        using var push = Icons?.Invoke();
        var size = ImGui.CalcTextSize(icon);
        draw.AddText(middle - size / 2f, color, icon);
    }

    // Where something that moves or fades is on its way.
    private static readonly Dictionary<uint, float> eased = [];
    private static float Ease(uint id, bool on, float speed = 12f)
    {
        var goal = on ? 1f : 0f;
        var now = eased.TryGetValue(id, out var was) ? was + (goal - was) * MathF.Min(1f, ImGui.GetIO().DeltaTime * speed) : goal;
        return eased[id] = MathF.Abs(goal - now) < 0.005f ? goal : now;
    }

    // ---- Windows ----

    /// <param name="Id">What the page goes by in the code.</param>
    /// <param name="Note">Something small on the right, like how many lines there are.</param>
    public readonly record struct Page(char Id, string Icon, string Name, string Note = "", string Tip = "");

    /// <summary>A whole window. The content is drawn by the caller, for the page that's open.</summary>
    /// <param name="smaller">Called when it's to become the small one. Without it there's no button for that.</param>
    /// <param name="foot">How she is, under her name with a dot in front, and in which color.</param>
    public static void Window(string id, Vector2 size, ref bool open, string name, string under, IReadOnlyList<Page> pages, ref char page, (string Text, Vector4 Color) foot, Action<char> content, Action? smaller = null)
    {
        Style();
        ImGui.SetNextWindowSize(size * Scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(560, 430) * Scale, new Vector2(1200, 1200) * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        Move(id);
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
            Paper(at, whole);
            var draw = ImGui.GetWindowDrawList();
            Drag(id, at, new Vector2(whole.X - S(smaller != null ? 128 : 54), S(56)));

            // Her name at the top of the column, and how she is right under it.
            using (Heading?.Invoke()) { draw.AddText(at + new Vector2(S(24), S(20)), C(Text), Short(name, S(SideWidth - 36))); headingHeight = ImGui.GetTextLineHeight(); }
            var line = at + new Vector2(S(24), S(23) + headingHeight);
            var dot = foot.Text.Length > 0 ? S(14) : 0;
            if (dot > 0) draw.AddCircleFilled(line + new Vector2(S(4), ImGui.GetTextLineHeight() / 2f), S(4), C(foot.Color), 24);
            draw.AddText(line + new Vector2(dot, 0), C(Faint), Short(dot > 0 ? foot.Text : under, S(SideWidth - 36) - dot));

            var row = S(40);
            var y = S(92);
            foreach (var p in pages)
            {
                ImGui.SetCursorPos(new Vector2(S(14), y));
                if (ImGui.InvisibleButton($"##page{p.Id}", new Vector2(S(SideWidth - 18), row))) page = p.Id;
                var (from, to, over) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.IsItemHovered());
                if (over && p.Tip.Length > 0) ImGui.SetTooltip(p.Tip);
                var on = Ease(ImGui.GetID($"on{p.Id}"), page == p.Id);
                var hot = Ease(ImGui.GetID($"hot{p.Id}"), over);
                if (hot > 0 && on < 1) draw.AddRectFilled(from, to, C(T.Card, 0.55f * hot * (1 - on)), S(12));
                if (on > 0)
                {
                    Shadow(draw, from, to, S(12), S(9), on);
                    Glass(draw, from, to, S(12), on);
                }
                var mid = (from.Y + to.Y) / 2f;
                var tile = new Vector2(from.X + S(22), mid);
                if (on > 0) { Gradient(draw, tile - new Vector2(S(13)), tile + new Vector2(S(13)), S(8), on); Gloss(draw, tile - new Vector2(S(13)), tile + new Vector2(S(13)), S(8), on); }
                Icon(draw, p.Icon, tile, C(Vector4.Lerp(T.Label, White, on)));
                draw.AddText(new Vector2(from.X + S(45), mid - ImGui.GetTextLineHeight() / 2f), C(Vector4.Lerp(T.Label, T.Text, MathF.Max(on, hot))), p.Name);
                if (p.Note.Length > 0) draw.AddText(new Vector2(to.X - S(12) - ImGui.CalcTextSize(p.Note).X, mid - ImGui.GetTextLineHeight() / 2f), C(Faint), p.Note);
                y += row + S(4);
            }
            if (foot.Text.Length > 0 && y < whole.Y - S(46)) draw.AddText(at + new Vector2(S(24), whole.Y - S(22) - ImGui.GetTextLineHeight()), C(Faint, 0.8f), under);

            // The page's name, and the way out.
            var title = string.Empty;
            foreach (var p in pages) if (p.Id == page) title = p.Name;
            using (Heading?.Invoke()) draw.AddText(at + new Vector2(S(SideWidth + 20), S(20)), C(Text), title);
            if (Corner(draw, new Vector2(whole.X - S(48), S(16)), Sign.Close)) open = false;
            if (smaller != null && Corner(draw, new Vector2(whole.X - S(84), S(16)), Sign.Smaller)) { corner = at + new Vector2(whole.X, 0); smaller(); }
            if (smaller != null && SwitchDark != null && Corner(draw, new Vector2(whole.X - S(120), S(16)), Sign.Light)) SwitchDark();

            // Each page scrolls by itself, and starts at the top. There's room around the cards for their shadows.
            ImGui.SetCursorPos(new Vector2(S(SideWidth), S(56)));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(S(18), S(10)));
            var inside = ImGui.BeginChild($"##content{page}", new Vector2(whole.X - S(SideWidth) - S(4), whole.Y - S(62)), false, ImGuiWindowFlags.AlwaysUseWindowPadding);
            ImGui.PopStyleVar();
            if (inside) { inCard = false; content(page); Gap(4); }
            ImGui.EndChild();
        }
        ImGui.End();
        Unstyle();
    }

    private static float headingHeight = 18f;
    // The upper right corner of the one that's just been swapped for the other, so the buttons stay under the mouse.
    private static Vector2? corner;
    private enum Sign { Close, Smaller, Bigger, Light }

    /// <summary>A small button at the top right of a window.</summary>
    private static bool Corner(ImDrawListPtr draw, Vector2 at, Sign sign)
    {
        ImGui.SetCursorPos(at);
        var pressed = ImGui.InvisibleButton($"##{sign}", new Vector2(S(30), S(30)));
        var hot = Ease(ImGui.GetID($"c{sign}"), ImGui.IsItemHovered());
        if (ImGui.IsItemHovered() && sign != Sign.Close) ImGui.SetTooltip(sign switch { Sign.Smaller => "Make it small", Sign.Bigger => "Make it big again", _ => Dark ? "Light mode" : "Dark mode" });
        var (from, to) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var mid = (from + to) / 2f;
        if (hot > 0) { Shadow(draw, from, to, S(9), S(6), hot); Glass(draw, from, to, S(9), hot); }
        var (arm, color, thick) = (S(4.5f), C(Vector4.Lerp(T.Label, T.Text, hot)), S(1.6f));
        switch (sign)
        {
            case Sign.Close:
                draw.AddLine(mid - new Vector2(arm, arm), mid + new Vector2(arm, arm), color, thick);
                draw.AddLine(mid + new Vector2(-arm, arm), mid + new Vector2(arm, -arm), color, thick);
                break;
            case Sign.Smaller: draw.AddLine(mid - new Vector2(arm, 0), mid + new Vector2(arm, 0), color, thick); break;
            // The font's sun looks like a gear when it's this small, so this one is drawn.
            case Sign.Light when Dark:
                draw.AddCircleFilled(mid, S(3.2f), color, 24);
                for (var i = 0; i < 8; i++) { var (y, x) = MathF.SinCos(i * MathF.PI / 4f); draw.AddLine(mid + new Vector2(x, y) * S(5.4f), mid + new Vector2(x, y) * S(7.6f), color, S(1.5f)); }
                break;
            case Sign.Light: Icon(draw, char.ConvertFromUtf32(0xf186), mid, color); break;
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
        Move(id);
        if (ImGui.Begin(id, ref open, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysAutoResize))
        {
            var at = ImGui.GetWindowPos();
            Paper(at, ImGui.GetWindowSize());
            var draw = ImGui.GetWindowDrawList();
            Drag(id, at, new Vector2(S(width - 82), S(44)));
            using (Heading?.Invoke()) draw.AddText(at + new Vector2(S(16), S(12)), C(Text), Short(name, S(width - 100)));
            if (Corner(draw, new Vector2(S(width - 40), S(9)), Sign.Close)) open = false;
            if (Corner(draw, new Vector2(S(width - 74), S(9)), Sign.Bigger)) { corner = at + new Vector2(S(width), 0); bigger(); }
            ImGui.SetCursorPos(new Vector2(S(14), S(46)));
            inCard = false;
            content();
        }
        ImGui.End();
        Unstyle();
    }

    // Which window is being moved, and where in it the mouse has hold of it.
    private static (string Id, Vector2 At)? held;

    /// <summary>Moves the window along with the mouse. Before it's begun, so all of it is drawn in the same spot.</summary>
    private static void Move(string id)
    {
        if (held is not { } h || h.Id != id) return;
        if (ImGui.IsMouseDown(ImGuiMouseButton.Left)) ImGui.SetNextWindowPos(ImGui.GetMousePos() - h.At);
        else held = null;
    }

    /// <summary>The top of the window, to move it by.</summary>
    private static void Drag(string id, Vector2 at, Vector2 size)
    {
        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.InvisibleButton("##drag", size);
        if (ImGui.IsItemActivated()) held = (id, ImGui.GetMousePos() - at);
        else if (held?.Id == id && !ImGui.IsItemActive()) held = null;
    }

    private static string Short(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        while (text.Length > 1 && ImGui.CalcTextSize(text + "...").X > width) text = text[..^1];
        return text + "...";
    }

    // ---- Cards ----

    private static bool inCard, hero;
    private static Vector2 cardAt;
    private static float cardWidth;
    private static Vector4? cardMark;

    /// <summary>A card around whatever comes until <see cref="EndCard"/>.</summary>
    /// <param name="mark">Something to pay attention to: it's tinted in this color.</param>
    public static void Card(string title = "", Vector4? mark = null)
    {
        var draw = ImGui.GetWindowDrawList();
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);
        cardAt = ImGui.GetCursorScreenPos();
        cardWidth = ImGui.GetContentRegionAvail().X;
        cardMark = mark;
        ImGui.SetCursorScreenPos(cardAt + new Vector2(S(Pad), S(Pad - 2)));
        ImGui.BeginGroup();
        inCard = true;
        if (title.Length == 0) return;
        using (Heading?.Invoke())
        {
            // A little smaller than the name of the page.
            ImGui.SetWindowFontScale(0.8f);
            ImGui.TextUnformatted(title);
            ImGui.SetWindowFontScale(1f);
        }
        Gap(0);
    }

    /// <summary>The one card in color, for how she is right now. Ends with <see cref="EndCard"/> too.</summary>
    public static void Hero(string text)
    {
        Card();
        hero = true;
        ImGui.PushStyleColor(ImGuiCol.Text, White);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Width);
        if (text.Length <= 24) { using (Heading?.Invoke()) ImGui.TextUnformatted(text); }
        else ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        Gap(2);
    }

    public static void EndCard()
    {
        if (hero) ImGui.PopStyleColor();
        ImGui.EndGroup();
        inCard = false;
        var draw = ImGui.GetWindowDrawList();
        var end = new Vector2(cardAt.X + cardWidth, ImGui.GetItemRectMax().Y + S(Pad - 2));
        draw.ChannelsSetCurrent(0);
        if (hero)
        {
            Shadow(draw, cardAt, end, S(CardRound), S(14), 1.7f, To with { W = 0.16f });
            Gradient(draw, cardAt, end, S(CardRound));
            Gloss(draw, cardAt, end, S(CardRound), 0.6f);
            // Two faint rings running off the corner, so it isn't only a colored box.
            draw.PushClipRect(cardAt, end, true);
            draw.AddCircle(new Vector2(end.X - S(34), cardAt.Y + S(6)), S(62), C(White, 0.14f), 64, S(18));
            draw.AddCircle(new Vector2(end.X - S(34), cardAt.Y + S(6)), S(104), C(White, 0.08f), 64, S(18));
            draw.PopClipRect();
        }
        else
        {
            Tile(draw, cardAt, end, S(CardRound), 12);
            if (cardMark is { } color) { draw.AddRectFilled(cardAt, end, C(color, 0.1f), S(CardRound)); draw.AddRect(cardAt, end, C(color, 0.35f), S(CardRound)); }
        }
        hero = false;
        draw.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(cardAt.X, end.Y + S(14)));
        ImGui.Dummy(Vector2.Zero);
        ImGui.SetCursorScreenPos(new Vector2(cardAt.X, end.Y + S(14)));
    }

    /// <summary>A setting: what it is on the left, and room for the control on the right.</summary>
    public static void Row(string label)
    {
        var x = ImGui.GetCursorPosX();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(T.Label, label);
        ImGui.SameLine(x + S(MathF.Max(132, ImGui.CalcTextSize(label).X / Scale + 14)));
        ImGui.SetNextItemWidth(Width);
    }

    /// <summary>A list to pick from. Goes on like the usual one: EndCombo if it's open.</summary>
    public static bool Combo(string id, string now, ImGuiComboFlags flags = ImGuiComboFlags.None)
    {
        var (draw, at, wide, high) = (ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos(), ImGui.CalcItemWidth(), ImGui.GetFrameHeight());
        var open = ImGui.BeginCombo(id, now, flags | ImGuiComboFlags.NoArrowButton);
        Chevron(draw, at + new Vector2(wide - S(18), high / 2f), S(4), true, C(T.Label));
        return open;
    }

    private static void Chevron(ImDrawListPtr draw, Vector2 mid, float a, bool down, uint color)
    {
        var (one, two, three) = down ? (new Vector2(-a, -a / 2f), new Vector2(0, a / 2f), new Vector2(a, -a / 2f)) : (new Vector2(-a / 2f, -a), new Vector2(a / 2f, 0), new Vector2(-a / 2f, a));
        draw.AddLine(mid + one, mid + two, color, S(1.7f));
        draw.AddLine(mid + two, mid + three, color, S(1.7f));
    }

    /// <summary>A line to click that shows or hides what's under it.</summary>
    /// <returns>True when it was just clicked.</returns>
    public static bool Fold(string label, string note, ref bool shown)
    {
        var pressed = ImGui.InvisibleButton($"##fold{label}", new Vector2(Width, S(34)));
        if (pressed) shown = !shown;
        var (from, to, over) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.IsItemHovered());
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(from, to, C(over ? Vector4.Lerp(T.Box, To, 0.08f) : T.Box), S(Round));
        Edge(draw, from, to, S(Round), Dark ? 0.16f : 0.7f, Dark ? 0.04f : 0.3f);
        var mid = (from.Y + to.Y) / 2f;
        Chevron(draw, new Vector2(from.X + S(16), mid), S(4), shown, C(over ? Text : T.Label));
        var y = mid - ImGui.GetTextLineHeight() / 2f;
        draw.AddText(new Vector2(from.X + S(30), y), C(Text), label);
        if (note.Length > 0) draw.AddText(new Vector2(to.X - S(12) - ImGui.CalcTextSize(note).X, y), C(Faint), note);
        return pressed;
    }

    // ---- Sliders ----

    private static string sliding = string.Empty;

    /// <summary>Drags a value along a line. The part in color starts at <paramref name="zero"/>.</summary>
    /// <returns>True once it's let go of.</returns>
    private static bool Track(string id, float width, ref float at, float zero, bool middle)
    {
        ImGui.InvisibleButton(id, new Vector2(width, ImGui.GetFrameHeight()));
        var (from, to, over, held) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.IsItemHovered(), ImGui.IsItemActive());
        var (left, right, y) = (from.X + S(10), to.X - S(10), (from.Y + to.Y) / 2f);
        if (held)
        {
            sliding = id;
            at = Math.Clamp((ImGui.GetIO().MousePos.X - left) / MathF.Max(1f, right - left), 0f, 1f);
        }
        var done = !held && sliding == id;
        if (done) sliding = string.Empty;
        var draw = ImGui.GetWindowDrawList();
        float X(float part) => left + (right - left) * part;
        var (knob, thin) = (new Vector2(X(at), y), S(3.5f));
        draw.AddRectFilled(new Vector2(left - thin, y - thin), new Vector2(right + thin, y + thin), C(T.Groove), thin);
        var (a, b) = (MathF.Min(X(zero), knob.X), MathF.Max(X(zero), knob.X));
        if (b - a > 1) Gradient(draw, new Vector2(a - (zero == 0 ? thin : 0), y - thin), new Vector2(b, y + thin), zero == 0 ? thin : S(1), 1f, (new Vector2(left, y), new Vector2(right, y)));
        if (middle) draw.AddCircleFilled(new Vector2(X(0.5f), y), S(2), C(T.Faint, MathF.Abs(at - 0.5f) < 0.04f ? 0f : 0.9f), 16);
        // A white knob with the color of where it stands in the middle.
        var size = S(9 + 1.5f * Ease(ImGui.GetID(id + "k"), over || held));
        Shadow(draw, knob - new Vector2(size), knob + new Vector2(size), size, S(5), 1.6f);
        draw.AddCircleFilled(knob, size, C(White), 40);
        draw.AddCircleFilled(knob, size * 0.42f, C(Vector4.Lerp(From, To, at)), 24);
        return done;
    }

    /// <summary>Somewhere between two opposites, each named at its own end. The nearer one lights up.</summary>
    /// <returns>True once it's let go of. The mouse being over it counts for all of it.</returns>
    public static bool Between(string id, string left, string right, ref int value)
    {
        var (start, whole, ends) = (ImGui.GetCursorPos(), Width, S(92));
        var at = Math.Clamp(value / 100f, 0f, 1f);
        ImGui.SetCursorPos(start + new Vector2(ends, 0));
        var done = Track(id, MathF.Max(S(60), whole - ends * 2), ref at, 0.5f, true);
        value = (int)MathF.Round(at * 100);
        // Right in the middle is easy to hit.
        if (value is > 47 and < 53) value = 50;
        var (from, to) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var draw = ImGui.GetWindowDrawList();
        var y = (from.Y + to.Y - ImGui.GetTextLineHeight()) / 2f;
        Vector4 Lit(float how) => Vector4.Lerp(T.Faint, T.Text, Math.Clamp(how * 1.6f, 0f, 1f));
        draw.AddText(new Vector2(from.X - ends, y), C(Lit(1 - at * 2 + 0.05f)), left);
        draw.AddText(new Vector2(to.X + ends - ImGui.CalcTextSize(right).X, y), C(Lit(at * 2 - 1 + 0.05f)), right);
        return done;
    }

    /// <summary>From little to much, with what it's at now written behind it.</summary>
    public static bool Amount(string id, ref float value, float least, float most, float step, string shown)
    {
        var words = S(78);
        var at = Math.Clamp((value - least) / (most - least), 0f, 1f);
        var done = Track(id, MathF.Max(S(60), Width - words), ref at, 0f, false);
        value = least + MathF.Round(at * (most - least) / step) * step;
        var to = ImGui.GetItemRectMax();
        ImGui.GetWindowDrawList().AddText(new Vector2(to.X + words - ImGui.CalcTextSize(shown).X, (ImGui.GetItemRectMin().Y + to.Y - ImGui.GetTextLineHeight()) / 2f), C(Text), shown);
        return done;
    }

    // ---- Buttons ----

    public enum Kind { Plain, Main, Danger }

    /// <summary>A button, as wide as it needs to be. On the card in color, the main one is white and the others are see-through.</summary>
    public static bool Button(string icon, string label, Kind kind = Kind.Plain, bool enabled = true, float width = 0)
    {
        var text = label.Split("##")[0];
        var w = width > 0 ? width : ImGui.CalcTextSize(text).X + S(icon.Length > 0 ? 54 : 36);
        var size = new Vector2(w, ImGui.GetFrameHeight());
        if (!enabled) ImGui.BeginDisabled();
        var pressed = ImGui.InvisibleButton(label, size);
        if (!enabled) ImGui.EndDisabled();
        var (from, to, down) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.IsItemActive());
        var hot = Ease(ImGui.GetID(label + "b"), enabled && ImGui.IsItemHovered());
        var draw = ImGui.GetWindowDrawList();
        var fade = enabled ? 1f : 0.45f;
        var round = kind == Kind.Main || hero ? size.Y / 2f : S(Round);
        Vector4 ink;
        if (hero)
        {
            ink = kind == Kind.Main ? H(0x7A3FD6) : White;
            draw.AddRectFilled(from, to, C(White, (kind == Kind.Main ? 0.92f + 0.08f * hot : 0.2f + 0.1f * hot) * fade), round);
        }
        else if (kind == Kind.Main)
        {
            ink = White;
            if (enabled) Shadow(draw, from, to, round, S(8 + 3 * hot), 1.6f, To with { W = 0.2f });
            Gradient(draw, from, to, round, fade);
            Gloss(draw, from, to, round, fade * (1f + 0.25f * hot));
            if (hot > 0) draw.AddRectFilled(from, to, C(White, 0.1f * hot), round);
        }
        else
        {
            ink = kind == Kind.Danger ? T.Red : T.Text;
            // Outside of a card there's nothing to stand out from but the background.
            var fill = kind == Kind.Danger ? T.Red with { W = 0.13f + 0.1f * hot } : Vector4.Lerp(inCard ? T.Box : T.Card, To, 0.1f * hot);
            if (!inCard) Shadow(draw, from, to, round, S(7));
            draw.AddRectFilled(from, to, C(fill, fade), round);
            Edge(draw, from, to, round, (Dark ? 0.24f : 0.95f) * fade, (Dark ? 0.05f : 0.4f) * fade);
        }
        if (down) draw.AddRectFilled(from, to, C(T.Text, 0.06f), round);
        var mid = (from.Y + to.Y) / 2f;
        var x = from.X + (w - ImGui.CalcTextSize(text).X - (icon.Length > 0 ? S(22) : 0)) / 2f;
        if (icon.Length > 0) { Icon(draw, icon, new Vector2(x + S(6), mid), C(ink, fade)); x += S(22); }
        draw.AddText(new Vector2(x, mid - ImGui.GetTextLineHeight() / 2f), C(ink, fade), text);
        return pressed && enabled;
    }

    /// <summary>A switch.</summary>
    /// <returns>True when it was just clicked.</returns>
    public static bool Toggle(string id, ref bool on)
    {
        var size = new Vector2(S(44), S(24));
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (ImGui.GetFrameHeight() - size.Y) / 2f);
        var pressed = ImGui.InvisibleButton(id, size);
        if (pressed) on = !on;
        var (from, to) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var draw = ImGui.GetWindowDrawList();
        var part = Ease(ImGui.GetID(id + "t"), on, 16f);
        draw.AddRectFilled(from, to, C(T.Groove), size.Y / 2f);
        if (part > 0) Gradient(draw, from, to, size.Y / 2f, part);
        Gloss(draw, from, to, size.Y / 2f, Dark || part > 0.5f ? 0.25f + 0.45f * part : 0.4f);
        var knob = new Vector2(from.X + size.Y / 2f + (size.X - size.Y) * part, (from.Y + to.Y) / 2f);
        Shadow(draw, knob - new Vector2(S(8)), knob + new Vector2(S(8)), S(8), S(3), 1.5f);
        draw.AddCircleFilled(knob, S(9), C(White), 40);
        return pressed;
    }

    /// <summary>Only an icon, for small things in a row.</summary>
    public static bool IconButton(string icon, string id)
    {
        var side = S(30);
        var lower = MathF.Max(0, (ImGui.GetFrameHeight() - side) / 2f);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + lower);
        var pressed = ImGui.InvisibleButton(id, new Vector2(side, side));
        var hot = Ease(ImGui.GetID(id + "i"), ImGui.IsItemHovered());
        var (from, to) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(from, to, C(Vector4.Lerp(inCard ? T.Box : T.Card, To, 0.14f * hot)), S(9));
        Icon(draw, icon, (from + to) / 2f, C(Vector4.Lerp(T.Label, T.Text, hot)));
        return pressed;
    }

    /// <summary>A little card with one line of text that can be clicked, shown whole however long it is.</summary>
    /// <param name="marked">With a dot in front.</param>
    public static bool Line(string text, string id, bool marked)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var wrap = width - S(marked ? 48 : 32);
        var high = ImGui.CalcTextSize(text, false, wrap).Y + S(24);
        var pressed = ImGui.InvisibleButton(id, new Vector2(width, high));
        var (from, to) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var hot = Ease(ImGui.GetID(id + "l"), ImGui.IsItemHovered());
        var draw = ImGui.GetWindowDrawList();
        Shadow(draw, from, to, S(12), S(8 + 3 * hot));
        draw.AddRectFilled(from, to, C(Vector4.Lerp(T.Card, To, 0.05f * hot)), S(12));
        if (marked) { var dot = new Vector2(from.X + S(19), from.Y + S(12) + ImGui.GetTextLineHeight() / 2f); Gradient(draw, dot - new Vector2(S(4)), dot + new Vector2(S(4)), S(4)); }
        var after = ImGui.GetCursorPos();
        ImGui.SetCursorScreenPos(from + new Vector2(S(marked ? 32 : 16), S(12)));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wrap);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.SetCursorPos(after);
        ImGui.Dummy(Vector2.Zero);
        ImGui.SetCursorPos(after);
        return pressed;
    }

    // ---- To look at ----

    /// <summary>The top of something with pages: what this one is called, and arrows to turn them.</summary>
    /// <returns>Which way to go: -1, 0 or 1.</returns>
    public static int Flip(string title, string under, int at, int count)
    {
        var draw = ImGui.GetWindowDrawList();
        var (from, width, side, turn) = (ImGui.GetCursorScreenPos(), Width, S(32), 0);
        var place = $"{at + 1} / {count}";
        var middle = MathF.Max(S(52), ImGui.CalcTextSize(place).X + S(16));
        using (Heading?.Invoke()) { draw.AddText(from, C(Text), Short(title, width - side * 2 - middle - S(8))); headingHeight = ImGui.GetTextLineHeight(); }
        if (under.Length > 0)
        {
            var first = Drawn(draw);
            draw.AddText(from + new Vector2(0, headingHeight + S(4)), C(White), under);
            Shade(draw, first, from, from + new Vector2(ImGui.CalcTextSize(under).X, 0), From, To);
        }
        bool Arrow(string id, float x, int way, bool can)
        {
            ImGui.SetCursorScreenPos(from + new Vector2(x, 0));
            if (!can) ImGui.BeginDisabled();
            var pressed = ImGui.InvisibleButton(id, new Vector2(side, side));
            if (!can) ImGui.EndDisabled();
            var hot = Ease(ImGui.GetID(id + "a"), can && ImGui.IsItemHovered());
            var mid = from + new Vector2(x + side / 2f, side / 2f);
            draw.AddRectFilled(mid - new Vector2(side) / 2f, mid + new Vector2(side) / 2f, C(Vector4.Lerp(T.Box, To, 0.14f * hot), can ? 1f : 0.6f), S(Round));
            var (a, ink) = (S(4.5f), C(Vector4.Lerp(T.Label, T.Text, hot), can ? 1f : 0.35f));
            draw.AddLine(mid + new Vector2(-way * a / 2f, -a), mid + new Vector2(way * a / 2f, 0), ink, S(1.7f));
            draw.AddLine(mid + new Vector2(way * a / 2f, 0), mid + new Vector2(-way * a / 2f, a), ink, S(1.7f));
            return pressed && can;
        }
        if (Arrow("##back", width - side * 2 - middle, -1, at > 0)) turn = -1;
        if (Arrow("##on", width - side, 1, at < count - 1)) turn = 1;
        draw.AddText(from + new Vector2(width - side - middle / 2f - ImGui.CalcTextSize(place).X / 2f, (side - ImGui.GetTextLineHeight()) / 2f), C(Faint), place);
        var low = from.Y + headingHeight + S(under.Length > 0 ? 38 : 16);
        draw.AddLine(new Vector2(from.X, low), new Vector2(from.X + width, low), C(T.Edge));
        ImGui.SetCursorScreenPos(new Vector2(from.X, low + S(16)));
        return turn;
    }

    /// <summary>Something longer to read, with room between the lines.</summary>
    public static void Read(string text)
    {
        // Short lines are easier on the eyes than ones across a wide window.
        var wide = MathF.Min(Width, S(560));
        var draw = ImGui.GetWindowDrawList();
        var step = ImGui.GetTextLineHeight() * 1.5f;
        foreach (var part in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = ImGui.GetCursorScreenPos();
            var (line, y) = (string.Empty, 0f);
            foreach (var word in part.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Length > 0 && ImGui.CalcTextSize($"{line} {word}").X > wide) { draw.AddText(at + new Vector2(0, y), C(Text), line); (line, y) = (word, y + step); }
                else line = line.Length > 0 ? $"{line} {word}" : word;
            }
            draw.AddText(at + new Vector2(0, y), C(Text), line);
            ImGui.Dummy(new Vector2(wide, y + step + S(2)));
        }
    }

    /// <summary>How much of something is used up.</summary>
    public static void Bar(float part, string tip)
    {
        var size = new Vector2(Width, S(8));
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##bar", size);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, C(T.Groove), S(4));
        part = Math.Clamp(part, 0f, 1f);
        if (part <= 0) return;
        var end = at + size with { X = MathF.Max(S(8), size.X * part) };
        if (part > 0.9f) draw.AddRectFilled(at, end, C(Warn), S(4)); else Gradient(draw, at, end, S(4), 1f, (at, at + size with { Y = 0 }));
    }

    /// <summary>A dot and some text next to it.</summary>
    public static void Dot(string text, Vector4 color)
    {
        ImGui.AlignTextToFramePadding();
        var at = ImGui.GetCursorScreenPos();
        var mid = at + new Vector2(S(6), ImGui.GetFrameHeight() / 2f);
        ImGui.GetWindowDrawList().AddCircleFilled(mid, S(7), C(color, 0.18f), 24);
        ImGui.GetWindowDrawList().AddCircleFilled(mid, S(4), C(color), 24);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + S(20));
        ImGui.TextUnformatted(text);
    }

    /// <summary>What comes next goes at the right end of the same line, as wide as an icon.</summary>
    public static void ToRight()
    {
        var end = cardAt.X + cardWidth - S(Pad + 30);
        ImGui.SameLine();
        ImGui.SetCursorScreenPos(ImGui.GetCursorScreenPos() with { X = end });
    }

    /// <summary>Some room in between.</summary>
    public static void Gap(float size) => ImGui.Dummy(new Vector2(0, S(size)));
}
