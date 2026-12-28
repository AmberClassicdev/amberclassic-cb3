using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>What the world reports. GameServer turns each of these into packets.</summary>
internal interface IWorldEvents
{
    void MinionSpawned(Unit minion);
    /// <summary>How many seconds pass between what we tell the player of this champion and the answer to it.</summary>
    float DelayOf(Unit champion);
    void Seen(Unit unit, Team viewer);
    void Lost(Unit unit, Team viewer);
    void Moved(Unit unit);
    /// <summary>The unit stands somewhere else at once, without a way between.</summary>
    void Placed(Unit unit);
    void Attacked(Unit unit, Unit target);
    /// <summary>The attack was broken off before its blow: a new order, a spell, a stun, a target out of reach.</summary>
    void BlowDropped(Unit unit);
    void Damaged(Unit source, Unit target, float damage, HitResult result, bool isAttack);
    void Died(Unit unit, Unit killer, float seconds);
    void Summoned(Unit unit);
    /// <summary>What spells say: to every player who sees the unit, or to the player of the champion only.</summary>
    void Tell(Unit about, Packet packet);
    void TellOwner(Unit champion, Packet packet);
    void TellTeam(Team team, Packet packet);
    void Revived(Unit unit);
    void InhibitorChanged(Unit inhibitor, bool standing, float seconds);
    void GameEnded(Team winner);
}

/// <summary>The rules of the map: waves, targets, attacks and deaths. Runs on the network thread, in steps of 1/30 s.</summary>
internal sealed partial class World
{
    public const float Step = 1f / 30;
    private const uint FirstId = 0x40000001;
    /// <summary>ser_ClosenessLineOfSightThresholdTurret of Constants.var.</summary>
    private const float TurretCloseSight = 200;

    private readonly ClientData _data;
    private readonly IWorldEvents _events;
    private readonly NavGrid _grid;
    private readonly Dictionary<Lane, Vector2[]> _lanes;
    private readonly List<(float At, Action Do)> _later = [];
    private readonly List<Shot> _shots = [];
    private readonly List<Unit> _units = [];
    private readonly Barracks[] _barracks;
    private readonly CharacterData _deathTimes;
    private readonly Monsters _monsters;
    private float _nextWave, _nextSight, _nextRegen, _nextHaste;
    private int _wave;
    /// <summary>For the side that brought an inhibitor down: the growth step in which its minions are all paid as melee ones.</summary>
    private readonly Dictionary<Team, int> _paidAsMelee = [];
    private uint _nextId = FirstId;

    /// <summary>Where the minions of one team and lane come from, with the inhibitor that keeps it going.</summary>
    private sealed record Barracks(Team Team, Lane Lane, string Name, Vector2 Position, Unit Inhibitor)
    {
        /// <summary>How many times the inhibitor fell. Each time, the lane stays without minions longer.</summary>
        public int Falls { get; set; }
    }

    public World(ClientData data, IWorldEvents events, float firstWave, SpellLibrary? spells = null, int map = 1)
    {
        _data = data;
        _events = events;
        Spells = new Spells(this, data, spells ?? data.Library);
        _nextWave = firstWave;
        // The winter map (2) has a grid of its own. Its buildings, spawns, scripts, times and experience are those of map 1, so the rest is read there.
        _grid = new NavGrid(data.Read($"Map{map}.zip", $"LEVELS/Map{map}/AIPath.aimesh_ngrid"));
        _deathTimes = data.Table("Map1.zip", "LEVELS/Map1/DeathTimes.inibin");
        _lanes = Enum.GetValues<Lane>().ToDictionary(lane => lane, lane => SummonersRift.LanePoints(data, lane));
        foreach (var turret in SummonersRift.Turrets)
            Turrets.Add((turret, Add(new Unit(NewId(), UnitKind.Turret, turret.Team, data.SceneObject(1, turret.Name), turret.Character, data.Character(turret.Character))
            {
                MissileSpeed = data.MissileSpeed(turret.Character),
                Invulnerable = true,
            })));
        Unit Building(UnitKind kind, Team team, string name) => Add(new Unit(NameId(name), kind, team, data.SceneObject(1, name)) { Invulnerable = true });
        _barracks = [.. from team in SummonersRift.PlayerTeams from lane in Enum.GetValues<Lane>()
            let name = SummonersRift.BarracksOf(team, lane)
            select new Barracks(team, lane, name, data.SceneObject(1, name), Building(UnitKind.Inhibitor, team, SummonersRift.InhibitorOf(team, lane)))];
        foreach (var team in SummonersRift.PlayerTeams) Building(UnitKind.Nexus, team, SummonersRift.NexusOf(team));
        foreach (var unit in _units) _grid.PutBuilding(unit.Position, unit.Kind == UnitKind.Turret ? SummonersRift.TurretPlace : unit.Radius);
        Later(SummonersRift.TurretsOpenAfter, () => { foreach (var (turret, unit) in Turrets) if (turret.Position == 3) unit.Invulnerable = false; });
        Later(0, () => { foreach (var (_, unit) in Turrets) Spells.AddStructureOrMinion(unit); }); // once the champions are there: a turret counts them
        _monsters = new Monsters(this, data);
    }

    public List<(SummonersRift.Turret Turret, Unit Unit)> Turrets { get; } = [];
    public IReadOnlyList<Unit> Units => _units;
    public float Time { get; private set; }
    public bool Ended { get; private set; }

    /// <summary>The number of an object: the owner in the high byte, then a count.</summary>
    public uint NewId() => _nextId++;
    public Unit? Find(uint id) => _units.FirstOrDefault(u => u.Id == id);
    public void Later(float seconds, Action action) => _later.Add((Time + seconds, action));

    public void AddMonster(Unit monster) { Spells.AddMonster(monster); Add(monster); _events.MinionSpawned(monster); }

    private Unit Add(Unit unit) { _units.Add(unit); return unit; }

    /// <summary>The client numbers the objects of the map itself, from their names (CRC-32, high byte FF).</summary>
    private static uint NameId(string name)
    {
        var crc = uint.MaxValue;
        foreach (var c in name)
        {
            crc ^= (byte)c;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc | 0xFF000000;
    }

    private readonly Dictionary<Team, Vector2> _spawns = [];

    /// <summary>Asked for each champion at every step, so the file of the map is only read the first time.</summary>
    public Vector2 SpawnOf(Team team)
    {
        if (!_spawns.TryGetValue(team, out var place)) _spawns[team] = place = _grid.Nearest(_data.SceneObject(1, team == Team.Order ? "__Spawn_T1" : "__Spawn_T2"));
        return place;
    }

    public Unit AddHero(Team team, string champion)
    {
        var hero = Add(new Unit(NewId(), UnitKind.Hero, team, SpawnOf(team), champion, _data.Character(champion)) { MissileSpeed = _data.MissileSpeed(champion) });
        Spells.AddChampion(hero);
        return hero;
    }

    // Orders of the players

    public void MoveHero(Unit hero, Vector2 target, bool attacks = false)
    {
        if (hero.IsDead || !float.IsFinite(target.X) || !float.IsFinite(target.Y)) return;
        if (Spells.Refuses(hero)) return;
        Spells.Interrupt(hero);
        _postponed.Remove(hero);
        if (hero.ThrowSpeed > 0 || !Spells.MayMove(hero))
        {
            if (Spells.MayPostpone(hero)) _postponed[hero] = new(target, attacks, IsNew: true);
            return;
        }
        StopAttack(hero);
        hero.HoldsPosition = !attacks;
        // ORDER_ATTACKMOVE of Hero.lua: with an enemy close already it only turns to that one, and forgets the place it was sent to.
        if (attacks && HeroesActAlone && Spells.MayAttack(hero) && NearestFoe(hero, isAttackMove: true) is { } foe)
        {
            (hero.Order, hero.Target, hero.NextThought) = (HeroOrder.Stand, foe, 0);
            StandsBefore(hero, foe);
            return;
        }
        hero.Follow(WayTo(hero, target));
        (hero.Order, hero.Goal, hero.NextThought) = (attacks ? HeroOrder.AttackMove : HeroOrder.Move, hero.Destination, 0);
        _events.Moved(hero);
    }

    public void StopHero(Unit hero, bool holds = false)
    {
        _postponed.Remove(hero);
        if (hero.IsDead || hero.ThrowSpeed > 0) return;
        if (!hero.IsAway && Spells.Refuses(hero)) return;
        Spells.Interrupt(hero);
        StopAttack(hero);
        hero.Path.Clear();
        hero.Order = holds ? HeroOrder.Hold : HeroOrder.Stand;
        hero.HoldsPosition = true;
        _events.Moved(hero);
    }

    public void AttackWithHero(Unit hero, Unit target)
    {
        if (hero.IsDead || target.IsDead || target.Team == hero.Team || !target.IsSeenBy(hero.Team) || !Spells.MayBeTarget(target)) return;
        if (hero.Target == target) { _postponed.Remove(hero); hero.HoldsPosition = false; return; } // goes on, and an earlier click elsewhere no longer counts
        if (Spells.Refuses(hero)) return;
        Spells.Interrupt(hero);
        _postponed.Remove(hero);
        StopAttack(hero);
        hero.Target = target;
        hero.Order = HeroOrder.Attack;
        hero.HoldsPosition = false;
        hero.NextThought = 0;
        StandsBefore(hero, target);
    }

    /// <summary>The walk of an earlier order is over when the new target is within reach: a champion that could not strike again yet went on with it, away from its target.</summary>
    private void StandsBefore(Unit hero, Unit target)
    {
        if (hero.Path.Count == 0 || hero.ThrowSpeed > 0 || !InRange(hero, target, StrikingRange(hero, target))) return;
        hero.Path.Clear();
        _events.Moved(hero);
    }

    /// <summary>An order to walk that waits. IsNew: the player gave it while the champion could not obey; else it is the walk that a spell broke off.</summary>
    private sealed record Postponed(Vector2 To, bool Attacks, bool IsNew);

    /// <summary>
    /// The orders the champions could not carry out yet: the last one of each. The client has the class that held them on the server (IssueOrders): one saved order,
    /// with its command, place and object, that is pending, postponed or executed, and PostponeOrder, which postpones the last one even when it was executed already.
    /// What called it was in the server alone. So these are deduced: a click during the gesture of a spell, a stun or a throw counts once that is over,
    /// and a champion that casts on its way walks on afterwards.
    /// </summary>
    private readonly Dictionary<Unit, Postponed> _postponed = [];

    private void CarryOutPostponed()
    {
        if (_postponed.Count == 0) return;
        foreach (var (hero, order) in _postponed.ToArray())
            if (hero.IsDead) _postponed.Remove(hero);
            else if (hero.ThrowSpeed <= 0 && Spells.MayMove(hero)) MoveHero(hero, order.To, order.Attacks);
    }

    public void StopAttack(Unit unit)
    {
        unit.Target = null;
        DropBlow(unit);
    }

    private void DropBlow(Unit unit)
    {
        if (float.IsPositiveInfinity(unit.HitAt)) return;
        (unit.HitAt, unit.NextAttack) = (float.PositiveInfinity, 0); // the blow did not land, so it does not count
        _events.BlowDropped(unit);
    }

    /// <summary>
    /// A turret that loses its target to death waits the time of one attack before it begins the next. Seen in games of 16 September and 17 October 2009: seven changes of target
    /// after a death, 1.7 to 2.2 s from shot to shot, against 1 to 1.2 on the same target. No file of the beta says so.
    /// </summary>
    private void StartOver(Unit turret)
    {
        StopAttack(turret);
        turret.NextAttack = Time + turret.AttackDelay;
    }

    // One step

    public void Update()
    {
        if (Ended) return;
        Time += Step;
        for (var i = _later.Count - 1; i >= 0; i--)
            if (_later[i].At <= Time) { var action = _later[i].Do; _later.RemoveAt(i); action(); }
        if (Time >= _nextWave) SpawnWave();
        foreach (var unit in _units) unit.Before = unit.Position;
        foreach (var unit in _units) if (!unit.IsDead && unit.Path.Count > 0) MoveUnit(unit); else unit.Motion = Vector2.Zero;
        Spells.Update();
        CarryOutPostponed();
        foreach (var unit in _units.ToArray()) if (!unit.IsDead && unit.Kind is not (UnitKind.Inhibitor or UnitKind.Nexus)) Fight(unit);
        FlyShots();
        if (Time >= _nextRegen) { _nextRegen += 1; Regenerate(); }
        if (Time >= _nextHaste) { _nextHaste += .25f; HasteAroundSuperMinions(); }
        if (Time >= _nextSight) { _nextSight += .1f; UpdateSight(); }
        _units.RemoveAll(u => u is { IsDead: true, Kind: UnitKind.Minion or UnitKind.Turret or UnitKind.Monster });
    }

    private void Regenerate()
    {
        foreach (var unit in _units)
        {
            if (unit.IsDead || unit.Health >= unit.MaxHealth) continue;
            // Constants.var: the spawn point heals 8.5 % a second within 1100.
            var fountain = unit.Kind == UnitKind.Hero && Vector2.Distance(unit.Position, SpawnOf(unit.Team)) <= 1100 ? .085f * unit.MaxHealth : 0;
            // Chrono Shift and Guardian Angel take 100 a second from it so that nothing heals the body: that never kills.
            unit.Health = Math.Max(Math.Min(1, unit.Health), unit.Health + unit.HealthRegen + unit.HealthRegenFactor * unit.MaxHealth + fountain);
        }
    }

    /// <summary>Super minions make the minions and champions of their side walk faster. That it counts for themselves is a guess.</summary>
    private void HasteAroundSuperMinions()
    {
        foreach (var giant in _units.Where(u => u is { Birth.Kind: MinionKind.Super, IsDead: false }).ToArray())
            foreach (var unit in _units)
            {
                if (unit.Team != giant.Team || unit.IsDead || unit.Kind is not (UnitKind.Minion or UnitKind.Hero)
                    || Vector2.Distance(unit.Position, giant.Position) > SummonersRift.SuperMinionHasteRadius) continue;
                if (Time >= unit.HastedUntil) Spells.Of(unit).StatsChanged = true;
                unit.HastedUntil = Time + .5f;
            }
    }

    // Waves

    /// <summary>What GetMinionSpawnInfo of the level script answers for each barracks.</summary>
    private void SpawnWave()
    {
        var wave = ++_wave;
        _nextWave += SummonersRift.WaveInterval;
        // Close to the most minions the map may hold, the waves shrink: three archers, then two super minions, then none.
        var room = SummonersRift.MaxMinions - _units.Count(u => u is { Birth: not null, IsDead: false });
        var isFull = room <= _barracks.Length * 7;
        foreach (var barracks in _barracks)
        {
            if (barracks.Inhibitor.IsDead) continue;
            var fallen = _barracks.Where(b => b.Team != barracks.Team && b.Inhibitor.IsDead).ToArray();
            int melee = SummonersRift.MeleePerWave, archers = SummonersRift.ArchersPerWave, casters = wave % SummonersRift.CasterEveryWaves == 0 ? 1 : 0, supers = 0;
            if (isFull) (melee, archers, casters, supers) = room >= _barracks.Length * 3 ? (0, 3, 0, 0) : room >= _barracks.Length ? (0, 0, 0, 2) : (0, 0, 0, 0);
            if (fallen.Any(b => b.Lane == barracks.Lane)) (casters, supers) = (0, fallen.Length == 3 ? 2 : 1);
            // The cannon and the super minion come last: seen in an official video of 17 September 2009.
            MinionKind[] kinds = [.. Enumerable.Repeat(MinionKind.Melee, melee), .. Enumerable.Repeat(MinionKind.Archer, archers),
                .. Enumerable.Repeat(MinionKind.Caster, casters), .. Enumerable.Repeat(MinionKind.Super, supers)];
            for (var i = 0; i < kinds.Length; i++)
            {
                var kind = kinds[i];
                Later(i * SummonersRift.SpawnDelay, () => SpawnMinion(barracks, kind, wave, fallen.Length));
            }
        }
    }

    private int Upgrades => (int)(Time / SummonersRift.UpgradeInterval);

    private static float GoldOf(MinionKind kind, int upgrades) =>
        SummonersRift.ValuesOf(kind) is var values ? values.Gold + Math.Min(upgrades * values.GoldUpgrade, values.MaxGoldBonus) : 0;

    private void SpawnMinion(Barracks barracks, MinionKind kind, int wave, int fallenInhibitors)
    {
        var values = SummonersRift.ValuesOf(kind);
        var upgrades = Upgrades;
        var health = upgrades * values.HealthUpgrade + fallenInhibitors * values.InhibitorHealth;
        var damage = upgrades * values.DamageUpgrade + fallenInhibitors * values.InhibitorDamage;
        var character = SummonersRift.CharacterOf(barracks.Team, kind);
        // The level script writes the gold of the melee minion on all four kinds when an inhibitor falls or returns. The next upgrade repairs it.
        var paidAs = _paidAsMelee.GetValueOrDefault(barracks.Team, -1) == upgrades ? MinionKind.Melee : kind;
        var minion = new Unit(NewId(), UnitKind.Minion, barracks.Team, barracks.Position, character, _data.Character(character))
        {
            MissileSpeed = _data.MissileSpeed(character),
            Birth = new(NameId(barracks.Name), kind, wave, damage, health),
            LanePoints = barracks.Team == Team.Order ? _lanes[barracks.Lane] : [.. _lanes[barracks.Lane].Reverse()],
            Gold = GoldOf(paidAs, upgrades),
            Experience = values.Experience + upgrades * values.ExperienceUpgrade,
        };
        minion.MaxHealth += health;
        minion.Health = minion.MaxHealth;
        minion.AttackDamage += damage;
        minion.Position = FreePlaceBeside(minion);
        Add(minion);
        _events.MinionSpawned(minion);
        Spells.AddStructureOrMinion(minion);
        WalkLane(minion);
    }

    private void WalkLane(Unit minion)
    {
        while (minion.NextLanePoint < minion.LanePoints.Length && IsBehind(minion)) minion.NextLanePoint++;
        var path = new List<Vector2>();
        var from = minion.Position;
        // After the last point of the lane: the enemy nexus, on the side one comes from. The open ground closest to its middle lies behind it,
        // and led along the outer wall, out of reach of the turrets of the nexus. The scripts only say "forward nav", so this end of the way is ours.
        var nexus = _units.First(u => u.Kind == UnitKind.Nexus && u.Team != minion.Team);
        var front = nexus.Position + Vector2.Normalize(minion.LanePoints[^1] - nexus.Position) * (nexus.Radius + minion.Radius);
        foreach (var point in minion.LanePoints.Skip(minion.NextLanePoint).Append(front))
        {
            path.AddRange(_grid.FindPath(from, point).Skip(1));
            from = path[^1];
        }
        minion.Follow(path);
        _events.Moved(minion);
    }

    /// <summary>True when the next lane point is reached, or lies on the way already done.</summary>
    private static bool IsBehind(Unit minion)
    {
        var point = minion.LanePoints[minion.NextLanePoint];
        if (Vector2.Distance(minion.Position, point) < 200) return true;
        if (minion.NextLanePoint + 1 >= minion.LanePoints.Length) return false;
        var way = minion.LanePoints[minion.NextLanePoint + 1] - point;
        return Vector2.Dot(minion.Position - point, way) > 0;
    }

    // Fighting

    private static bool InRange(Unit unit, Unit target, float range) =>
        Vector2.DistanceSquared(unit.Position, target.Position) is var d && (range + unit.Radius + target.Radius) is var r && d <= r * r;

    private void Fight(Unit unit)
    {
        if (!float.IsPositiveInfinity(unit.HitAt) && unit.Target is { IsDead: false } fleeing && Escaped(unit, fleeing))
        {
            DropBlow(unit);
            unit.NextThought = 0;
        }
        // Minion.lua and Hero.lua let the gesture end (LastAutoAttackFinished), then take the next target. Two archers filmed on 17 October 2009 (350 to 353 s) whose target
        // died during it shot again 2.1 s after their last shot: the blow that never left did not count. After a full wait it would have been 3 s.
        if (Time >= unit.HitAt && unit.Target is not { IsDead: false }) DropBlow(unit);
        if (Time >= unit.HitAt)
        {
            var left = unit.HitAt;
            unit.HitAt = float.PositiveInfinity;
            var hit = unit.Target!;
            if (unit.MissileSpeed > 0) _shots.Add(new(unit, hit, Spells.ShotSpeed(unit, hit), left));
            else Spells.AttackLands(unit, hit);
        }
        if (unit.Kind == UnitKind.Monster && Time >= unit.NextThought && float.IsPositiveInfinity(unit.HitAt) && unit.ThrowSpeed <= 0)
        {
            unit.NextThought = Time + .25f;
            _monsters.Think(unit);
        }
        if (!float.IsPositiveInfinity(unit.HitAt) || unit.ThrowSpeed > 0) return;
        if (!Spells.MayAttack(unit))
        {
            // Hero.lua and Minion.lua close to a target without asking whether they may strike: Rammus rolls to whom he was sent at, a champion without its arms follows.
            if (unit is { Kind: UnitKind.Hero, Target: not null } or { Birth: not null, Target: not null } && Time >= unit.NextThought && Spells.MayMove(unit) && !Spells.IsCasting(unit)) Choose(unit);
            return;
        }

        if (Time >= unit.NextThought) Choose(unit);
        if (unit.Target is not { Invulnerable: false } target) return;
        if (!InRange(unit, target, StrikingRange(unit, target)) || Time < unit.NextAttack || !Knows(unit, target)) return;
        if (unit.Path.Count > 0) { unit.Path.Clear(); _events.Moved(unit); }
        // Counted from the moment when the unit was ready, else every attack would wait for the end of a step and all would hit some 3 % less often.
        unit.NextAttack = (Time - unit.NextAttack < Step ? unit.NextAttack : Time) + unit.AttackDelay;
        unit.HitAt = Time + unit.AttackWindup;
        Reveal(unit, target); // first: the attack is told only to those who see the unit
        Spells.AttackStarts(unit, target);
        Spells.EndHiding(unit); // else those it attacks from hiding would see neither its first blow nor the missile
        _events.Attacked(unit, target);
    }

    /// <summary>
    /// From how far a champion begins its blow. Somebody who runs away is let closer first, else they are gone before the arm comes down: at level 1 that lost three blows
    /// out of four. ChasingAttackRangePercent of the beta, .3 to .5 of the range for those who fight hand to hand, .8 for the others. That it means this follows from its name
    /// and from what it does to the lost blows: no code of the client uses it.
    /// </summary>
    private float StrikingRange(Unit unit, Unit target) =>
        ClosesInOnRunners && unit.Kind == UnitKind.Hero && Vector2.Dot(target.Motion, target.Position - unit.Position) > 0 ? unit.AttackRange * _data.ChasingRange(unit.Character) : unit.AttackRange;

    /// <summary>The missile of a basic attack, on its way to its target.</summary>
    private sealed class Shot(Unit source, Unit target, float speed, float leftAt)
    {
        public Unit Source { get; } = source;
        public Unit Target { get; } = target;
        public float Speed { get; } = speed;
        public Vector2 Position { get; set; } = source.Position;
        public float MovedAt { get; set; } = leftAt;
    }

    /// <summary>
    /// The client flies the missile of an attack by itself (obj_SpellMissile::UpdateProjectile, 0x705d90): each image straight at where the target is by then, until it gets
    /// to its middle, or to <see cref="TurretHitOffset"/> before that of a turret. The same here, so that somebody who runs away is hurt when the missile arrives and not before.
    /// </summary>
    private void FlyShots()
    {
        foreach (var shot in _shots.ToArray())
        {
            var step = shot.Speed * (Time - shot.MovedAt);
            var left = Vector2.Distance(shot.Position, shot.Target.Position);
            shot.MovedAt = Time;
            if (left - (shot.Target.Kind == UnitKind.Turret ? TurretHitOffset : 0) > step) { shot.Position += (shot.Target.Position - shot.Position) * (step / left); continue; }
            _shots.Remove(shot);
            Spells.AttackLands(shot.Source, shot.Target);
        }
    }

    private const float TurretHitOffset = 125; // obj_AI_Turret::GetHitEffectOffset of the client

    /// <summary>Walks until the target is in range of attack.</summary>
    public void Approach(Unit unit, Unit target)
    {
        if (unit.Speed <= 0 || !Spells.MayMove(unit)) return;
        if (InRange(unit, target, StrikingRange(unit, target)) && (unit.Path.Count == 0 || unit.Kind == UnitKind.Hero)) return;
        // After somebody who walks, straight at them: a place at the edge of the range is out of range again once reached, and the pursuer would run along without a blow.
        var flees = target.Motion.LengthSquared() > 1e-4f;
        var closesIn = StrikingRange(unit, target) is var striking && striking < unit.AttackRange;
        if (unit.Path.Count > 0 && Vector2.Distance(unit.Destination, target.Position) <= (closesIn ? striking / 2 : flees ? Math.Max(unit.AttackRange / 2, 80) : unit.AttackRange + unit.Radius + target.Radius)) return;
        // To where a runner will be at the next thought: at where it is now the pursuer would stand still a moment each time, never close enough for a short striking range.
        var place = closesIn ? target.Position + target.Motion * (HeroThought / Step) : flees ? target.Position : PlaceAround(unit, target);
        // Around those who already fight, instead of into their backs.
        Vector2[] way = unit.Birth is null ? WayTo(unit, place) : [.. _grid.FindPath(unit.Position, place, StandingNear(unit)).Skip(1)];
        // A minion that waits its turn goes nowhere: told the same way at each thought, then to stop, it trembled in the client.
        if (way.Length > 0 && (unit.Path.Count > 0 ? Vector2.Distance(unit.Destination, way[^1]) < 1 : unit.Birth is not null && IsAsNearAsItGets(unit, way[^1])))
        {
            if (unit.Path.Count == 0) WayIsBlocked(unit);
            return;
        }
        unit.Follow(way);
        _events.Moved(unit);
    }

    /// <summary>A place to attack from, beside the units that already fight there.</summary>
    private Vector2 PlaceAround(Unit unit, Unit target)
    {
        var away = unit.Position - target.Position;
        if (away.LengthSquared() < 1) away = Vector2.UnitX;
        away = Vector2.Normalize(away) * Math.Max(unit.AttackRange + unit.Radius + target.Radius - 20, 20);
        var others = _units.Where(u => u != unit && u.Kind is UnitKind.Minion or UnitKind.Monster && u.Team == unit.Team && !u.IsDead && Vector2.Distance(u.Position, target.Position) < 1000).ToArray();
        for (var i = 0; i < 12; i++)
        {
            var turn = (i + 1) / 2 * (i % 2 == 0 ? 1 : -1) * 2f * unit.Radius / away.Length();
            if (Math.Abs(turn) > MathF.PI) break;
            var place = target.Position + Vector2.Transform(away, Matrix3x2.CreateRotation(turn));
            if (_grid.IsOpen(place) && !others.Any(u => Vector2.Distance(u.Destination, place) < (u.Radius + unit.Radius) * .9f)) return place;
        }
        return target.Position + away;
    }

    /// <summary>dr_* of Constants.var: minions do less to buildings and champions, every other pair is 1.</summary>
    public static float DamageRatio(Unit source, Unit target) =>
        source.Kind == UnitKind.Hero || source.IsBuilding ? 1 : target.IsBuilding ? .4f : target.Kind == UnitKind.Hero ? .7f : 1;

    /// <summary>Physical damage, lowered by armor and by who hits whom.</summary>
    public void Damage(Unit source, Unit target, float amount)
    {
        amount *= DamageRatio(source, target);
        Hurt(source, target, target.Armor >= 0 ? amount * 100 / (100 + target.Armor) : amount * (2 - 100 / (100 - target.Armor)), HitResult.Normal, isAttack: true);
    }

    /// <summary>Takes health away. Every reduction was counted before.</summary>
    public void Hurt(Unit source, Unit target, float damage, HitResult result, bool isAttack = false)
    {
        if (target.IsDead || target.Invulnerable) return;
        target.Health -= damage;
        _events.Damaged(source, target, damage, result, isAttack);
        if (target.Kind == UnitKind.Monster) _monsters.Hurt(target, source);
        if (target.Health <= 0) Kill(target, source);
        else CallForHelp(target, source);
    }

    /// <summary>
    /// DeathTimes.inibin: the time of the level, then 2.5 % more for each minute after 30, up to 1.44 times. That the minutes multiply, not add, follows from the
    /// notes of 2 September 2009: with a cap of 1.75 they give 82 s after 50 minutes for a level of 50 s. That only whole minutes count is a guess.
    /// </summary>
    public float DeathTime(int level)
    {
        float Scaling(string name, float otherwise) => _deathTimes.Number("DeathTimeScaling*" + name, otherwise);
        var minutes = MathF.Floor(Math.Max(0, Time - Scaling("StartTime", 1800)) / Scaling("IncrementTime", 60));
        return _deathTimes.Number($"TimeDeadPerLevel*Level{level:00}", 30) * Math.Min(Scaling("PercentCap", 1.44f), MathF.Pow(1 + Scaling("PercentIncrease", .025f), minutes));
    }

    private void Kill(Unit unit, Unit killer)
    {
        unit.IsDead = true;
        unit.Path.Clear();
        unit.ThrowSpeed = 0;
        // Nobody comes back to life with an order given before.
        (unit.Order, unit.HoldsPosition) = (HeroOrder.Stand, false);
        StopAttack(unit);
        foreach (var turret in _units) if (turret.Kind == UnitKind.Turret && turret.Target == unit) StartOver(turret);
        var seconds = unit.Kind == UnitKind.Hero ? DeathTime(Spells.LevelOf(unit)) * (1 + Spells.Of(unit)["PercentRespawnTimeMod"]) : 0;
        unit.BackAt = Time + seconds;
        Spells.Died(unit, ref killer);
        _events.Died(unit, killer, seconds);
        switch (unit.Kind)
        {
            case UnitKind.Hero: Later(seconds, () => { if (unit.IsDead && Time >= unit.BackAt - Step) Revive(unit); }); break;
            case UnitKind.Monster: _monsters.Died(unit, killer); break;
            case UnitKind.Turret: TurretFell(unit); break;
            case UnitKind.Inhibitor: InhibitorFell(_barracks.First(b => b.Inhibitor == unit)); break;
            case UnitKind.Nexus:
                Ended = true;
                _events.GameEnded(unit.Team == Team.Order ? Team.Chaos : Team.Order);
                break;
        }
    }

    /// <summary>Development: the first hero brings down the middle lane, inhibitor and nexus of the other side, one building every ten seconds, not before the turrets can be hit.</summary>
    public void Siege(float start, int buildings = int.MaxValue)
    {
        var hero = _units.First(u => u.Kind == UnitKind.Hero);
        var enemies = Turrets.Where(t => t.Turret.Team != hero.Team).ToArray();
        var lane = _barracks.First(b => b.Team != hero.Team && b.Lane == Lane.Center);
        Unit[] order = [.. enemies.Where(t => t.Turret.Lane == lane.Lane && t.Turret.Position is >= 1 and <= 3).OrderByDescending(t => t.Turret.Position).Select(t => t.Unit), lane.Inhibitor,
            .. enemies.Where(t => t.Turret.Position is 4 or 5).Select(t => t.Unit), _units.First(u => u.Kind == UnitKind.Nexus && u.Team != hero.Team)];
        for (var i = 0; i < Math.Min(order.Length, buildings); i++) { var unit = order[i]; Later(MathF.Max(start, SummonersRift.TurretsOpenAfter + 1) + 10 * i, () => { Log.Write("game", $"siege: {unit.Kind} {unit.Id:x}, invulnerable {unit.Invulnerable}"); Damage(hero, unit, 1e6f); }); }
    }

    /// <summary>Development: the first hero starts beside a camp.</summary>
    public void VisitCamp(int number)
    {
        var center = Monsters.Camps[number - 1].Center;
        _units.First(u => u.Kind == UnitKind.Hero).Position = _grid.Nearest(new Vector2(center.X, center.Z) + new Vector2(0, -350));
        _monsters.SpawnNow(number);
    }

    private bool _isBrawl;

    /// <summary>Development: all champions fight each other in a ring at the middle of the map, and come back there. Those without a player fight by themselves.</summary>
    public void Brawl()
    {
        _isBrawl = true;
        Later(1, () => { foreach (var hero in _units.Where(u => u.Kind == UnitKind.Hero)) { hero.Position = BirthOf(hero); _events.Moved(hero); } });
    }

    private Vector2 BirthOf(Unit hero)
    {
        if (!_isBrawl) return SpawnOf(hero.Team);
        var heroes = _units.Where(u => u.Kind == UnitKind.Hero).ToList();
        var (y, x) = MathF.SinCos(MathF.Tau * heroes.IndexOf(hero) / heroes.Count);
        return _grid.Nearest(new Vector2(7000, 7100) + new Vector2(x, y) * 420);
    }

    private void Revive(Unit hero)
    {
        hero.IsDead = false;
        hero.Position = BirthOf(hero);
        hero.Health = hero.MaxHealth;
        Spells.Revived(hero);
        _events.Revived(hero);
    }

    private void TurretFell(Unit unit)
    {
        _grid.RemoveBuilding(unit.Position, SummonersRift.TurretPlace);
        var data = _data.Character(unit.Character);
        Spells.GiveToTeam(unit.Team == Team.Order ? Team.Chaos : Team.Order, unit, data.Number("Data*GlobalGoldGivenOnDeath"), data.Number("Data*GlobalExpGivenOnDeath"));
        var fallen = Turrets.First(t => t.Unit == unit).Turret;
        void Open(Func<SummonersRift.Turret, bool> which) { foreach (var (turret, other) in Turrets) if (turret.Team == fallen.Team && which(turret)) other.Invulnerable = false; }
        if (fallen.Position is 2 or 3) Open(t => t.Lane == fallen.Lane && t.Position == fallen.Position - 1);
        else if (fallen.Position == 1) _barracks.First(b => b.Team == fallen.Team && b.Lane == fallen.Lane).Inhibitor.Invulnerable = false;
        else if (Turrets.Where(t => t.Turret.Team == fallen.Team && t.Turret.Position >= 4).All(t => t.Unit.IsDead))
            _units.First(u => u.Kind == UnitKind.Nexus && u.Team == fallen.Team).Invulnerable = false;
    }

    private void InhibitorFell(Barracks barracks)
    {
        var seconds = SummonersRift.InhibitorDownTime + SummonersRift.InhibitorDownTimeMore * barracks.Falls++;
        var inhibitor = barracks.Inhibitor;
        inhibitor.Invulnerable = true;
        inhibitor.BackAt = Time + seconds;
        foreach (var (turret, unit) in Turrets) if (turret.Team == barracks.Team && turret.Position >= 4) unit.Invulnerable = false;
        var winner = barracks.Team == Team.Order ? Team.Chaos : Team.Order;
        _paidAsMelee[winner] = Upgrades;
        _events.InhibitorChanged(inhibitor, false, seconds);
        Later(seconds, () =>
        {
            inhibitor.IsDead = false;
            inhibitor.Health = inhibitor.MaxHealth;
            inhibitor.Invulnerable = false;
            _paidAsMelee[winner] = Upgrades;
            _events.InhibitorChanged(inhibitor, true, 0);
        });
    }

    // Sight: a team knows a unit when one of its own is close enough and no wall or grass is between them.

    private bool Sees(Unit viewer, Unit unit) =>
        Vector2.DistanceSquared(viewer.Position, unit.Position) is var d && d <= viewer.SightRange * viewer.SightRange
        && HasClearSight(viewer, unit);

    public bool HasClearSight(Unit viewer, Unit unit) => viewer.IsBuilding && Vector2.Distance(viewer.Position, unit.Position) <= TurretCloseSight
        || _grid.CanSee(viewer.Position, unit.Position, viewer.IsBuilding ? TurretCloseSight : 0);

    private void UpdateSight()
    {
        _eyes.RemoveAll(e => e.EndsAt <= Time || e.On is { IsDead: true });
        foreach (var past in _revealed.Where(r => r.Value <= Time).Select(r => r.Key).ToArray()) _revealed.Remove(past);
        LookAt(_units);
    }

    /// <summary>Which team sees these units now. What is told about a unit reaches only those who see it, so a new one is looked at when it is made and not a moment later.</summary>
    private void LookAt(IReadOnlyCollection<Unit> units)
    {
        foreach (var viewer in SummonersRift.PlayerTeams)
        {
            var eyes = _units.Where(u => u.Team == viewer && !u.IsDead).ToArray();
            bool InSight(Unit unit) => unit.Team == viewer || unit.IsBuilding || !Spells.IsHidden(unit) && eyes.Any(u => Sees(u, unit)) || SeenByEye(viewer, unit) || IsRevealed(unit, viewer);
            foreach (var unit in units)
            {
                if (unit.IsDead) continue;
                var seen = InSight(unit) || unit.SeenWith.Exists(u => !u.IsDead && InSight(u));
                if (seen == unit.IsSeenBy(viewer)) continue;
                unit.SetSeenBy(viewer, seen);
                if (seen) _events.Seen(unit, viewer); else _events.Lost(unit, viewer);
            }
        }
    }
}
