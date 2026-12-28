using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>
/// Units on foot push past each other. The client does this by itself for every unit that it shows (obj_AI_Base::UpdateMovement), so the server must
/// follow the same rules or the two disagree about places. Taken from the client: Actor_Common::Update, CollectActorNeighbors and HandleActorCollision,
/// with the numbers of Data/Cfg/NSEAI.cfg. Finding a new way when stuck was the work of the 2009 server and is not in the client: that part is ours.
/// </summary>
internal sealed partial class World
{
    // NSEAI.cfg
    private const float MinSpeedRatioBeforeStuck = .25f, ExtraSeparationSpeed = 50, StuckDelay = .2f, TimeBetweenRepaths = .25f;
    // HandleActorCollision
    private const float Slim = .8f, Tiny = 1e-5f, HeadOn = .707f, Shove = 5.1f, MaxPush = 95;
    private static readonly float[] RepathWaits = [1, 1, 2, 2, 3, 3, 3, 4, 4, 4, 10, 20]; // times TimeBetweenRepaths

    private const float HeldUpAfter = .5f, MinionHeldUpAfter = 1, SlipsFor = .5f, Narrow = .6f;

    private readonly List<Unit> _colliders = [], _avoided = [];
    /// <summary>Whether the last way that was looked for goes around those who stand, all the way.</summary>
    private bool _isWayOpen;

    private bool TakesRoom(Unit unit) => unit.Kind is UnitKind.Hero or UnitKind.Minion or UnitKind.Monster && !unit.IsDead && unit.ThrowSpeed <= 0 && !unit.LetsThrough && !Spells.IsGhosted(unit);

    /// <summary>
    /// The place of a new minion: the open ground closest to its barracks, or beside it where nobody stands. Two of the blue barracks are within the place of their nexus
    /// (352.8, by the rule of the client), and a unit that is pushed on closed ground cannot move; and when a base is under attack the ranged minions fight from the very point
    /// where they were made. The search is ours. In its favour: the client has a flag that lets an object be made on ground that is taken
    /// (OBJFLAG_IgnoreCollisionOnPlacement), so the game looked for free ground otherwise; whether it did so for lane minions is unknown.
    /// </summary>
    private Vector2 FreePlaceBeside(Unit unit)
    {
        var start = _grid.Nearest(unit.Position);
        var standing = _units.Where(u => u != unit && u.Path.Count == 0 && TakesRoom(u) && Vector2.Distance(u.Position, start) < 700).ToArray();
        bool IsFree(Vector2 place) => !standing.Any(u => Vector2.Distance(u.Position, place) < u.Radius + unit.Radius);
        if (IsFree(start)) return start;
        for (var distance = 2 * unit.Radius; distance <= 500; distance += unit.Radius)
            for (var i = 0; i < 12; i++)
            {
                var (y, x) = MathF.SinCos(MathF.Tau * i / 12);
                var place = start + new Vector2(x, y) * distance;
                if (IsFree(place) && _grid.CanWalkStraight(start, place)) return place;
            }
        return start;
    }

    /// <summary>One step on foot among the others.</summary>
    private void Walk(Unit unit)
    {
        var step = unit.Speed * Step;
        if (step <= 0) { unit.Motion = Vector2.Zero; return; }
        if (!TakesRoom(unit)) { unit.Move(Step); (unit.FreeSince, unit.Repaths) = (Time, 0); return; }

        // AssembleWaypointList: points within this step are passed.
        var left = step;
        var way = unit.Path[0] - unit.Position;
        var distance = way.Length();
        while (distance <= left)
        {
            if (unit.Path.Count == 1) { unit.Position = unit.Path[0]; unit.Path.Clear(); unit.Motion = Vector2.Zero; return; }
            unit.Path.RemoveAt(0);
            left -= distance;
            way = unit.Path[0] - unit.Position;
            distance = way.Length();
        }
        unit.Motion = way * (left / distance);

        CollectNeighbors(unit);
        bool collided = false, slow = false, blocked = false;
        for (var i = 0; i < 3; i++)
        {
            collided = _colliders.Count > 0;
            if (collided && i == 0) Bumped(unit);
            if (collided) PushAside(unit, step, ref slow, ref blocked);
            else { if (_avoided.Count > 0) Avoid(unit); break; }
            if (blocked) break;
        }

        // The way must get shorter, else the unit waits.
        var next = unit.Position + unit.Motion;
        var advances = !blocked && Vector2.Distance(next, unit.Path[0]) < distance;
        // Ours: who has waited long enough also takes the step aside. Between two others that push it sideways it never moved again, with open ground beside it.
        // Lane minions wait longer, for those they fight among move on by themselves; three champions around a large one held it for good. One with a target waits its turn.
        var getsOut = unit.Birth is null || unit.Target is null;
        if (advances || getsOut && !blocked && Time - unit.FreeSince > (unit.Birth is null ? HeldUpAfter : MinionHeldUpAfter)) unit.Position = next;
        if (getsOut && IsKeptOnTheSpot(unit)) { WalkAround(unit); if (unit.Birth is null) StepsOut(unit); return; }
        if (advances && !slow) { (unit.FreeSince, unit.Repaths) = (Time, 0); return; }

        // Somebody already stands at the end of the way: near enough.
        if (IsAsNearAsItGets(unit, unit.Destination) || GivesUpClose(unit))
        {
            unit.Path.Clear();
            unit.Motion = Vector2.Zero;
            if (unit is { Order: HeroOrder.AttackMove, Target: null }) unit.Order = HeroOrder.Stand; // or it set out for the same place again at each thought
            _events.Moved(unit);
            return;
        }
        var wait = RepathWaits[Math.Min(unit.Repaths, RepathWaits.Length - 1)] * TimeBetweenRepaths;
        if (Time - unit.FreeSince <= wait + StuckDelay || Time < unit.NextRepath) return;
        unit.Repaths++;
        unit.NextRepath = Time + wait;
        WalkAround(unit);
        if (unit.Repaths > 1) WayIsBlocked(unit); // another way was tried already
    }

    /// <summary>
    /// Ours: who bounces off somebody makes a full step each time, some of them forward, and never counted as stuck. So the way really made is looked at as well:
    /// less than a quarter of its speed (the ratio of the beta) for half a second, and it looks for another way.
    /// </summary>
    private bool IsKeptOnTheSpot(Unit unit)
    {
        var since = Time - unit.Milestone.At;
        if (since < HeldUpAfter) return false;
        var isKept = since < 2 * HeldUpAfter && Vector2.Distance(unit.Position, unit.Milestone.Place) < MinSpeedRatioBeforeStuck * unit.Speed * since;
        unit.Milestone = (unit.Position, Time);
        return isKept;
    }

    /// <summary>
    /// Ours: the ways are made of cells, and one that starts between units and a wall can begin with a few steps to the middle of a cell. A champion that is pushed off those steps
    /// each time stood there until it died, with the way out open. It was kept on the spot for half a second already, so it makes them at once.
    /// And the ways pass by those who stand a little closer than where the push begins (touch, in CollectNeighbors, is 12 to 20 wider). Beside a wall there is no other room, and it was
    /// pushed into the wall or back at every step. So for a moment it follows its way past those who stand, but only when that way is open: who is surrounded stays so.
    /// </summary>
    private void StepsOut(Unit unit)
    {
        if (_isWayOpen) unit.SlipsUntil = Time + SlipsFor;
        if (unit.Path.Count < 2 || Vector2.Distance(unit.Path[0], unit.Position) >= _grid.CellWidth || !_grid.CanWalkStraight(unit.Position, unit.Path[0])) return;
        unit.Position = unit.Path[0];
        unit.Path.RemoveAt(0);
    }

    /// <summary>
    /// Ours: a champion on its way to a place, not to a target, stops when others keep it from the last steps and another way did not help either.
    /// Without this, two champions sent to the same place pushed each other there until the next order, since neither had arrived.
    /// </summary>
    private bool GivesUpClose(Unit unit) => unit is { Kind: UnitKind.Hero, Target: null, Repaths: > 0 } && Time - unit.FreeSince > HeldUpAfter
        && Vector2.Distance(unit.Destination, unit.Position) < unit.Radius + 50;

    /// <summary>Close to a place where somebody else stands.</summary>
    private bool IsAsNearAsItGets(Unit unit, Vector2 place) => Vector2.Distance(place, unit.Position) < unit.Radius + 50 && _units.Exists(u => u != unit && u.Path.Count == 0 && TakesRoom(u)
        && Vector2.Distance(u.Position, place) < u.Radius + Math.Max(10, unit.Radius - _grid.CellWidth / 2));

    /// <summary>CollectActorNeighbors: who is in the way, and who will be soon.</summary>
    private void CollectNeighbors(Unit unit)
    {
        _colliders.Clear();
        _avoided.Clear();
        var next = unit.Position + unit.Motion;
        foreach (var other in _units)
        {
            if (other == unit || !TakesRoom(other) || Time < unit.SlipsUntil && other.Path.Count == 0) continue;
            var distance = Vector2.DistanceSquared(other.Position, next);
            float mine = Slim * unit.Radius, theirs = Slim * other.Radius, soon = other.Radius + 1.8f * unit.Radius;
            var touch = mine + theirs + Math.Clamp(Math.Min(mine, theirs) / 4, 12, 20);
            if (distance < touch * touch) _colliders.Add(other);
            else if (distance < soon * soon && (Math.Abs(unit.Motion.X - other.Motion.X) > Tiny || Math.Abs(unit.Motion.Y - other.Motion.Y) > Tiny)) _avoided.Add(other);
        }
    }

    /// <summary>The middle of a group, and how far it reaches.</summary>
    private static (Vector2 Center, float Reach) Group(List<Unit> units)
    {
        var center = Vector2.Zero;
        foreach (var unit in units) center += unit.Position / units.Count;
        return (center, units.Max(u => Vector2.Distance(u.Position, center) + Slim * u.Radius));
    }

    private static Vector2 Unit1(Vector2 v, Vector2 otherwise) => v.LengthSquared() > Tiny ? Vector2.Normalize(v) : otherwise;
    /// <summary>The side to pass on: away from what lies there.</summary>
    private static float SideAwayFrom(Vector2 side, Vector2 what) => Vector2.Dot(side, what) > 0 ? -1 : 1;

    /// <summary>HandleActorCollision, when units touch: changes the motion of this step.</summary>
    private void PushAside(Unit unit, float step, ref bool slow, ref bool blocked)
    {
        var before = unit.Motion.LengthSquared();
        var ahead = Unit1(unit.Motion, Vector2.Zero);
        var (center, reach) = Group(_colliders);
        var mine = Slim * unit.Radius;
        var room = mine + reach + Math.Clamp(Math.Min(mine, reach) / 4, 12, 20);
        var toCenter = center - unit.Position;
        var fromNext = toCenter - unit.Motion;
        var toward = Unit1(fromNext, ahead);
        var overlap = Math.Max(0, room - fromNext.Length());
        var side = new Vector2(-ahead.Y, ahead.X);
        var heading = Vector2.Dot(ahead, toward);
        var motion = unit.Motion;
        if (Math.Abs(heading) > Tiny)
        {
            var push = Math.Min(Math.Max(overlap / Math.Abs(heading), .01f), room);
            if (heading <= 0) motion += ahead * push;                                                             // walking away already
            else if (heading >= HeadOn) motion += side * (overlap * Shove * SideAwayFrom(side, toCenter));        // straight at them: step aside
            else motion += (ahead - 2 * heading * toward) * (Shove * push);                                       // bounce off
        }
        else if (Math.Abs(Vector2.Dot(side, toward)) is > Tiny and var across)
            motion += side * (Math.Min(Math.Max(overlap / across, .01f), room) * Shove * SideAwayFrom(side, toCenter));
        else motion -= toward * (Shove * overlap);

        if (motion.LengthSquared() <= MathF.Pow(step * MinSpeedRatioBeforeStuck, 2))
        {
            slow = true;
            var times = (Time - unit.FreeSince) / TimeBetweenRepaths + 1;
            motion -= Unit1(toCenter, Vector2.Zero) * Math.Min(Math.Min(times * times * ExtraSeparationSpeed * Step, step * 1.5f), MaxPush);
        }
        if (Math.Abs(motion.X) > Tiny || Math.Abs(motion.Y) > Tiny)
        {
            motion = KeepSpeed(motion, before, .75f, .375f);
            if (!_grid.IsOpen(unit.Position + motion)) { blocked = true; slow = false; motion = Vector2.Zero; }
        }
        unit.Motion = motion;
    }

    /// <summary>HandleActorCollision, when nobody touches yet: a small turn in time.</summary>
    private void Avoid(Unit unit)
    {
        var before = unit.Motion.LengthSquared();
        var ahead = Unit1(unit.Motion, Vector2.Zero);
        var (center, reach) = Group(_avoided);
        var toCenter = center - unit.Position;
        if (Vector2.Dot(ahead, toCenter) < 0) return;
        var theirs = Vector2.Zero;
        foreach (var other in _avoided) theirs += other.Motion / _avoided.Count;
        var room = reach + 1.8f * unit.Radius + Math.Clamp(Math.Min(Slim * unit.Radius, reach) / 4, 12, 15);
        var fromNext = toCenter - unit.Motion;
        var toward = Unit1(fromNext, ahead);
        var overlap = Math.Max(0, room - fromNext.Length());
        var along = Unit1(theirs.LengthSquared() > Tiny ? theirs : toCenter, Vector2.Zero);
        var side = new Vector2(-ahead.Y, ahead.X);
        // The same way and not faster than they are: nothing to do.
        var turn = Vector2.Dot(ahead, along) <= HeadOn ? SideAwayFrom(side, toCenter) : before > theirs.LengthSquared() ? SideAwayFrom(side, along) : 0;
        var push = Math.Min(Math.Max(overlap / Math.Max(Math.Abs(Vector2.Dot(side, toward)), Tiny), .01f), .4f * MathF.Sqrt(before));
        unit.Motion = KeepSpeed(unit.Motion + side * (turn * push), before, .25f, .125f);
    }

    /// <summary>A push must not make a unit much slower or faster: beyond the tolerance, its squared speed is brought within the limit.</summary>
    private static Vector2 KeepSpeed(Vector2 motion, float before, float tolerance, float limit)
    {
        var after = motion.LengthSquared();
        if (after <= Tiny || Math.Abs(after - before) <= tolerance * before) return motion;
        return motion * MathF.Sqrt(Math.Clamp(after, (1 - limit) * before, (1 + limit) * before) / after);
    }

    /// <summary>MaxPathDistanceBeforeStopCheckingBeforeUnits of the client.</summary>
    private const float LooksForUnits = 1500;

    /// <summary>
    /// The way of a unit to a place, around those who stand. The search of the beta is still in its client (TestNavGrid::TryPushToHeap, HasStuckActor, IsStruckTest): for every unit
    /// that is not ghosted, a cell under somebody who stands is closed, except on the way out from beside them; further than 1500 from the start nobody is looked at.
    /// Without this a champion sent through a row of minions bounced off them on the spot, and never came past.
    /// </summary>
    private Vector2[] WayTo(Unit unit, Vector2 to, bool isStuck = false)
    {
        var way = _grid.FindPath(unit.Position, to);
        _isWayOpen = true;
        if (way.Count < 2 || !TakesRoom(unit) || StandingNear(unit, LooksForUnits, isStuck ? 1 : Slim, isStuck) is not { Length: > 0 } standing) return [.. way.Skip(1)];
        // The part that is looked at, then the rest as it was.
        var (index, left) = (1, LooksForUnits);
        while (Vector2.Distance(way[index - 1], way[index]) is var part && part < left && index + 1 < way.Count) (index, left) = (index + 1, left - part);
        var isWhole = index == way.Count - 1 && Vector2.Distance(way[index - 1], way[index]) <= left;
        var until = isWhole ? way[index] : way[index - 1] + Vector2.Normalize(way[index] - way[index - 1]) * left;
        var around = _grid.FindPath(unit.Position, until, standing);
        bool Arrives() => Vector2.Distance(around[^1], until) < 2 * _grid.CellWidth;
        // Nowhere to go at that width. The narrow one is ours: past a minion beside a wall the cells leave no way, but the client pushes a champion through.
        if (isStuck && Vector2.Distance(around[^1], unit.Position) < _grid.CellWidth) around = _grid.FindPath(unit.Position, until, StandingNear(unit, LooksForUnits));
        if (isStuck && !Arrives() && _grid.FindPath(unit.Position, until, StandingNear(unit, LooksForUnits, Narrow)) is var narrow && Vector2.Distance(narrow[^1], until) < 2 * _grid.CellWidth) around = narrow;
        _isWayOpen = Arrives();
        return [.. around.Skip(1), .. way.Skip(isWhole ? index + 1 : index)];
    }

    /// <param name="heldUpToo">Also those that want to walk and cannot (the beta counts them, Actor_Common::IsStuck). Two champions who met beside a wall waited for each other
    /// for good: neither stood, so neither went around the other.</param>
    private (Vector2 Place, float Radius)[] StandingNear(Unit unit, float within = 500, float width = Slim, bool heldUpToo = false) => [.. _units.Where(u => u != unit
        && (u.Path.Count == 0 || heldUpToo && Time - u.FreeSince > HeldUpAfter) && TakesRoom(u) && Vector2.Distance(u.Position, unit.Position) < within)
        .Select(u => (u.Position, width * (u.Radius + unit.Radius)))];

    /// <summary>Another way to the same place, around those who stand still nearby. Our own rule.</summary>
    private void WalkAround(Unit unit)
    {
        if (unit.Birth is null)
        {
            // At their full width: the gap it is stuck in would be chosen again.
            unit.Follow(WayTo(unit, unit.Destination, isStuck: true));
            _events.Moved(unit);
            return;
        }
        // Those held up count too for one on its way: minions that met on the lane, some of them coming back from a chase, waited for each other.
        var standing = StandingNear(unit, heldUpToo: unit.Target is null);
        // The points close by may lie under somebody, or in the middle of a crowd that turns around them and lets nobody touch them:
        // the first one further on counts, also when nobody stands.
        var index = unit.Path.FindIndex(p => Vector2.Distance(p, unit.Position) > 300);
        if (index < 0) index = unit.Path.Count - 1;
        Vector2[] rest = [.. unit.Path.Skip(index + 1)];
        unit.Follow([.. _grid.FindPath(unit.Position, unit.Path[index], standing).Skip(1), .. rest]);
        _events.Moved(unit);
    }
}
