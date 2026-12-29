using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Lumina.Excel.Sheets;

namespace AiCompanion;

/// <summary>Sees what people look like, from how they're drawn on this screen. Glamour counts, and so do changes made here.</summary>
internal sealed unsafe class Sight
{
    private enum Part { Head, Body, Hands, Legs, Feet, Ears, Neck }
    private sealed record Piece(string Name, bool CoversLegs, bool CoversHands, bool CoversFeet, bool Nothing);

    private readonly IDataManager data;
    // Going through every item takes a moment, so that happens on the side. Until it's done she sees faces only.
    private readonly Task<Dictionary<(Part, ushort, byte), Piece>> pieces;

    public Sight(IDataManager data)
    {
        this.data = data;
        pieces = Task.Run(Collect);
        palette = new Lazy<byte[]?>(() => { try { return data.GetFile("chara/xls/charamake/human.cmp")?.Data; } catch (Exception) { return null; } });
    }

    private Dictionary<(Part, ushort, byte), Piece> Collect()
    {
        var all = new Dictionary<(Part, ushort, byte), Piece>();
        foreach (var item in data.GetExcelSheet<Item>())
        {
            if (item.ModelMain == 0 || item.EquipSlotCategory.ValueNullable is not { } slot) continue;
            Part? part = slot.Head > 0 ? Part.Head : slot.Body > 0 ? Part.Body : slot.Gloves > 0 ? Part.Hands : slot.Legs > 0 ? Part.Legs : slot.Feet > 0 ? Part.Feet : slot.Ears > 0 ? Part.Ears : slot.Neck > 0 ? Part.Neck : null;
            if (part is not { } where) continue;
            var name = item.Name.ExtractText();
            if (name.Length == 0) continue;
            // These are the game's invisible clothes.
            all.TryAdd((where, (ushort)item.ModelMain, (byte)(item.ModelMain >> 16)), new Piece(name, slot.Legs < 0, slot.Gloves < 0, slot.Feet < 0, name.Contains("Emperor's New")));
        }
        return all;
    }

    /// <summary>What someone looks like, in one line, or null if they can't be seen right now.</summary>
    public string? Describe(Character* chara)
    {
        var drawn = chara == null ? null : chara->GameObject.DrawObject;
        if (drawn == null || !drawn->IsVisible || drawn->Object.GetObjectType() != ObjectType.CharacterBase) return null;
        if (((CharacterBase*)drawn)->GetModelType() != CharacterBase.ModelType.Human) return null;
        var human = (Human*)drawn;
        ref var body = ref human->Customize;
        var man = body.Sex == 0;
        var race = data.GetExcelSheet<Race>().TryGetRow(body.Race, out var r) ? (man ? r.Masculine : r.Feminine).ExtractText() : string.Empty;
        if (race.Length == 0) return null;
        var tribe = data.GetExcelSheet<Tribe>().TryGetRow(body.Tribe, out var t) ? (man ? t.Masculine : t.Feminine).ExtractText() : string.Empty;
        var kind = $"{race} {(man ? "man" : "woman")}{(tribe.Length > 0 && tribe != race ? $" ({tribe})" : string.Empty)}";

        var (skin, hair, streaks, eyes) = (string.Empty, string.Empty, string.Empty, string.Empty);
        if (human->CustomizeParameterCBuffer != null && human->CustomizeParameterTypedCBuffer.TryGetBuffer() is { Length: > 0 } colors)
        {
            ref var c = ref colors[0];
            skin = Shades.Skin(new Vector3(c.SkinColor.X, c.SkinColor.Y, c.SkinColor.Z));
            hair = Shades.Name(new Vector3(c.MainColor.X, c.MainColor.Y, c.MainColor.Z));
            if (body.Highlights) streaks = Shades.Name(new Vector3(c.MeshColor.X, c.MeshColor.Y, c.MeshColor.Z));
            var (left, right) = (Shades.Name(new Vector3(c.LeftColor.X, c.LeftColor.Y, c.LeftColor.Z)), Shades.Name(new Vector3(c.RightColor.X, c.RightColor.Y, c.RightColor.Z)));
            eyes = left == right ? left : $"one {left} eye and one {right}";
        }
        else if (palette.Value is { } all)
        {
            // Mostly that isn't to be had, so it's looked up in the game's own list of colors by number instead.
            var own = ((body.Tribe * 2 + (man ? 0 : 1)) * 5 + 3) * 256;
            if (Color(all, own + body.SkinColor) is { } s) skin = Shades.Skin(s);
            if (Color(all, own + 256 + body.HairColor) is { } h) hair = Shades.Name(h);
            if (body.Highlights && Color(all, 256 + body.HighlightsColor) is { } m) streaks = Shades.Name(m);
            if (Color(all, body.EyeColorLeft) is { } l && Color(all, body.EyeColorRight) is { } e)
                eyes = Shades.Name(l) is var a && a == Shades.Name(e) ? a : $"one {a} eye and one {Shades.Name(e)}";
        }

        var wears = new List<string>();
        var bare = new List<string>();
        if (pieces.IsCompletedSuccessfully)
        {
            var top = Find(Part.Body, human->Top);
            See(Part.Head, human->Head, null, false);
            if (human->Glasses0.Id != 0)
                wears.Add(data.GetExcelSheet<Glasses>().TryGetRow(chara->DrawData.GlassesIds[0], out var glasses) && glasses.Name.ExtractText() is { Length: > 0 } called ? called : "something on the face, like glasses");
            See(Part.Body, human->Top, "top", false);
            See(Part.Hands, human->Arms, null, top?.CoversHands == true);
            See(Part.Legs, human->Legs, "bottoms", top?.CoversLegs == true);
            See(Part.Feet, human->Feet, "shoes", top?.CoversFeet == true || Find(Part.Legs, human->Legs)?.CoversFeet == true);
            See(Part.Neck, human->Neck, null, false);
        }
        return Shades.Line(kind, body.Height, skin, hair, streaks, eyes, wears, bare);

        void See(Part part, EquipmentModelId model, string? missing, bool covered)
        {
            if (covered) return;
            var piece = Find(part, model);
            if (model.Id == 0 || piece is { Nothing: true }) { if (missing != null) bare.Add(missing); return; }
            if (piece == null) { if (missing != null) wears.Add($"some {missing} you can't place"); return; }
            var dye = model.Stain0 != 0 && data.GetExcelSheet<Stain>().TryGetRow(model.Stain0, out var stain) ? stain.Name.ExtractText().ToLowerInvariant() : string.Empty;
            wears.Add(dye.Length > 0 ? $"{piece.Name} in {dye}" : piece.Name);
        }
    }

    // Four bytes a color: red, green, blue and one that doesn't matter here.
    private readonly Lazy<byte[]?> palette;

    private static Vector3? Color(byte[] all, int number)
    {
        var at = number * 4;
        if (at < 0 || at + 3 >= all.Length) return null;
        var c = new Vector3(all[at], all[at + 1], all[at + 2]) / 255f;
        return c * c;
    }

    private Piece? Find(Part part, EquipmentModelId model) => pieces.Result.GetValueOrDefault((part, model.Id, model.Variant));
}
