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

    /// <summary>Something to wear, by its name in the game.</summary>
    public readonly record struct Wearable(string Name, string Place, uint Id, ushort Model);

    private Dictionary<string, Wearable> wearables = [];

    /// <summary>Every item she could put on, or none if they're still being gone through.</summary>
    public IReadOnlyDictionary<string, Wearable> Wearables => pieces.IsCompletedSuccessfully ? wearables : [];

    private Dictionary<(Part, ushort, byte), Piece> Collect()
    {
        var named = new Dictionary<string, Wearable>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in data.GetExcelSheet<Item>())
        {
            if (item.ModelMain == 0 || item.EquipSlotCategory.ValueNullable is not { } slot || item.Name.ExtractText() is not { Length: > 0 } name) continue;
            var place = slot.Head > 0 ? "Head" : slot.Body > 0 ? "Body" : slot.Gloves > 0 ? "Hands" : slot.Legs > 0 ? "Legs" : slot.Feet > 0 ? "Feet" : slot.Ears > 0 ? "Ears" : slot.Neck > 0 ? "Neck" : slot.Wrists > 0 ? "Wrists" : slot.FingerR > 0 || slot.FingerL > 0 ? "RFinger" : null;
            if (place != null) named.TryAdd(name, new Wearable(name, place, item.RowId, (ushort)item.ModelMain));
        }
        wearables = named;
        var all = new Dictionary<(Part, ushort, byte), Piece>();
        foreach (var item in data.GetExcelSheet<Item>())
        {
            if (item.ModelMain == 0 || Where(item) is not { } where || Make(item) is not { } piece) continue;
            all.TryAdd((where, (ushort)item.ModelMain, (byte)(item.ModelMain >> 16)), piece);
        }
        return all;
    }

    private static Part? Where(Item item) => item.EquipSlotCategory.ValueNullable is not { } slot ? null
        : slot.Head > 0 ? Part.Head : slot.Body > 0 ? Part.Body : slot.Gloves > 0 ? Part.Hands : slot.Legs > 0 ? Part.Legs : slot.Feet > 0 ? Part.Feet : slot.Ears > 0 ? Part.Ears : slot.Neck > 0 ? Part.Neck : null;

    private static Piece? Make(Item item)
    {
        if (item.EquipSlotCategory.ValueNullable is not { } slot || item.Name.ExtractText() is not { Length: > 0 } name) return null;
        // These are the game's invisible clothes.
        return new Piece(name, slot.Legs < 0, slot.Gloves < 0, slot.Feet < 0, name.Contains("Emperor's New"));
    }

    private static Human* Seen(Character* chara)
    {
        var drawn = chara == null ? null : chara->GameObject.DrawObject;
        if (drawn == null || !drawn->IsVisible || drawn->Object.GetObjectType() != ObjectType.CharacterBase) return null;
        return ((CharacterBase*)drawn)->GetModelType() == CharacterBase.ModelType.Human ? (Human*)drawn : null;
    }

    /// <summary>The places where what's on the screen isn't what she's supposed to be wearing.</summary>
    /// <returns>Null when she can't be seen yet, so there's nothing to compare.</returns>
    public string[]? Differs(Character* chara, IReadOnlyDictionary<string, (ulong Item, byte Dye)> worn)
    {
        var human = Seen(chara);
        if (human == null || !pieces.IsCompletedSuccessfully) return null;
        var wrong = new List<string>();
        foreach (var (part, name, model) in new[] { (Part.Head, "Head", human->Head), (Part.Body, "Body", human->Top), (Part.Hands, "Hands", human->Arms), (Part.Legs, "Legs", human->Legs), (Part.Feet, "Feet", human->Feet) })
        {
            if (!worn.TryGetValue(name, out var should)) continue;
            // Low numbers are the bare body. Anything that isn't a real item can't be compared.
            if (should.Item == 0) { if (Find(part, model) is { Nothing: false }) wrong.Add(name); }
            else if (should.Item <= uint.MaxValue && data.GetExcelSheet<Item>().TryGetRow((uint)should.Item, out var item) && ((ushort)item.ModelMain != model.Id || (byte)(item.ModelMain >> 16) != (byte)model.Variant)) wrong.Add(name);
        }
        foreach (var (name, model) in new[] { ("Ears", human->Ear), ("Neck", human->Neck), ("Wrists", human->Wrist), ("RFinger", human->RFinger), ("LFinger", human->LFinger) })
            if (worn.TryGetValue(name, out var should) && should.Item is > 0 and <= uint.MaxValue && data.GetExcelSheet<Item>().TryGetRow((uint)should.Item, out var item) && (ushort)item.ModelMain != model.Id) wrong.Add(name);
        return [.. wrong];
    }

    /// <summary>What's worn in each place, by the game's number for its shape. That's how a mod's item is recognized, whatever it's called.</summary>
    public HashSet<(string Place, ushort Model)> Shapes(Character* chara)
    {
        var human = Seen(chara);
        return human == null ? [] : [("Head", human->Head.Id), ("Body", human->Top.Id), ("Hands", human->Arms.Id), ("Legs", human->Legs.Id), ("Feet", human->Feet.Id), ("Ears", human->Ear.Id), ("Neck", human->Neck.Id), ("Wrists", human->Wrist.Id), ("RFinger", human->RFinger.Id), ("LFinger", human->LFinger.Id)];
    }

    /// <summary>What someone has on in each place, by the names of the items, and nothing where it's bare. Null when they can't be seen.</summary>
    public Dictionary<string, string>? Wears(Character* chara)
    {
        var human = Seen(chara);
        if (human == null || !pieces.IsCompletedSuccessfully) return null;
        var on = new Dictionary<string, string>();
        foreach (var (part, name, model) in new[] { (Part.Head, "Head", human->Head), (Part.Body, "Body", human->Top), (Part.Hands, "Hands", human->Arms), (Part.Legs, "Legs", human->Legs), (Part.Feet, "Feet", human->Feet), (Part.Ears, "Ears", human->Ear), (Part.Neck, "Neck", human->Neck) })
        {
            var piece = Find(part, model);
            var dye = model.Stain0 != 0 && data.GetExcelSheet<Stain>().TryGetRow(model.Stain0, out var stain) ? $" in {stain.Name.ExtractText().ToLowerInvariant()}" : string.Empty;
            on[name] = model.Id == 0 || piece is { Nothing: true } ? string.Empty : (piece?.Name ?? "something you can't place") + dye;
        }
        foreach (var (name, model) in new[] { ("Wrists", human->Wrist), ("RFinger", human->RFinger), ("LFinger", human->LFinger) }) on[name] = model.Id == 0 ? string.Empty : $"something, number {model.Id}";
        return on;
    }

    /// <summary>What someone looks like, in one line, or null if they can't be seen right now.</summary>
    /// <param name="worn">What she's wearing for certain, if that's known. The screen can be a moment behind.</param>
    public string? Describe(Character* chara, IReadOnlyDictionary<string, (ulong Item, byte Dye)>? worn = null)
    {
        var human = Seen(chara);
        if (human == null) return null;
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
            var top = Get(Part.Body, human->Top);
            See(Part.Head, human->Head, null, false);
            if (human->Glasses0.Id != 0)
                wears.Add(data.GetExcelSheet<Glasses>().TryGetRow(chara->DrawData.GlassesIds[0], out var glasses) && glasses.Name.ExtractText() is { Length: > 0 } called ? called : "something on the face, like glasses");
            See(Part.Body, human->Top, "top", false);
            See(Part.Hands, human->Arms, null, top?.CoversHands == true);
            See(Part.Legs, human->Legs, "bottoms", top?.CoversLegs == true);
            See(Part.Feet, human->Feet, "shoes", top?.CoversFeet == true || Get(Part.Legs, human->Legs)?.CoversFeet == true);
            See(Part.Neck, human->Neck, null, false);
            // Too small to make out on others, but she knows what she's put on herself.
            foreach (var place in new[] { "Ears", "Wrists", "RFinger", "LFinger" })
                if (worn != null && worn.TryGetValue(place, out var on) && on.Item is > 0 and <= uint.MaxValue && data.GetExcelSheet<Item>().TryGetRow((uint)on.Item, out var small) && small.Name.ExtractText() is { Length: > 0 } named && !wears.Contains(named))
                    wears.Add(named);
        }
        return Shades.Line(kind, body.Height, skin, hair, streaks, eyes, wears, bare);

        void See(Part part, EquipmentModelId model, string? missing, bool covered)
        {
            if (covered) return;
            var piece = Get(part, model);
            var known = worn != null && worn.TryGetValue(part.ToString(), out var sure) ? sure : ((ulong Item, byte Dye)?)null;
            if (part == Part.Head && worn != null && known == null) return;
            if ((known is { } k ? k.Item == 0 : model.Id == 0) || piece is { Nothing: true }) { if (missing != null) bare.Add(missing); return; }
            if (piece == null) { if (missing != null) wears.Add($"some {missing} you can't place"); return; }
            var color = known?.Dye ?? model.Stain0;
            var dye = color != 0 && data.GetExcelSheet<Stain>().TryGetRow(color, out var stain) ? stain.Name.ExtractText().ToLowerInvariant() : string.Empty;
            wears.Add(dye.Length > 0 ? $"{piece.Name} in {dye}" : piece.Name);
        }

        Piece? Get(Part part, EquipmentModelId model) => worn == null || !worn.TryGetValue(part.ToString(), out var sure) ? Find(part, model)
            : sure.Item is > 0 and <= uint.MaxValue && data.GetExcelSheet<Item>().TryGetRow((uint)sure.Item, out var item) ? Make(item) : null;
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

    private Piece? Find(Part part, EquipmentModelId model) => pieces.IsCompletedSuccessfully ? pieces.Result.GetValueOrDefault((part, model.Id, model.Variant)) : null;
}
