using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using ObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;

namespace AiCompanion;

/// <summary>
/// Reads how you and her are standing while you hold her, and shows it on a friend's screen. Bodies only change in what's drawn, never in what the game knows.
/// The part that bends them is only switched on once a friend's companion is held.
/// </summary>
internal sealed unsafe class Shaper(IGameInteropProvider interop, IPluginLog log) : IDisposable
{
    private delegate nint RenderDelegate(nint a, nint b, nint c, int d);
    // Where the game draws a frame, after everyone's animations are worked out. Other plugins that touch bones are here too.
    private const string Render = "E8 ?? ?? ?? ?? 48 81 C3 ?? ?? ?? ?? BF ?? ?? ?? ?? 33 ED";
    private Hook<RenderDelegate>? hook;
    private bool broken;

    /// <summary>One friend's companion being held.</summary>
    internal sealed class Held
    {
        public int Her = -1, Owner = -1;
        public nint HerAddress, OwnerAddress;
        public required Shape Now;
        public float Share;
    }

    /// <summary>Everyone who's to be bent in the next frame.</summary>
    public readonly List<Held> Frame = [];

    private sealed record Rig(nint Skeleton, int Count, int[] Slots, short[] Parents);
    private readonly Dictionary<nint, Rig> rigs = [];

    private static CharacterBase* Body(Character* who)
    {
        var drawn = who == null ? null : who->GameObject.DrawObject;
        if (drawn == null || drawn->Object.GetObjectType() != ObjectType.CharacterBase) return null;
        var body = (CharacterBase*)drawn;
        return body->GetModelType() == CharacterBase.ModelType.Human && body->Skeleton != null && body->Skeleton->PartialSkeletonCount > 0 && body->Skeleton->PartialSkeletons != null ? body : null;
    }

    private static hkaPose* Pose(Skeleton* skeleton, int part)
    {
        var pose = skeleton->PartialSkeletons[part].GetHavokPose(0);
        return pose == null || pose->Skeleton == null || pose->ModelInSync == 0 || pose->ModelPose.Data == null ? null : pose;
    }

    private Rig? RigOf(hkaPose* pose)
    {
        var key = (nint)pose->Skeleton;
        var count = pose->Skeleton->Bones.Length;
        if (count is < 20 or > 1024 || pose->ModelPose.Length < count || pose->Skeleton->ParentIndices.Length < count) return null;
        // Another skeleton can end up at the same place, so its size and a name are compared too.
        if (rigs.TryGetValue(key, out var known) && known.Count == count && Array.FindIndex(known.Slots, s => s == 0) is >= 0 and var first && pose->Skeleton->Bones[first].Name.String == Shape.Bones[0]) return known;
        var (slots, parents) = (new int[count], new short[count]);
        for (var i = 0; i < count; i++)
        {
            slots[i] = Array.IndexOf(Shape.Bones, pose->Skeleton->Bones[i].Name.String ?? string.Empty);
            parents[i] = pose->Skeleton->ParentIndices[i];
        }
        if (rigs.Count > 60) rigs.Clear();
        return Array.IndexOf(slots, 0) < 0 ? null : rigs[key] = new Rig(key, count, slots, parents);
    }

    private static void Load(hkaPose* pose, Vector3[] at, Quaternion[] turn)
    {
        for (var i = 0; i < at.Length; i++)
        {
            ref var b = ref pose->ModelPose.Data[i];
            at[i] = new(b.Translation.X, b.Translation.Y, b.Translation.Z);
            turn[i] = new(b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W);
        }
    }

    private static void Store(hkaPose* pose, int i, Vector3 at, Quaternion turn)
    {
        ref var b = ref pose->ModelPose.Data[i];
        (b.Translation.X, b.Translation.Y, b.Translation.Z) = (at.X, at.Y, at.Z);
        (b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
    }

    /// <summary>How you two are right now, as it was last drawn. Null if one of you can't be seen. Only reads.</summary>
    public Shape? Take(Character* you, Character* her, bool whole)
    {
        var yours = Body(you);
        var hers = Body(her);
        if (yours == null || hers == null) return null;
        var yourPose = Pose(yours->Skeleton, 0);
        var herPose = Pose(hers->Skeleton, 0);
        if (yourPose == null || herPose == null || RigOf(yourPose) is not { } yourRig || RigOf(herPose) is not { } herRig) return null;
        var shape = new Shape { Whole = whole };
        var (at, turn) = (new Vector3[herRig.Count], new Quaternion[herRig.Count]);
        Load(herPose, at, turn);
        Shape.Read(herRig.Slots, herRig.Parents, at, turn, shape.Hers, shape.Shift, b => whole || Shape.Upper(b));
        (at, turn) = (new Vector3[yourRig.Count], new Quaternion[yourRig.Count]);
        Load(yourPose, at, turn);
        Shape.Read(yourRig.Slots, yourRig.Parents, at, turn, shape.Yours, null, Shape.Upper);
        var back = Quaternion.Inverse((Quaternion)yours->Skeleton->Transform.Rotation);
        shape.At = Vector3.Transform((Vector3)hers->Skeleton->Transform.Position - (Vector3)yours->Skeleton->Transform.Position, back);
        shape.Turn = Quaternion.Normalize(back * (Quaternion)hers->Skeleton->Transform.Rotation);
        return float.IsFinite(shape.At.X + shape.At.Y + shape.At.Z + shape.Turn.W) && shape.At.Length() < 5.5f ? shape : null;
    }

    /// <summary>Switches on the part that shows it.</summary>
    public void Ready()
    {
        if (hook != null || broken) return;
        try
        {
            hook = interop.HookFromSignature<RenderDelegate>(Render, OnRender);
            hook.Enable();
        }
        catch (Exception e) { broken = true; log.Warning(e, "Can't show how friends' companions are held."); }
    }

    private nint OnRender(nint a, nint b, nint c, int d)
    {
        if (Frame.Count > 0)
            try { foreach (var held in Frame) Show(held); }
            catch (Exception e) { broken = true; Frame.Clear(); log.Warning(e, "Showing how a friend's companion is held went wrong, so it's off."); }
        return hook!.Original(a, b, c, d);
    }

    /// <summary>Still the same one the game has there.</summary>
    private static Character* At(int index, nint address)
    {
        var all = GameObjectManager.Instance();
        if (all == null || address == 0 || index is < 0 or >= 240) return null;
        var there = all->Objects.IndexSorted[index].Value;
        return (nint)there == address ? (Character*)there : null;
    }

    private void Show(Held held)
    {
        if (broken) return;
        var her = Body(At(held.Her, held.HerAddress));
        var owner = Body(At(held.Owner, held.OwnerAddress));
        if (her == null || owner == null || held.Share <= 0.001f) return;
        var share = Math.Clamp(held.Share, 0f, 1f);
        Bend(owner->Skeleton, held.Now.Yours, null, share);
        if (!Bend(her->Skeleton, held.Now.Hers, held.Now.Whole ? held.Now.Shift : null, share)) return;
        // Put onto your friend where she's seen on their screen, wherever they are by now.
        var turn = (Quaternion)owner->Skeleton->Transform.Rotation;
        var at = (Vector3)owner->Skeleton->Transform.Position + Vector3.Transform(held.Now.At, turn);
        at = Vector3.Lerp(her->Skeleton->Transform.Position, at, share);
        turn = Quaternion.Normalize(Quaternion.Slerp(her->Skeleton->Transform.Rotation, turn * held.Now.Turn, share));
        if (!float.IsFinite(at.X + at.Y + at.Z + turn.W)) return;
        her->DrawObject.Object.Position = at;
        her->DrawObject.Object.Rotation = turn;
        her->Skeleton->Transform.Position = at;
        her->Skeleton->Transform.Rotation = turn;
    }

    private bool Bend(Skeleton* skeleton, Quaternion?[] to, Vector3[]? shift, float share)
    {
        var pose = Pose(skeleton, 0);
        if (pose == null || RigOf(pose) is not { } rig) return false;
        var (at, turn) = (new Vector3[rig.Count], new Quaternion[rig.Count]);
        Load(pose, at, turn);
        var (wasAt, was) = ((Vector3[])at.Clone(), (Quaternion[])turn.Clone());
        if (!Shape.Bend(rig.Slots, rig.Parents, at, turn, to, shift, share)) return false;
        for (var i = 0; i < rig.Count; i++) Store(pose, i, at[i], turn[i]);
        // The face, the hair and so on are skeletons of their own, hung on this one.
        for (var part = 1; part < skeleton->PartialSkeletonCount; part++)
        {
            int on = skeleton->PartialSkeletons[part].ConnectedParentBoneIndex;
            if (on < 0 || on >= rig.Count) continue;
            var its = Pose(skeleton, part);
            if (its == null || its->ModelPose.Length is <= 0 or > 1024) continue;
            var by = Quaternion.Normalize(turn[on] * Quaternion.Inverse(was[on]));
            for (var i = 0; i < its->ModelPose.Length; i++)
            {
                ref var b = ref its->ModelPose.Data[i];
                var from = new Vector3(b.Translation.X, b.Translation.Y, b.Translation.Z) - wasAt[on];
                Store(its, i, at[on] + Vector3.Transform(from, by), Quaternion.Normalize(by * new Quaternion(b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W)));
            }
        }
        return true;
    }

    public void Dispose()
    {
        Frame.Clear();
        hook?.Dispose();
        hook = null;
    }
}
