using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Lumina.Excel.Sheets;

namespace AiCompanion;

/// <summary>The character creator's voices, grouped by race and gender.</summary>
internal sealed unsafe class Voices : IDisposable
{
    public sealed record Group(string Name, byte Race, byte Tribe, byte Sex, ushort[] Ids);

    public List<Group> Groups { get; } = [];
    private readonly Dictionary<(byte Tribe, byte Sex), Group> byLook = new();

    private delegate nint LoadSoundDelegate(VfxContainer* self, int sound, int a3, nint source, ulong a5, int a6, int a7, ulong a8);
    private readonly Hook<LoadSoundDelegate> hook;

    /// <summary>Her character's address, the voice she uses and which race and gender it belongs to.</summary>
    public nint Speaker;
    private ushort voice;
    private Group? group;

    /// <summary>The last few sounds she made, for the report.</summary>
    public Queue<string> Heard { get; } = new();

    public Voices(IDataManager data, IGameInteropProvider interop)
    {
        hook = interop.HookFromAddress<LoadSoundDelegate>((nint)VfxContainer.MemberFunctionPointers.LoadCharacterSound, OnLoadSound);
        hook.Enable();

        foreach (var row in data.GetExcelSheet<CharaMakeType>())
        {
            var ids = row.VoiceStruct.Select(v => (ushort)v).Where(v => v != 0).ToArray();
            if (ids.Length == 0 || row.Race.ValueNullable is not { } race || row.Tribe.ValueNullable is not { } tribe) continue;
            var sex = (byte)row.Gender;
            // Both clans of a race share voices, except Hyur.
            var name = (row.Race.RowId == 1 ? tribe.Feminine : race.Feminine).ExtractText();
            var group = new Group($"{name} {(sex == 1 ? "female" : "male")}", (byte)row.Race.RowId, (byte)row.Tribe.RowId, sex, ids);
            byLook[(group.Tribe, sex)] = group;
            if (Groups.All(g => g.Name != group.Name)) Groups.Add(group);
        }
    }

    /// <summary>The voices that match how she looks right now, including Glamourer changes.</summary>
    public Group? For(Character* chara) => Look(chara) is { } look && byLook.TryGetValue(look, out var group) ? group : null;

    /// <summary>
    /// Settles on her voice. Zero picks one: the player's if they look alike, otherwise the first for her race and gender.
    /// </summary>
    public ushort Choose(Character* chara, Character* player, ushort wanted, string? wantedGroup)
    {
        Speaker = (nint)chara;
        var hers = For(chara);
        if (wanted != 0)
        {
            voice = wanted;
            group = Groups.FirstOrDefault(g => g.Name == wantedGroup) ?? Groups.FirstOrDefault(g => g.Ids.Contains(wanted));
            return voice;
        }
        var mine = For(player);
        group = hers;
        return voice = hers == null || mine != null && mine.Name == hers.Name ? player->Vfx.VoiceId : hers.Ids[0];
    }

    /// <summary>
    /// The game keeps emote sounds per race and gender, and falls back to a default when her voice isn't one of her
    /// own race's. So for the moment it takes to look up a sound, she counts as the race the voice belongs to.
    /// </summary>
    private nint OnLoadSound(VfxContainer* self, int sound, int a3, nint source, ulong a5, int a6, int a7, ulong a8)
    {
        var chara = self->OwnerObject;
        var from = group;
        if (Speaker == 0 || (nint)chara != Speaker || from == null)
            return hook.Original(self, sound, a3, source, a5, a6, a7, a8);

        ref var body = ref chara->DrawData.CustomizeData;
        var draw = (CharacterBase*)chara->GameObject.DrawObject;
        var human = draw != null && draw->GetModelType() == CharacterBase.ModelType.Human ? (Human*)draw : null;
        var bodyBefore = (body.Race, body.Tribe, body.Sex);
        var humanBefore = human == null ? default : (human->Customize.Race, human->Customize.Tribe, human->Customize.Sex);
        self->VoiceId = voice;
        (body.Race, body.Tribe, body.Sex) = (from.Race, from.Tribe, from.Sex);
        if (human != null) (human->Customize.Race, human->Customize.Tribe, human->Customize.Sex) = (from.Race, from.Tribe, from.Sex);
        try
        {
            var result = hook.Original(self, sound, a3, source, a5, a6, a7, a8);
            lock (Heard)
            {
                Heard.Enqueue($"{DateTime.Now:HH:mm:ss} sound={sound} args={a3},{a6},{a7} voice={voice} as {from.Name}, body was {bodyBefore}, model was {humanBefore}, played={result != 0}");
                if (Heard.Count > 30) Heard.Dequeue();
            }
            return result;
        }
        finally
        {
            (body.Race, body.Tribe, body.Sex) = bodyBefore;
            if (human != null) (human->Customize.Race, human->Customize.Tribe, human->Customize.Sex) = humanBefore;
        }
    }

    public void Dispose() => hook.Dispose();

    public string Describe(ushort id, string? groupName)
    {
        foreach (var g in Groups.OrderByDescending(g => g.Name == groupName))
            if (Array.IndexOf(g.Ids, id) is >= 0 and var i) return $"{g.Name} {i + 1}";
        return $"Voice {id}";
    }

    private static (byte, byte)? Look(Character* chara)
    {
        if (chara == null) return null;
        var draw = (CharacterBase*)chara->GameObject.DrawObject;
        if (draw == null || draw->GetModelType() != CharacterBase.ModelType.Human) return null;
        var customize = ((Human*)draw)->Customize;
        return (customize.Tribe, customize.Sex);
    }
}
