using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace AiCompanion;

/// <summary>
/// How a body is bent right now, for friends to see: while you carry her or hold her hand, that's another plugin's doing and only on your screen.
/// Only how the bones are turned, so everyone keeps their own size. Has no game code in it.
/// </summary>
public sealed class Shape
{
    private static readonly string[] Middle = ["n_hara", "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao"];
    private static readonly string[] Arm = ["j_sako", "j_ude_a", "j_ude_b", "j_te", "n_hkata", "n_hhiji", "n_hte", "j_oya_a", "j_oya_b", "j_hito_a", "j_hito_b", "j_naka_a", "j_naka_b", "j_kusu_a", "j_kusu_b", "j_ko_a", "j_ko_b"];
    private static readonly string[] Leg = ["j_asi_a", "j_asi_b", "j_asi_c", "j_asi_d", "j_asi_e"];
    private static readonly string[] Tail = ["n_sippo_a", "n_sippo_b", "n_sippo_c", "n_sippo_d", "n_sippo_e"];
    /// <summary>Every bone that's sent, always in this order.</summary>
    public static readonly string[] Bones = [.. Middle, .. Arm.SelectMany(b => new[] { b + "_l", b + "_r" }), .. Leg.SelectMany(b => new[] { b + "_l", b + "_r" }), .. Tail];
    /// <summary>These can be shifted as well, the rest only turned.</summary>
    public const int Shifted = 3;
    private static readonly int LegsFrom = Middle.Length + Arm.Length * 2;
    /// <summary>From the waist up. Walking hand in hand, everyone's legs do their own thing.</summary>
    public static bool Upper(int bone) => bone >= 2 && bone < LegsFrom;

    /// <summary>Where she is, seen from you: in front of you, on your arm.</summary>
    public Vector3 At;
    public Quaternion Turn = Quaternion.Identity;
    /// <summary>All of her, not just from the waist up.</summary>
    public bool Whole;
    public readonly Vector3[] Shift = new Vector3[Shifted];
    /// <summary>Each bone's turn against the one it hangs on. Null if she hasn't got it.</summary>
    public readonly Quaternion?[] Hers = new Quaternion?[Bones.Length], Yours = new Quaternion?[Bones.Length];

    private const byte Kind = 1;
    private const float Reach = 6f;

    public string Pack()
    {
        using var all = new MemoryStream();
        using var w = new BinaryWriter(all);
        w.Write(Kind);
        w.Write(Whole);
        Put(w, At);
        Put(w, Turn);
        foreach (var s in Shift) Put(w, s);
        foreach (var body in new[] { Hers, Yours })
        {
            ulong which = 0;
            for (var i = 0; i < body.Length; i++) if (body[i] != null) which |= 1ul << i;
            w.Write(which);
            foreach (var q in body) if (q is { } turn) Put(w, turn);
        }
        return Convert.ToBase64String(all.ToArray());
    }

    /// <summary>It comes from other people's PCs, so anything odd is left out: null.</summary>
    public static Shape? Unpack(string? text)
    {
        if (text is not { Length: > 40 and < 2400 }) return null;
        try
        {
            using var r = new BinaryReader(new MemoryStream(Convert.FromBase64String(text)));
            if (r.ReadByte() != Kind) return null;
            var shape = new Shape { Whole = r.ReadByte() != 0, At = GetVector(r), Turn = GetTurn(r) };
            for (var i = 0; i < Shifted; i++) shape.Shift[i] = GetVector(r);
            if (!(shape.At.Length() < Reach) || shape.Shift.Any(s => !(s.Length() < 3f))) return null;
            foreach (var body in new[] { shape.Hers, shape.Yours })
            {
                var which = r.ReadUInt64();
                if (which >> Bones.Length != 0) return null;
                for (var i = 0; i < Bones.Length; i++) if ((which >> i & 1) != 0) body[i] = GetTurn(r);
            }
            return r.BaseStream.Position == r.BaseStream.Length ? shape : null;
        }
        catch (Exception e) when (e is FormatException or IOException or InvalidDataException) { return null; }
    }

    private static void Put(BinaryWriter w, Vector3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }

    private static void Put(BinaryWriter w, Quaternion q)
    {
        q = Quaternion.Normalize(q);
        // The fourth number follows from the other three.
        if (q.W < 0) q = -q;
        w.Write((short)MathF.Round(q.X * 32000)); w.Write((short)MathF.Round(q.Y * 32000)); w.Write((short)MathF.Round(q.Z * 32000));
    }

    private static Vector3 GetVector(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    private static Quaternion GetTurn(BinaryReader r)
    {
        var (x, y, z) = (r.ReadInt16() / 32000f, r.ReadInt16() / 32000f, r.ReadInt16() / 32000f);
        return Quaternion.Normalize(new Quaternion(x, y, z, MathF.Sqrt(MathF.Max(0f, 1f - x * x - y * y - z * z))));
    }

    /// <summary>A step closer to the newest one, so it moves smoothly though it's only told a few times a second.</summary>
    public void Towards(Shape to, float share)
    {
        Whole = to.Whole;
        At = Vector3.Lerp(At, to.At, share);
        Turn = Quaternion.Slerp(Turn, to.Turn, share);
        for (var i = 0; i < Shifted; i++) Shift[i] = Vector3.Lerp(Shift[i], to.Shift[i], share);
        for (var i = 0; i < Bones.Length; i++)
        {
            Hers[i] = to.Hers[i] is { } h ? Hers[i] is { } was ? Quaternion.Slerp(was, h, share) : h : null;
            Yours[i] = to.Yours[i] is { } y ? Yours[i] is { } had ? Quaternion.Slerp(had, y, share) : y : null;
        }
    }

    public Shape Copy() => Unpack(Pack()) ?? new Shape();

    /// <summary>Reads how a skeleton is bent.</summary>
    /// <param name="slots">For each of its bones the place in the list above, or -1.</param>
    /// <param name="parents">What each hangs on. Always one before it.</param>
    public static void Read(ReadOnlySpan<int> slots, ReadOnlySpan<short> parents, ReadOnlySpan<Vector3> at, ReadOnlySpan<Quaternion> turn, Quaternion?[] into, Vector3[]? shift, Func<int, bool> wanted)
    {
        Array.Clear(into);
        for (var i = 0; i < slots.Length; i++)
        {
            var (slot, up) = (slots[i], parents[i]);
            if (slot < 0 || up < 0 || up >= i || !wanted(slot)) continue;
            var back = Quaternion.Inverse(turn[up]);
            into[slot] = Quaternion.Normalize(back * turn[i]);
            if (shift != null && slot < Shifted) shift[slot] = Vector3.Transform(at[i] - at[up], back);
        }
    }

    /// <summary>Bends a skeleton that way. Whatever isn't in the list, like hair, clothes and wings, goes along with what it hangs on.</summary>
    /// <param name="share">How much of it, from nothing to all.</param>
    /// <returns>False if the skeleton isn't what it should be. Then nothing's changed.</returns>
    public static bool Bend(ReadOnlySpan<int> slots, ReadOnlySpan<short> parents, Span<Vector3> at, Span<Quaternion> turn, Quaternion?[] to, Vector3[]? shift, float share)
    {
        for (var i = 1; i < slots.Length; i++) if (parents[i] >= i) return false;
        var (wasAt, was) = (at.ToArray(), turn.ToArray());
        for (var i = 0; i < slots.Length; i++)
        {
            var up = parents[i];
            if (up < 0) continue;
            var back = Quaternion.Inverse(was[up]);
            var (hangs, turned) = (Vector3.Transform(wasAt[i] - wasAt[up], back), back * was[i]);
            if (slots[i] is >= 0 and var slot && to[slot] is { } wanted)
            {
                turned = Quaternion.Slerp(turned, wanted, share);
                if (shift != null && slot < Shifted) hangs = Vector3.Lerp(hangs, shift[slot], share);
            }
            at[i] = at[up] + Vector3.Transform(hangs, turn[up]);
            turn[i] = Quaternion.Normalize(turn[up] * turned);
            if (!float.IsFinite(at[i].X + at[i].Y + at[i].Z + turn[i].W)) { wasAt.CopyTo(at); was.CopyTo(turn); return false; }
        }
        return true;
    }
}
