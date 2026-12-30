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
        var start = from;
        for (var i = 0; i < 4; i++)
        {
            if (!CastOnce(from, direction, reach, out hit, sightOnly)) return false;
            if (!Passable(hit))
            {
                hit.Distance = Vector3.Distance(start, hit.Point);
                return true;
            }
            var past = Vector3.Distance(from, hit.Point) + 0.01f;
            from += direction * past;
            if ((reach -= past) <= 0) return false;
        }
        hit = default;
        return false;
    }

    // Things that look solid from here but that people walk through, like the surface of a bath.
    private static readonly List<(nint Object, ulong Material, Vector3 At)> through = [];
    private readonly Dictionary<nint, (Vector3 At, float Still)> watched = [];

    private static bool Passable(in RaycastHit hit)
    {
        foreach (var t in through)
            if (t.Object == (nint)hit.Object && t.Material == hit.Material && MathF.Abs(t.At.Y - hit.Point.Y) < 0.04f && Vector2.Distance(new(t.At.X, t.At.Z), new(hit.Point.X, hit.Point.Z)) < 5f) return true;
        return false;
    }

    public void NewPlace()
    {
        through.Clear();
        watched.Clear();
        water.Clear();
    }

    /// <summary>Somebody standing still below something that seems like ground means it isn't.</summary>
    /// <returns>What was found, for the log, or null.</returns>
    public string? Watch(nint who, Vector3 feet, float dt)
    {
        var still = watched.TryGetValue(who, out var was) && Vector3.Distance(was.At, feet) < 0.05f ? was.Still + dt : 0f;
        watched[who] = (feet, still);
        return still < 0.75f ? null : Below(feet);
    }

    /// <summary>What she's learned to go through here, to have it again after the plugin was off.</summary>
    public static float[][] Learned => [.. through.Select(t => new[] { t.At.X, t.At.Y, t.At.Z })];

    /// <summary>Back where she was: what she knew counts again, as long as it's all still there. And so does where she was herself.</summary>
    /// <returns>What was found, for the log.</returns>
    public List<string> Remind(IEnumerable<float[]>? learned, Vector3 feet)
    {
        var found = new List<string>();
        foreach (var p in learned ?? [])
        {
            if (p is not { Length: 3 } || through.Count >= 40) continue;
            var at = new Vector3(p[0], p[1], p[2]);
            if (!Cast(at + new Vector3(0, 0.1f, 0), -Vector3.UnitY, 0.2f, out var lid) || MathF.Abs(lid.Point.Y - at.Y) > 0.04f) continue;
            // Something to stand on has to be underneath, or she'd drop through a floor.
            if (!Cast(lid.Point - new Vector3(0, 0.02f, 0), -Vector3.UnitY, 2f, out _)) continue;
            through.Add(((nint)lid.Object, lid.Material, lid.Point));
            found.Add($"passable, from before: at {lid.Point:F2}, material {lid.Material:X}");
        }
        for (var i = 0; i < 3 && Below(feet) is { } more; i++) found.Add(more);
        return found;
    }

    private static string? Below(Vector3 feet)
    {
        if (through.Count >= 40) return null;
        if (!Cast(feet + new Vector3(0, 0.75f, 0), -Vector3.UnitY, 3f, out var lid) || lid.Point.Y < feet.Y + 0.15f) return null;
        // Only if there's real ground right where they stand, below it.
        var below = lid.Point - new Vector3(0, 0.02f, 0);
        if (!Cast(below, -Vector3.UnitY, 2f, out var floor) || MathF.Abs(floor.Point.Y - feet.Y) > 0.12f) return null;
        through.Add(((nint)lid.Object, lid.Material, lid.Point));
        return $"passable: at {lid.Point:F2}, material {lid.Material:X}, {lid.Point.Y - floor.Point.Y:F2} above the floor";
    }

    private static bool CastOnce(Vector3 from, Vector3 direction, float reach, out RaycastHit hit, bool sightOnly)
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

    // The ponds and pools around here.
    private readonly List<(Vector3 Min, Vector3 Max)> water = [];

    public bool Wet(Vector3 at)
    {
        foreach (var (min, max) in water)
        {
            if (at.Y < min.Y - 1.5f || at.Y > max.Y + 1f) continue;
            // They're mostly round, and right on the rim is still dry.
            var (x, z) = ((at.X - (min.X + max.X) / 2) / ((max.X - min.X) / 2), (at.Z - (min.Z + max.Z) / 2) / ((max.Z - min.Z) / 2));
            if (x * x + z * z < 0.85f * 0.85f) return true;
        }
        return false;
    }

    /// <summary>Notes where the water is.</summary>
    /// <param name="things">What's around here that has water in it.</param>
    public int Waters(IEnumerable<Vector3> things)
    {
        water.Clear();
        foreach (var t in things) if (Footprint(t) is { } size && size.Max.X - size.Min.X > 1f && size.Max.Z - size.Min.Z > 1f) water.Add(size);
        return water.Count;
    }

    public (Vector3 Min, Vector3 Max)? Footprint(Vector3 thing)
    {
        var framework = Framework.Instance();
        var module = framework == null ? null : framework->BGCollisionModule;
        if (module == null || module->SceneManager == null || module->SceneManager->FirstScene == null) return null;
        var scene = module->SceneManager->FirstScene->Scene;
        if (scene == null) return null;
        (Vector3 Min, Vector3 Max)? best = null;
        foreach (var c in scene->Colliders)
        {
            if (c == null || (c->VisibilityFlags & 1) == 0) continue;
            AABB box;
            c->GetWorldBB(&box);
            var (min, max) = ((Vector3)box.Min, (Vector3)box.Max);
            // Its own shape: right around it, and not the whole yard.
            var (wide, deep) = (max.X - min.X, max.Z - min.Z);
            if (!(wide is > 0.1f and < 14f && deep is > 0.1f and < 14f) || min.Y > thing.Y + 1.5f || max.Y < thing.Y - 1.5f) continue;
            if (MathF.Abs((min.X + max.X) / 2 - thing.X) > MathF.Max(0.3f, wide * 0.15f) || MathF.Abs((min.Z + max.Z) / 2 - thing.Z) > MathF.Max(0.3f, deep * 0.15f)) continue;
            if (best is not { } had || wide * deep > (had.Max.X - had.Min.X) * (had.Max.Z - had.Min.Z)) best = (min, max);
        }
        return best;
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
