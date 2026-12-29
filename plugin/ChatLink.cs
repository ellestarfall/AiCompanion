using System;
using System.Runtime.InteropServices;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using FFXIVClientStructs.FFXIV.Component.Shell;

namespace AiCompanion;

/// <summary>
/// Catches tells meant for her before the game sends them, so they never reach the server.
/// Everything else passes through untouched.
/// </summary>
internal sealed unsafe class ChatLink : IDisposable
{
    private const int TellChannel = 0;

    private delegate void ExecuteDelegate(ShellCommandModule* self, Utf8String* command, UIModule* ui);
    private readonly Hook<ExecuteDelegate> hook;
    private readonly IPluginLog log;

    private delegate AcquaintanceModule.Acquaintance* HistoryDelegate(AcquaintanceModule* self, int index);
    private readonly Hook<HistoryDelegate> historyHook;
    private readonly AcquaintanceModule.Acquaintance* her;

    // Chat 2 skips anyone without a player ID, and sends straight to the ID it's given instead of going through the chat command.
    // So she gets a made-up one, and anything addressed to it is caught here and never leaves this PC.
    private const ulong HerId = 0x00FE_A1C0_0000_0001;
    private delegate byte SendTellDelegate(void* network, ulong contentId, ushort world, Utf8String* name, Utf8String* message, ushort reason, ushort world2);
    private readonly Hook<SendTellDelegate>? sendHook;

    // How many people have messaged you since she last did, or -1 if she isn't up for a reply.
    private int place = -1;

    /// <summary>Her full name, or empty when there's nobody to talk to.</summary>
    public string Name = string.Empty;
    public Func<bool> IsTarget = () => false;
    public Action<string>? OnTell;
    /// <summary>Gets a chat command first, with whether the chat box is set to party. True if it's been dealt with.</summary>
    public Func<string, bool, bool>? OnCommand;
    /// <summary>Like OnTell, but the chat window shows your line itself.</summary>
    public Action<string>? OnSent;

    public ChatLink(IGameInteropProvider interop, IPluginLog log)
    {
        this.log = log;
        hook = interop.HookFromAddress<ExecuteDelegate>((nint)ShellCommandModule.MemberFunctionPointers.ExecuteCommandInner, OnExecute);
        her = (AcquaintanceModule.Acquaintance*)NativeMemory.AllocZeroed((nuint)sizeof(AcquaintanceModule.Acquaintance));
        her->Name.Ctor();
        her->WorldName.Ctor();
        historyHook = interop.HookFromAddress<HistoryDelegate>((nint)AcquaintanceModule.MemberFunctionPointers.GetTellHistory, OnHistory);
        try
        {
            sendHook = interop.HookFromSignature<SendTellDelegate>("E8 ?? ?? ?? ?? 48 8D 4C 24 ?? E8 ?? ?? ?? ?? 48 8D 8C 24 ?? ?? ?? ?? E8 ?? ?? ?? ?? B0 ?? 48 8B 8C 24", OnSend);
            sendHook.Enable();
            // Only once the catch is in place.
            her->ContentId = HerId;
        }
        catch (Exception e) { log.Warning(e, "Replying to her from Chat 2 won't work."); }
        hook.Enable();
        historyHook.Enable();
    }

    private byte OnSend(void* network, ulong contentId, ushort world, Utf8String* name, Utf8String* message, ushort reason, ushort world2)
    {
        if (contentId != HerId) return sendHook!.Original(network, contentId, world, name, message, reason, world2);
        try
        {
            var text = message == null ? string.Empty : message->ToString().Trim();
            if (text.Length > 0) OnSent?.Invoke(text);
        }
        catch (Exception e) { log.Error(e, "Couldn't pass your reply on to her."); }
        return 1; // "Sent", as far as the chat window is concerned.
    }

    /// <summary>
    /// The reply key asks the game who messaged you last. While she's one of them, she's slipped into the answer.
    /// The game's own saved list is never changed.
    /// </summary>
    private AcquaintanceModule.Acquaintance* OnHistory(AcquaintanceModule* self, int index)
    {
        if (place < 0 || Name.Length == 0 || index < place) return historyHook.Original(self, index);
        return index == place ? her : historyHook.Original(self, index - 1);
    }

    /// <summary>She just messaged you, so the reply key should go to her.</summary>
    public void SheWrote(string world, ushort worldId)
    {
        her->Name.SetString(Name);
        her->WorldName.SetString(world);
        her->WorldId = worldId;
        place = 0;
    }

    /// <summary>Someone else messaged you: they come first now.</summary>
    public void SomeoneElseWrote()
    {
        if (place >= 0 && ++place > 5) place = -1;
    }

    private void OnExecute(ShellCommandModule* self, Utf8String* command, UIModule* ui)
    {
        try
        {
            var box = AgentChatLog.Instance();
            if (Name.Length > 0 && command != null && OnCommand?.Invoke(command->ToString(), box != null && (int)box->CurrentChannel == 2) == true) return;
            if (Name.Length > 0 && command != null
                && Talk.MessageFor(command->ToString(), Name, TellingHer(), IsTarget(), place == 0) is { } message)
            {
                if (message.Length > 0) OnTell?.Invoke(message);
                return;
            }
        }
        catch (Exception e) { log.Error(e, "Couldn't check a chat line."); }
        hook.Original(self, command, ui);
    }

    /// <summary>Is the chat box itself set to send tells to her?</summary>
    private bool TellingHer()
    {
        var chat = AgentChatLog.Instance();
        return chat != null && (int)chat->CurrentChannel == TellChannel
               && chat->TellPlayerName.ToString().StartsWith(Name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Points the chat box at her.</summary>
    public void StartTell(string world, ushort worldId)
    {
        var shell = RaptureShellModule.Instance();
        if (shell == null) return;
        var name = Utf8String.FromString(Name);
        var where = Utf8String.FromString(world);
        shell->SetContextTellTarget(name, where, worldId, 0, 0, 0, true);
        name->Dtor(true);
        where->Dtor(true);
    }

    /// <summary>
    /// Clears the game's own buttons from the right-click menu that's about to open, keeping only Send Tell.
    /// Returns false if Send Tell wasn't there.
    /// </summary>
    public static bool TrimMenu(AgentContext* agent)
    {
        const int header = 8;
        var menu = agent->CurrentContextMenu;
        if (menu == null) return false;
        var values = menu->EventParams;
        var count = Math.Min((int)values[0].UInt, values.Length - header);
        var keep = -1;
        for (var i = 0; i < count; i++)
            if (values[header + i].String.HasValue && values[header + i].String.ToString().Trim() == "Send Tell") keep = i;

        if (keep > 0)
        {
            (values[header], values[header + keep]) = (values[header + keep], values[header]);
            // The matching actions sit one slot earlier than the names, so carry over both neighbours.
            foreach (var at in new[] { header - 1, header })
            {
                if (at + keep >= menu->EventIds.Length) continue;
                menu->EventIds[at] = menu->EventIds[at + keep];
                menu->EventHandlers[at] = menu->EventHandlers[at + keep];
                menu->EventHandlerParams[at] = menu->EventHandlerParams[at + keep];
            }
        }
        var left = keep >= 0 ? 1 : 0;
        values[0].SetUInt((uint)left);
        // No submenus or back arrows left, and nothing greyed out.
        values[2].SetUInt(0);
        values[3].SetUInt(0);
        if (count > left) values[header + left].SetInt(0);
        menu->ContextItemDisabledMask = 0;
        menu->ContextSubMenuMask = 0;
        return keep >= 0;
    }

    public void Dispose()
    {
        hook.Dispose();
        historyHook.Dispose();
        sendHook?.Dispose();
        her->Name.Dtor();
        her->WorldName.Dtor();
        NativeMemory.Free(her);
    }
}
