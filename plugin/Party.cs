using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

namespace AiCompanion;

/// <summary>Someone's companion in the pretend party. The game's own party isn't touched, and its server never hears of it.</summary>
/// <param name="Job">For the icon in front of her name.</param>
internal readonly record struct Pretend(string Name, uint Health, uint Job, nint Address);

internal static unsafe class Party
{
    /// <summary>The real people in your party, you included if there's more than you.</summary>
    public static List<(string Name, uint World)> Members(IPartyList list)
    {
        var found = new List<(string, uint)>();
        foreach (var m in list)
            if (m.Name.TextValue.Length > 0) found.Add((m.Name.TextValue, m.World.RowId));
        if (found.Count > 0) return found;
        // A party with people from other worlds is kept somewhere else.
        var cross = InfoProxyCrossRealm.Instance();
        if (cross == null || !cross->IsInCrossRealmParty) return found;
        var count = InfoProxyCrossRealm.GetPartyMemberCount();
        for (uint i = 0; i < count && i < 8; i++)
        {
            var m = InfoProxyCrossRealm.GetGroupMember(i);
            if (m != null && m->NameString.Length > 0) found.Add((m->NameString, (uint)(ushort)m->HomeWorld));
        }
        return found;
    }

    /// <summary>Draws them right below the game's own party list. That list itself is only looked at.</summary>
    /// <returns>The one that was clicked, or zero.</returns>
    public static nint Draw(IGameGui gui, ITextureProvider textures, IReadOnlyList<Pretend> who)
    {
        var addon = (AddonPartyList*)gui.GetAddonByName("_PartyList").Address;
        if (who.Count == 0 || addon == null || addon->RootNode == null) return 0;
        var scale = addon->Scale;
        var row = MathF.Max(30f, addon->RowHeight > 0 ? addon->RowHeight : 40f) * scale;
        var at = new Vector2(addon->X + 14f * scale, addon->Y + 24f * scale);
        var shown = addon->IsVisible && addon->RootNode->IsVisible();
        if (shown)
        {
            // Below the last one that's really there, whether that's a person, a pet or a chocobo.
            var low = 0f;
            for (var i = 0; i < 8; i++)
            {
                Lower(addon->PartyMembers[i]);
                Lower(addon->TrustMembers[i]);
            }
            Lower(addon->Chocobo);
            Lower(addon->Pet);
            if (low > 0) at.Y = low;

            void Lower(in AddonPartyList.PartyListMemberStruct m)
            {
                if (m.PartyMemberComponent == null || m.PartyMemberComponent->OwnerNode == null) return;
                var node = &m.PartyMemberComponent->OwnerNode->AtkResNode;
                if (node->IsVisible() && node->ScreenY + row > low) (low, at.X) = (node->ScreenY + row, node->ScreenX);
            }
        }

        nint clicked = 0;
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().Pos + at);
        ImGui.SetNextWindowSize(new Vector2(260f * scale, row * who.Count + 4f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if (ImGui.Begin("##aiCompanionParty", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus))
        {
            var draw = ImGui.GetWindowDrawList();
            var origin = ImGui.GetWindowPos();
            var size = ImGui.GetFontSize() * Math.Clamp(scale, 0.7f, 1.6f);
            for (var i = 0; i < who.Count; i++)
            {
                var p = origin + new Vector2(0, i * row);
                ImGui.SetCursorPos(new Vector2(0, i * row));
                if (ImGui.InvisibleButton($"##{i}", new Vector2(250f * scale, row - 2f))) clicked = who[i].Address;
                if (ImGui.IsItemHovered()) draw.AddRectFilled(p, p + new Vector2(250f * scale, row - 2f), 0x22FFFFFF, 4f);
                var icon = 30f * scale;
                if (who[i].Job is > 0 and < 50 && textures.GetFromGameIcon(new GameIconLookup(62100 + who[i].Job)).GetWrapOrDefault() is { } picture)
                    draw.AddImage(picture.Handle, p + new Vector2(2f, (row - icon) / 2f), p + new Vector2(2f + icon, (row + icon) / 2f));
                var x = icon + 10f * scale;
                Write($"Lv1  {who[i].Name}", p + new Vector2(x, 0), size);
                // The bar's always full: nothing can hurt her.
                var bar = p + new Vector2(x, size + 5f * scale);
                draw.AddRectFilled(bar - Vector2.One, bar + new Vector2(120f * scale, 6f * scale) + Vector2.One, 0xC0000000, 3f);
                draw.AddRectFilled(bar, bar + new Vector2(120f * scale, 6f * scale), 0xFFB9F0C8, 3f);
                Write($"{who[i].Health}", bar + new Vector2(126f * scale, -size * 0.4f), size * 0.9f);
            }

            void Write(string text, Vector2 where, float big)
            {
                var font = ImGui.GetFont();
                foreach (var off in new[] { new Vector2(1, 0), new(-1, 0), new(0, 1), new(0, -1) }) draw.AddText(font, big, where + off, 0xFF5A3A10, text);
                draw.AddText(font, big, where, 0xFFFFFFFF, text);
            }
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
        return clicked;
    }
}
