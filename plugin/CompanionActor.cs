using System.Collections.Generic;
using System.Linq;
using System;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using CopyFlags = FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterSetupContainer.CopyFlags;

namespace AiCompanion;

/// <summary>What she's up to this frame, as animation numbers. Zero means nothing.</summary>
internal readonly record struct Act(ushort Dance, ushort Pose, ushort PoseIntro, ushort Emote, ushort Voice, ushort DanceIntro = 0, ushort Outro = 0);

/// <summary>Where she is and how she's moving.</summary>
internal readonly record struct Body(Vector3 Position, float Rotation, Gait Gait, float Playback, bool InChair);

/// <summary>
/// The spawned character. She exists only in this game client.
/// Every method must run on the game's main thread.
/// </summary>
internal sealed unsafe class CompanionActor
{
    private const uint InvalidIndex = 0xFFFFFFFF;

    // Rows of the game's ActionTimeline sheet: normal/idle, turn_loop_l, turn_loop_r, walk, run, jump_start, jump_falling, jump_landing.
    private const ushort Idle = 3, TurnLeft = 7, TurnRight = 8, Walk = 13, Run = 22, JumpStart = 31, InAir = 32, Landing = 33;
    private const ushort SitDown = 653, Sitting = 654, GetUp = 655, ChairDown = 642, ChairSitting = 643, ChairUp = 644;
    private const ulong NoTarget = 0xE0000000;

    private uint index = InvalidIndex;
    private uint health;
    private nint drawObject;
    private int framesAlive;
    private ushort currentTimeline, oneShot;
    private Gait lastGait;
    private long oneShotFrom, oneShotUntil;
    private bool oneShotSeen, oneShotRepeats;
    private float oneShotAt;
    // Her relaxed poses push an emote aside right after it starts, so she stands or sits plainly underneath until it's over.
    private bool plain;

    // Where she was put last. Found somewhere else? Then another plugin is moving her: she's on a leash, led by the hand, or carried.
    private Vector3? putAt;
    private long movedAt = -100000;

    /// <summary>Where another plugin has her right now, or null if she's on her own feet. While it does, nothing here moves or animates her.</summary>
    public (Vector3 At, float Facing)? Led { get; private set; }

    /// <summary>It's known that something has a hold on her, so standing still in between doesn't end it.</summary>
    public bool Held;
    private bool walkedByOther;

    /// <summary>She can't be targeted right now.</summary>
    public bool OutOfReach;

    /// <summary>Says which animations start over by themselves, so she only does those once.</summary>
    public Func<ushort, bool>? Repeats;

    /// <summary>Told when an emote starts and how it ended, to find out what cuts them short.</summary>
    public Action<string>? Note;

    private void Begin(ushort id, int longest)
    {
        if (oneShot != 0) Finish($"replaced by {id}");
        oneShot = id;
        oneShotSeen = false;
        oneShotRepeats = Repeats?.Invoke(id) == true;
        oneShotAt = 0;
        oneShotFrom = Environment.TickCount64;
        oneShotUntil = oneShotFrom + longest;
        Acting = true;
        Note?.Invoke($"{id} started (pose {currentTimeline})");
    }

    private void Finish(string how)
    {
        Note?.Invoke($"{oneShot} {how} after {(Environment.TickCount64 - oneShotFrom) / 1000f:F1}s");
        oneShot = 0;
        Acting = false;
    }

    /// <summary>An emote or fidget is still playing, going by the game itself.</summary>
    public bool Acting { get; private set; }

    public static uint HealthOf(string name)
    {
        var health = 120u;
        foreach (var c in name) health = 120 + (health * 7 + c) % 41;
        return health;
    }

    public uint Job => Get() is var c && c != null ? c->ClassJob : 0u;

    public nint Address { get; private set; }
    public bool Drawn { get; private set; }

    /// <summary>Her character if she's really still there, otherwise null.</summary>
    public Character* Live => Get();

    /// <summary>Her slot in the game's object list, which is how other plugins refer to her.</summary>
    public int ObjectIndex => Get() is var c && c != null ? c->GameObject.ObjectIndex : -1;

    /// <summary>Her model is on screen and has been for a moment, so other plugins can work with it.</summary>
    public bool Settled => Drawn && framesAlive > 30 && Get() is var c && c != null && c->GameObject.DrawObject != null;

    public float Height => Get() is var c && c != null && c->GameObject.Height > 0.3f ? c->GameObject.Height : 1.7f;

    public bool Spawn(Character* source, Vector3 position, float rotation, string name)
    {
        Despawn();
        var com = ClientObjectManager.Instance();
        if (com == null || source == null) return false;

        var id = com->CreateBattleCharacter();
        if (id == InvalidIndex) return false;
        var chara = com->GetObjectByIndex((ushort)id);
        if (chara == null) return false;

        index = id;
        Address = (nint)chara;
        Drawn = false;
        drawObject = 0;
        framesAlive = 0;
        putAt = null;
        Led = null;
        movedAt = -100000;
        currentTimeline = oneShot = 0;
        lastGait = default;
        plain = Acting = false;

        // Her own full name plus a home world is what makes Glamourer list her as a separate person.
        // The second copy, from herself, tells Penumbra that she isn't the player.
        chara->CharacterSetup.CopyFromCharacter(source, CopyFlags.WeaponHiding);
        chara->GameObject.SetName(name);
        chara->GameObject.ObjectKind = ObjectKind.Pc;
        chara->HomeWorld = source->HomeWorld;
        chara->CurrentWorld = source->CurrentWorld;
        chara->CharacterSetup.CopyFromCharacter(chara, CopyFlags.None);

        // While you sit on something, the game draws you a bit away from where you are. That came along with the copy.
        chara->GameObject.DrawOffset = Vector3.Zero;

        // A fresh level 1 adventurer. The HP comes from her name, so it's always the same for her.
        health = HealthOf(name);
        GiveStats(chara);

        chara->GameObject.DefaultPosition = position;
        chara->GameObject.DefaultRotation = rotation;
        chara->GameObject.Position = position;
        chara->GameObject.Rotation = rotation;
        return true;
    }

    private const VisibilityFlags Unseen = VisibilityFlags.Model | VisibilityFlags.Nameplate;

    /// <summary>
    /// Out of sight, but still there. Making her anew takes the game a moment, and everything stops for it. So that's only done when it has to be.
    /// Called again and again while she's hidden.
    /// </summary>
    /// <returns>Whether she's still there.</returns>
    public bool Hide()
    {
        var chara = Get();
        if (chara == null || !Drawn) return false;
        if ((chara->GameObject.RenderFlags & Unseen) != Unseen) { ReleaseTargets((GameObject*)chara); chara->GameObject.RenderFlags |= Unseen; }
        chara->GameObject.TargetableStatus &= ~ObjectTargetableFlags.IsTargetable;
        return true;
    }

    /// <summary>Back in sight, at this place.</summary>
    /// <returns>Whether she was still there.</returns>
    public bool Return(Vector3 position, float rotation)
    {
        var chara = Get();
        if (chara == null || !Drawn || chara->GameObject.DrawObject == null) return false;
        if (oneShot != 0) Finish("CUT by going away");
        chara->SetMode(CharacterModes.Normal, 0);
        chara->Timeline.BaseOverride = 0;
        chara->Timeline.TimelineSequencer.SetSlotSpeed(0, 1f);
        chara->Timeline.TimelineSequencer.PlayTimeline(Idle);
        chara->GameObject.SetPosition(position.X, position.Y, position.Z);
        chara->GameObject.SetRotation(rotation);
        chara->GameObject.RenderFlags &= ~Unseen;
        putAt = null;
        Led = null;
        movedAt = -100000;
        currentTimeline = 0;
        lastGait = default;
        plain = Acting = false;
        return true;
    }

    /// <summary>Returns the character, or null if the game has removed or replaced it.</summary>
    private Character* Get()
    {
        if (index == InvalidIndex) return null;
        var com = ClientObjectManager.Instance();
        var chara = com == null ? null : com->GetObjectByIndex((ushort)index);
        if (chara != null && (nint)chara == Address) return chara;
        Forget();
        return null;
    }

    /// <param name="target">Who she's targeting, or null for nobody.</param>
    public bool Update(in Body body, GameObject* target, in Act act)
    {
        var chara = Get();
        if (chara == null) return false;

        framesAlive++;
        // Not while you're fighting, or she'd get in the way when you're picking a target.
        if (OutOfReach) chara->GameObject.TargetableStatus &= ~ObjectTargetableFlags.IsTargetable;
        else chara->GameObject.TargetableStatus |= ObjectTargetableFlags.IsTargetable;

        if (chara->Level != 1 || chara->Health != health) GiveStats(chara);
        if (act.Voice != 0) chara->Vfx.VoiceId = act.Voice;
        ulong wanted = target == null ? NoTarget : target->GetGameObjectId();
        if ((ulong)chara->TargetId != wanted) chara->SetTargetId(wanted);

        if (!Drawn)
        {
            if (framesAlive < 3 || !chara->GameObject.IsReadyToDraw()) return true;
            chara->GameObject.EnableDraw();
            Drawn = true;
        }

        Vector3 found = chara->GameObject.Position;
        if (putAt is { } put && new Vector2(found.X - put.X, found.Z - put.Z).Length() > 0.01f) movedAt = Environment.TickCount64;
        var ledBefore = Led != null;
        // A bit longer than the last push, since it's also the other one that tidies up its own animation afterwards.
        Led = framesAlive > 30 && (Environment.TickCount64 - movedAt < 400 || ledBefore && Held) ? (found, chara->GameObject.Rotation) : null;
        if (Led != null)
        {
            putAt = found;
            if (!ledBefore)
            {
                if (oneShot != 0) Finish("CUT by being led");
                // Nothing of her own left running, or she'd slide along in it.
                chara->SetMode(CharacterModes.Normal, 0);
                chara->Timeline.BaseOverride = 0;
                chara->Timeline.TimelineSequencer.SetSlotSpeed(0, 1f);
                chara->Timeline.TimelineSequencer.PlayTimeline(Idle);
                walkedByOther = false;
            }
            // The other plugin has her walk while they do. Once it stops, she has to be told to stand again.
            var walks = chara->Timeline.BaseOverride != 0;
            if (walkedByOther && !walks) chara->Timeline.TimelineSequencer.PlayTimeline(Idle);
            walkedByOther = walks;
            // Whatever she was doing starts over once she's let go.
            currentTimeline = 0;
            drawObject = (nint)chara->GameObject.DrawObject;
            return true;
        }

        // Once more when she's there, in case another plugin copied it too.
        if (framesAlive is 5 or 30 or 90 && (Vector3)chara->GameObject.DrawOffset is var off && off.Length() > 0.001f && (MathF.Abs(off.X) + MathF.Abs(off.Z) > 0.02f || off.Y < -0.2f)) chara->GameObject.SetDrawOffset(0, 0, 0);

        chara->GameObject.SetPosition(body.Position.X, body.Position.Y, body.Position.Z);
        chara->GameObject.SetRotation(body.Rotation);
        putAt = body.Position;

        // Changing her look can rebuild the model, which drops the animation.
        if ((nint)chara->GameObject.DrawObject != drawObject)
        {
            drawObject = (nint)chara->GameObject.DrawObject;
            currentTimeline = 0;
            if (oneShot != 0) Finish("CUT by her look being rebuilt");
        }
        if (drawObject == 0) return true;

        var timeline = body.Gait switch
        {
            Gait.Run => Run,
            Gait.Walk => Walk,
            Gait.Jump or Gait.Fall => InAir,
            Gait.Land => Idle,
            Gait.TurnLeft => TurnLeft,
            Gait.TurnRight => TurnRight,
            Gait.SitDown or Gait.Sit => act.Pose != 0 && body.Gait == Gait.Sit ? act.Pose : body.InChair ? ChairSitting : Sitting,
            Gait.GetUp => Idle,
            _ => act.Dance != 0 ? act.Dance : act.Pose != 0 ? act.Pose : Idle,
        };
        // Small things like shifting her feet or changing how she stands wait until an emote is over.
        // Only really moving, sitting down, getting up or a lasting emote may end one early.
        var small = currentTimeline != 0 && body.Gait == lastGait && body.Gait is Gait.Idle or Gait.Sit
                    || currentTimeline != 0 && body.Gait is Gait.TurnLeft or Gait.TurnRight or Gait.Idle && lastGait is Gait.Idle or Gait.TurnLeft or Gait.TurnRight;
        if (oneShot != 0 && small && act.Dance == 0 && act.Outro == 0) timeline = currentTimeline;
        else lastGait = body.Gait;
        if (timeline != currentTimeline)
        {
            if (oneShot != 0) Finish($"CUT by {body.Gait} (animation {timeline})");
            plain = false;
            chara->SetMode(CharacterModes.AnimLock, 0);
            chara->Timeline.BaseOverride = timeline;
            // Some have a lead-in that plays once before the loop takes over.
            var first = body.Gait switch
            {
                Gait.Jump => JumpStart,
                Gait.Land => Landing,
                Gait.SitDown => body.InChair ? ChairDown : SitDown,
                Gait.GetUp => body.InChair ? ChairUp : GetUp,
                Gait.Idle when act.Dance != 0 && timeline == act.Dance && act.DanceIntro != 0 => act.DanceIntro,
                Gait.Idle when act.Dance == 0 && act.Outro != 0 => act.Outro,
                Gait.Idle or Gait.Sit when timeline == act.Pose && act.PoseIntro != 0 => act.PoseIntro,
                _ => timeline,
            };
            chara->Timeline.TimelineSequencer.PlayTimeline(first);
            currentTimeline = timeline;
            // Starting and stopping a lasting emote takes a moment too, and shouldn't be cut short.
            if (first == act.DanceIntro && first != 0 || first == act.Outro && first != 0)
            {
                Begin(first, 8000);
            }
        }
        // Plays once on top of standing still, then she settles back by herself.
        if (act.Emote != 0)
        {
            var under = body.Gait is Gait.Sit or Gait.SitDown ? body.InChair ? ChairSitting : Sitting : Idle;
            plain = under != currentTimeline;
            chara->Timeline.BaseOverride = under;
            chara->Timeline.TimelineSequencer.PlayTimeline(act.Emote);
            // Nothing she does once lasts longer than this, in case the game never lets go of it.
            Begin(act.Emote, Repeats?.Invoke(act.Emote) == true ? 6000 : 40000);
        }
        if (oneShot != 0)
        {
            var there = false;
            var now = Environment.TickCount64;
            var again = false;
            var ids = chara->Timeline.TimelineSequencer.TimelineIds;
            for (var i = 0; i < ids.Length; i++)
            {
                if (ids[i] != oneShot) continue;
                there = true;
                if (!oneShotRepeats) continue;
                // Its clock jumping back means it has been through once and is starting over.
                var running = chara->Timeline.TimelineSequencer.GetSchedulerTimeline((uint)i);
                if (running == null) continue;
                var at = running->CurrentTimestamp;
                if (!float.IsFinite(at)) continue;
                again |= oneShotSeen && at < oneShotAt - 0.3f && now - oneShotFrom > 700;
                oneShotAt = at;
            }
            oneShotSeen |= there;
            // One she hasn't done before has to be loaded from disk first, which can take a moment.
            if (again || now > oneShotUntil)
            {
                Finish(again ? "done once" : "stopped at the time limit");
                // It wouldn't stop by itself, so back to how she was standing.
                chara->Timeline.TimelineSequencer.PlayTimeline(currentTimeline);
            }
            else if (!there && oneShotSeen) Finish("finished");
            else if (!there && now - oneShotFrom > 2000) Finish("never showed up");
            if (oneShot == 0 && plain)
            {
                plain = false;
                chara->Timeline.BaseOverride = currentTimeline;
                chara->Timeline.TimelineSequencer.PlayTimeline(currentTimeline);
            }
        }
        chara->Timeline.TimelineSequencer.SetSlotSpeed(0, oneShot != 0 ? 1f : body.Playback);
        return true;
    }

    /// <summary>A speech bubble over her head, only on this screen. For as long as it takes to read.</summary>
    /// <returns>Whether she could have one.</returns>
    public bool Bubble(string line)
    {
        var chara = Get();
        // Every character looks after its own bubble. If this isn't hers, something's different from what's known here.
        if (chara == null || !Drawn || chara->YellBalloon.Character != chara) return false;
        chara->YellBalloon.OpenBalloon(line, Math.Clamp(2.5f + line.Length * 0.06f, 3f, 12f), false, 0f, false, false, true, 25);
        return true;
    }

    /// <summary>
    /// Where someone's hips are compared to the spot the game says they're at: how far forward, and how far up.
    /// Read from the skeleton as it's drawn, so it fits any race, height or body mod. Null if it can't be read right now.
    /// </summary>
    public static (float Forward, float Up)? Hips(Character* chara)
    {
        var drawn = chara == null ? null : chara->GameObject.DrawObject;
        if (drawn == null || drawn->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return null;
        var skeleton = ((CharacterBase*)drawn)->Skeleton;
        if (skeleton == null || skeleton->PartialSkeletonCount == 0 || skeleton->PartialSkeletons == null) return null;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        if (pose == null || pose->Skeleton == null || pose->ModelInSync == 0) return null;
        var count = Math.Min(pose->ModelPose.Length, pose->Skeleton->Bones.Length);
        var sum = Vector3.Zero;
        var found = 0;
        for (var i = 0; i < count && found < 2; i++)
        {
            // The two joints where the legs meet the hips.
            var name = pose->Skeleton->Bones[i].Name.String;
            if (name is not ("j_asi_a_l" or "j_asi_a_r")) continue;
            var t = pose->ModelPose[i].Translation;
            sum += new Vector3(t.X, t.Y, t.Z);
            found++;
        }
        if (found < 2) return null;
        var at = sum / 2f * (Vector3)skeleton->Transform.Scale;
        // The game can draw someone away from where they are, like you on a chair. That counts too.
        var off = (Vector3)chara->GameObject.DrawOffset;
        return float.IsFinite(at.X + at.Y + at.Z) && at.Length() < 4f ? (at.Z + off.Z, at.Y + off.Y) : null;
    }

    /// <summary>The joints that say how somebody holds themselves, in the order of <see cref="Frame"/>.</summary>
    private static readonly string[] Joints = ["j_kao", "j_kubi", "j_sebo_c", "j_kosi", "j_asi_a_l", "j_asi_b_l", "j_asi_c_l", "j_asi_d_l", "j_asi_d_r", "j_te_l", "j_te_r"];
    // Where they are in each skeleton, since looking for them by name takes a while.
    private static readonly Dictionary<nint, (int Count, int[] At)> found = [];

    /// <summary>Where someone's joints really are, as they're drawn right now. Null if it can't be read.</summary>
    private static Vector3[]? Frame(Character* chara)
    {
        var drawn = chara == null ? null : chara->GameObject.DrawObject;
        if (drawn == null || !drawn->IsVisible || drawn->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return null;
        var skeleton = ((CharacterBase*)drawn)->Skeleton;
        if (skeleton == null || skeleton->PartialSkeletonCount == 0 || skeleton->PartialSkeletons == null) return null;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        if (pose == null || pose->Skeleton == null || pose->ModelInSync == 0) return null;
        var count = pose->Skeleton->Bones.Length;
        if (count is < 20 or > 1024 || pose->ModelPose.Length < count) return null;
        var key = (nint)pose->Skeleton;
        if (!found.TryGetValue(key, out var known) || known.Count != count || known.At[0] >= 0 && pose->Skeleton->Bones[known.At[0]].Name.String != Joints[0])
        {
            var places = new int[Joints.Length];
            Array.Fill(places, -1);
            for (var i = 0; i < count; i++) if (Array.IndexOf(Joints, pose->Skeleton->Bones[i].Name.String) is >= 0 and var which) places[which] = i;
            if (found.Count > 60) found.Clear();
            found[key] = known = (count, places);
        }
        if (known.At.Any(i => i < 0)) return null;
        var (at, turn, scale) = ((Vector3)skeleton->Transform.Position, (Quaternion)skeleton->Transform.Rotation, (Vector3)skeleton->Transform.Scale);
        var all = new Vector3[Joints.Length];
        for (var i = 0; i < all.Length; i++)
        {
            var t = pose->ModelPose[known.At[i]].Translation;
            all[i] = at + Vector3.Transform(new Vector3(t.X, t.Y, t.Z) * scale, turn);
            if (!float.IsFinite(all[i].X + all[i].Y + all[i].Z) || Vector3.Distance(all[i], chara->GameObject.Position) > 8f) return null;
        }
        return all;
    }

    /// <summary>How upright somebody really is on the screen, whatever the game thinks: about 1 is standing straight, and half of that is on all fours.</summary>
    public static float? Upright(Character* chara) => Frame(chara) is { } j ? Stance.Upright(j) : null;

    /// <summary>Only for show on her target bar.</summary>
    private void GiveStats(Character* chara)
    {
        chara->Level = 1;
        chara->MaxHealth = chara->Health = health;
        chara->MaxMana = chara->Mana = 10000;
    }

    public void Despawn()
    {
        var chara = Get();
        if (chara != null)
        {
            ReleaseTargets((GameObject*)chara);
            ClientObjectManager.Instance()->DeleteObjectByIndex((ushort)index, 0);
        }
        Forget();
    }

    // Never leave the game's targeting pointing at someone who no longer exists.
    private static void ReleaseTargets(GameObject* obj)
    {
        var ts = TargetSystem.Instance();
        if (ts == null) return;
        if (ts->Target == obj) ts->Target = null;
        if (ts->SoftTarget == obj) ts->SoftTarget = null;
        if (ts->FocusTarget == obj) ts->FocusTarget = null;
        if (ts->PreviousTarget == obj) ts->PreviousTarget = null;
        if (ts->MouseOverTarget == obj) ts->MouseOverTarget = null;
        if (ts->MouseOverNameplateTarget == obj) ts->MouseOverNameplateTarget = null;
    }

    private void Forget()
    {
        index = InvalidIndex;
        Address = 0;
        Drawn = false;
    }
}
