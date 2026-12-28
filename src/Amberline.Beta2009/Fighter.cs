using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>A named set of values that scripts read and write.</summary>
internal sealed class Table : Dictionary<string, object?>
{
    public Table() { }
    public Table(Table other) : base(other) { }
}

/// <summary>One spell of a champion, learned or not.</summary>
internal sealed class SpellSlot(Spell? spell)
{
    public Spell? Spell { get; } = spell;
    public int Level { get; set; }
    public float ReadyAt { get; set; }
    public float ExtraMana { get; set; }
    public bool Sealed { get; set; }
    /// <summary>How many of the events that the spell waits for have happened since its last cast: see <see cref="BetaTexts.Charge"/>.</summary>
    public int Charge { get; set; }
    public bool IsCharged => Spell is null || Charge >= BetaTexts.Charge(Spell, Level);
    /// <summary>What the spell's own script remembers from one update to the next.</summary>
    public Table Memory { get; } = [];
    /// <summary>True while the scripts of the spell allow it.</summary>
    public bool Allowed { get; set; } = true;
}

/// <summary>A mastery with at least one point.</summary>
internal sealed record Talent(int Id, int Rank, Script Script)
{
    /// <summary>What its script remembers from one update to the next.</summary>
    public Table Memory { get; } = [];
}

/// <summary>An effect that lasts on a unit. Each stack is one buff.</summary>
internal sealed class Buff(string name, Script? script, Unit owner, Unit caster, string type, int level, Table vars)
{
    public string Name { get; } = name;
    public Script? Script { get; } = script;
    public Unit Owner { get; } = owner;
    public Unit Caster { get; } = caster;
    public string Type { get; } = type;
    public int Level { get; set; } = level;
    public Table Vars { get; } = vars;
    public float StartedAt { get; init; }
    public float EndsAt { get; set; }
    /// <summary>The end the client was told of.</summary>
    public float ToldEnd { get; set; }
    public float RenewedAt { get; set; } = float.NegativeInfinity;
    public float Period { get; init; }
    public float NextUpdate { get; set; }
    /// <summary>True for a buff such as TurretBonus, which only adds permanent values.</summary>
    public bool Grows { get; } = script?.Events.GetValueOrDefault("BuffOnUpdateStats") is { Count: > 0 } blocks && blocks.TrueForAll(b => b.Kind == "IncPermanentStat");
    public float NextGrowth { get; set; }
    public bool Removed { get; set; }
    /// <summary>Place in the client's list, shared by the stacks. Negative when the client does not know of it.</summary>
    public int Place { get; set; } = -1;
}

/// <summary>An attack on its way: when the blow falls or the shot leaves, and the spell it carries, if any.</summary>
internal sealed class Swing(Unit target, float leavesAt, Cast? cast)
{
    public Unit Target { get; } = target;
    public float LeavesAt { get; } = leavesAt;
    public Cast? Cast { get; } = cast;
    /// <summary>A shot of its own flies, so nothing more happens when the attack would land.</summary>
    public bool Flies { get; set; }
    public bool HasLeft { get; set; }
    /// <summary>Decided when the arm goes up, because the gesture shows it.</summary>
    public bool IsCritical { get; init; }
    /// <summary>The attack the beta names for a critical blow of this champion. It is only looked at.</summary>
    public Cast? Look { get; init; }
}

/// <summary>What a unit needs to use spells and to suffer them: stats, buffs, states and, for a champion, mana, gold, experience and spells.</summary>
internal sealed class Fighter : IItemOwner
{
    public const int MaxLevel = 18, ItemSlots = 4, ItemSlotCount = 7, ExtraSlots = 41, SummonerSlots = 100;

    private readonly CharacterData _data;
    private readonly Dictionary<string, float> _current = [], _permanent = [];
    private readonly Dictionary<string, bool> _states = [];
    private float _moveFactor = 1, _attackFactor = 1;

    public Fighter(Unit unit, CharacterData data)
    {
        Unit = unit;
        _data = data;
        Level = 1;
        Mana = MaxMana = Stat("BaseMP", "MPPerLevel");
        AttackDelayAtStart = unit.AttackDelay;
        (HealthAtStart, DamageAtStart, ArmorAtStart) = (unit.MaxHealth, unit.AttackDamage, unit.Armor);
    }

    public Unit Unit { get; }
    public bool IsChampion => Unit.Kind == UnitKind.Hero;
    /// <summary>The champion behind a summoned unit, else the unit itself.</summary>
    public Unit Master { get; init; } = null!;
    public Script? Script { get; init; }

    // Champion
    public int Level { get; set; }
    public int Points { get; set; } = 1;
    public float Experience { get; set; }
    public float Gold { get; set; }
    public float Mana { get; set; }
    public float MaxMana { get; private set; }
    public Dictionary<int, SpellSlot> Slots { get; } = [];
    public Table Vars { get; } = [];
    /// <summary>The other bodies it was given, by the number of the change.</summary>
    public List<uint> Bodies { get; } = [];
    /// <summary>What the character's own script remembers from one update to the next.</summary>
    public Table Memory { get; } = [];
    /// <summary>The masteries chosen in the lobby.</summary>
    public List<Talent> Talents { get; } = [];
    /// <summary>What its runes give in all: at once, and for each level.</summary>
    public Dictionary<string, (float Now, float PerLevel)> Runes { get; } = [];
    /// <summary>What they give to the two spells of the summoner.</summary>
    public Table Avatar { get; } = [];
    /// <summary>Who gets the gold of what this unit kills, when a spell says so.</summary>
    public Unit? GoldGoesTo { get; set; }
    /// <summary>Told when a spell of an item was cast and paid, with its slot.</summary>
    public Action<int>? ItemUsed { get; set; }

    /// <summary>A cheat of its player: every spell can be cast again at once.</summary>
    public bool HasNoCooldowns { get; set; }

    // Everyone
    public List<Buff> Buffs { get; } = [];
    public bool StatsChanged { get; set; } = true;
    public float NextStats { get; set; }
    /// <summary>For trials: when the conditions of its spells are met again.</summary>
    public float NextTrial { get; set; }
    public Vector2 Facing { get; set; } = Vector2.UnitX;
    /// <summary>Slot of the spell that replaces the basic attack, or null.</summary>
    public int? AttackSlot { get; set; }
    public int AttackLevel { get; set; } = 1;
    /// <summary>Attacks that started and did not land yet.</summary>
    public List<Swing> Swings { get; } = [];
    /// <summary>The champion's own attack, when it has a script: Double Strike of Master Yi is there.</summary>
    public Spell? BasicAttack { get; set; }

    /// <summary>Always the sum so far, so that what adds a share of it does not count its own share of the last update.</summary>
    public float AbilityPower => (_data.Number("Data*BaseAbilityPower") + _data.Number("Data*AbilityPowerIncPerLevel") * (IsChampion ? Level : 0) + this["FlatMagicDamageMod"]) * (1 + this["PercentMagicDamageMod"]);
    /// <summary>How large the client draws it.</summary>
    public float Size { get; set; } = 1;
    public float MagicResist { get; private set; }
    private float AttackDelayAtStart { get; }
    private float HealthAtStart { get; }
    private float ArmorAtStart { get; }
    private float DamageAtStart { get; }

    // States

    public void SetState(string name, bool value) => _states[name] = value;
    public bool Is(string name, bool unset = false) => _states.GetValueOrDefault(name, unset);

    private bool Helpless => Is("Stunned") || Is("Sleep") || Is("Suppressed");
    public bool CanMove => Is("CanMove", true) && !Helpless && !Is("Rooted") && !Is("Netted");
    // As in the client's CharacterState: rooted stops walking and attacks, netted only walking, pacified attacks and spells.
    public bool CanAttack => Is("CanAttack", true) && !Helpless && !Is("Rooted") && !Is("Disarmed") && !Is("Pacified") && !Is("Feared") && !Is("Charmed");
    public bool CanCast => MayChannel && !Is("Silenced");
    /// <summary>Where its fear took hold: it wanders around this place.</summary>
    public Vector2? FearPlace { get; set; }
    /// <summary>What ends a channel, unlike a silence.</summary>
    public bool MayChannel => Is("CanCast", true) && !Helpless && !Is("Pacified") && !Is("Feared") && !Is("Taunted") && !Is("Charmed");
    /// <summary>Walks where it is told to, not where the player wants.</summary>
    public bool IsLed => Is("Feared") || Is("Taunted") || Is("Charmed");
    public bool Targetable => Is("Targetable", true);

    // Stats. The names are those of the scripts, without Inc, Get and Permanent.

    public float this[string stat] => _current.GetValueOrDefault(stat) + _permanent.GetValueOrDefault(stat);

    public void Add(string stat, float amount)
    {
        if (stat == "PercentMultiplicativeMovementSpeedMod") _moveFactor *= Math.Max(0, 1 + amount);
        else if (stat == "PercentMultiplicativeAttackSpeedMod") _attackFactor *= Math.Max(.05f, 1 + amount);
        // Two chances to dodge or to miss are two rolls, not a sum (0x6e0160).
        else if (stat is "FlatDodgeMod" or "FlatMissChanceMod") _current[stat] = 1 - (1 - _current.GetValueOrDefault(stat)) * (1 - Math.Clamp(amount, 0, 1));
        else _current[stat] = _current.GetValueOrDefault(stat) + amount;
    }

    public void AddForever(string stat, float amount)
    {
        _permanent[stat] = _permanent.GetValueOrDefault(stat) + amount;
        StatsChanged = true;
    }

    /// <summary>Forgets what buffs gave, before they give it again.</summary>
    public void Reset() { _current.Clear(); (_moveFactor, _attackFactor) = (1, 1); }

    /// <summary>The client adds one level's worth at level 1 already: base + per level x level.</summary>
    private float Stat(string start, string perLevel) => _data.Number("Data*" + start) + _data.Number("Data*" + perLevel) * Level;

    public float CooldownFactor => Math.Max(.6f, 1 + this["PercentCooldownMod"]); // gcd_PercentCooldownModMinimum is -40 %
    public float CritChance => (_data.Number("Data*BaseCritChance") + _data.Number("Data*CritPerLevel") * Level) / 100 + this["FlatCritChanceMod"];
    public float CritDamage => _data.Number("Data*CritDamageBonus", 2) + this["FlatCritDamageMod"];
    /// <summary>Only Evelynn and Teemo dodge by themselves. Their files say 0.03 and 0.04: a share, where the critical chances above are written in percent.</summary>
    public float Dodge => Stat("BaseDodge", "LevelDodge") + this["FlatDodgeMod"];
    public float HealthRegen => (Stat("BaseStaticHPRegen", "HPRegenPerLevel") + this["FlatHPRegenMod"]) * (1 + this["PercentHPRegenMod"]);
    /// <summary>The part of the maximum is 0 for the champions of the beta; those that never came out still have it.</summary>
    public float ManaRegen => (Stat("BaseStaticMPRegen", "MPRegenPerLevel") + _data.Number("Data*BaseFactorMPRegen") * MaxMana + this["FlatMPRegenMod"]) * (1 + this["PercentMPRegenMod"]);

    /// <summary>The attack damage of its level alone.</summary>
    public float BaseDamage => IsChampion ? Stat("BaseDamage", "DamagePerLevel") : DamageAtStart;

    /// <summary>Writes the sums into the unit, where walking and fighting read them.</summary>
    public void Apply()
    {
        float health = IsChampion ? Stat("BaseHP", "HPPerLevel") : HealthAtStart, damage = BaseDamage;
        var maxHealth = Math.Max(1, health + this["FlatHPPoolMod"]) * (1 + this["PercentHPPoolMod"]);
        if (maxHealth != Unit.MaxHealth)
        {
            // The health of a unit never goes above its maximum, so the maximum comes first.
            var gain = Math.Max(0, maxHealth - Unit.MaxHealth);
            Unit.MaxHealth = maxHealth;
            if (!Unit.IsDead) Unit.Health = Math.Clamp(Unit.Health + gain, 1, maxHealth);
        }
        if (Unit.Kind is not (UnitKind.Inhibitor or UnitKind.Nexus or UnitKind.Turret)) Unit.HealthRegen = HealthRegen;
        Unit.AttackDamage = Math.Max(0, (damage + this["FlatPhysicalDamageMod"]) * (1 + this["PercentPhysicalDamageMod"]));
        Unit.Armor = (IsChampion ? Stat("Armor", "ArmorPerLevel") : ArmorAtStart) + this["FlatArmorMod"];
        MagicResist = (IsChampion ? Stat("SpellBlock", "SpellBlockPerLevel") : _data.Number("Data*SpellBlock")) + this["FlatSpellBlockMod"];
        Unit.Speed = Eased(Math.Max(0, (_data.Number("Data*MoveSpeed", 300) + this["FlatMovementSpeedMod"]) * (1 + this["PercentMovementSpeedMod"]) * _moveFactor));
        Unit.AttackRange = _data.Number("Data*AttackRange", 125) + this["FlatAttackRangeMod"];
        var haste = (1 + (IsChampion ? _data.Number("Data*AttackSpeedPerLevel") * (Level - 1) / 100 : 0) + this["PercentAttackSpeedMod"]) * _attackFactor;
        Unit.AttackDelay = Math.Clamp(AttackDelayAtStart / Math.Max(.05f, haste), Unit.AttackDelayMin, Unit.AttackDelayMax);
        AttackHaste = haste;

        var maxMana = Math.Max(0, (Stat("BaseMP", "MPPerLevel") + this["FlatMPPoolMod"]) * (1 + this["PercentMPPoolMod"]));
        Mana = Math.Clamp(Mana + Math.Max(0, maxMana - MaxMana), 0, maxMana);
        MaxMana = maxMana;
    }

    /// <summary>
    /// DATA/Globals/UnitStats.inibin of the beta: what goes above 400 counts for 0.8, and what goes above 475 for half. The file gives the numbers and not
    /// how they are used: that they apply to the speed before the loss is taken from later clients, where the rule is known. The limit for slowed units (210) came in patch 0.9.25.21.
    /// </summary>
    private static float Eased(float speed)
    {
        const float minor = 400, major = 475, minorPart = .8f, majorPart = .5f;
        return speed <= minor ? speed : speed <= major ? minor + (speed - minor) * minorPart : minor + (major - minor) * minorPart + (speed - major) * majorPart;
    }

    public float AttackHaste { get; private set; } = 1;

    public int CountBuffs(string name, Unit? caster = null) => Buffs.Count(b => !b.Removed && b.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && (caster is null || b.Caster == caster));

    /// <summary>Points a spell may hold now: every second level for the first three, levels 6, 11 and 16 for the last (read in the client).</summary>
    public bool CanLearn(int slot) => Points > 0 && Slots.TryGetValue(slot, out var known) && known.Spell is not null &&
        (slot == 3 ? known.Level < 3 && Level >= 6 + 5 * known.Level : slot is >= 0 and < 3 && known.Level < Spell.MaxLevel && Level >= 1 + 2 * known.Level);
}
