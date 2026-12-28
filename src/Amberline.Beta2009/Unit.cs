using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>Stand: takes the enemies that come close. Attack: this target was asked for.</summary>
internal enum HeroOrder { Stand, Hold, Move, Attack, AttackMove }

internal enum UnitKind { Hero, Minion, Turret, Inhibitor, Nexus, Monster }

/// <summary>Anything with health on the map. World decides what it does; GameServer tells the clients.</summary>
internal sealed class Unit
{
    // Constants.var of the map: gcd_AttackDelay and gcd_AttackDelayCastPercent.
    private const float AttackDelayBase = 1.6f, CastPercentBase = .3f;
    public const float AttackDelayMin = .4f, AttackDelayMax = 5; // gcd_AttackMinDelay, gcd_AttackMaxDelay
    private const float NexusHealth = 5500, InhibitorHealth = 4000; // [HQ_T1] of ObjectCFG.cfg, bar_MaxHP of Constants.var
    private const float NexusRegen = 20, InhibitorRegen = 15; // mBaseStaticHPRegen of ObjectCFG.cfg

    private readonly HashSet<Team> _seenBy = [];
    private readonly float _castPercent;
    private float _health, _maxHealth;
    private bool _invulnerable;

    /// <summary>A champion, minion or turret, with the values of its character file at level 1.</summary>
    /// <summary>The client keeps no values for such a helper, and asserts when it is told some.</summary>
    public bool IsServerOnly { get; }

    /// <summary>Of a unit whose file gives none, such as Teemo's mushroom: 100 and 10 a level, 1 and 1 a level (CharacterDataArray::Add of the client), at level 1.</summary>
    public const float BareHealth = 110, BareArmor = 2;

    public Unit(uint id, UnitKind kind, Team team, Vector2 position, string character, CharacterData data)
    {
        (Id, Kind, Team, Position, Character) = (id, kind, team, position, character);
        IsServerOnly = data.Number("Data*ServerOnly", data.Number("Data*NeverRender")) != 0;
        var isBare = data.Number("Data*BaseHP") == 0;
        AttackDamage = data.Number("Data*BaseDamage") + data.Number("Data*DamagePerLevel");
        Armor = data.Number("Data*Armor", isBare ? BareArmor : 0);
        AttackRange = data.Number("Data*AttackRange", 125);
        // Where a file leaves these two out, the client takes 750 and 1350 (CharacterDataArray::Add, in a source file that it shared with the server).
        AcquisitionRange = data.Number("Data*AcquisitionRange", 750);
        SightRange = data.Number("Data*PerceptionBubbleRadius", 1350);
        Radius = data.Number("Data*PathfindingCollisionRadius", 35);
        Speed = data.Number("Data*MoveSpeed", 300);
        HealthRegen = data.Number("Data*BaseStaticHPRegen") + data.Number("Data*HPRegenPerLevel");
        AttackDelay = Math.Clamp(AttackDelayBase * (1 + data.Number("Data*AttackDelayOffsetPercent")), AttackDelayMin, AttackDelayMax);
        _castPercent = CastPercentBase + data.Number("Data*AttackDelayCastOffsetPercent");
        HealthRegenFactor = data.Number("Data*BaseFactorHPRegen");
        MaxHealth = isBare ? BareHealth : data.Number("Data*BaseHP") + data.Number("Data*HPPerLevel");
        Health = MaxHealth;
    }

    /// <summary>An inhibitor or a nexus.</summary>
    public Unit(uint id, UnitKind kind, Team team, Vector2 position)
    {
        (Id, Kind, Team, Position, Character) = (id, kind, team, position, "");
        (Radius, SightRange) = (SummonersRift.PlaceOf(kind, team), 1350);
        MaxHealth = kind == UnitKind.Nexus ? NexusHealth : InhibitorHealth;
        HealthRegen = kind == UnitKind.Nexus ? NexusRegen : InhibitorRegen;
        Health = MaxHealth;
    }

    public uint Id { get; }
    public UnitKind Kind { get; }
    public Team Team { get; }
    public string Character { get; }
    public Vector2 Position { get; set; }

    /// <summary>
    /// A helper that is never drawn, such as a puddle of Poison Trail, lets everybody through until it moves or casts. The client stops whoever walks into a unit that it
    /// was told to show, drawn or not (Actor_Common::CollectActorNeighbors), so it is told that the helper left its sight, which takes it out of the way (OnVisibleLeaveClient).
    /// </summary>
    public bool LetsThrough => IsServerOnly && !HasActed;
    public bool HasActed { get; set; }

    /// <summary>What the clients know about this unit's values.</summary>
    public Replicated Stats { get; } = new();

    public float MaxHealth
    {
        get => _maxHealth;
        set
        {
            _maxHealth = value;
            if (Kind is UnitKind.Hero or UnitKind.Minion or UnitKind.Monster or UnitKind.Turret)
                Stats.Show(StatGroup.Local1, Kind switch { UnitKind.Hero => 2, UnitKind.Minion or UnitKind.Monster => 1, _ => 13 }, value);
        }
    }

    public float Health
    {
        get => _health;
        set
        {
            _health = Math.Clamp(value, 0, _maxHealth);
            Stats.Show(StatGroup.Local1, Kind switch { UnitKind.Turret => 12, UnitKind.Inhibitor or UnitKind.Nexus => 2, _ => 0 }, _health);
        }
    }

    public float HealthRegen { get; set; }
    /// <summary>
    /// The part of its health that the unit gains back each second besides that. The files have it beside BaseStaticHPRegen: 0 for every champion and turret, 0.0015 for every monster.
    /// What it multiplies is deduced from the two names; the client reads it and leaves it to the server.
    /// </summary>
    public float HealthRegenFactor { get; }
    public float AttackDamage { get; set; }
    public float Armor { get; set; }
    public float AttackRange { get; set; }
    public float AcquisitionRange { get; }
    public float SightRange { get; }
    public float Radius { get; }
    public float Speed { get; set; }
    public float AttackDelay { get; set; }
    public float AttackWindup => AttackDelay * _castPercent;
    /// <summary>Speed of the attack missile; zero for a blow.</summary>
    public float MissileSpeed { get; init; }

    public bool IsDead { get; set; }
    public float NextCallForHelp { get; set; }
    /// <summary>How urgent its last call was: World.UrgencyOf.</summary>
    public int LastCall { get; set; }
    /// <summary>What makes it a target that others turn to, and until when.</summary>
    public (int Urgency, float Until) Threat { get; set; }
    /// <summary>When a dead champion or inhibitor returns.</summary>
    public float BackAt { get; set; }
    /// <summary>
    /// The client makes inhibitors and nexuses untargetable by itself and waits for the server: until it hears otherwise a click on one is a walk.
    /// The level script of the beta always changes both values together.
    /// </summary>
    public bool Invulnerable
    {
        get => _invulnerable;
        set
        {
            _invulnerable = value;
            if (Kind is not (UnitKind.Inhibitor or UnitKind.Nexus)) return;
            Stats.Show(StatGroup.Local1, 0, value ? 1u : 0);
            Stats.Show(StatGroup.Local1, 1, value ? 0u : 1);
        }
    }
    /// <summary>A cheat of its player: nobody else can hurt it.</summary>
    public bool IsProtected { get; set; }
    /// <summary>The player of this champion left the game.</summary>
    public bool IsAway { get; set; }
    public bool IsBuilding => Kind is UnitKind.Turret or UnitKind.Inhibitor or UnitKind.Nexus;

    /// <summary>Known to the players of a team at this moment.</summary>
    public bool IsSeenBy(Team viewer) => _seenBy.Contains(viewer);
    /// <summary>A team that sees one of these sees them all: the pieces of the Wall of Pain.</summary>
    public List<Unit> SeenWith { get; } = [];
    public void SetSeenBy(Team viewer, bool seen) { if (seen) _seenBy.Add(viewer); else _seenBy.Remove(viewer); }

    /// <summary>Points still to reach. Empty when standing.</summary>
    public List<Vector2> Path { get; } = [];
    public Vector2 Destination => Path.Count > 0 ? Path[^1] : Position;

    // Among others
    /// <summary>The way made in the last step on foot.</summary>
    public Vector2 Motion { get; set; }
    /// <summary>Where it stood when this step began.</summary>
    public Vector2 Before { get; set; }
    /// <summary>The last moment when nobody held it up.</summary>
    public float FreeSince { get; set; }
    public int Repaths { get; set; }
    public float NextRepath { get; set; }
    /// <summary>Where it was at the last look at whether it gets on, and when that was.</summary>
    public (Vector2 Place, float At) Milestone { get; set; }
    /// <summary>Until then those who stand do not push it: World.StepsOut.</summary>
    public float SlipsUntil { get; set; }

    // Fighting
    public Unit? Target { get; set; }
    public float NextAttack { get; set; }
    public float HitAt { get; set; } = float.PositiveInfinity;
    public float NextThought { get; set; }
    /// <summary>A lane minion that has not reached its target by then looks for another one.</summary>
    public float GivesUpAt { get; set; }
    /// <summary>When a lane minion may next say that it cannot get to its target.</summary>
    public float NextBlocked { get; set; }
    /// <summary>A lane minion that walks into others looks for a target again, not before this time.</summary>
    public float NextBump { get; set; }
    /// <summary>Close to a super minion of its own side until then.</summary>
    public float HastedUntil { get; set; }
    /// <summary>The target it gave up, and until when it is left out.</summary>
    public (Unit? Unit, float Until) Ignored { get; set; }
    /// <summary>What a champion was last told, for what it does by itself afterwards.</summary>
    public HeroOrder Order { get; set; }
    /// <summary>Where an attack-move leads.</summary>
    public Vector2 Goal { get; set; }
    /// <summary>obj_AI_Hero::IsHoldingPosition of the client (0x721360): the last order was to hold or to walk, not to attack.</summary>
    public bool HoldsPosition { get; set; }
    /// <summary>A throw took a champion out of sight of its target: it walks to Goal, where that one was, once it may.</summary>
    public bool GoesBack { get; set; }

    // Lane minions
    public MinionBirth? Birth { get; init; }
    /// <summary>For a unit made by a spell.</summary>
    public Summoning? Summoning { get; init; }
    /// <summary>A pet told to stay where it was sent.</summary>
    public bool Stays { get; set; }
    public Vector2[] LanePoints { get; init; } = [];
    public int NextLanePoint { get; set; }
    /// <summary>Set for monsters of the jungle only.</summary>
    public MonsterMind? Monster { get; init; }

    public float Gold { get; init; }
    public float Experience { get; init; }

    public void Follow(IEnumerable<Vector2> points) { Path.Clear(); Path.AddRange(points); }

    /// <summary>Speed of a dash or a throw in progress, else zero.</summary>
    public float ThrowSpeed { get; set; }
    public float ThrowGravity { get; set; }

    public void Move(float seconds)
    {
        var left = (ThrowSpeed > 0 ? ThrowSpeed : Speed) * seconds;
        while (Path.Count > 0 && left > 0)
        {
            var distance = Vector2.Distance(Position, Path[0]);
            if (distance > left) { Position += (Path[0] - Position) * (left / distance); return; }
            left -= distance;
            Position = Path[0];
            Path.RemoveAt(0);
        }
    }

    /// <summary>Where the unit is, then where it goes: the form in which the client takes movements.</summary>
    public Packet WritePath(Packet packet)
    {
        packet.I16(Path.Count + 1).U32(Id);
        if (ThrowSpeed > 0) packet.F32(ThrowSpeed).F32(ThrowGravity).F32(Position.X).F32(Position.Y);
        packet.F32(Position.X).F32(Position.Y);
        foreach (var point in Path) packet.F32(point.X).F32(point.Y);
        return packet;
    }
}

/// <summary>How a spell made a unit: a pet of a champion, or a helper such as a trap.</summary>
internal sealed record Summoning(string Name, Unit Master, bool IsPet, float EndsAt, int Level, float HealthBonus, float DamageBonus);

/// <summary>How a minion came out of its barracks. Kept so that a player who comes back can be told.</summary>
internal sealed record MinionBirth(uint Barracks, MinionKind Kind, int Wave, int DamageBonus, int HealthBonus);
