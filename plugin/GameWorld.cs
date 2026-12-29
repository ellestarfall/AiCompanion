using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Dalamud.Plugin;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Layer;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision.Math;

namespace AiCompanion;

/// <summary>Senses the real level using the game's own collision, plus vnavmesh when it's installed.</summary>
internal sealed unsafe class GameWorld(IDalamudPluginInterface pi) : IWorld
{
    /// <summary>
    /// Everything solid, whatever it's made of. The usual filter (0x4000) only finds surfaces that
    /// block sight, which misses ledges, railings, furniture and invisible barriers.
    /// </summary>
    private static bool Cast(Vector3 from, Vector3 direction, float reach, out RaycastHit hit, bool sightOnly = false)
    {
        hit = default;
        var framework = Framework.Instance();
        var module = framework == null ? null : framework->BGCollisionModule;
        if (module == null) return false;
        var filter = stackalloc int[4];
        filter[0] = sightOnly ? 0x4000 : -1; // mask, low and high
        filter[1] = sightOnly ? 0 : -1;
        filter[2] = sightOnly ? 0x4000 : 0;  // value; zero means "any of the mask"
        filter[3] = 0;
        var result = new RaycastHit();
        var found = module->RaycastMaterialFilter(&result, &from, &direction, reach, 1, filter);
        hit = result;
        return found;
    }

    public bool Blocked(Vector3 from, Vector3 to, float lift = 0f)
    {
        var flat = new Vector3(to.X - from.X, 0, to.Z - from.Z);
        if (flat.LengthSquared() < 1e-6f) return false;
        var aside = Vector3.Normalize(new Vector3(-flat.Z, 0, flat.X)) * 0.22f;
        var low = new Vector3(0, 0.6f + lift, 0);
        var high = new Vector3(0, 1.2f + lift, 0);
        return Ray(from + low, to + low) || Ray(to + low, from + low)
               || Ray(from + aside + low, to + aside + low) || Ray(from - aside + low, to - aside + low)
               || Ray(from + high, to + high);
    }

    public static bool Ray(Vector3 from, Vector3 to, bool sightOnly = false)
    {
        var d = to - from;
        var length = d.Length();
        return length > 1e-3f && Cast(from, d / length, length, out _, sightOnly);
    }

    public bool Hit(Vector3 from, Vector3 direction, float reach, out float distance)
    {
        var found = Cast(from, direction, reach, out var hit);
        distance = found ? Vector3.Distance(from, hit.Point) : reach;
        return found;
    }

    public bool Ground(Vector3 at, out float y)
    {
        var hit = Cast(at + new Vector3(0, 0.75f, 0), -Vector3.UnitY, 80f, out var info);
        y = hit ? info.Point.Y : at.Y;
        return hit;
    }

    public Task<List<Vector3>>? Route(Vector3 from, Vector3 to)
    {
        try
        {
            if (!pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").InvokeFunc()) return null;
            return pi.GetIpcSubscriber<Vector3, Vector3, bool, Task<List<Vector3>>>("vnavmesh.Nav.Pathfind").InvokeFunc(from, to, false);
        }
        catch { return null; } // vnavmesh isn't installed or loaded.
    }

    /// <summary>A seat the game itself lets you sit on: benches out in the world as well as housing furniture.</summary>
    internal readonly record struct Marker(Vector3 At, float Facing, int Sides, bool Active);

    public static List<Marker> Seats(Vector3 near, float reach)
    {
        var found = new List<Marker>();
        var world = LayoutWorld.Instance();
        if (world == null) return found;
        AddSeats(world->ActiveLayout);
        if (world->GlobalLayout != world->ActiveLayout) AddSeats(world->GlobalLayout);
        // Leaves out the ones that aren't there right now, like seasonal decorations.
        return found.Any(s => s.Active) ? found.Where(s => s.Active).ToList() : found;

        void AddSeats(LayoutManager* layout)
        {
            if (layout == null || layout->InitState != 7) return;
            if (!layout->InstancesByType.TryGetValuePointer(InstanceType.ChairMarker, out var list) || list == null || list->Value == null) return;
            foreach (var pair in *list->Value)
            {
                var chair = (ChairMarkerLayoutInstance*)pair.Item2.Value;
                if (chair == null || chair->ObjectType != ChairMarkerObjectType.Chair) continue;
                var where = chair->GetTransformImpl();
                if (where == null || Vector3.Distance(where->Translation, near) > reach) continue;
                var ahead = Vector3.Transform(Vector3.UnitZ, where->Rotation);
                found.Add(new Marker(where->Translation, MathF.Atan2(ahead.X, ahead.Z), (int)chair->EnableFlags, chair->IsActive));
            }
        }
    }

    /// <summary>Is there space for her legs on this side of a seat?</summary>
    public bool Legroom(Vector3 seat, float facing)
    {
        var ahead = new Vector3(MathF.Sin(facing), 0, MathF.Cos(facing));
        var from = seat + new Vector3(0, 0.35f, 0);
        return !Ray(from, from + ahead * 0.6f) && !Ray(from + ahead * 0.6f, from);
    }

    /// <summary>Describes the solid things around a spot, for working out why she walked through one.</summary>
    public static void Describe(StringBuilder text, string label, Vector3 at)
    {
        text.AppendLine($"== Around {label} {at:F2}");
        foreach (var height in new[] { 0.3f, 0.6f, 1.2f })
            for (var i = 0; i < 16; i++)
            {
                var a = i * MathF.Tau / 16f;
                var dir = new Vector3(MathF.Sin(a), 0, MathF.Cos(a));
                var from = at + new Vector3(0, height, 0);
                var all = Cast(from, dir, 6f, out var h1);
                var sight = Cast(from, dir, 6f, out var h2, true);
                if (all || sight)
                    text.AppendLine($"ray h={height:F1} deg={i * 22.5f:F0}: solid={(all ? h1.Distance.ToString("F2") : "-")} mat={h1.Material:X} sight={(sight ? h2.Distance.ToString("F2") : "-")}");
            }

        var framework = Framework.Instance();
        var module = framework == null ? null : framework->BGCollisionModule;
        if (module == null || module->SceneManager == null || module->SceneManager->FirstScene == null) return;
        var scene = module->SceneManager->FirstScene->Scene;
        if (scene == null) return;
        var count = 0;
        foreach (var c in scene->Colliders)
        {
            if (c == null) continue;
            AABB box;
            c->GetWorldBB(&box);
            if (box.Min.X > at.X + 6 || box.Max.X < at.X - 6 || box.Min.Z > at.Z + 6 || box.Max.Z < at.Z - 6
                || box.Min.Y > at.Y + 4 || box.Max.Y < at.Y - 3) continue;
            if (++count > 200) { text.AppendLine("(more not listed)"); break; }
            text.AppendLine($"{c->GetColliderType()} layers={c->LayerMask:X} mat={c->ObjectMaterialValue:X}/{c->ObjectMaterialMask:X} active={c->VisibilityFlags & 1} min={box.Min:F2} max={box.Max:F2}");
        }
    }
}
