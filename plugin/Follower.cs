using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

namespace AiCompanion;

public enum Gait { Idle, Walk, Run, Jump, Fall, Land, TurnLeft, TurnRight, SitDown, Sit, GetUp }

/// <summary>Where to stand, seen from the player.</summary>
public enum Spot { Beside, Left, Right, Front, Behind, Closer, Back }

/// <summary>What the companion can sense about the level around her.</summary>
public interface IWorld
{
    /// <summary>Is there a wall, fence or similar between two spots on the ground? Lift checks higher up.</summary>
    bool Blocked(Vector3 from, Vector3 to, float lift = 0f);

    /// <summary>Finds the ground under a point, looking a little above it and then down.</summary>
    bool Ground(Vector3 at, out float y);

    /// <summary>Distance to the nearest solid surface in a direction, if there is one within reach.</summary>
    bool Hit(Vector3 from, Vector3 direction, float reach, out float distance);

    /// <summary>Asks for a walking route around obstacles, or null if that isn't available.</summary>
    Task<List<Vector3>>? Route(Vector3 from, Vector3 to);

    /// <summary>Is this in a pond, a pool or the like? She can get through there, but it's no place to stand, unless she's sent in or you're in it too.</summary>
    bool Wet(Vector3 at) => false;

    /// <summary>How much room something takes up: the corners of it, or null if that isn't known.</summary>
    (Vector3 Min, Vector3 Max)? Footprint(Vector3 thing) => null;
}

/// <summary>
/// Movement brain. She walks beside the player when there is room, falls in behind along the
/// player's own path when there isn't, and asks for a route when she's cut off.
/// </summary>
public sealed class Follower(IWorld world, int seed = 0)
{
    private const float TurnSpeed = 2.8f, RunSpeed = 6f, Gravity = 18f, StepHeight = 0.55f, CrumbSpacing = 0.4f;

    private readonly Random random = seed == 0 ? new Random() : new Random(seed);
    private readonly List<Vector3> trail = [];
    private Task<List<Vector3>>? route;

    private Vector3 lastPlayer, playerGround, playerVelocity, heading;
    private Leap? leap;
    private float landing;
    private float speed, reaction, stillTime, faceDelay, side = 1f, restJitter;
    private float stuckTime, blockedTime, routeCooldown, sideCooldown;
    private Vector3 stuckFrom;
    private float recheck, levelTime, slotSide;
    private bool direct;

    // Standing next to the player.
    private const float Shoulder = 0.75f;
    private bool parking, parked;
    private bool beckoned;
    private float beckonAge, steady, steadyLook;
    private Vector3 steadySpot;
    private Vector3? sideAnchor;
    private Spot spot;
    private bool waitForTurn, wantCloser;
    private int tries;
    private string beckonNote = "none";
    private float usualDistance = 2f;

    // Off on her own: strolls from one place to another, stopping now and then.
    private sealed class Outing(bool jog, float left)
    {
        public readonly bool Jog = jog;
        public readonly bool Timed = left > 0;
        public float Left = left, Pause;
        public Task<List<Vector3>>? Route;
    }
    private Outing? outing;
    private bool toldToStay;

    /// <summary>Past this the game may not have the ground loaded around her any more, so she can only reappear next to you.</summary>
    private const float TooFar = 150f;
    private bool wantRoute;

    // What a player can manage: this steep, and this high a jump. The jump is raised if you're seen jumping higher.
    private const float SteepRise = 1.43f; // 55 degrees
    private float hop = 1.2f;
    private float? jumpFrom;
    private bool offPath;

    /// <summary>A slope a player would slide off. Steps don't count, only a rise that keeps going.</summary>
    private bool TooSteep(Vector3 from, Vector3 dir)
    {
        var at = from;
        for (var i = 1; i <= 3; i++)
        {
            var next = from + dir * (0.3f * i);
            next.Y = at.Y;
            if (!world.Ground(next, out var y) || y - at.Y < 0.3f * SteepRise * 0.8f) return false;
            next.Y = y;
            at = next;
        }
        return at.Y - from.Y > 0.9f * SteepRise;
    }

    /// <summary>Flat enough to land on, and nothing in the way at that height.</summary>
    private bool CanLand(Vector3 to)
    {
        if (!world.Ground(to, out var y) || MathF.Abs(y - to.Y) > 0.35f) return false;
        for (var i = 0; i < 4; i++)
        {
            var a = i * MathF.PI / 2f;
            if (world.Ground(to + new Vector3(MathF.Sin(a), 0, MathF.Cos(a)) * 0.2f, out var side) && side - y > 0.2f * SteepRise) return false;
        }
        return !world.Blocked(Position with { Y = MathF.Max(Position.Y, to.Y) + 0.1f }, to with { Y = MathF.Max(Position.Y, to.Y) + 0.1f });
    }
    private float noProgress;

    /// <summary>
    /// Called from further off: finds her own way rather than retracing every step you took since she stopped.
    /// </summary>
    private void PlanWayBack()
    {
        if (!wantRoute || toldToStay || !Standing || falling) return;
        wantRoute = false;
        if (Flat(playerGround - Position).Length() < 8f) return;
        route = world.Route(Feet(Position), playerGround);
        routeCooldown = 3f;
    }

    /// <summary>Wandering about by herself instead of keeping you company.</summary>
    public bool Wandering => outing != null;

    /// <summary>Goes off to walk around near you.</summary>
    /// <param name="seconds">How long before she comes back by herself, or zero to stay out until she's called.</param>
    public void Wander(bool jog, float seconds)
    {
        Relax();
        LeaveSeat();
        wantSit = wantJump = false;
        spinLeft = 0;
        outing = new Outing(jog, seconds);
    }

    private void EndOuting()
    {
        if (outing == null) return;
        outing = null;
        StopParking();
        // Your path from while she was away is old news.
        trail.Clear();
        reaction = 0.3f;
    }

    private void Roam(float dt)
    {
        var o = outing!;
        // Time's up, or you're leaving: back to you.
        if (o.Timed && (o.Left -= dt) <= 0 || Flat(playerGround - Position).Length() > 26f) { EndOuting(); return; }
        if (parking || !Standing || falling) return;
        moving = false;
        if ((o.Pause -= dt) > 0 || Busy || turning) return;
        if (o.Route != null)
        {
            if (!o.Route.IsCompleted) return;
            var found = o.Route.IsCompletedSuccessfully ? o.Route.Result : null;
            o.Route = null;
            if (found is { Count: > 0 }) { SetOff(found[^1], found); return; }
            o.Pause = 1f;
            return;
        }

        var from = Feet(Position);
        var searches = 0;
        Vector3? wish = null;
        if (strollTo is { } last)
        {
            if (FindWayRound(from, last, out var found, 300)) { strollTo = null; SetOff(last, found); return; }
            if (looking) return;
            strollTo = null;
        }
        for (var i = 0; i < 18; i++)
        {
            // Shorter trips if nothing further away works, like in a small room.
            var cramped = i >= 9;
            var angle = random.NextSingle() * MathF.Tau;
            var spot = playerGround + new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle)) * (cramped ? 0.8f + random.NextSingle() * 3f : 3.5f + random.NextSingle() * 9f);
            if (Flat(spot - Position).Length() < (cramped ? 1f : 3.5f) || Taken(spot, 1f) || Flat(spot - playerGround).Length() < 0.7f || Soaks(spot) || !world.Ground(spot with { Y = from.Y }, out var y) || MathF.Abs(y - from.Y) > 3f) continue;
            spot.Y = y;
            wish ??= spot;
            if (Open(from, spot)) { SetOff(spot, []); return; }
            if (searches++ < 2 && FindWayRound(from, spot, out var way, 300)) { SetOff(spot, way); return; }
            if (looking) { strollTo = spot; return; }
        }
        if (wish is { } far) o.Route = world.Route(from, far);
        o.Pause = 1.5f;
    }

    // Where she'd like to stroll, while she's still working out how.
    private Vector3? strollTo;

    private void SetOff(Vector3 to, List<Vector3> way)
    {
        parkSlot = to;
        parkVia.Clear();
        parkVia.AddRange(way);
        parking = moving = true;
        facing = turning = askedToFace = parked = false;
    }

    // Someone she's been sent over to, to do an emote at them.
    private sealed class Visit(Func<Vector3?> who, float gap)
    {
        public readonly Func<Vector3?> Who = who;
        public readonly float Gap = gap;
        // For standing somewhere in particular: which side of them, which way they face, and where you were.
        public Spot? Where, From;
        public Func<float> Facing = () => 0f;
        public Vector3 Anchor;
        public Vector3 PlannedFor;
        public bool Arrived, Ready, SteppingIn;
        // A place rather than a person. Inside means right on that spot.
        public bool Place, Inside;

        /// <summary>How near she ends up, for things like a hug. The last bit is a step straight at them.</summary>
        public float Close = gap;
        public int Chases, Tries;
        public float Age, Stay = 1.5f;
    }
    private Visit? visit;

    /// <summary>On her way to someone or some place, or staying there.</summary>
    public bool Visiting => visit != null;
    private Task<List<Vector3>>? visitRoute;

    /// <summary>Her attention is on the person she was sent to, not on you. At their side or back, she looks where they look.</summary>
    public bool MindsThem => visit is { Where: null or Spot.Front };

    /// <summary>Set once she's in front of them and facing them.</summary>
    public bool VisitReady;

    /// <summary>
    /// Walks up to someone and faces them, then sets VisitReady. Goes back to following you after a moment.
    /// </summary>
    /// <param name="who">Where they are right now, or null if they've gone.</param>
    /// <param name="gap">How close to stand.</param>
    /// <param name="from">Which side of them to come up to, or null for whichever is closest.</param>
    /// <param name="facing">Which way they're facing.</param>
    public void GoUpTo(Func<Vector3?> who, float gap, Spot? from = null, Func<float>? facing = null, float? close = null)
    {
        Relax();
        LeaveSeat();
        wantSit = wantJump = VisitReady = false;
        spinLeft = 0;
        visit = new Visit(who, gap) { From = from, Close = close ?? gap };
        if (facing != null) visit.Facing = facing;
        visitRoute = null;
    }

    /// <summary>Comes right up to you, face to face and nearly touching.</summary>
    public void ComeClose()
    {
        var away = Flat(playerGround - Position).Length();
        if (away > 12f) { ComeHere(Spot.Closer, false); return; }
        if (away < 0.45f && Standing) { Relax(); FacePlayer(); return; }
        GoUpTo(() => playerGround, 0.75f, close: 0.35f);
    }

    /// <summary>Goes to stand by someone else and stays there until told otherwise, or you walk off.</summary>
    public void StandBy(Func<Vector3?> who, Func<float> facing, Spot where)
    {
        GoUpTo(who, where == Spot.Front ? 1.2f : where == Spot.Behind ? 0.95f : Shoulder);
        visit!.Where = where;
        visit.Facing = facing;
        visit.Anchor = playerGround;
    }

    /// <summary>Set once she's at the place she was sent to, or had to give up on it.</summary>
    public bool AtPlace, NoWayThere;

    /// <summary>Goes to a piece of furniture or a spot in the area. Once there, she's on her own feet again, so it's up to the caller to have her stay.</summary>
    /// <param name="inside">Right on it, rather than next to it.</param>
    /// <param name="side">On your side of it, on the far side, or null for whichever is closest.</param>
    public void GoToPlace(Vector3 place, bool inside, Spot? side = null)
    {
        if (world.Ground(place with { Y = place.Y - 0.1f }, out var y) && MathF.Abs(y - place.Y) < 1f) place.Y = y;
        // Somebody's in there already: next to them, then.
        if (inside && (Others.Any(o => Vector3.Distance(o, place) < 0.3f) || Vector3.Distance(playerGround, place) < 0.3f))
        {
            var there = place;
            var free = Around(there, [0.5f, 0.8f]).Where(p => !Others.Any(o => Flat(o - p).Length() < 0.3f) && Flat(playerGround - p).Length() >= 0.35f).Cast<Vector3?>().FirstOrDefault();
            if (free is { } room) place = room;
        }
        GoUpTo(() => place, 0.02f, side, close: 0.02f);
        visit!.Place = true;
        visit.Inside = inside;
        AtPlace = NoWayThere = false;
    }

    // In the water, while you aren't.
    private bool Soaks(Vector3 at) => world.Wet(at) && !world.Wet(playerGround);

    /// <summary>Right at the edge of something, all the way around it. "Next to the pond" is on the shore, not a step from the middle of it.</summary>
    private List<Vector3> Beside(Vector3 thing, (Vector3 Min, Vector3 Max) size, Vector3? towards)
    {
        var to = Flat((towards ?? Position) - thing);
        to = to.Length() < 0.05f ? new Vector3(0, 0, 1) : Vector3.Normalize(to);
        var found = new List<(float Dislike, Vector3 At)>();
        foreach (var gap in new[] { 0.5f, 0.9f, 1.4f })
            for (var i = 0; i < 16; i++)
            {
                var turn = WrapAngle(i * MathF.PI / 8f);
                var way = Turned(to, turn);
                // How far it is to the edge that way.
                var x = MathF.Abs(way.X) < 0.001f ? float.MaxValue : ((way.X > 0 ? size.Max.X : size.Min.X) - thing.X) / way.X;
                var z = MathF.Abs(way.Z) < 0.001f ? float.MaxValue : ((way.Z > 0 ? size.Max.Z : size.Min.Z) - thing.Z) / way.Z;
                var at = thing + way * (MathF.Max(0, MathF.Min(x, z)) + gap);
                if (world.Wet(at) || !world.Ground(at with { Y = thing.Y }, out var y) || MathF.Abs(y - thing.Y) > 1f) continue;
                found.Add((gap + MathF.Abs(turn) * (towards == null ? 0.5f : 1.5f) + (towards == null ? Flat(at - Position).Length() * 0.2f : 0), at with { Y = y }));
            }
        return [.. found.OrderBy(f => f.Dislike).Select(f => f.At)];
    }

    /// <summary>Points around a place where there's floor, near ones first and then the ones nearest to her.</summary>
    private IEnumerable<Vector3> Around(Vector3 place, float[] rings, Vector3? towards = null)
    {
        var wet = world.Wet(place);
        var to = Flat((towards ?? Position) - place);
        to = to.Length() < 0.05f ? new Vector3(0, 0, 1) : Vector3.Normalize(to);
        var found = new List<(float Dislike, Vector3 At)>();
        foreach (var ring in rings)
            for (var i = 0; i < 12; i++)
            {
                var turn = WrapAngle(i * MathF.PI / 6f);
                var at = place + Turned(to, turn) * ring;
                if (!wet && Soaks(at) || !world.Ground(at with { Y = place.Y }, out var y) || MathF.Abs(y - place.Y) > 0.6f) continue;
                found.Add((ring + MathF.Abs(turn) * (towards == null ? 0.25f : 1f) + MathF.Abs(y - place.Y) * 2f, at with { Y = y }));
            }
        return found.OrderBy(f => f.Dislike).Select(f => f.At);
    }

    /// <summary>Where to dance with these people: a gap in their circle, in front of their line, or somewhere among them. Null if she's fine where she is, or there's no room.</summary>
    /// <param name="look">Where to face from there.</param>
    /// <param name="other">She's been told to find a better one, so the one she's on isn't good enough.</param>
    public Vector3? SpotAmong(IReadOnlyList<Dancer> dancers, out Vector3 look, out string why, bool other = false)
    {
        var spots = DanceSpot.Find(dancers, Position, out look, out var shape, out var fine);
        var middle = look;
        why = $"{shape}";
        // Dancing in the pond isn't fine, however well she fits in.
        fine &= !other && !Soaks(Position);
        if (spots.Count == 0 || fine) { why += fine ? ", fine where she is" : string.Empty; return null; }
        foreach (var spot in spots)
        {
            if (other && Flat(Position - spot).Length() < 0.8f || Soaks(spot) || Flat(playerGround - spot).Length() < 0.85f || Others.Any(o => Flat(o - spot).Length() < 0.8f)) continue;
            if (!world.Ground(spot with { Y = middle.Y }, out var y) || MathF.Abs(y - middle.Y) > 0.6f) continue;
            return spot with { Y = y };
        }
        why += ", no room";
        return null;
    }

    /// <summary>The middle of these people, or the roomiest bit right around it. Null if there's no room for her in there.</summary>
    public Vector3? MiddleOf(IReadOnlyList<Dancer> people)
    {
        if (DanceSpot.Middle(people) is not { } middle) return null;
        (float Good, Vector3 At)? best = null;
        for (var r = 0f; r <= 0.9f; r += 0.15f)
            for (var i = 0; i < (r == 0 ? 1 : 12); i++)
            {
                var at = middle + new Vector3(MathF.Sin(i * MathF.PI / 6f), 0, MathF.Cos(i * MathF.PI / 6f)) * r;
                var room = Others.Concat(people.Select(p => p.At)).Append(playerGround).Min(o => Flat(o - at).Length());
                if (room < 0.45f || Soaks(at) || !world.Ground(at with { Y = middle.Y }, out var y) || MathF.Abs(y - middle.Y) > 0.6f) continue;
                // Enough room is enough. After that, the closer to the middle the better.
                var good = MathF.Min(room, 0.8f) - r * 0.4f;
                if (best is not { } had || good > had.Good) best = (good, at with { Y = y });
            }
        return best?.At;
    }

    private bool PlanPlace(Visit v, Vector3 place)
    {
        var from = Feet(Position);
        if (v.Inside && Flat(from - place).Length() < 0.15f) { v.Arrived = true; return true; }
        List<Vector3>? walked = null;
        if (visitRoute != null)
        {
            if (visitRoute.IsCompletedSuccessfully && visitRoute.Result is { Count: > 0 } points) walked = [.. points];
            visitRoute = null;
            if (walked == null) return false;
        }
        Vector3? towards = v.From switch { Spot.Front => playerGround, Spot.Behind => place + (place - playerGround), _ => null };
        IEnumerable<Vector3> tries = !v.Inside && world.Footprint(place) is { } size ? Beside(place, size, towards) : v.Inside ? Around(place, [0.6f, 1f, 1.5f, 2f, 2.6f]).Prepend(place) : Around(place, [0.7f, 1f, 1.4f, 1.9f, 2.5f], towards);
        var free = tries.Where(p => !Others.Any(o => Flat(o - p).Length() < 0.3f) && Flat(playerGround - p).Length() >= 0.35f).ToList();
        var searches = 0;
        foreach (var spot in free)
        {
            if (Flat(spot - from).Length() < 0.2f) { v.Arrived = true; return true; }
            List<Vector3> way = [];
            if (walked != null) way = walked;
            else if (!Open(from, spot))
            {
                if (searches++ >= 4) continue;
                if (!FindWayRound(from, spot, out way, 500) && !PastPeople(from, spot, out way))
                {
                    // Still looking. It goes on in the next frame.
                    if (looking) return true;
                    continue;
                }
            }
            parkSlot = spot;
            parkVia.Clear();
            parkVia.AddRange(way);
            parking = moving = true;
            facing = turning = askedToFace = parked = false;
            v.PlannedFor = place;
            return true;
        }
        if (walked != null || v.Age > 3f || free.Count == 0) return false;
        visitRoute = world.Route(from, free[0]);
        return visitRoute != null;
    }

    private void FinishPlace(bool there)
    {
        EndVisit();
        turning = false;
        placedFor = playerGround;
        (AtPlace, NoWayThere) = (there, !there);
    }

    /// <summary>Sits down right where she is, without changing her mind about being there.</summary>
    public void SitHere() { wantSit = true; sitDelay = 0.3f; }

    /// <summary>How long to stay with them, for the emote to finish.</summary>
    public void StayAWhile(float seconds) { if (visit != null) visit.Stay = seconds; }

    private void EndVisit()
    {
        visit = null;
        visitRoute = null;
        VisitReady = false;
    }

    private void GoVisit(float dt)
    {
        var v = visit!;
        v.Age += dt;
        // They left, you left, or it's just taking too long.
        if (v.Who() is not { } them || !toldToStay && Flat(playerGround - Position).Length() > 30f || !v.Arrived && v.Age > 25f)
        {
            if (v.Place) FinishPlace(false); else EndVisit();
            StopParking();
            return;
        }
        if (!toldToStay && v is { Where: not null, Ready: true } && Flat(playerGround - v.Anchor).Length() > 6f && Flat(playerGround - Position).Length() > 5f)
        {
            EndVisit();
            wantSit = false;
            return;
        }
        if (!Standing || falling) return;
        if (!v.Arrived)
        {
            if (parking && Flat(them - v.PlannedFor).Length() < 0.6f) return;
            if (visitRoute is { IsCompleted: false }) return;
            StopParking();
            if (v.Place ? PlanPlace(v, them) : PlanVisit(v, them)) return;
            // No way to get to them, so it'll have to be from here.
            v.Arrived = true;
        }
        moving = false;
        if (speed > 0.1f) return;
        var to = Flat(them - Position);
        if (v.Place)
        {
            // Into something with bars or sides around it: the last bit is straight through.
            if (v.Inside && to.Length() is > 0.08f and < 3.5f && MathF.Abs(them.Y - Position.Y) < 1.2f) { v.SteppingIn = true; return; }
            // Next to something big can be quite far from the middle of it.
            var far = !v.Inside && world.Footprint(them) is { } size ? MathF.Max(3.5f, Flat(size.Max - size.Min).Length() / 2f + 2f) : 3.5f;
            if (to.Length() > far || MathF.Abs(them.Y - Position.Y) > 1.5f) { FinishPlace(false); return; }
            // In it she looks at you, next to it at the thing itself.
            var see = v.Inside ? Flat(playerGround - Position) : to;
            var turn = see.Length() < 0.1f ? 0f : WrapAngle(MathF.Atan2(see.X, see.Z) - Rotation);
            turnRate = Math.Clamp(turn * 6f, -TurnSpeed * 1.3f, TurnSpeed * 1.3f);
            turning = MathF.Abs(turn) > 0.06f;
            Rotation = WrapAngle(Rotation + turnRate * dt);
            if (!turning) FinishPlace(true);
            return;
        }
        // They wandered off while she was walking over.
        if (!v.Ready && (v.Where == null ? to.Length() > v.Gap + 0.5f : Flat(them - v.PlannedFor).Length() > 0.6f) && v.Chases < 3)
        {
            v.Chases++;
            v.Arrived = false;
            return;
        }
        // At someone's side or back she looks where they look.
        var look = v.Where is null or Spot.Front ? MathF.Atan2(to.X, to.Z) : v.Facing();
        var off = to.Length() < 0.1f ? 0f : WrapAngle(look - Rotation);
        if (!v.Ready || MathF.Abs(off) > 0.5f)
        {
            turnRate = Math.Clamp(off * 6f, -TurnSpeed * 1.3f, TurnSpeed * 1.3f);
            turning = MathF.Abs(off) > 0.06f;
            Rotation = WrapAngle(Rotation + turnRate * dt);
            if (turning || v.Ready) return;
            if (to.Length() > v.Close + 0.05f && v.Where == null && v.Close < v.Gap && !world.Blocked(Feet(Position), them)) { v.SteppingIn = true; return; }
            v.Ready = VisitReady = true;
            return;
        }
        turning = false;
        if (v.Where != null) return;
        // Long emotes get to finish before she comes back to you.
        if ((v.Stay -= dt) <= 0 && !Busy) EndVisit();
    }

    /// <summary>The last step, right up against them.</summary>
    private void StepIn(float dt)
    {
        var v = visit!;
        moving = turning = false;
        var to = v.Who() is { } them ? Flat(them - Position) : Vector3.Zero;
        var left = to.Length() - v.Close;
        if (left > 0.02f && left < (v.Inside ? 3.6f : 1.2f))
        {
            speed = 1f;
            var step = MathF.Min(left, 1.1f * dt);
            Position += to / to.Length() * step;
            // Whatever is around it could count as ground on the way in.
            if (v.Inside) Position = Position with { Y = Position.Y + (v.Who()!.Value.Y - Position.Y) * Math.Clamp(step / MathF.Max(left, 0.01f), 0f, 1f) };
            else FollowGround(dt);
            return;
        }
        speed = 0;
        v.SteppingIn = false;
        if (v.Place) return;
        v.Ready = VisitReady = true;
    }

    private bool PlanVisit(Visit v, Vector3 them)
    {
        var from = Feet(Position);
        var toHer = Flat(from - them);
        toHer = toHer.Length() < 0.05f ? new Vector3(0, 0, 1) : Vector3.Normalize(toHer);
        // Already right there.
        var away = Flat(from - them).Length();
        if (v.Where == null && v.From == null && away < v.Gap + 0.15f && away > 0.45f && MathF.Abs(from.Y - them.Y) < 0.6f) { v.Arrived = true; return true; }
        List<Vector3>? walked = null;
        if (visitRoute != null)
        {
            if (visitRoute.IsCompletedSuccessfully && visitRoute.Result is { Count: > 0 } points) walked = [.. points];
            visitRoute = null;
            if (walked == null) return false;
        }
        var searches = 0;
        var dislikes = new List<float>();
        float NearbyDislike(int i) => dislikes[i];
        // Her own side of them, unless a particular one was asked for. Then the nearest gap to it.
        IEnumerable<Vector3> tries = new[] { 0f, 0.6f, -0.6f, 1.2f, -1.2f, 1.9f, -1.9f, 2.6f, -2.6f, MathF.PI }.Select(turn => Turned(toHer, turn) * v.Gap);
        if ((v.Where ?? v.From) is { } where)
        {
            var ahead = new Vector3(MathF.Sin(v.Facing()), 0, MathF.Cos(v.Facing()));
            var right = new Vector3(-ahead.Z, 0, ahead.X);
            var near = Vector3.Dot(toHer, right) >= 0 ? 1f : -1f;
            Vector3[] sides = where switch
            {
                Spot.Left => [-right], Spot.Right => [right], Spot.Front => [ahead], Spot.Behind => [-ahead], _ => [right * near, -right * near],
            };
            tries = sides.SelectMany((s, i) => Nearby.Select(n => (At: Turned(s, n.Turn) * v.Gap * n.Out, Dislike: n.Dislike + i * 0.4f))).OrderBy(o => o.Dislike).Select(o => { dislikes.Add(o.Dislike); return o.At; }).ToList();
        }
        var exact = (v.Where ?? v.From) != null;
        var spots = tries.Select((o, i) => (Spot: Beside(them, o, false) ?? Beside(them, o, true), Dislike: exact ? NearbyDislike(i) : i * 0.35f)).Where(o => o.Spot is { } p && Flat(playerGround - p).Length() >= 0.35f)
            .Select(o => (Spot: o.Spot!.Value, Dislike: o.Dislike + (Crowded(o.Spot.Value, them) ?? 99f))).Where(o => o.Dislike < 90f).OrderBy(o => o.Dislike).ToList();
        foreach (var (spot, _) in spots)
        {
            if ((v.Where ?? v.From) != null && Flat(spot - Position).Length() < 0.3f) { v.PlannedFor = them; v.Arrived = true; return true; }
            List<Vector3> way = [];
            if (walked != null) way = walked;
            else if (!Open(from, spot))
            {
                if (searches++ >= 3) continue;
                if (!FindWayRound(from, spot, out way, 500) && !PastPeople(from, spot, out way))
                {
                    // Still looking. It goes on in the next frame.
                    if (looking) return true;
                    continue;
                }
            }
            parkSlot = spot;
            parkVia.Clear();
            parkVia.AddRange(way);
            parking = moving = true;
            facing = turning = askedToFace = parked = false;
            v.PlannedFor = them;
            return true;
        }
        if (walked != null || v.Age > 3f) return false;
        visitRoute = world.Route(from, them);
        return visitRoute != null;
    }

    // A real chair or bench: where she sits, which way she faces, and where she stands to sit down.
    private sealed record Seat(Vector3 At, float Facing, Vector3 Stand, Vector3 Anchor)
    {
        public enum Step { Walking, Turning, Down, On, Up }
        public Step Now;
        public float Time;
        public int Tries;
        public bool Leave;
    }
    private Seat? seat;

    /// <summary>
    /// Where her feet go compared to the seat, forward and up, so that it's her hips that end up on it.
    /// </summary>
    public (float Forward, float Up) SeatFit = (0.3f, -0.45f);
    private Vector3 OnSeat(Seat s) => s.At + new Vector3(MathF.Sin(s.Facing) * SeatFit.Forward, SeatFit.Up, MathF.Cos(s.Facing) * SeatFit.Forward);
    private Task<List<Vector3>>? seatRoute;

    /// <summary>She's sitting on furniture, not on the ground.</summary>
    public bool InChair => seat is { Now: Seat.Step.Down or Seat.Step.On or Seat.Step.Up };

    /// <summary>The seat she's sitting on right now, with the way it faces.</summary>
    public (Vector3 At, float Facing)? OnSeatNow => seat is { Now: Seat.Step.Down or Seat.Step.On, Leave: false } s ? (s.At, s.Facing) : null;

    /// <summary>Carries on where she was, without walking there or sitting down all over again. She keeps the spot until you go somewhere.</summary>
    public void Resume((Vector3 At, float Facing)? on, bool sitting, bool turned)
    {
        if (on is { } s && SitOn(s.At, s.Facing))
        {
            seat!.Now = Seat.Step.On;
            posture = Posture.Sitting;
            Rotation = s.Facing;
            Position = OnSeat(seat);
            return;
        }
        if (sitting) (wantSit, posture) = (true, Posture.Sitting);
        if (turned) (parked, parkFacing) = (true, Rotation);
        placedFor = playerGround;
    }

    /// <summary>On her way to a seat, or using one.</summary>
    public bool UsingSeat => seat != null;

    /// <summary>Where she's sitting or about to, so she can pick a different one.</summary>
    public Vector3? SeatAt => seat?.At;
    /// <summary>The seat she's on or on her way to.</summary>
    public (Vector3 At, float Facing)? SeatGoal => seat is { } s ? (s.At, s.Facing) : null;

    /// <summary>Counts how often she couldn't get where she wanted, for the log.</summary>
    public int GaveUp { get; private set; }
    private int parkFails;
    private bool squeezed;

    // A few steps on the spot, for "back up a bit" and the like.
    private sealed record Shuffle(Vector3 To, bool Turns, bool SitAfter, float? Look)
    {
        public float Age;
    }
    private Shuffle? shuffle;
    // Where you were when she was put somewhere exactly. She doesn't drift from there until you go.
    private Vector3? placedFor;

    /// <summary>Takes a step or a few in a direction, still looking the same way, and stays there until you walk off.</summary>
    /// <param name="way">The direction, or null for right where you are.</param>
    /// <returns>False if there's no room for it at all.</returns>
    public bool Step(float? way, float far, float? look = null)
    {
        var from = Feet(Position);
        var onYou = way == null;
        var to = playerGround;
        if (way is { } angle)
        {
            var dir = new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle));
            var reached = 0f;
            for (var d = 0.1f; d <= far + 0.001f; d += 0.1f)
            {
                var p = from + dir * d;
                // Not through you or anyone else. Being close already is fine, as long as it isn't any closer.
                if (!world.Ground(p, out var y) || MathF.Abs(y - Position.Y) > 0.5f || !Clear(from, p with { Y = y }) || world.Hit(p with { Y = y + 0.7f }, dir, 0.3f, out _) || Crowds(p, playerGround, 0.3f) || Others.Any(o => Crowds(p, o, 0.35f))) break;
                (reached, to) = (d, p with { Y = y });
            }
            if (reached < 0.1f) return false;
        }
        else if (Flat(to - Position).Length() > 4f || !Clear(from, to)) return false;
        var sits = Seated && !InChair;
        LeaveSeat();
        Relax();
        parked = false;
        if (sits || wantSit) { wantSit = false; if (posture != Posture.Standing) StartPosture(Posture.GettingUp); }
        // Going some way, she turns and walks. For a step or two she just shifts over.
        shuffle = new Shuffle(to, onYou || Flat(to - Position).Length() > 1.3f, sits, look);
        placedFor = playerGround;
        return true;

        bool Crowds(Vector3 p, Vector3 who, float room) => Flat(who - p).Length() is var then && then < room && then < Flat(who - Position).Length();
    }

    private void DoShuffle(float dt)
    {
        var s = shuffle!;
        moving = false;
        turning = facing = askedToFace = false;
        s.Age += dt;
        var to = Flat(s.To - Position);
        var left = to.Length();
        if (left > 0.03f && s.Age < 8f)
        {
            if (s.Turns)
            {
                var off = WrapAngle(MathF.Atan2(to.X, to.Z) - Rotation);
                Rotation = WrapAngle(Rotation + Math.Clamp(off, -5f * dt, 5f * dt));
                if (MathF.Abs(off) > 0.6f) { speed = 0; Gait = off > 0 ? Gait.TurnLeft : Gait.TurnRight; Playback = 1f; return; }
            }
            speed = s.Turns ? 1.7f : 0.9f;
            Position += to / left * MathF.Min(left, speed * dt);
            FollowGround(dt);
            var ahead = Vector3.Dot(to / left, new Vector3(MathF.Sin(Rotation), 0, MathF.Cos(Rotation)));
            (Gait, Playback) = ahead > 0.6f ? (Gait.Walk, 0.7f) : (Vector3.Dot(to / left, new Vector3(MathF.Cos(Rotation), 0, -MathF.Sin(Rotation))) >= 0 ? Gait.TurnLeft : Gait.TurnRight, 0.9f);
            return;
        }
        speed = 0;
        stuckFrom = Position;
        stuckTime = blockedTime = 0;
        shuffle = null;
        placedFor = playerGround;
        if (s.Look is { } look) { parked = true; parkFacing = look; }
        if (s.SitAfter) SitHere();
    }

    /// <summary>Turns a bit, from the way she's facing now. More than zero is to her left.</summary>
    public void TurnBy(float angle)
    {
        Face(WrapAngle(Rotation + angle));
        placedFor = playerGround;
    }

    /// <summary>Finished with whatever she was last told to do, so the next thing can start.</summary>
    public bool Settled => visit is (null or { Where: not null, Ready: true }) && outing is not { Timed: true } && leap == null && shuffle == null && !parking && !turning && !askedToFace && !wantJump && spinLeft <= 0
                           && landing <= 0 && seat is (null or { Now: Seat.Step.On, Leave: false }) && !(beckoned && sideAnchor == null)
                           && (InChair ? Seated : posture == (wantSit ? Posture.Sitting : Posture.Standing));

    /// <summary>Set when she couldn't walk to a seat after all.</summary>
    public bool CantReach;

    private enum Posture { Standing, SittingDown, Sitting, GettingUp }
    private Posture posture;
    private float postureTime, sitDelay;
    private bool wantSit, wantJump;
    private float spinLeft;

    public bool Seated => posture == Posture.Sitting;
    public bool Standing => posture == Posture.Standing;

    /// <summary>Set when she was asked to stand somewhere that doesn't have room.</summary>
    public bool NoRoom;
    private Vector3 parkSlot;
    private readonly List<Vector3> parkVia = [];
    private float parkCooldown, parkFacing, refaceDelay;

    /// <summary>Which way the player faces, or null to never stand beside them.</summary>
    public float? PlayerFacing;
    /// <summary>Everyone else nearby, so she doesn't stand on top of them.</summary>
    public IReadOnlyList<Vector3> Others = [];
    public bool Parked => parked;

    /// <summary>
    /// Comes to a spot near you and stays there until you walk off. After a beckon, which turns you towards her,
    /// she waits until you've turned the way you want and settled.
    /// </summary>
    public void ComeHere(Spot where = Spot.Beside, bool waitForTurn = true)
    {
        shuffle = null;
        placedFor = null;
        spot = where;
        this.waitForTurn = waitForTurn;
        LeaveSeat();
        EndVisit();
        EndOuting();
        beckoned = true;
        wantCloser = NoRoom = false;
        beckonAge = steady = parkCooldown = 0;
        tries = 0;
        wantRoute = true;
        sideAnchor = null;
        parked = false;
        StopParking();
    }

    /// <summary>
    /// Walks to a seat, turns around and sits down on it. She stays there until told otherwise, or you walk off.
    /// </summary>
    public bool SitOn(Vector3 at, float facing)
    {
        var ahead = new Vector3(MathF.Sin(facing), 0, MathF.Cos(facing));
        Vector3? stand = null;
        foreach (var d in new[] { 0.55f, 0.75f, 0.4f, 1f })
        {
            // Looks down from just above the seat, so a table or the seat itself isn't mistaken for the floor.
            var p = at + ahead * d;
            if (!world.Ground(p, out var y) || y > at.Y + 0.25f || y < at.Y - 1.6f || Taken(p with { Y = y }, Touching)) continue;
            stand = p with { Y = y };
            break;
        }
        if (stand is not { } spot) return false;

        Relax();
        var next = new Seat(at, facing, spot, playerGround);
        wantJump = false;
        spinLeft = 0;
        CantReach = false;
        if (InChair)
        {
            // Off this one first.
            seat!.Leave = true;
            afterSeat = next;
            return true;
        }
        seat = next;
        seatRoute = null;
        wantSit = false;
        return true;
    }
    private Seat? afterSeat;

    private void LeaveSeat()
    {
        afterSeat = null;
        if (seat == null) return;
        if (InChair) { seat.Leave = true; return; }
        seat = null;
        seatRoute = null;
        StopParking();
    }

    /// <summary>Finds the way there once she's on her feet. False if there isn't one.</summary>
    private bool WalkToSeat()
    {
        if (parking || seat is not { } s) return true;
        if (Flat(s.Stand - Position).Length() < 0.12f) { s.Now = Seat.Step.Turning; return true; }
        var from = Feet(Position);
        List<Vector3> way;
        if (seatRoute != null)
        {
            if (!seatRoute.IsCompleted) return true;
            if (!seatRoute.IsCompletedSuccessfully || seatRoute.Result is not { Count: > 0 } points) return false;
            seatRoute = null;
            way = [.. points];
        }
        else if (Open(from, s.Stand)) way = [];
        else if (!FindWayRound(from, s.Stand, out way, 700))
        {
            if (looking) return true;
            seatRoute = world.Route(from, s.Stand);
            return seatRoute != null;
        }
        parkSlot = s.Stand;
        parkVia.Clear();
        parkVia.AddRange(way);
        parking = moving = true;
        facing = turning = askedToFace = parked = false;
        return true;
    }

    /// <summary>Turning round, sitting down, staying put and getting up again. Nothing else moves her meanwhile.</summary>
    private void UseSeat(float dt)
    {
        var s = seat!;
        moving = parking = facing = askedToFace = false;
        speed = 0;
        s.Time += dt;
        var toYou = Flat(playerGround - Position).Length();
        if (!toldToStay && Flat(playerGround - s.Anchor).Length() > 6f && toYou > 5f) s.Leave = true;
        switch (s.Now)
        {
            case Seat.Step.Turning:
                if (s.Leave) { seat = afterSeat; afterSeat = null; turning = false; return; }
                Position = Vector3.Lerp(Position, s.Stand, 1f - MathF.Exp(-10f * dt));
                var off = WrapAngle(s.Facing - Rotation);
                turnRate = Math.Clamp(off * 5f, -TurnSpeed, TurnSpeed);
                turning = MathF.Abs(off) > 0.05f;
                Rotation = WrapAngle(Rotation + turnRate * dt);
                if (turning) return;
                Next(Seat.Step.Down, Posture.SittingDown);
                break;
            case Seat.Step.Down:
                Rotation = s.Facing;
                Position = Vector3.Lerp(s.Stand, OnSeat(s), Smooth(s.Time / 0.45f));
                if (s.Time > 1.4f) Next(Seat.Step.On, Posture.Sitting);
                break;
            case Seat.Step.On:
                Position = OnSeat(s);
                if (s.Leave) Next(Seat.Step.Up, Posture.GettingUp);
                break;
            case Seat.Step.Up:
                Position = Vector3.Lerp(OnSeat(s), s.Stand, Smooth((s.Time - 0.35f) / 0.6f));
                if (s.Time < 1.2f) break;
                Position = s.Stand;
                posture = Posture.Standing;
                seat = afterSeat;
                afterSeat = null;
                trail.Clear();
                stuckFrom = Position;
                stuckTime = blockedTime = 0;
                break;
        }

        void Next(Seat.Step step, Posture looks)
        {
            s.Now = step;
            s.Time = 0;
            turning = false;
            posture = looks;
        }
        static float Smooth(float t) { t = Math.Clamp(t, 0f, 1f); return t * t * (3f - 2f * t); }
    }

    public void Sit() { if (seat != null) LeaveSeat(); if (visit != null) { EndVisit(); StopParking(); } EndOuting(); wantSit = true; sitDelay = 0.4f + random.NextSingle() * 0.5f; }
    public void GetUp() { wantSit = false; LeaveSeat(); }

    /// <summary>Hops on the spot, or mid-stride, getting up first if she's sitting.</summary>
    public void Jump() { LeaveSeat(); wantJump = true; wantSit = false; }

    /// <summary>One full turn on the spot.</summary>
    public void Spin() { LeaveSeat(); wantSit = false; spinLeft = MathF.Tau; }

    private void DoTricks(float dt)
    {
        if (!Standing || falling) return;
        if (wantJump && !turning)
        {
            wantJump = false;
            var ahead = new Vector3(MathF.Sin(Rotation), 0, MathF.Cos(Rotation));
            var stride = Position + ahead * speed * 0.7f;
            // Mid-stride she carries on forward, as long as that's safe. Otherwise straight up and down.
            if (speed > 1f && world.Ground(stride, out var y) && MathF.Abs(y - Position.Y) < 0.3f && Clear(Feet(Position), stride with { Y = y }))
                TakeOff(stride with { Y = y }, 1.1f);
            else TakeOff(Position, 1.1f);
        }
        if (moving) spinLeft = 0;
        if (spinLeft <= 0) return;
        var step = MathF.Min(spinLeft, 5.5f * dt);
        spinLeft -= step;
        Rotation = WrapAngle(Rotation + step);
    }

    /// <summary>Comes back to following you, from wherever she is.</summary>
    public void Follow()
    {
        GetUp();
        Relax();
        wantRoute = true;
    }

    /// <summary>She's keeping to a side of yours, as asked, until you walk off.</summary>
    public bool Beckoned => beckoned;

    /// <summary>Stops where she is for a moment. Where she belongs isn't forgotten, that's for whoever stopped her.</summary>
    public void Halt()
    {
        EndVisit();
        EndOuting();
        if (seat is { Now: Seat.Step.Walking }) LeaveSeat();
        shuffle = null;
        StopParking();
    }

    /// <summary>Forgets about standing anywhere special.</summary>
    public void Relax()
    {
        beckoned = parked = wantCloser = false;
        shuffle = null;
        placedFor = null;
        EndVisit();
        EndOuting();
        if (seat is { Now: Seat.Step.Walking }) LeaveSeat();
        StopParking();
    }

    /// <summary>Someone she's been told to face. She keeps turned to them, even if they move, whatever else she's doing on the spot.</summary>
    public Vector3? Toward;
    private float? inPlace;

    /// <summary>Turns without stopping what she's keeping up, the way anyone turns while dancing.</summary>
    public void FaceInPlace(float direction) => inPlace = direction;

    private void Swivel(float dt)
    {
        if (Toward is { } them) inPlace = Flat(them - Position).Length() < 0.15f ? null : MathF.Atan2(them.X - Position.X, them.Z - Position.Z);
        if (inPlace is not { } direction) return;
        var off = WrapAngle(direction - Rotation);
        Rotation = WrapAngle(Rotation + Math.Clamp(off * 4f, -TurnSpeed, TurnSpeed) * dt);
        // Without someone to face, that's it once she's there.
        if (Toward == null && MathF.Abs(off) < 0.03f) inPlace = null;
    }

    private void TurnTowards(Vector3 them, float dt)
    {
        inPlace = null;
        var to = Flat(them - Position);
        var off = to.Length() < 0.15f ? 0 : WrapAngle(MathF.Atan2(to.X, to.Z) - Rotation);
        facing = false;
        if (!turning && MathF.Abs(off) < 0.3f || MathF.Abs(off) < 0.05f) { turning = false; turnRate = 0; return; }
        turning = true;
        var want = MathF.CopySign(MathF.Min(TurnSpeed, MathF.Sqrt(2f * 10f * MathF.Abs(off))), off);
        turnRate += Math.Clamp(want - turnRate, -16f * dt, 16f * dt);
        Rotation = WrapAngle(Rotation + turnRate * dt);
    }

    /// <summary>Turns to a direction and stays that way until she moves.</summary>
    public void Face(float direction)
    {
        Relax();
        LeaveSeat();
        if (Seated && !InChair) StartPosture(Posture.GettingUp);
        parked = true;
        parkFacing = direction;
        facing = askedToFace = false;
    }

    private void StartPosture(Posture next)
    {
        posture = next;
        postureTime = next == Posture.SittingDown ? 1.6f : 1.3f;
    }

    private void UpdatePosture(float dt)
    {
        if (falling) { posture = Posture.Standing; wantSit = false; return; }
        switch (posture)
        {
            case Posture.SittingDown or Posture.GettingUp:
                if ((postureTime -= dt) <= 0) posture = posture == Posture.SittingDown ? Posture.Sitting : Posture.Standing;
                break;
            case Posture.Sitting:
                if (!wantSit) StartPosture(Posture.GettingUp);
                break;
            default:
                // Finishes walking and turning first.
                var ready = wantSit && Still && !parking && !turning && !facing && !askedToFace && !Busy && !(beckoned && sideAnchor == null);
                if (!ready) sitDelay = MathF.Max(sitDelay, 0.3f);
                else if ((sitDelay -= dt) <= 0) StartPosture(Posture.SittingDown);
                break;
        }
    }

    /// <summary>For the movement report.</summary>
    public string Debug => $"{Mode} moving={moving} falling={falling} speed={speed:F1} trail={trail.Count} blocked={blockedTime:F2} stuck={stuckTime:F1} level={levelTime:F1} {posture} sit={wantSit} beckon={beckoned}/{(beckoned ? beckonNote : "-")} steady={steady:F1} parking={parking} parked={parked} busy={Busy} others={Others.Count}";
    private bool moving, falling, facing, approached, turning, askedToFace;
    private float turnRate, turnEnd;

    public Vector3 Position { get; private set; }
    public float Rotation { get; private set; }
    public Gait Gait { get; private set; }

    /// <summary>Animation speed that matches her feet to the ground.</summary>
    public float Playback { get; private set; } = 1f;
    /// <summary>Standing in one place (turning counts as still).</summary>
    public bool Still => !moving && !falling && speed < 0.1f;
    public bool Turning => turning || askedToFace;
    /// <summary>Keeping up a pose like playing dead: she doesn't walk, turn or look around until it's over.</summary>
    public bool Frozen;

    /// <summary>The same, for something that ends by itself. Doesn't make her forget who she's doing it at.</summary>
    public bool Committed;

    /// <summary>She walks everywhere and never runs, until told otherwise.</summary>
    public bool WalkOnly;
    private const float WalkSpeed = 2.4f;

    /// <summary>You've been standing around for a moment.</summary>
    public bool PlayerSettled => stillTime > 1.5f;

    /// <summary>Set while she's doing an emote, so she doesn't start turning in the middle of it.</summary>
    public bool Busy;
    public string Mode { get; private set; } = "idle";

    public void Reset(Vector3 position, float rotation, Vector3 player)
    {
        trail.Clear();
        lookups.Clear();
        dead.Clear();
        strollTo = null;
        route = null;
        Position = position;
        Rotation = rotation;
        lastPlayer = playerGround = player;
        playerVelocity = Vector3.Zero;
        heading = new Vector3(MathF.Sin(rotation), 0, MathF.Cos(rotation));
        leap = null;
        shuffle = null;
        placedFor = null;
        seat = afterSeat = null;
        seatRoute = null;
        EndVisit();
        outing = null;
        landing = 0;
        speed = stuckTime = blockedTime = 0;
        stuckFrom = position;
        moving = falling = facing = turning = askedToFace = false;
        turnRate = 0;
        parking = parked = false;
        parkVia.Clear();
        if (sideAnchor != null) beckoned = false;
        posture = Posture.Standing;
        wantSit = wantCloser = wantJump = false;
        spinLeft = 0;
        Gait = Gait.Idle;
        Playback = 1f;
    }

    /// <summary>Reappears next to the player, on whichever side has room.</summary>
    public void CatchUp(float distance)
    {
        var spot = playerGround;
        foreach (var s in new[] { side, -side })
        {
            var p = playerGround + new Vector3(-heading.Z, 0, heading.X) * (s * distance * 0.75f);
            if (Soaks(p) || !world.Ground(p, out var y) || MathF.Abs(y - playerGround.Y) > 1f || world.Blocked(playerGround, p with { Y = y })) continue;
            spot = p with { Y = y };
            break;
        }
        Reset(spot, Rotation, lastPlayer);
    }

    /// <summary>Somebody else is moving her. She goes along, and carries on from there once they let go.</summary>
    public void GoAlong(Vector3 at, float facing, Vector3 player, float dt)
    {
        var pace = dt > 0 ? Flat(at - Position).Length() / dt : 0f;
        Reset(at, facing, player);
        gaitFor += dt;
        led += (MathF.Min(pace, 9f) - led) * (1f - MathF.Exp(-8f * dt));
        Gait = led > (Gait == Gait.Run ? 3f : 3.8f) ? Gait.Run : led > 0.3f ? Gait.Walk : Gait.Idle;
        Playback = 1f;
    }
    private float led;

    /// <summary>The spot under a point, ignoring the smoothing applied to her height.</summary>
    private Vector3 Feet(Vector3 p) => !falling && world.Ground(p, out var y) && MathF.Abs(y - p.Y) < 1f ? p with { Y = y } : p;

    public void FacePlayer() { facing = askedToFace = true; faceDelay = 0.2f; }

    /// <summary>Turns to you and keeps looking at you, getting up for it if she has to.</summary>
    public void LookAtMe()
    {
        // From a chair she can't turn without getting up, and she's comfortable.
        if (InChair) return;
        Relax();
        if (Seated) StartPosture(Posture.GettingUp);
        FacePlayer();
    }

    public void Update(Vector3 player, bool airborne, float distance, float dt, bool stay = false)
    {
        if (dt <= 0) return;
        dt = MathF.Min(dt, 0.1f);
        ObservePlayer(player, airborne, dt);
        Remember(dt);

        if (Vector3.Distance(player, Position) > TooFar && !stay || Position.Y < player.Y - 60f && !stay)
        {
            CatchUp(distance);
            return;
        }

        usualDistance = distance;
        toldToStay = stay;
        if (leap != null)
        {
            // Once she's off the ground, nothing else gets to push, stop or turn her until she lands.
            Fly(dt);
            PickAnimation(dt);
            return;
        }
        if (seat is { Now: not Seat.Step.Walking })
        {
            UseSeat(dt);
            PickAnimation(dt);
            return;
        }
        if (shuffle != null && Standing)
        {
            DoShuffle(dt);
            if (shuffle == null) PickAnimation(dt);
            return;
        }
        if (visit is { SteppingIn: true } && Standing)
        {
            StepIn(dt);
            PickAnimation(dt);
            return;
        }
        if ((Frozen || Committed) && Standing)
        {
            // Stops first if she was still on her way somewhere.
            moving = turning = facing = askedToFace = false;
            speed = turnRate = 0;
            stuckTime = 0;
            stuckFrom = Position;
            direct = false;
            if (Frozen && visit != null) EndVisit();
            StopParking();
            if (Frozen) Swivel(dt);
            PickAnimation(dt);
            return;
        }
        UpdatePosture(dt);
        PlanWayBack();
        if (seat != null && Standing && !WalkToSeat())
        {
            LeaveSeat();
            CantReach = true;
        }
        if (visit != null && seat == null) GoVisit(dt);
        if (outing != null && stay) EndOuting();
        if (outing != null && visit == null && seat == null) Roam(dt);
        var visiting = visit != null || outing != null;
        if (visiting) stay = false;
        if (seat == null && !visiting) ConsiderParking(stay, dt);
        // Whether she can see you is out of date by the time she sets off again.
        if (stay || seat != null || visiting) { direct = false; recheck = 0; }
        var goal = stay || (seat != null || visiting) && !parking ? Position : parking ? ParkGoal() : ChooseGoal(distance, dt);
        var toGoal = Flat(goal - Position);
        var remaining = toGoal.Length() + (Mode == "trail" ? TrailLength() : parkVia.Count > 0 ? ViaLength() : 0f);

        DecideToMove(remaining, distance, stay, dt);
        if (moving && !parking) parked = false;
        if (moving && !Standing)
        {
            // Up first, then off she goes. Following you ends the sitting; moving to another spot to sit doesn't.
            if (!parking) wantSit = false;
            if (posture is Posture.Sitting or Posture.SittingDown) StartPosture(Posture.GettingUp);
            moving = false;
        }
        Steer(toGoal, remaining, dt);
        DoTricks(dt);
        FollowGround(dt);
        if (falling) { PickAnimation(dt); return; }
        if (Standing) KeepClear(dt);
        if (!moving && speed < 0.1f && !falling && landing <= 0 && Standing && spinLeft <= 0 && (!visiting || visit == null && askedToFace))
        {
            if (Toward is { } them && !askedToFace) TurnTowards(them, dt); else LookAtPlayer(dt);
        }
        else if (visit == null) { turning = false; turnRate = 0; }
        CheckStuck(distance, dt);
        PickAnimation(dt);
    }

    private void ObservePlayer(Vector3 player, bool airborne, float dt)
    {
        var delta = Flat(player - lastPlayer);
        if (delta.Length() > 10f) { trail.Clear(); delta = Vector3.Zero; }
        lastPlayer = player;
        playerVelocity += (delta / dt - playerVelocity) * MathF.Min(1f, dt * 8f);

        if (!airborne) playerGround = player;
        else playerGround = player with { Y = world.Ground(player, out var y) && player.Y - y < 3f ? y : playerGround.Y };

        if (playerVelocity.Length() > 0.6f)
        {
            // Smoothed, so a quick wiggle doesn't send her running around you.
            var h = heading + Vector3.Normalize(playerVelocity) * MathF.Min(1f, dt * 4f);
            if (h.Length() > 0.05f) heading = Vector3.Normalize(h);
            stillTime = 0;
        }
        else stillTime += dt;

        // How high you can jump, as seen.
        if (!airborne) jumpFrom = null;
        else
        {
            jumpFrom ??= player.Y;
            hop = Math.Clamp(player.Y - jumpFrom.Value, hop, 1.6f);
        }

        if (airborne) return;
        // Flying, swimming and the like leave no path anyone could walk.
        if (!world.Ground(player, out var under) || player.Y - under > 0.7f) { offPath = true; return; }
        var last = trail.Count > 0 ? trail[^1] : Position;
        if (offPath || trail.Count > 0 && player.Y - last.Y > hop + 0.3f)
        {
            offPath = false;
            if (Vector3.Distance(player, last) > 2.5f)
            {
                // Your path has a hole in it she can't cross, so she has to find another way.
                trail.Clear();
                wantRoute = true;
            }
        }
        if (Vector3.Distance(player, trail.Count > 0 ? trail[^1] : Position) > CrumbSpacing)
            trail.Add(player);
        if (trail.Count > 400) trail.RemoveAt(0);
    }

    /// <summary>Beside the player if she can get there in a straight line, otherwise along the trail.</summary>
    private Vector3 ChooseGoal(float distance, float dt)
    {
        sideCooldown -= dt;
        if (!moving) side = Vector3.Dot(Flat(Position - playerGround), Right) >= 0 ? 1f : -1f;

        // Checking the way is the costly part, so it runs about 12 times a second.
        if ((recheck -= dt) <= 0 || falling)
        {
            recheck = 0.08f;
            direct = !falling && Clear(Feet(Position), playerGround) && FindSlot(distance);
        }
        if (direct)
        {
            var slot = Slot(slotSide, distance);
            if (world.Ground(slot, out var y)) slot.Y = y;
            // Only the newest crumb matters now: it's in plain sight from here.
            if (trail.Count > 1) trail.RemoveRange(0, trail.Count - 1);
            route = null;
            Mode = "beside";
            return slot;
        }

        Mode = "trail";
        if (route is { IsCompleted: true })
        {
            if (route.IsCompletedSuccessfully && route.Result is { Count: > 0 } points)
            {
                trail.Clear();
                trail.AddRange(points);
            }
            route = null;
        }

        while (trail.Count > 0 && Flat(trail[0] - Position).Length() < 0.3f && MathF.Abs(trail[0].Y - Position.Y) < 0.4f)
            trail.RemoveAt(0);
        // Cut ahead to the next crumb when it's safely in view, which rounds off the path.
        while (trail.Count > 1 && !falling && Flat(trail[1] - Position).Length() < 3f
               && Clear(Feet(Position), trail[1]))
            trail.RemoveAt(0);
        return trail.Count > 0 ? trail[0] : playerGround;
    }

    private Vector3 Right => new(-heading.Z, 0, heading.X);

    private Vector3 Slot(float s, float distance)
        => playerGround + Right * (s * distance * 0.75f) - heading * (distance * (s == 0 ? 0.9f : Behind));

    /// <summary>How far behind you she walks when she's at your side, as a part of the distance. Below zero is ahead of you.</summary>
    public float Behind { get; set; } = 0.35f;

    private bool FindSlot(float distance)
    {
        foreach (var s in sideCooldown > 0 ? new[] { side, 0f } : new[] { side, -side, 0f })
        {
            var slot = Slot(s, distance);
            if (Soaks(slot) || !world.Ground(slot, out var y) || MathF.Abs(y - playerGround.Y) > 1f) continue;
            slot.Y = y;
            if (!Clear(playerGround, slot) || !Clear(Feet(Position), slot)) continue;
            if (s != 0 && s != side) { side = s; sideCooldown = 1.5f; }
            slotSide = s;
            return true;
        }
        return false;
    }

    /// <summary>
    /// When beckoned, she comes to stand at your shoulder, facing the same way, on whichever side is free.
    /// The beckon itself turns you towards her, so she waits for you to turn away again and hold still.
    /// </summary>
    private void ConsiderParking(bool stay, float dt)
    {
        parkCooldown -= dt;
        if (PlayerFacing is not { } look) return;

        // How long you've held the same spot and direction.
        if (MathF.Abs(WrapAngle(look - steadyLook)) > 0.12f || Flat(playerGround - steadySpot).Length() > 0.15f)
        {
            steadyLook = look;
            steadySpot = playerGround;
            steady = 0;
        }
        else steady += dt;

        if (!beckoned) return;
        // Running over from far away takes as long as it takes.
        if (Flat(playerGround - Position).Length() < 12f) beckonAge += dt;
        var walkedOff = sideAnchor is { } anchor ? Flat(playerGround - anchor).Length() > 3.5f : beckonAge > (waitForTurn ? 45f : 20f);
        if (stay || walkedOff)
        {
            // Told to wait: she stops where she is, still facing the way she was.
            var kept = parked && stay;
            Relax();
            parked = kept;
            return;
        }

        // You changed your mind while she was on her way: wait for you to settle again.
        beckonNote = parking ? "walking" : falling ? "falling" : Busy ? "busy" : parkCooldown > 0 ? "retrying" : wantCloser ? "path blocked" : "waiting for you to settle";
        if (steady == 0 && parking) StopParking();
        if (parking) return;
        // Once she's sitting she doesn't shuffle around with every turn you make.
        if (sideAnchor != null && !Standing) return;

        var toHer = Flat(Position - playerGround);
        var away = toHer.Length();
        var lookingAtHer = away > 0.3f && MathF.Abs(WrapAngle(MathF.Atan2(toHer.X, toHer.Z) - look)) < 0.6f;
        if (lookingAtHer && (waitForTurn || sideAnchor != null))
        {
            // Turn to look at her while she's beside you and she looks back.
            if (parked) { parked = false; facing = true; faceDelay = 0.4f + random.NextSingle() * 0.7f; }
            // Still facing her after a moment? Then she comes anyway, and shifts over if you turn later.
            if (sideAnchor != null || steady < 3f) return;
        }
        if (steady < (waitForTurn || sideAnchor != null ? 1f : 0.35f) || falling || Busy || !Standing && !wantSit || parkCooldown > 0) return;

        var ahead = new Vector3(MathF.Sin(look), 0, MathF.Cos(look));
        var right = new Vector3(-ahead.Z, 0, ahead.X);
        var near = Vector3.Dot(toHer, right) >= 0 ? 1f : -1f;
        var outward = away > 0.3f ? toHer / away : -ahead;
        // Already standing somewhere good, and you haven't moved or turned since.
        if (parked && MathF.Abs(WrapAngle(look - parkFacing)) < 0.12f && sideAnchor is { } was && Flat(playerGround - was).Length() < 0.3f && (squeezed || !Taken(Position, Touching))) return;

        (Vector3 At, float Dislike)[] wanted = spot switch
        {
            Spot.Left => [(-right * Shoulder, 0)],
            Spot.Right => [(right * Shoulder, 0)],
            // Right in front, and closer still if somebody's standing there.
            Spot.Front => wantSit ? [(ahead * 0.7f, 0), (ahead * 0.5f, 0.15f)] : [(ahead * 0.95f, 0), (ahead * 0.6f, 0.15f)],
            Spot.Behind => [(-ahead, 0)],
            Spot.Closer => [(outward * 0.85f, 0)],
            Spot.Back => [(outward * (usualDistance + 0.4f), 0)],
            _ => [(right * near * Shoulder, 0), (-right * near * Shoulder, 0.4f)],
        };
        const float room = Touching;
        var near1 = spot == Spot.Front ? 0.2f : 0.35f;
        if (Flat(playerGround + wanted[0].At - Position).Length() < near1 && !Taken(Position, room))
        {
            // Already in the right place, so at most she turns.
            parkFacing = look;
            Arrive();
            return;
        }

        var fits = false;
        var far = away > 12f || MathF.Abs(playerGround.Y - Position.Y) > 1.3f;
        var from = Feet(Position);
        // Squeezed in between people rather than off to where nobody is. The nearest gap to the exact spot will do.
        var spots = wanted.SelectMany(w => Nearby.Select(n => (At: Turned(w.At, n.Turn) * n.Out, Dislike: w.Dislike + n.Dislike)))
            .Select(o => (Slot: Beside(playerGround, o.At, false) ?? Beside(playerGround, o.At, true), o.Dislike)).Where(o => o.Slot != null)
            .Select(o => (Slot: o.Slot!.Value, Dislike: o.Dislike + (Crowded(o.Slot.Value, playerGround) ?? 99f) + MathF.Max(0f, playerGround.Y - o.Slot.Value.Y - 0.5f))).Where(o => o.Dislike < 90f).OrderBy(o => o.Dislike).ToList();
        var looked = 0;
        foreach (var option in spots)
        {
            var slot = option.Slot;
            fits = true;
            if (far) break;
            if (Flat(slot - Position).Length() < near1 && !Taken(Position, room))
            {
                parkFacing = look;
                Arrive();
                return;
            }
            // Working out a way round is slow, so only for the best spot, and not every frame.
            // Not to be reached? Then maybe the next best is, on the other side of whatever it is.
            if (!FindWay(from, slot, ahead, right, out var way) && !FindWayRound(from, slot, out way) && !PastPeople(from, slot, out way)) { if (looking) return; if (++looked >= 3) break; continue; }

            squeezed = false;
            parkSlot = slot;
            parkVia.Clear();
            parkVia.AddRange(way);
            parkFacing = look;
            parked = wantCloser = false;
            parking = moving = true;
            sideAnchor = playerGround;
            facing = turning = false;
            return;
        }

        if (fits)
        {
            // Told to sit or kneel and still no way there after a while: then right here, rather than just standing around.
            if (wantSit && !far && away < 3f && beckonAge > 4f)
            {
                Relax();
                FacePlayer();
                return;
            }
            // There's room, she just can't get to it from here: come closer first.
            wantCloser = true;
            parkCooldown = far ? 0.3f : 1f;
            return;
        }
        // Near enough already, and nothing better to be had: this is it then, without a fuss.
        if (away < 3.5f && !far && ++tries >= 2)
        {
            Relax();
            FacePlayer();
            return;
        }
        parkCooldown = 1.5f;
        // Keeps trying for a bit, in case someone's just passing, then says so.
        if (sideAnchor != null || (far || away >= 3.5f) && ++tries < 4 || tries < 4) return;
        NoRoom = true;
        GaveUp++;
        Relax();
    }

    // Small shifts from the ideal spot: turned around you, further out, and how much worse that is.
    private static readonly (float Turn, float Out, float Dislike)[] Nearby =
        (from turn in new[] { 0f, 0.45f, -0.45f, 0.9f, -0.9f, 1.35f, -1.35f }
         from away in new[] { 1f, 0.75f, 1.4f, 1.9f }
         select (turn, away, MathF.Abs(turn) * 1.2f + MathF.Abs(away - 1f) * 1.6f)).ToArray();

    // Nearer to someone than this and she'd be standing in them.
    private const float Touching = 0.26f;

    /// <summary>
    /// How much people make a spot worse. Close to somebody is only a little worse, since friends don't mind. Behind somebody, seen from the one
    /// she's going to, is a lot worse: that's not next to them any more. Null if she'd be on top of somebody.
    /// </summary>
    private float? Crowded(Vector3 spot, Vector3 whose)
    {
        var worse = 0f;
        foreach (var o in Others)
        {
            if (MathF.Abs(o.Y - spot.Y) > 1.5f || Flat(o - whose).Length() < 0.3f) continue;
            var away = Flat(o - spot).Length();
            if (away < Touching) return null;
            if (away < 0.6f) worse += (0.6f - away) * 0.9f;
            if (Flat(o - whose).Length() < Flat(spot - whose).Length() && Passes(whose, spot, o, 0.3f)) worse += 2.5f;
        }
        return worse;
    }

    /// <summary>A spot next to someone, or null if there's no floor there or a wall in between.</summary>
    /// <param name="loose">Somewhere lower counts as well, like the bottom of a tub when they're sitting on its bench or its edge.</param>
    private Vector3? Beside(Vector3 whose, Vector3 offset, bool loose)
    {
        var spot = whose + offset;
        if (!world.Ground(spot, out var y) || y - whose.Y > 0.6f || whose.Y - y > (loose ? 1.3f : 0.6f)) return null;
        spot.Y = y;
        return (loose ? !world.Blocked(whose, spot, 0.5f) : Clear(whose, spot)) ? spot : null;
    }

    private static Vector3 Turned(Vector3 v, float angle)
    {
        var (sin, cos) = MathF.SinCos(angle);
        return new Vector3(v.X * cos + v.Z * sin, 0, v.Z * cos - v.X * sin);
    }

    /// <summary>With people packed all around there's no way that doesn't brush past someone. Then she just does, like anyone would.</summary>
    private bool PastPeople(Vector3 from, Vector3 slot, out List<Vector3> way)
    {
        way = [];
        if (looking || Others.Count == 0) return false;
        pushing = true;
        try { return Open(from, slot) || FindWayRound(from, slot, out way); }
        finally { pushing = false; }
    }
    private bool pushing;

    /// <summary>Straight there, or round you rather than through you.</summary>
    private bool FindWay(Vector3 from, Vector3 slot, Vector3 ahead, Vector3 right, out List<Vector3> way)
    {
        way = [];
        if (PassesDeadEnd(from, slot)) return false;
        if (!PassesThroughPlayer(from, slot) && !PassesThroughOthers(from, slot)) return Clear(from, slot);
        Vector3? via = null;
        var best = float.MaxValue;
        foreach (var side in new[] { -ahead, right, -right, ahead })
        {
            var p = playerGround + side * 0.95f;
            if (!world.Ground(p, out var y)) continue;
            p.Y = y;
            var length = Flat(p - from).Length() + Flat(slot - p).Length();
            if (length >= best || Taken(p) || PassesThroughPlayer(from, p) || PassesThroughPlayer(p, slot)
                || PassesThroughOthers(from, p) || PassesThroughOthers(p, slot) || !Clear(from, p) || !Clear(p, slot)) continue;
            best = length;
            via = p;
        }
        if (via is not { } found) return false;
        way.Add(found);
        return true;
    }

    /// <summary>Feels out a way round furniture, walls and people, in half-metre steps.</summary>
    private bool FindWayRound(Vector3 from, Vector3 slot, out List<Vector3> way, int most = 260)
    {
        way = [];
        looking = false;
        var search = lookups.FirstOrDefault(s => s.Pushing == pushing && Flat(s.From - from).Length() < 0.25f && MathF.Abs(s.From.Y - from.Y) < 0.5f && Vector3.Distance(s.Slot, slot) < 0.12f && (s.Most >= most || s.Done && s.Found));
        if (search is { Done: true, Found: true })
        {
            // People move. If it's shut by now, it's looked for again.
            var on = from;
            foreach (var p in search.Way.Append(slot)) { if (!Open(on, p)) { lookups.Remove(search); search = null; break; } on = p; }
            if (search != null) { way = [.. search.Way]; return true; }
        }
        if (search is { Done: true }) return false;
        if (search == null) lookups.Add(search = new Lookup(from, slot, most, pushing));
        // A bit in every frame. All at once the game would stand still for it.
        while (!search.Done && steps > 0) { steps--; Look(search); }
        if (!search.Done) { looking = true; return false; }
        way = [.. search.Way];
        return search.Found;
    }

    /// <summary>A way round that's being looked for, or was a moment ago.</summary>
    private sealed class Lookup
    {
        public readonly Vector3 From, Slot;
        public readonly int Most;
        public readonly bool Pushing;
        public readonly Dictionary<(int, int), Vector3> Ground;
        public readonly Dictionary<(int, int), float> Cost = new() { [(0, 0)] = 0 };
        public readonly Dictionary<(int, int), (int, int)> Before = [];
        public readonly HashSet<(int, int)> Seen = [];
        public readonly PriorityQueue<(int X, int Z), float> Next = new();
        public readonly List<Vector3> Way = [];
        public bool Done, Found;
        public float Age;

        public Lookup(Vector3 from, Vector3 slot, int most, bool pushing)
        {
            (From, Slot, Most, Pushing) = (from, slot, most, pushing);
            Ground = new() { [(0, 0)] = from };
            Next.Enqueue((0, 0), 0);
        }
    }

    // How far a search gets in one frame.
    private const int StepsInAFrame = 40;
    private readonly List<Lookup> lookups = [];
    private int steps = StepsInAFrame;
    // The last search isn't over yet, so "no way" only means "not yet".
    private bool looking;

    // Where she ran into something that wasn't to be seen beforehand. She goes round that for a while.
    private readonly List<(Vector3 At, float Left)> dead = [];

    private void Remember(float dt)
    {
        steps = StepsInAFrame;
        for (var i = lookups.Count - 1; i >= 0; i--) if ((lookups[i].Age += dt) > (lookups[i].Done ? 3f : 6f)) lookups.RemoveAt(i);
        for (var i = dead.Count - 1; i >= 0; i--) { dead[i] = (dead[i].At, dead[i].Left - dt); if (dead[i].Left <= 0) dead.RemoveAt(i); }
    }

    private void RanInto(Vector3 towards)
    {
        var way = Flat(towards - Position);
        if (way.Length() < 0.05f) return;
        dead.Add((Position + Vector3.Normalize(way) * 0.4f, 60f));
        if (dead.Count > 24) dead.RemoveAt(0);
        lookups.Clear();
    }

    private bool PassesDeadEnd(Vector3 a, Vector3 b)
    {
        foreach (var (at, _) in dead)
            // She's right next to it herself, so stepping away has to be fine.
            if (MathF.Abs(at.Y - a.Y) < 1.5f && Flat(at - b).Length() < Flat(at - a).Length() + Flat(b - a).Length() - 0.05f && Passes(a, b, at, 0.3f)) return true;
        return false;
    }

    private void Look(Lookup s)
    {
        const float size = 0.5f;
        var (from, slot) = (s.From, s.Slot);
        Vector3 At((int X, int Z) c) => from + new Vector3(c.X * size, 0, c.Z * size);
        if (s.Seen.Count >= s.Most || !s.Next.TryDequeue(out var c, out _)) { s.Done = true; return; }
        if (!s.Seen.Add(c)) return;
        var here = s.Ground[c];
        if (Flat(slot - here).Length() < 0.8f && Open(here, slot))
        {
            var points = new List<Vector3> { slot };
            for (var at = c; at != (0, 0); at = s.Before[at]) points.Add(s.Ground[at]);
            points.Reverse();
            // Keep only the corners.
            var on = from;
            for (var i = 0; i < points.Count - 1;)
            {
                var next = points.Count - 1;
                while (next > i && !Open(on, points[next])) next--;
                if (next == points.Count - 1) break;
                s.Way.Add(on = points[next]);
                i = next + 1;
            }
            s.Done = s.Found = true;
            return;
        }
        for (var x = -1; x <= 1; x++)
        for (var z = -1; z <= 1; z++)
        {
            var n = (X: c.X + x, Z: c.Z + z);
            if (x == 0 && z == 0 || s.Seen.Contains(n) || Flat(At(n) - playerGround).Length() > 14f && Flat(At(n) - from).Length() > 14f) continue;
            var total = s.Cost[c] + size * (x != 0 && z != 0 ? 1.414f : 1f);
            if (s.Cost.TryGetValue(n, out var old) && old <= total) continue;
            var p = At(n) with { Y = here.Y };
            if (!world.Ground(p, out var y)) continue;
            p.Y = y;
            if (!Open(here, p)) continue;
            s.Ground[n] = p;
            s.Cost[n] = total;
            s.Before[n] = c;
            s.Next.Enqueue(n, total + Flat(slot - p).Length());
        }
    }

    private bool Open(Vector3 a, Vector3 b) => !PassesDeadEnd(a, b) && !PassesThroughPlayer(a, b) && !PassesThroughOthers(a, b) && Clear(a, b);

    /// <summary>At your side she faces the way you do. Anywhere else she faces you, and that's that.</summary>
    private void Arrive()
    {
        wantCloser = false;
        if (seat != null) { seat.Now = Seat.Step.Turning; seat.Time = 0; return; }
        if (visit != null) { visit.Arrived = true; return; }
        if (outing != null) { outing.Pause = random.NextSingle() < 0.25f ? 0.1f : (outing.Jog ? 1f : 2.5f) + random.NextSingle() * (outing.Jog ? 3f : 7f); return; }
        if (spot is Spot.Beside or Spot.Left or Spot.Right or Spot.Behind)
        {
            parked = true;
            sideAnchor ??= playerGround;
            return;
        }
        beckoned = parked = false;
        sideAnchor = null;
        FacePlayer();
    }

    private void StopParking()
    {
        if (parking) moving = false;
        parking = false;
        parkVia.Clear();
    }

    private Vector3 ParkGoal()
    {
        Mode = "park";
        while (parkVia.Count > 0)
        {
            if (Flat(parkVia[0] - Position).Length() > 0.3f) return parkVia[0];
            parkVia.RemoveAt(0);
        }
        return parkSlot;
    }

    private bool Taken(Vector3 spot, float room = 0.65f)
    {
        foreach (var o in Others)
            if (Flat(o - spot).Length() < room && MathF.Abs(o.Y - spot.Y) < 1.5f) return true;
        return false;
    }

    /// <summary>When she's right up against you, or meant to be, she may squeeze past closer than usual. Never straight through.</summary>
    private bool PassesThroughPlayer(Vector3 from, Vector3 to)
        => Passes(from, to, playerGround, MathF.Max(0.2f, MathF.Min(0.55f, MathF.Min(Flat(from - playerGround).Length(), Flat(to - playerGround).Length()) - 0.06f)));

    private bool PassesThroughOthers(Vector3 from, Vector3 to)
    {
        if (pushing) return false;
        foreach (var o in Others)
            // If she's already squeezed in next to someone, she's allowed to step away.
            if (Flat(o - from).Length() > 0.3f && MathF.Abs(o.Y - from.Y) < 1.5f && Passes(from, to, o, 0.3f)) return true;
        return false;
    }

    private static bool Passes(Vector3 from, Vector3 to, Vector3 who, float room)
    {
        var line = Flat(to - from);
        var length = line.LengthSquared();
        if (length < 0.01f) return false;
        var t = Math.Clamp(Vector3.Dot(Flat(who - from), line) / length, 0f, 1f);
        return Flat(from + line * t - who).Length() < room;
    }

    private float ViaLength()
    {
        var total = Flat(parkSlot - parkVia[^1]).Length();
        for (var i = 1; i < parkVia.Count; i++) total += Flat(parkVia[i] - parkVia[i - 1]).Length();
        return total;
    }

    private float TrailLength()
    {
        var total = 0f;
        for (var i = 1; i < trail.Count; i++) total += Vector3.Distance(trail[i - 1], trail[i]);
        return total;
    }

    /// <summary>
    /// Can she simply walk there? Follows the ground in short steps, so a ledge, drop or fence
    /// anywhere along the way counts, not just what a straight line happens to touch.
    /// </summary>
    private bool Clear(Vector3 from, Vector3 to)
    {
        var length = Flat(to - from).Length();
        if (length < 0.05f) return MathF.Abs(to.Y - from.Y) < StepHeight;
        if (length > 25f) return false;
        var steps = Math.Max(1, (int)MathF.Ceiling(length / 0.5f));
        var limit = MathF.Max(StepHeight, length / steps * 1.1f);
        var at = from;
        for (var i = 1; i <= steps; i++)
        {
            var next = Vector3.Lerp(from, to, i / (float)steps) with { Y = at.Y };
            if (!world.Ground(next, out var g) || MathF.Abs(g - at.Y) > limit) return false;
            next.Y = g;
            if (world.Blocked(at, next)) return false;
            at = next;
        }
        // Ending up under or over the target means there's a ledge in between.
        return MathF.Abs(at.Y - to.Y) < StepHeight;
    }

    /// <summary>Keeps her shoulders out of walls she's standing or walking next to.</summary>
    private void KeepClear(float dt)
    {
        const float body = 0.32f;
        var push = Vector3.Zero;
        var from = Position + new Vector3(0, 0.7f, 0);
        for (var i = 0; i < 8; i++)
        {
            var a = i * MathF.Tau / 8f;
            var dir = new Vector3(MathF.Sin(a), 0, MathF.Cos(a));
            if (world.Hit(from, dir, body, out var d)) push -= dir * (body - d);
        }
        var size = push.Length();
        if (size < 0.01f) return;
        // Eased out over a moment. All at once, it looks like she's being shoved.
        push = push / size * MathF.Min(size * (1f - MathF.Exp(-10f * dt)) + 0.05f * dt, 1.6f * dt);
        if (!world.Hit(from, Vector3.Normalize(push), push.Length() + 0.1f, out _)) Position += push;
    }

    private void DecideToMove(float remaining, float distance, bool stay, float dt)
    {
        var toPlayer = Flat(playerGround - Position).Length();
        var playerSpeed = playerVelocity.Length();
        // Put somewhere exactly: she stays there as long as you do.
        if (placedFor is { } at && Flat(playerGround - at).Length() > 2f) placedFor = null;
        if (stay || placedFor != null && !parking || (seat != null || visit != null || outing != null) && !parking) { moving = false; return; }

        // You're standing on something higher or lower than her: that's worth following you for.
        levelTime = MathF.Abs(playerGround.Y - Position.Y) > 0.6f && !falling && (!direct || MathF.Abs(playerGround.Y - Position.Y) > 1.5f)
            ? levelTime + dt : 0f;
        var otherLevel = levelTime > 0.35f;

        if (parking)
        {
            moving = true;
            // Close enough, if something solid keeps her from the exact spot.
            var against = blockedTime > 0.15f && remaining < 0.4f;
            if (parkVia.Count == 0 && (remaining < 0.05f || against))
            {
                squeezed = against;
                parkFails = 0;
                parking = moving = false;
                speed = MathF.Min(speed, 0.3f);
                Arrive();
                faceDelay = 0.1f + random.NextSingle() * 0.3f;
            }
            return;
        }

        // You're walking up to her: stand still and let you. Being beside or behind you doesn't count.
        var toHer = Flat(Position - playerGround);
        approached = playerSpeed > 0.4f && toPlayer < distance + 2.5f && !otherLevel && MathF.Abs(playerGround.Y - Position.Y) < 0.8f
                     && (toPlayer < 0.3f || Vector3.Dot(playerVelocity / playerSpeed, toHer / toPlayer) > 0.6f);
        if (approached)
        {
            moving = false;
            if (!facing) { facing = true; faceDelay = 0.2f + random.NextSingle() * 0.3f; }
            reaction = 0.15f;
            return;
        }

        if (moving)
        {
            // Settle anywhere comfortable near you instead of on an exact spot.
            var near = playerSpeed < 0.4f && speed < 2.2f && toPlayer > 0.9f && toPlayer < distance + 0.5f + restJitter
                       && !otherLevel && Mode == "beside";
            near |= playerSpeed < 0.4f && Mode == "trail" && toPlayer < 1.4f && MathF.Abs(playerGround.Y - Position.Y) < 0.6f;
            if (near || playerSpeed < 0.4f && remaining < 0.2f)
            {
                moving = false;
                facing = true;
                faceDelay = 0.6f + random.NextSingle();
            }
            return;
        }

        // Finishes her little fidget first, unless you're really leaving.
        if (Committed || Busy && toPlayer < distance + 3f && !otherLevel) return;
        // Only distance sets her off, so moving around close to her doesn't.
        var away = otherLevel || beckoned && wantCloser && toPlayer > 1.6f || toPlayer > distance + 0.7f + restJitter * 0.5f;
        if (!away) { reaction = 0.2f + random.NextSingle() * 0.35f; return; }
        reaction -= dt;
        if (reaction > 0) return;
        moving = true;
        facing = false;
        restJitter = random.NextSingle() * 0.8f;
    }

    private void Steer(Vector3 toGoal, float remaining, float dt)
    {
        // Going somewhere of her own, your pace doesn't matter.
        var playerSpeed = visit != null || seat != null || outing != null ? 0f : playerVelocity.Length();
        var want = wantSpeed = 0f;
        var direction = toGoal;
        if (moving && toGoal.Length() > 0.01f)
        {
            // A bit ahead of her spot next to you: she eases off until you've caught up. Turning back for it while keeping
            // up with you would cancel out, and have her waver from side to side.
            if (Mode == "beside" && !parking && playerSpeed > 0.6f)
            {
                var way = playerVelocity / playerSpeed;
                var lag = Vector3.Dot(toGoal, way);
                if (lag is < 0f and > -3f)
                {
                    direction = toGoal - way * lag;
                    // Sideways she still has to get there.
                    remaining = MathF.Max(0f, 0.4f + direction.Length() * 0.3f + lag);
                }
            }
            // Match the player's pace, plus a bit to close the gap; ease off when arriving.
            want = playerSpeed > 0.6f
                ? playerSpeed + Math.Clamp((remaining - 0.4f) * 1.3f, -playerSpeed * 0.6f, 4f)
                // Hurries a bit when she's a long way off.
                : MathF.Min(RunSpeed + Math.Clamp((remaining - 12f) * 0.2f, 0f, 2f), MathF.Sqrt(2f * 3.5f * remaining));
            want = Math.Clamp(want, 0.8f, MathF.Max(9f, playerSpeed * 1.4f));
            if (outing is { Jog: false }) want = MathF.Min(want, 2.3f);
            // Told to only walk: never faster than that, however far behind she gets. If you walk too, just enough to keep up.
            if (WalkOnly) want = MathF.Min(want, playerSpeed is > 0.6f and < 2.9f && remaining > 0.4f ? 3f : WalkSpeed);
            wantSpeed = want;
            // When keeping pace beside the player, look ahead rather than at her own feet.
            if (Mode == "beside") direction += playerVelocity * 0.45f;
        }

        if (want > 0 && direction.Length() > 0.05f)
        {
            direction = AroundWalls(direction, toGoal.Length(), dt);
            var off = WrapAngle(MathF.Atan2(direction.X, direction.Z) - Rotation);
            // Quick pivots when slow, wider curves at speed.
            var rate = speed < 1.5f ? 9f : 6.5f;
            Rotation = WrapAngle(Rotation + Math.Clamp(off * (1f - MathF.Exp(-rate * dt)), -9f * dt, 9f * dt));
            want *= MathF.Max(0.15f, MathF.Cos(MathF.Min(MathF.Abs(off), MathF.PI / 2f)));
        }

        var change = want > speed ? 8f : 9f;
        speed += Math.Clamp(want - speed, -change * dt, change * dt);
        if (speed < 0.02f) { speed = 0; blockedTime = 0; return; }

        var step = MathF.Min(speed * dt, moving && playerSpeed < 0.6f ? MathF.Max(0.001f, remaining) : float.MaxValue);
        var ahead = new Vector3(MathF.Sin(Rotation), 0, MathF.Cos(Rotation));
        var straight = toGoal.Length() > 0.05f ? Vector3.Normalize(toGoal) : ahead;
        // Up against something she slides along it, towards where she's going, a bit slower the more it's in the way.
        var bend = WrapAngle(MathF.Atan2(straight.X, straight.Z) - Rotation) >= 0 ? 1f : -1f;
        var cliff = moving && (TooSteep(Feet(Position), straight) || TooSteep(Feet(Position), ahead));
        foreach (var angle in moving ? Slides : AheadOnly)
        {
            var dir = angle == Straight ? straight : angle == 0 ? ahead : new Vector3(MathF.Sin(Rotation + bend * angle), 0, MathF.Cos(Rotation + bend * angle));
            // Only ever nearer to where she's going, or she'd slide off in the wrong direction.
            // Not on a cliff either: that's not a wall to get past, and going up it at an angle would be cheating.
            if (angle is not (0 or Straight) && (cliff || Vector3.Dot(dir, straight) < 0.1f)) continue;
            // The further sideways, the slower: at a run it would look like she's being thrown aside.
            var turnTo = MathF.Abs(WrapAngle(MathF.Atan2(dir.X, dir.Z) - Rotation));
            var next = Position + dir * step * MathF.Max(0.3f, MathF.Cos(turnTo));
            var probe = Position + dir * (step + 0.3f);
            var here = Feet(Position);
            var there = Feet(probe);
            // Stepping off an edge: look straight ahead, not down through the edge itself.
            if (there.Y < here.Y - StepHeight) there.Y = here.Y;
            if (world.Blocked(here, there) || moving && TooSteep(here, dir)) continue;
            // Don't wander off an edge unless you went that way too.
            if (!falling && Mode == "beside" && (!world.Ground(probe, out var g) || g < Position.Y - 0.8f)) continue;
            Position = next;
            blockedTime = 0;
            if (turnTo > 0.5f) speed = MathF.Max(MathF.Min(speed, 2.4f), speed - 20f * dt);
            return;
        }
        // Squeezes through a tight gap you went through, as long as there's nothing dead ahead.
        if (moving && !falling && Mode == "trail" && blockedTime > 0.12f
            && !world.Hit(Feet(Position) + new Vector3(0, 0.6f, 0), straight, step + 0.35f, out _)
            && !world.Hit(Feet(Position) + new Vector3(0, 1.2f, 0), straight, step + 0.35f, out _))
        {
            Position += straight * MathF.Min(step, 2f * dt);
            speed = MathF.Min(speed, 2f);
            return;
        }
        if (falling) return;
        speed = MathF.Min(speed, 0.8f);
        blockedTime += dt;
        if (!moving) speed = 0;
    }

    private const float Straight = 9f;
    private static readonly float[] Slides = [0f, 0.3f, -0.3f, 0.6f, -0.6f, 0.9f, -0.9f, 1.2f, Straight], AheadOnly = [0f];
    private float leaning, leanFor, lean, wantSpeed, gaitFor;

    /// <summary>
    /// Sees a corner or a crate coming and curves past it, rather than walking up against it first.
    /// Keeps to the side it picked for a moment, so she doesn't waver between the two.
    /// </summary>
    private Vector3 AroundWalls(Vector3 direction, float far, float dt)
    {
        leanFor -= dt;
        // Never further than where she's going: that can be right up against something.
        var reach = MathF.Min(Math.Clamp(speed * 0.22f, 0.45f, 1.1f), far);
        if (falling || reach < 0.3f) { leaning = lean = 0; return direction; }
        var here = Feet(Position);
        var to = MathF.Atan2(direction.X, direction.Z);
        bool Free(float angle)
        {
            var there = Feet(Position + new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle)) * reach);
            // Something to step or jump onto isn't in the way.
            if (MathF.Abs(there.Y - here.Y) > StepHeight) there.Y = here.Y;
            return !world.Blocked(here, there);
        }
        var wanted = 0f;
        if (Free(to) || TooSteep(here, direction / direction.Length())) { if (leanFor <= 0) leaning = 0; }
        else
        {
            var first = leaning != 0 ? leaning : WrapAngle(Rotation - to) >= 0 ? 1f : -1f;
            foreach (var way in leanFor > 0 ? new[] { first } : new[] { first, -first })
            {
                foreach (var turn in new[] { 0.35f, 0.7f, 1.05f, 1.4f })
                    if (Free(to + way * turn)) { wanted = way * turn; break; }
                if (wanted == 0) continue;
                if (way != leaning) { leaning = way; leanFor = 0.6f; }
                break;
            }
        }
        // Eases into it and out of it again, so it's one curve and not a zigzag.
        lean += Math.Clamp(wanted - lean, -5f * dt, 5f * dt);
        return new Vector3(MathF.Sin(to + lean), 0, MathF.Cos(to + lean)) * direction.Length();
    }

    /// <summary>One jump or drop, worked out in full before she leaves the ground.</summary>
    private sealed record Leap(Vector3 From, Vector3 To, float Rise, float Time, float Delay, bool Jumped)
    {
        public float Age;
    }

    private void TakeOff(Vector3 to, float height)
    {
        var rise = MathF.Sqrt(2f * Gravity * height);
        var time = (rise + MathF.Sqrt(MathF.Max(0f, rise * rise - 2f * Gravity * (to.Y - Position.Y)))) / Gravity;
        // Going up onto something: mostly up first, then across, so she clears the edge.
        var delay = 1f + Math.Clamp(to.Y - Position.Y, 0f, 1.2f) * 0.6f;
        leap = new Leap(Position, to, rise, time, delay, height > 0);
        falling = true;
        blockedTime = stuckTime = 0;
        turning = false;
    }

    private void Fly(float dt)
    {
        var l = leap!;
        l.Age = MathF.Min(l.Age + dt, l.Time);
        var across = Flat(l.To - l.From);
        var at = l.From + across * MathF.Pow(l.Age / l.Time, l.Delay);
        at.Y = l.From.Y + l.Rise * l.Age - 0.5f * Gravity * l.Age * l.Age;
        Position = at;
        if (across.Length() > 0.3f)
        {
            var off = WrapAngle(MathF.Atan2(across.X, across.Z) - Rotation);
            Rotation = WrapAngle(Rotation + off * (1f - MathF.Exp(-12f * dt)));
        }
        if (l.Age < l.Time) return;

        Position = l.To;
        leap = null;
        falling = false;
        speed = moving ? MathF.Min(across.Length() / l.Time, RunSpeed) : 0f;
        // Landing on the spot gets its own animation. On the move she keeps her stride.
        landing = l.Jumped || l.From.Y - l.To.Y > 0.8f ? 0.45f : 0f;
        stuckFrom = Position;
        // Forget the part of your path she just jumped past.
        for (var i = trail.Count - 1; i > 0; i--)
        {
            if (Flat(trail[i] - Position).Length() > 6f || !Clear(Position, trail[i])) continue;
            trail.RemoveRange(0, i);
            break;
        }
    }

    /// <summary>The same landing spot, shifted if you're standing on it.</summary>
    private Vector3 NextToYou(Vector3 to)
    {
        if (Flat(to - playerGround).Length() >= 0.75f) return to;
        var way = Flat(to - Position);
        way = way.Length() > 0.05f ? Vector3.Normalize(way) : new Vector3(MathF.Sin(Rotation), 0, MathF.Cos(Rotation));
        var right = new Vector3(-way.Z, 0, way.X);
        foreach (var shift in new[] { right, -right, -way * 0.8f, way })
        {
            var spot = playerGround + shift * 0.95f;
            if (Soaks(spot) || !world.Ground(spot, out var y) || MathF.Abs(y - to.Y) > 0.3f || Taken(spot)) continue;
            spot.Y = y;
            if (Clear(playerGround, spot)) return spot;
        }
        return to;
    }

    private void FollowGround(float dt)
    {
        if (moving && Mode == "trail" && trail.Count > 0)
        {
            var to = trail[0];
            var up = to.Y - Position.Y;
            var gap = Flat(to - Position).Length();
            // Jump up when your path climbs onto something too tall to step on.
            if (up > StepHeight && up < hop && gap < 3.5f && (blockedTime > 0 || gap < 0.8f) && CanLand(to))
            {
                TakeOff(NextToYou(to), MathF.Min(up + 0.4f, hop + 0.2f));
                return;
            }
            // Hop a low fence if you did, landing just past it.
            if (blockedTime > 0 && gap is > 0.5f and < 5f && MathF.Abs(up) < StepHeight && !world.Blocked(Feet(Position), to, 0.6f))
            {
                var over = Flat(to - Position) / gap;
                for (var d = 1.5f; d < gap; d += 0.3f)
                {
                    var spot = Position + over * d;
                    if (!world.Ground(spot, out var y) || MathF.Abs(y - to.Y) > 0.3f || !Clear(spot with { Y = y }, to)) continue;
                    to = spot with { Y = y };
                    break;
                }
                TakeOff(to, hop);
                return;
            }
        }

        if (!world.Ground(Position, out var ground))
        {
            // Nothing loaded under her this far from you: goes by the height of the path instead.
            if (moving && Mode == "trail" && trail.Count > 0 && Flat(playerGround - Position).Length() > 40f) Position = Position with { Y = Position.Y + (trail[0].Y - Position.Y) * (1f - MathF.Exp(-4f * dt)) };
            return;
        }
        if (ground < Position.Y - StepHeight) { StepOff(ground); return; }
        // Glide over single steps so stairs don't jolt her.
        Position = Position with { Y = Position.Y + (ground - Position.Y) * (1f - MathF.Exp(-16f * dt)) };
    }

    /// <summary>She's walked over an edge: carry on forward and down to a spot that's free, and not on top of you.</summary>
    private void StepOff(float below)
    {
        var ahead = new Vector3(MathF.Sin(Rotation), 0, MathF.Cos(Rotation));
        var usual = MathF.Max(0.5f, speed * MathF.Sqrt(2f * MathF.Max(0.1f, Position.Y - below) / Gravity));
        var land = Position with { Y = below };
        foreach (var scale in new[] { 1f, 1.35f, 0.65f, 1.7f, 0.4f })
        {
            var spot = Position + ahead * usual * scale;
            if (!world.Ground(spot, out var y) || y > Position.Y - StepHeight || world.Blocked(Position, spot)) continue;
            spot.Y = y;
            if (world.Blocked(spot - ahead * 0.35f, spot + ahead * 0.35f)) continue;
            var onYou = Flat(spot - playerGround).Length() < 0.8f && MathF.Abs(y - playerGround.Y) < 1f;
            if (onYou && scale != 0.4f) continue;
            land = spot;
            break;
        }
        TakeOff(land, 0f);
    }

    /// <summary>
    /// Turns on the spot the way a player does with A and D: steady speed, feet stepping.
    /// Small angles are left alone, since people don't square up to each other perfectly.
    /// </summary>
    private void LookAtPlayer(float dt)
    {
        var to = Flat(playerGround - Position);
        if (to.Length() < (askedToFace ? 0.15f : 0.4f) && !parked) { facing = turning = askedToFace = false; turnRate = 0; return; }
        // At your shoulder she looks where you look, except while she's reacting to you.
        if (askedToFace || Busy) refaceDelay = 1f;
        else refaceDelay -= dt;
        var sameWay = parked && !askedToFace && refaceDelay <= 0;
        var off = WrapAngle((sameWay ? parkFacing : MathF.Atan2(to.X, to.Z)) - Rotation);
        if (sameWay && !turning && !facing && MathF.Abs(off) > 0.12f) { facing = true; faceDelay = MathF.Max(faceDelay, 0.15f); }
        if (parked && !sameWay && !askedToFace && !turning) return;

        if (!turning)
        {
            turnRate = 0;
            if (Busy && !askedToFace) return;
            // If you settle somewhere off to her side, she turns to you after a moment.
            if (!parked && !facing && stillTime > 0.8f && MathF.Abs(off) > 1f) { facing = true; faceDelay = 0.4f + random.NextSingle() * 0.8f; }
            if (!facing || !approached && !askedToFace && stillTime < 0.3f || (faceDelay -= dt) > 0) return;
            if (MathF.Abs(off) < (sameWay ? 0.1f : askedToFace ? 0.15f : 0.75f)) { facing = askedToFace = false; return; }
            turning = true;
            turnEnd = sameWay ? 0.04f : 0.04f + random.NextSingle() * 0.15f;
        }

        var want = MathF.CopySign(MathF.Min(TurnSpeed, MathF.Sqrt(2f * 10f * MathF.Abs(off))), off);
        turnRate += Math.Clamp(want - turnRate, -16f * dt, 16f * dt);
        Rotation = WrapAngle(Rotation + turnRate * dt);
        if (MathF.Abs(off) < turnEnd) { turning = facing = askedToFace = false; turnRate = 0; }
    }

    private void CheckStuck(float distance, float dt)
    {
        routeCooldown -= dt;
        if (!moving) { stuckTime = 0; stuckFrom = Position; return; }
        // Only starts counting once she's really getting nowhere, wherever she was before she set off.
        if (Vector3.Distance(Position, stuckFrom) > (parking ? 0.15f : 0.5f)) { stuckTime = 0; stuckFrom = Position; return; }
        stuckTime += dt;
        if (parking && stuckTime > 1.2f)
        {
            // Something's in the way after all. She won't try that again for a while, and looks for another way.
            RanInto(parkVia.Count > 0 ? parkVia[0] : parkSlot);
            parking = moving = false;
            parkVia.Clear();
            stuckTime = 0;
            stuckFrom = Position;
            if (seat is { Tries: < 2 }) { seat.Tries++; return; }
            if (visit is { Tries: < 2 }) { visit.Tries++; return; }
            parkCooldown = 0.6f;
            GaveUp++;
            // No room to get any nearer: this will do, rather than bumping into things over and over.
            if (seat == null && visit == null && outing == null && ++parkFails >= 2 && Flat(playerGround - Position).Length() < 2.5f)
            {
                Relax();
                FacePlayer();
                return;
            }
            if (seat != null) { LeaveSeat(); CantReach = true; }
            if (visit != null) visit.Arrived = true;
            if (outing != null) outing.Pause = 0.8f;
            return;
        }

        if ((blockedTime > 0.25f || stuckTime > 0.8f) && routeCooldown <= 0 && route == null)
        {
            routeCooldown = 1.5f;
            route = world.Route(Position, playerGround);
        }
        // No help from there? She feels her own way round, to the next bit of your path or straight to you.
        if (stuckTime > 1.2f && route == null && (noProgress += dt) > 0.5f && Mode == "trail" && !falling)
        {
            noProgress = -1.5f;
            // Never aims for your exact spot, since you're standing on it.
            var at = trail.FindIndex(c => Flat(c - Position).Length() is > 1.5f and < 12f && Flat(c - playerGround).Length() > 0.8f);
            // Too far to feel her way there in one go: then a good bit of it.
            var next = at >= 0 ? trail[at] : Flat(playerGround - Position).Length() > 14f ? Position + Vector3.Normalize(Flat((trail.Count > 0 && Flat(trail[0] - Position).Length() > 1.5f ? trail[0] : playerGround) - Position)) * 9f : playerGround + Vector3.Normalize(Flat(Position - playerGround) + new Vector3(0.001f, 0, 0)) * 1f;
            var there = Flat(next - Position).Length() < 20f && world.Ground(next, out var y0) ? y0 : float.NaN;
            if (!float.IsNaN(there) && there is var y && FindWayRound(Feet(Position), next with { Y = y }, out var way, 800))
            {
                if (at >= 0) trail.RemoveRange(0, at + 1); else trail.Clear();
                trail.InsertRange(0, [.. way, next with { Y = y }]);
                stuckFrom = Position;
                stuckTime = blockedTime = 0;
                return;
            }
            // Goes on looking right in the next frame.
            if (looking) noProgress = 0.5f;
        }
        // The very last resort, after trying everything for a good while. With you far off nobody sees her do it, so it doesn't have to be that long.
        if (stuckTime > (Flat(playerGround - Position).Length() > 18f ? 5f : 15f) && Vector3.Distance(Position, playerGround) > distance)
            CatchUp(distance);
    }

    private void PickAnimation(float dt)
    {
        if (falling)
        {
            // A jump is one motion all the way down. Small drops don't interrupt her walk.
            if (leap is { Jumped: true }) Gait = Gait.Jump;
            else if (leap is { Age: > 0.2f }) Gait = Gait.Fall;
            if (Gait is Gait.Jump or Gait.Fall) Playback = 1f;
            return;
        }
        landing -= dt;
        if (landing > 0 && Standing && !turning && spinLeft <= 0 && !moving && speed < 1.2f) { Gait = Gait.Land; Playback = 1f; return; }
        landing = 0;
        if (!Standing)
        {
            Gait = posture switch { Posture.SittingDown => Gait.SitDown, Posture.Sitting => Gait.Sit, _ => Gait.GetUp };
            Playback = 1f;
            return;
        }
        if (spinLeft > 0) { Gait = Gait.TurnLeft; Playback = 1.4f; return; }
        if (turning)
        {
            Gait = turnRate >= 0 ? Gait.TurnLeft : Gait.TurnRight;
            Playback = Math.Clamp(MathF.Abs(turnRate) / TurnSpeed, 0.7f, 1f);
            return;
        }
        // Straight into a run and straight out of it, without a few steps of walking in between,
        // and never back and forth between the two just because she's going at a pace in the middle.
        gaitFor += dt;
        var was = Gait;
        // Pushing against something without getting anywhere: she stands there, instead of walking on the spot.
        if (blockedTime > 0.35f) Gait = Gait.Idle;
        else if (speed < 0.25f || !moving && (was == Gait.Run && speed < 1.2f || was == Gait.Idle) || was == Gait.Idle && gaitFor < 0.2f && speed < 1.4f) Gait = Gait.Idle;
        else if (was == Gait.Run) Gait = moving && speed < 3f && wantSpeed < 3f && gaitFor > 0.4f && (WalkOnly || playerVelocity.Length() > 0.6f) ? Gait.Walk : Gait.Run;
        else if (was == Gait.Walk) Gait = moving && speed > 3.6f && gaitFor > 0.3f ? Gait.Run : Gait.Walk;
        else Gait = moving && wantSpeed > 4.2f || speed > 3.6f ? Gait.Run : Gait.Walk;
        if (Gait != was) gaitFor = 0;
        Playback = Gait switch
        {
            Gait.Walk => Math.Clamp(speed / 2.4f, 0.65f, 1.4f),
            Gait.Run => Math.Clamp(speed / RunSpeed, 0.75f, 1.35f),
            _ => 1f,
        };
    }

    private static Vector3 Flat(Vector3 v) => v with { Y = 0 };

    public static float WrapAngle(float a)
    {
        a = (a + MathF.PI) % MathF.Tau;
        return a < 0 ? a + MathF.PI : a - MathF.PI;
    }
}
