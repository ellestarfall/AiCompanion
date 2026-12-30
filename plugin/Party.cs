using System;
using System.Collections.Generic;
using System.Numerics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Arrays;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace AiCompanion;

/// <summary>Someone's companion in the pretend party. The game's own party isn't touched, and its server never hears of it.</summary>
/// <param name="Job">For the icon in front of her name.</param>
internal readonly record struct Pretend(string Name, uint Health, uint Job, nint Address);

internal static class PartyPeople
{
    /// <summary>The real people in your party, you included if there's more than you.</summary>
    public static unsafe List<(string Name, uint World)> Members(IPartyList list)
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
}

/// <summary>
/// Gives them a row in the game's own party list, on this screen only. While the list redraws itself, it's handed one or
/// more extra rows, and right after that everything it was given is put back. So nothing else in the game ever sees them.
/// </summary>
internal sealed unsafe class PartyRows : IDisposable
{
    private const string Addon = "_PartyList";
    private const int Most = 8, RowInts = 43, Trusts = 7, FirstTrust = 353, AllInts = 746, AllStrings = 397, MemberStrings = 23, FirstString = 6;
    // Not anyone's number, so the game never takes her for a person.
    private const int JobIcons = 62100;
    private const uint MadeUp = 0x0FE0_A1C0;

    private readonly IAddonLifecycle lifecycle;
    private readonly IGameGui gui;
    private readonly IPluginLog log;
    private readonly string notes;
    private bool noted;
    private readonly int[] ints = new int[AllInts];
    private readonly nint[] texts = new nint[AllStrings];
    // One for each text. The game may hold on to these a little longer, so they're never given back. It's only a few bytes for each name.
    private readonly Dictionary<string, nint> ours = [];
    private bool patched, broken;
    // What each row of theirs should say: the number and the name. The game only looks at a text again when it changed it itself,
    // so without this a row keeps the name of whoever was in it before.
    private readonly Dictionary<int, (nint Number, nint Name)> says = [];
    // Rows that were written to, so a real person who gets one later isn't left with a companion's name.
    private readonly HashSet<int> written = [];
    private readonly List<int> shown = [];
    private string last = string.Empty;

    public IReadOnlyList<Pretend> Who = [];
    /// <summary>Who you're targeting, so her row lights up like anyone's.</summary>
    public nint Target;

    public PartyRows(IAddonLifecycle lifecycle, IGameGui gui, IPluginLog log, string notes)
    {
        (this.lifecycle, this.gui, this.log, this.notes) = (lifecycle, gui, log, notes);
        lifecycle.RegisterListener(AddonEvent.PreRequestedUpdate, Addon, Before);
        lifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, Addon, After);
    }

    private void Before(AddonEvent type, AddonArgs args)
    {
        if (broken || patched) return;
        shown.Clear();
        says.Clear();
        if (Who.Count == 0) return;
        try
        {
            var numbers = PartyListNumberArray.Instance();
            var strings = PartyListStringArray.Instance();
            if (numbers == null || strings == null) return;
            var all = (int*)numbers;
            var allTexts = (nint*)strings;
            var count = numbers->PartyListCount;
            // You're always in the first row. Without that there's nothing to go by.
            if (count is < 1 or > Most) return;
            for (var i = 0; i < AllInts; i++) ints[i] = all[i];
            for (var i = 0; i < AllStrings; i++) texts[i] = allTexts[i];
            patched = true;

            // The list has eight rows for people. Below those are seven more for the ones the game brings along itself, and with a full party she gets one of those.
            var trusts = Math.Clamp(numbers->TrustCount, 0, Trusts);
            var people = Math.Min(Who.Count, Most);
            var beside = Math.Min(people, Most - count);
            var below = Math.Min(people - beside, Trusts - trusts);
            var extra = beside + below;
            var under = numbers->PartyMembers[count - 1].DisplayRow;
            var yours = Marshal.PtrToStringUTF8(texts[FirstString + 1]) ?? string.Empty;
            // Trusts, chocobos and pets move down to make room.
            for (var i = 0; i < 7; i++) if (i < numbers->TrustCount) Down(ref numbers->TrustMembers[i]);
            for (var i = 0; i < 2; i++) if (i < numbers->ChocoboCount + numbers->PetCount) Down(ref numbers->Pets[i]);
            for (var i = 0; i < extra; i++)
            {
                var row = i < beside ? count + i : Most + trusts + i - beside;
                var at = row < Most ? 8 + row * RowInts : FirstTrust + (row - Most) * RowInts;
                var who = Who[i];
                // Starts out like your own row, and then it's made hers.
                for (var n = 0; n < RowInts; n++) all[at + n] = ints[8 + n];
                ref var her = ref *(PartyListNumberArray.PartyListMemberNumberArray*)(all + at);
                her.Level = 1;
                her.ClassIconId = JobIcons + (int)who.Job;
                her.CurrentHealth = her.MaxHealth = (int)who.Health;
                her.CurrentMana = her.MaxMana = 10000;
                her.ShieldsPercentage = her.EnmityPercent = her.EnmityLevel = her.StatusCount = 0;
                her.CastTime = -1;
                her.CastId = 0;
                her.EntityId = Number(who.Name);
                her.Targetable = true;
                her.DisplayRow = under + 1 + i;
                if (Target != 0 && Target == who.Address) numbers->TargetedEntityId = her.EntityId;

                var text = FirstString + row * MemberStrings;
                for (var n = 0; n < MemberStrings; n++) allTexts[text + n] = 0;
                var empty = Text(string.Empty);
                for (var n = 0; n < MemberStrings; n++) allTexts[text + n] = empty;
                allTexts[text] = Text(PartyNames.Slot(count + i + 1));
                allTexts[text + 1] = Text(PartyNames.Row(yours, who.Name));
                says[row] = (allTexts[text], allTexts[text + 1]);
                shown.Add(row);
            }
            numbers->PartyListCount = count + beside;
            numbers->TrustCount = trusts + below;
            numbers->PartyHasMembers = true;
            numbers->HideWhenInSoloParty = false;
            if (!noted)
            {
                // Once, for working out why it looks wrong if it does. Only your own row, and only on this PC.
                noted = true;
                var row = string.Join(' ', Enumerable.Range(0, RowInts).Select(n => ints[8 + n]));
                var mark = Marshal.PtrToStringUTF8(texts[FirstString]) ?? string.Empty;
                static string Codes(string t) => string.Concat(t.Select(c => c is >= ' ' and < (char)127 ? c.ToString() : $"<{(int)c:X}>"));
                System.IO.File.WriteAllText(notes, $"rows {count}, extra {beside}+{below}, trusts {ints[352]}, chocobo {ints[740]}, pet {ints[741]}, shown at {string.Join(',', Enumerable.Range(0, count).Select(n => ints[8 + n * RowInts + 42]))}\nyour row: {row}\nmark {Codes(mark)}, name {Codes(yours)}\nhers: {Codes(PartyNames.Row(yours, Who[0].Name))}, job {Who[0].Job}\n");
            }

            void Down(ref PartyListNumberArray.PartyListMemberNumberArray m) { if (m.DisplayRow > under) m.DisplayRow += extra; }
        }
        catch (Exception e) { Fail(e); }
    }

    private nint Text(string text)
    {
        if (text.Length > 60) text = text[..60];
        if (ours.TryGetValue(text, out var there)) return there;
        var bytes = Encoding.UTF8.GetBytes(text);
        var made = (byte*)NativeMemory.AllocZeroed((nuint)bytes.Length + 1);
        bytes.CopyTo(new Span<byte>(made, bytes.Length));
        return ours[text] = (nint)made;
    }

    /// <summary>Always the same for the same name, and far from anyone's real one.</summary>
    private static uint Number(string name)
    {
        var sum = 17u;
        foreach (var c in name) sum = sum * 31 + c;
        return MadeUp + sum % 0xF000;
    }

    private void After(AddonEvent type, AddonArgs args)
    {
        try
        {
            if (!broken && (says.Count > 0 || written.Count > 0)) Write((AddonPartyList*)args.Addon.Address);
        }
        catch (Exception e) { Fail(e); }
        finally { PutBack(); }
    }

    /// <summary>Puts the right name on each row, whatever the game thinks is there.</summary>
    private void Write(AddonPartyList* addon)
    {
        if (addon == null) return;
        foreach (var (row, text) in says)
        {
            Set(addon, row, text.Number, text.Name);
            written.Add(row);
        }
        var numbers = PartyListNumberArray.Instance();
        var strings = (nint*)PartyListStringArray.Instance();
        if (numbers == null || strings == null) return;
        foreach (var row in written.Where(r => !says.ContainsKey(r)).ToList())
        {
            written.Remove(row);
            // Somebody real is there now.
            var real = row < Most ? row < numbers->PartyListCount : row - Most < numbers->TrustCount;
            if (real) Set(addon, row, strings[FirstString + row * MemberStrings], strings[FirstString + row * MemberStrings + 1]);
        }
    }

    private static void Set(AddonPartyList* addon, int row, nint number, nint name)
    {
        ref var member = ref (row < Most ? ref addon->PartyMembers[row] : ref addon->TrustMembers[row - Most]);
        Put(member.GroupSlotIndicator, number);
        Put(member.Name, name);

        static void Put(AtkTextNode* node, nint text)
        {
            if (node == null || text == 0) return;
            if (node->NodeText.ToString() != (Marshal.PtrToStringUTF8(text) ?? string.Empty)) node->SetText((byte*)text);
        }
    }

    private void PutBack()
    {
        if (!patched) return;
        patched = false;
        var numbers = (int*)PartyListNumberArray.Instance();
        var strings = (nint*)PartyListStringArray.Instance();
        if (numbers == null || strings == null) return;
        for (var i = 0; i < AllInts; i++) numbers[i] = ints[i];
        for (var i = 0; i < AllStrings; i++) strings[i] = texts[i];
    }

    private void Fail(Exception e)
    {
        broken = true;
        shown.Clear();
        PutBack();
        log.Error(e, "Couldn't show her in the party list.");
    }

    /// <summary>Has the list redraw itself when something about her row changed. The game does that itself for everyone else.</summary>
    public void Refresh()
    {
        if (broken) return;
        var now = string.Join('|', Who.Select(w => $"{w.Name} {w.Health} {w.Job} {w.Address == Target && Target != 0}"));
        if (now == last) return;
        var addon = (AddonPartyList*)gui.GetAddonByName(Addon).Address;
        if (addon == null || !addon->IsReady) return;
        last = now;
        Redraw(addon);
    }

    private static void Redraw(AddonPartyList* addon)
    {
        var stage = AtkStage.Instance();
        if (stage == null) return;
        addon->OnRequestedUpdate(stage->GetNumberArrayData(), stage->GetStringArrayData());
    }

    /// <summary>
    /// The game would look for a real person behind the row that's clicked, and there isn't one. So clicks on hers are caught here.
    /// </summary>
    /// <returns>Whose row was clicked, and whether with the right button.</returns>
    public (nint Who, bool Menu)? Clicks()
    {
        if (broken || shown.Count == 0) return null;
        var addon = (AddonPartyList*)gui.GetAddonByName(Addon).Address;
        if (addon == null || !addon->IsVisible || addon->RootNode == null) return null;
        (nint, bool)? found = null;
        for (var i = 0; i < shown.Count && i < Who.Count; i++)
        {
            var part = (shown[i] < Most ? addon->PartyMembers[shown[i]] : addon->TrustMembers[shown[i] - Most]).PartyMemberComponent;
            if (part == null || part->OwnerNode == null) continue;
            var node = &part->OwnerNode->AtkResNode;
            if (!node->IsVisible()) continue;
            ImGui.SetNextWindowPos(ImGui.GetMainViewport().Pos + new Vector2(node->ScreenX, node->ScreenY));
            ImGui.SetNextWindowSize(new Vector2(node->Width, node->Height) * addon->Scale);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
            if (ImGui.Begin($"##aiCompanionRow{i}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus))
            {
                ImGui.InvisibleButton("##row", new Vector2(MathF.Max(1, node->Width * addon->Scale), MathF.Max(1, node->Height * addon->Scale)));
                if (ImGui.IsItemHovered() && ImGui.IsMouseReleased(ImGuiMouseButton.Left)) found = (Who[i].Address, false);
                if (ImGui.IsItemHovered() && ImGui.IsMouseReleased(ImGuiMouseButton.Right)) found = (Who[i].Address, true);
            }
            ImGui.End();
            ImGui.PopStyleVar(2);
        }
        return found;
    }

    public void Dispose()
    {
        Who = [];
        try
        {
            var addon = (AddonPartyList*)gui.GetAddonByName(Addon).Address;
            // One last time without her, so no row is left behind.
            if (!broken && addon != null && addon->IsReady) Redraw(addon);
        }
        catch (Exception e) { log.Warning(e, "Couldn't clear her row."); }
        lifecycle.UnregisterListener(Before, After);
        PutBack();
    }
}
