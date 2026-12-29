using System;
using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace AiCompanion;

/// <summary>
/// Backup for clicking her. The game gets the first go; if it ignores the click because she
/// isn't a real player, this targets her and opens the plugin's own menu instead.
/// </summary>
internal sealed unsafe class Clicker(IGameGui gui, ITargetManager targets, IObjectTable objects)
{
    private const int GraceFrames = 4;

    private Vector2 pressedAt;
    private MouseButtonFlags pressed;
    private float heldFor;
    private int pendingFrames;
    private bool pendingMenu;

    /// <summary>Set when the game's own right-click menu opened for her.</summary>
    public bool NativeMenuOpened;
    public bool OpenMenu;

    public void Update(CompanionActor actor, Vector3 feet, bool overWindow, Vector2 viewport, float dt)
    {
        if (pendingFrames > 0 && --pendingFrames == 0)
        {
            var other = targets.MouseOverTarget;
            if ((other == null || other.Address == actor.Address) && !NativeMenuOpened)
            {
                if (targets.Target?.Address != actor.Address && objects.CreateObjectReference(actor.Address) is { } her)
                    targets.Target = her;
                if (pendingMenu) OpenMenu = true;
            }
        }

        var input = UIInputData.Instance();
        if (input == null) return;
        ref var cursor = ref input->CursorInputs;
        var mouse = new Vector2(cursor.PositionX, cursor.PositionY);
        const MouseButtonFlags buttons = MouseButtonFlags.LBUTTON | MouseButtonFlags.RBUTTON;

        if ((cursor.MouseButtonPressedFlags & buttons) != 0)
        {
            var stage = AtkStage.Instance();
            var overGameUi = stage != null && stage->AtkCollisionManager != null && stage->AtkCollisionManager->IntersectingAddon != null;
            pressed = overWindow || overGameUi || !cursor.IsGameWindowFocused ? 0 : cursor.MouseButtonPressedFlags & buttons;
            pressedAt = mouse;
            heldFor = 0;
        }
        heldFor += dt;

        var released = cursor.MouseButtonReleasedFlags & pressed;
        if (released == 0) return;
        pressed = 0;
        // A drag or a long hold is the camera, not a click.
        if (heldFor > 0.5f || Vector2.Distance(mouse, pressedAt) > 8f || !Hits(actor, feet, mouse + viewport)) return;
        pendingFrames = GraceFrames;
        pendingMenu = (released & MouseButtonFlags.RBUTTON) != 0;
        NativeMenuOpened = false;
    }

    private bool Hits(CompanionActor actor, Vector3 feet, Vector2 mouse)
    {
        var top = feet + new Vector3(0, actor.Height, 0);
        if (!gui.WorldToScreen(feet, out var a) || !gui.WorldToScreen(top, out var b)) return false;
        var line = b - a;
        var size = line.Length();
        if (size < 8f) return false;
        var t = Math.Clamp(Vector2.Dot(mouse - a, line) / (size * size), 0f, 1f);
        if (Vector2.Distance(mouse, a + line * t) > size * 0.2f) return false;

        var cameras = CameraManager.Instance();
        var camera = cameras == null ? null : cameras->CurrentCamera;
        if (camera == null) return true;
        Vector3 eye = camera->Object.Position;
        return !GameWorld.Ray(eye, Vector3.Lerp(feet, top, 0.7f), true);
    }
}
