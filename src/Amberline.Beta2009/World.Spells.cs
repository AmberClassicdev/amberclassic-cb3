using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>What spells ask of the map: moving, throwing and hurting units, and making new ones.</summary>
internal sealed partial class World : ISpellHost
{
    public Spells Spells { get; }

    void ISpellHost.Tell(Unit about, Packet packet) => _events.Tell(about, packet);
    float ISpellHost.DelayOf(Unit champion) => _events.DelayOf(champion);
    void ISpellHost.LookAgain(Unit unit) => LookAt([unit]);
    void ISpellHost.TellTeam(Team team, Unit about, Packet packet) { if (about.IsSeenBy(team)) _events.TellTeam(team, packet); }
    void ISpellHost.TellOwner(Unit champion, Packet packet) => _events.TellOwner(champion, packet);

    public float HeightAt(Vector2 position) => _grid.HeightAt(position);
    public Vector2? GrassNear(Vector2 position, float within) => _grid.GrassNear(position, within);
    public Vector2 Nearest(Vector2 position) => _grid.Nearest(position);
    public Vector2 NearestFrom(Vector2 start, Vector2 position, float reach) => _grid.NearestFrom(start, position, reach);
    /// <summary>How far it is on foot.</summary>
    public float WayBetween(Vector2 from, Vector2 to) => _grid.FindPath(from, to) is { Count: > 0 } path ? path.Zip(path.Skip(1), Vector2.Distance).Sum() + Vector2.Distance(path[^1], to) : float.PositiveInfinity;

    /// <summary>
    /// Nobody walks in the air. Its way would be told with the speed and the gravity of the throw, and the client makes one arc of it all (obj_AI_Base::HandleParabolicMovement):
    /// somebody hit by Powerball who then asked for a spell on a far target rose thousands of units high, and a missile after them failed a check of the client.
    /// </summary>
    public void Walk(Unit unit, Vector2 to)
    {
        if (unit.ThrowSpeed > 0) return;
        StopAttack(unit);
        unit.Follow(WayTo(unit, to));
        if (unit.Kind == UnitKind.Hero) unit.Order = HeroOrder.Move;
        _events.Moved(unit);
    }

    public void Halt(Unit unit)
    {
        StopAttack(unit);
        if (unit.Order == HeroOrder.AttackMove) unit.Order = HeroOrder.Stand; // or it walked on after Recall, from its fountain
        if (unit.Path.Count == 0 || unit.ThrowSpeed > 0) return;
        unit.Path.Clear();
        _events.Moved(unit);
    }

    /// <summary>A champion stops for the gesture of a spell. Its target and its walk are kept for afterwards, see <see cref="_postponed"/>.</summary>
    public void Pause(Unit unit)
    {
        if (unit.Kind != UnitKind.Hero) { Halt(unit); return; }
        if (unit is { Order: HeroOrder.Move, Path.Count: > 0, ThrowSpeed: <= 0 }) _postponed.TryAdd(unit, new(unit.Goal, false, IsNew: false));
        Hold(unit, mayAttack: false);
    }

    /// <summary>Nothing in Hero, Minion or Leashed lets go of the target when the unit is stunned or held: it goes on with its attack afterwards.</summary>
    public void Hold(Unit unit, bool mayAttack)
    {
        if (!mayAttack) DropBlow(unit);
        if (unit.Path.Count == 0 || unit.ThrowSpeed > 0) return;
        unit.Path.Clear();
        _events.Moved(unit);
    }

    public void Attack(Unit unit, Unit target)
    {
        if (unit.Target == target) return;
        StopAttack(unit);
        unit.Target = target;
    }

    public void GoOnTo(Unit champion, Unit target) { if (!_postponed.TryGetValue(champion, out var order) || !order.IsNew) AttackWithHero(champion, target); }

    /// <summary>The target stays: nothing in Hero, Minion or Leashed lets go of it when the unit is moved, so it goes on with its attack once it lands.</summary>
    public void Throw(Unit unit, Vector2 to, float speed, float gravity)
    {
        if (unit.ThrowSpeed > 0) Spells.BrokenOff(unit);
        DropBlow(unit);
        unit.Path.Clear();
        // Who leaps or is thrown does not walk back to where it was going before.
        if (_postponed.TryGetValue(unit, out var walk) && !walk.IsNew) _postponed.Remove(unit);
        if (unit is { Kind: UnitKind.Hero, Order: HeroOrder.Attack, Target: { } target } && Knows(unit, target)) unit.Goal = target.Position;
        unit.ThrowSpeed = speed;
        unit.ThrowGravity = gravity;
        if (speed > 0) { unit.Path.Add(to); _events.Moved(unit); return; }
        unit.Position = to;
        _events.Placed(unit);
    }

    public void Raise(Unit champion) { if (champion.IsDead) Revive(champion); }

    private sealed record Eye(uint Id, Team Team, Unit? On, Vector2 At, float Radius, float EndsAt, bool ShowsHidden);
    private readonly List<Eye> _eyes = [];

    /// <summary>The client opens its fog of war with the same packets.</summary>
    public uint AddEye(Team team, Unit? on, Vector2 at, float radius, float seconds, bool showsHidden)
    {
        var eye = new Eye(NewId(), team, on, at, radius, Time + seconds, showsHidden);
        _eyes.Add(eye);
        var side = team switch { Team.Order => 0, Team.Chaos => 1, _ => 3 };
        var packet = new Packet(on is null ? PacketId.AddPosPerceptionBubble : PacketId.AddUnitPerceptionBubble).I32(side).U32(0).F32(radius);
        if (on is null) packet.F32(at.X).F32(HeightAt(at)).F32(at.Y); else packet.U32(on.Id);
        _events.TellTeam(team, packet.F32(seconds).U32(eye.Id).U32(showsHidden ? 1u : 0).U32(0).U32(0));
        return eye.Id;
    }

    public void RemoveEye(uint id)
    {
        if (_eyes.Find(e => e.Id == id) is not { } eye) return;
        _eyes.Remove(eye);
        _events.TellTeam(eye.Team, new Packet(PacketId.RemovePerceptionBubble).U32(id));
    }

    /// <summary>As in the client (the two TimedPerceptionBubble::Spawn): walls and grass stop an eye on a unit, such as a ward, but not one on a place.</summary>
    private bool SeenByEye(Team viewer, Unit unit) =>
        _eyes.Exists(e => e.Team == viewer && (e.ShowsHidden || !Spells.IsHidden(unit)) && Vector2.Distance(e.On?.Position ?? e.At, unit.Position) <= e.Radius
            && (e.On is not { } on || HasClearSight(on, unit)));

    /// <summary>One step of the way, on foot or thrown.</summary>
    private void MoveUnit(Unit unit)
    {
        if (unit.ThrowSpeed <= 0) { if (Spells.IsStuck(unit)) unit.Motion = Vector2.Zero; else Walk(unit); return; }
        unit.Move(Step);
        if (unit.Path.Count > 0) return;
        unit.ThrowSpeed = 0;
        unit.NextThought = 0;
        Spells.Landed(unit);
        // Thrown where it no longer sees its target, a champion goes back to where that one was: ChooseForHero, as soon as it may walk.
        if (unit is { Kind: UnitKind.Hero, Order: HeroOrder.Attack, Target: { } lost } && !Knows(unit, lost)) unit.GoesBack = true;
    }

    /// <summary>A pet lets go of its target beyond this distance from its master. Not found in the beta: our choice.</summary>
    private const float PetLeash = 1400;
    private const float PetReturnRadius = 200; // ai_DefaultPetReturnRadius

    private void FollowMaster(Unit pet, Unit master)
    {
        if (pet.Stays || Vector2.Distance(pet.Destination, master.Position) <= PetReturnRadius + pet.Radius) return;
        pet.Follow(WayTo(pet, PlaceAround(pet, master)));
        _events.Moved(pet);
    }

    /// <summary>What the player asks of a pet: attack, go somewhere and stay there, or come back.</summary>
    public void OrderPet(Unit pet, Unit? target, Vector2? place)
    {
        if (pet.IsDead || pet.ThrowSpeed > 0) return;
        if (target is not null) { if (CanTarget(pet, target)) Attack(pet, target); return; }
        if (place is { } to && !(float.IsFinite(to.X) && float.IsFinite(to.Y))) return;
        pet.Stays = place is not null;
        StopAttack(pet);
        if (place is { } there && Spells.MayMove(pet)) Walk(pet, there);
    }

    public Unit Summon(string character, Team team, Vector2 position, Summoning summoning)
    {
        var unit = new Unit(NewId(), UnitKind.Minion, team, position, character, _data.Character(character)) { MissileSpeed = _data.MissileSpeed(character), Summoning = summoning };
        unit.MaxHealth += summoning.HealthBonus;
        unit.Health = unit.MaxHealth;
        unit.AttackDamage += summoning.DamageBonus;
        Add(unit);
        _events.Summoned(unit);
        LookAt([unit]);
        return unit;
    }
}
