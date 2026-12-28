using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>
/// When and where a bot casts. The beta has nothing on it (its script says "cast slot 2", the server chose the rest), so all rules here are ours.
/// They go by what the file of a spell says: how it is aimed, whom it touches, how far it reaches. A few spells whose file does not
/// tell their use are named below.
/// </summary>
internal sealed class BotSpells(Bot bot)
{
    private const float FightRadius = 900, LowMana = .2f, ManaForMinions = .6f, ManaForMonsters = .4f;
    private const float LongCooldown = 60, HurtEnough = .6f, FarToWalk = 5000;

    /// <summary>Never cast in a fight, see <see cref="Travel"/>.</summary>
    private const string Teleport = "Gate";
    /// <summary>They heal or refresh their target: for the weakest friend in reach, below this share of health.</summary>
    private static readonly Dictionary<string, float> Heals = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AstralBlessing"] = .7f, ["Imbue"] = .7f, ["DivineBlessing"] = .7f, ["RemoveScurvy"] = .7f, ["TriumphantRoar"] = .8f, ["Bloodlust"] = .6f, ["Meditate"] = .5f, ["Wish"] = .4f,
        ["Entrench"] = .5f, ["AnimateVitalis"] = .75f,
    };
    /// <summary>They save a life: only for somebody about to die.</summary>
    private static readonly HashSet<string> Rescues = new(StringComparer.OrdinalIgnoreCase) { "UndyingRage", "Intervention", "ChronoShift" };
    /// <summary>Their file has a range that covers the whole map, or more than the script of the spell uses.</summary>
    private static readonly Dictionary<string, float> Reaches = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EnchantedCrystalArrow"] = 2500, ["CannonBarrage"] = 1500, ["WildCards"] = 1000, ["RiftWalk"] = 700, ["Destiny"] = 1200, ["FallenOne"] = 25000,
        // Gavd's plants grow from a vine within 150 of him: its roots reach 200, its thorns 400.
        ["AnimateTrapper"] = 300, ["AnimateThornspitter"] = 500,
    };
    /// <summary>Twitch's spells for enemies that carry his poison.</summary>
    private static readonly HashSet<string> ForPoisoned = new(StringComparer.OrdinalIgnoreCase) { "DebilitatingPoison", "Expunge" };

    /// <summary>They only hold, frighten or link: a careful bot does not spend them on lane minions.</summary>
    private static readonly HashSet<string> NotForMinions = new(StringComparer.OrdinalIgnoreCase) { "Tattoo", "Pacify", "Terrify", "PuncturingTaunt", "MegaAdhesive", "WallOfPain", "Crystallize" };
    /// <summary>They hide a champion: of use on the way to an enemy, and to get away from one.</summary>
    private static readonly HashSet<string> Hidings = new(StringComparer.OrdinalIgnoreCase) { "Ambush", "HideInShadows", "ShadowWalk" };
    private const float HidesFrom = 450, HidesUntil = 1300;

    private readonly Dictionary<string, bool> _toggles = [];
    /// <summary>Toggles that hurt whoever stands near, and nobody beyond their radius: Lich attacks many champions from outside that of Defile.</summary>
    private static readonly HashSet<string> Auras = ["Defile", "AuraofDespair", "BurningAgony"];

    private Unit Hero => bot.Hero;
    private Fighter Me => bot.Me;
    private World World => bot.World;

    /// <summary>A careful bot, during its tasks: casts the first spell that is of use now, the last one first.</summary>
    public bool Act(Unit? prey)
    {
        if (bot.HealthShare < .35f && bot.Enemies(UnitKind.Hero, FightRadius).Any() && Summon("SummonerHeal")) return true;
        // The first thing Rob does out of his hiding is Vital Blow, which then stuns.
        if (prey is not null && Stalks(prey)) return TryCast(2, prey);
        foreach (var slot in (int[])[3, 0, 1, 2])
        {
            if (prey is { Kind: not UnitKind.Hero } && !IsWorthMinions(slot, prey)) { if (TryCast(slot, null)) return true; }
            else if (TryCast(slot, prey)) return true;
        }
        return false;
    }

    /// <summary>Rob comes closer without a blow, hidden, until Vital Blow reaches.</summary>
    public bool Stalks(Unit prey) => bot.IsCareful && prey.Kind == UnitKind.Hero && Me.CountBuffs("Ambush") > 0 && Me.Slots[2].Spell?.Name == "VitalBlow" && IsReady(2);

    /// <summary>A careful bot that is chased: what helps without standing still.</summary>
    public bool Escape()
    {
        if (bot.HealthShare < .35f && Summon("SummonerHeal")) return true;
        var chaser = bot.Enemies(UnitKind.Hero, FightRadius).MinBy(bot.DistanceTo);
        if (chaser is null) return false;
        if (Summon("SummonerHaste")) return true;
        for (var slot = 0; slot < 4; slot++)
            if (Me.Slots[slot].Spell is { } hiding && Hidings.Contains(hiding.Name)) { if (IsReady(slot) && !World.Spells.IsHidden(Hero) && Cast(slot, Hero.Position, Hero)) return true; }
            else if (Me.Slots[slot].Spell is { } spell && (spell.Affects.HasFlag(Affects.Instant) || Rescues.Contains(spell.Name) || spell.Name == "Entrench") && !Dashes(spell) && TryCast(slot, chaser)) return true;
        return false;
    }

    private static bool Dashes(Spell spell) => spell.Name is "LeapStrike" or "Headbutt" or "Slash" or "RiftWalk" or "RocketJump";

    private bool Summon(string name)
    {
        for (var slot = Fighter.SummonerSlots; slot < Fighter.SummonerSlots + 2; slot++)
            if (Me.Slots.GetValueOrDefault(slot)?.Spell?.Name == name && IsReady(slot)) return Cast(slot, Hero.Position, Hero);
        return false;
    }

    /// <summary>On minions only with mana to spare, never the ultimate, and an area spell only for several of them.</summary>
    private bool IsWorthMinions(int slot, Unit prey)
    {
        var isMonster = prey.Kind == UnitKind.Monster;
        if (slot == 3 && !(prey.Character is "Dragon" or "Worm") || bot.ManaShare < (isMonster ? ManaForMonsters : ManaForMinions) || Me.Slots[slot].Spell is not { } spell || !isMonster && NotForMinions.Contains(spell.Name)) return false;
        return spell.Aim is Aim.Target || prey.MaxHealth > 1000 || World.Units.Count(u => u.Kind == prey.Kind && !u.IsDead && u.Team == prey.Team && Vector2.Distance(u.Position, prey.Position) < 300) >= 3;
    }

    private bool IsReady(int slot) => Me.Slots.GetValueOrDefault(slot) is { Spell: { } spell, Level: > 0, Sealed: false, Allowed: true, IsCharged: true } known
        && World.Time >= known.ReadyAt && Me.Mana >= spell.ManaCost(known.Level) + known.ExtraMana && (Me.CanCast || spell.WorksWhileDisabled) && !World.Spells.IsCasting(Hero);

    /// <summary>Casts a spell if it is ready and of use against this enemy, or for a friend. False when nothing was cast.</summary>
    public bool TryCast(int slot, Unit? foe)
    {
        if (!IsReady(slot) || Me.Slots[slot].Spell is not { } spell || spell.Name == Teleport) return false;
        if (foe is not null && (foe.IsDead || !World.CanTarget(Hero, foe))) foe = null;
        if (IsToggle(spell)) return !IsOn(spell) && IsWanted(spell, foe) && Cast(slot, foe!.Position, spell.Aim == Aim.Target ? foe : Hero);
        if (Heals.TryGetValue(spell.Name, out var limit)) return Help(slot, spell, limit);
        if (Rescues.Contains(spell.Name)) return bot.Enemies(UnitKind.Hero, FightRadius).Any() && Help(slot, spell, .25f);
        if (spell.Name == "FallenOne") return World.Units.FirstOrDefault(u => u.Kind == UnitKind.Hero && World.CanTarget(Hero, u) && u.Health < .3f * u.MaxHealth) is not null && !bot.Enemies(UnitKind.Hero, 600).Any() && Cast(slot, Hero.Position, Hero);
        if (foe is null || bot.IsCareful && !IsWorthWaiting(spell, slot, foe)) return false;

        var distance = bot.DistanceTo(foe);
        var (hitsEnemies, helpsFriends) = (spell.Affects.HasFlag(Affects.Enemies), spell.Affects.HasFlag(Affects.Friends));
        var reach = Reaches.GetValueOrDefault(spell.Name, spell.Range);
        switch (spell.Aim)
        {
            case Aim.Target:
                if (hitsEnemies)
                {
                    // Some spells do not take champions: a minion beside will do.
                    var target = World.Spells.Suits(spell, Hero, foe) ? foe : bot.Enemies(UnitKind.Minion, reach).FirstOrDefault(u => World.Spells.Suits(spell, Hero, u));
                    if (target is null) return false;
                    // Tabu's spells reach no further than his blows, and those count his own size too: he takes the last step.
                    var step = reach < 300 && Hero.AttackRange >= reach ? Hero.Radius : 0;
                    var gap = bot.DistanceTo(target) - reach - target.Radius;
                    return gap <= step && (Cast(slot, target.Position, target) || gap > 0);
                }
                if (distance > FightRadius || foe.Kind != UnitKind.Hero) return false;
                var friend = World.Spells.Suits(spell, Hero, Hero) ? Hero : World.Units.FirstOrDefault(u => u.Team == Hero.Team && bot.DistanceTo(u) <= reach && World.Spells.Suits(spell, Hero, u));
                return friend is not null && Cast(slot, friend.Position, friend);
            case Aim.Area:
                return Ahead(foe, spell) is var place && Vector2.Distance(Hero.Position, place) <= reach && Cast(slot, place, null);
            case Aim.Cone:
                return distance <= Math.Min(spell.ConeDistance, 1000) && Cast(slot, foe.Position, null);
            case Aim.Location or Aim.TargetOrLocation:
                // A trap lies next to the champion, on the side of the enemy.
                if (reach < 400) return distance <= FightRadius && Cast(slot, Hero.Position + Vector2.Normalize(foe.Position - Hero.Position) * Math.Min(reach, distance), null);
                return Ahead(foe, spell) is var aim && Vector2.Distance(Hero.Position, aim) <= reach && Cast(slot, aim, null);
            case Aim.SelfArea:
                return distance <= (hitsEnemies ? Math.Min(spell.Radius, reach > 0 ? Math.Max(reach, spell.Radius) : spell.Radius) : FightRadius) && distance <= FightRadius + 300
                    && (!hitsEnemies || helpsFriends || World.Spells.Suits(spell, Hero, foe)) && Cast(slot, Hero.Position, Hero);
            default:
                if (bot.IsCareful && Hidings.Contains(spell.Name)) return foe.Kind == UnitKind.Hero && distance is > HidesFrom and < HidesUntil && !World.Spells.IsHidden(Hero) && Cast(slot, Hero.Position, Hero);
                if (ForPoisoned.Contains(spell.Name)) return distance <= spell.Radius && IsPoisoned(foe) && Cast(slot, Hero.Position, Hero);
                // Pick a Card is cast a second time to take the card, and Wuju Style has its buff at all times while it is ready.
                return distance <= Math.Max(Hero.AttackRange + 150, 400) && (!IsOn(spell) || spell.Name is "PickACard" or "WujuStyle") && Cast(slot, Hero.Position, Hero);
        }
    }

    /// <summary>Ours: a careful bot keeps a spell that takes a minute or more to come back for an enemy already hurt, or for a fight against several.</summary>
    private bool IsWorthWaiting(Spell spell, int slot, Unit foe) => slot != 3 || spell.Cooldown(Me.Slots[slot].Level) < LongCooldown
        || foe.Health < HurtEnough * foe.MaxHealth || bot.HealthShare < HurtEnough && foe.Kind == UnitKind.Hero || bot.Enemies(UnitKind.Hero, FightRadius).Count() > 1;

    /// <summary>
    /// Ours: Twisted Fate leaves his fountain with Gate, to the turret of his own that stands nearest to the front of his lane. False when he had better walk.
    /// </summary>
    public bool Travel(Vector2 to)
    {
        var slot = Enumerable.Range(0, 4).FirstOrDefault(s => Me.Slots[s].Spell?.Name == Teleport, -1);
        if (slot < 0 || !IsReady(slot) || Vector2.Distance(Hero.Position, to) < FarToWalk) return false;
        var turret = World.Turrets.Where(t => t.Turret.Team == Hero.Team && !t.Unit.IsDead).MinBy(t => Vector2.Distance(t.Unit.Position, to)).Unit;
        if (turret is null || Vector2.Distance(Hero.Position, turret.Position) < FarToWalk || World.Units.Any(u => u is { Kind: UnitKind.Hero, IsDead: false } && u.Team != Hero.Team && u.IsSeenBy(Hero.Team) && Vector2.Distance(u.Position, turret.Position) < FightRadius)) return false;
        return Cast(slot, World.Nearest(turret.Position + Vector2.Normalize(Hero.Position - turret.Position) * 250), null);
    }

    private bool IsPoisoned(Unit foe) => World.Spells.Of(foe).Buffs.Any(b => b.Name.StartsWith("DeadlyVenom", StringComparison.OrdinalIgnoreCase));

    private bool Help(int slot, Spell spell, float limit)
    {
        var everywhere = spell.Range > 9000;
        var weakest = spell.Aim is Aim.Self || spell.Aim == Aim.SelfArea && !everywhere ? Hero
            : bot.Friends(everywhere ? float.MaxValue : spell.Range).Where(u => World.Spells.Suits(spell, Hero, u)).MinBy(u => u.Health / u.MaxHealth);
        if (weakest is null || weakest.Health > limit * weakest.MaxHealth) return false;
        // Nobody stands still to heal in front of an enemy, and the fountain does it better.
        if (spell.ChannelTime > 0 && bot.Enemies(UnitKind.Hero, FightRadius).Any() || bot.DistanceHome < 1100) return false;
        return Cast(slot, weakest.Position, weakest);
    }

    /// <summary>Easy bots aim at where the enemy is; careful ones at where it will be, if it goes on walking.</summary>
    private Vector2 Ahead(Unit foe, Spell spell)
    {
        if (!bot.IsCareful || foe.Path.Count == 0 || foe.Path[0] == foe.Position) return foe.Position;
        var delay = spell.CastTime + (spell.MissileSpeed > 300 ? bot.DistanceTo(foe) / spell.MissileSpeed : 0);
        var step = Math.Min(foe.Speed * delay, Vector2.Distance(foe.Position, foe.Path[0]));
        return foe.Position + Vector2.Normalize(foe.Path[0] - foe.Position) * step;
    }

    // Spells that stay on until they are cast again

    private bool IsOn(Spell spell) => Me.CountBuffs(spell.Name) > 0;

    /// <summary>Its script takes away the buff of the same name when it is there.</summary>
    private bool IsToggle(Spell spell)
    {
        if (_toggles.TryGetValue(spell.Name, out var known)) return known;
        return _toggles[spell.Name] = spell.Script is { } script && new[] { "SelfExecute", "TargetExecute" }.Any(e => script.Events.GetValueOrDefault(e)?.Any(b =>
            b.Kind == "IfHasBuff" && b.Params.GetValueOrDefault("BuffName") is string buff && buff.Equals(spell.Name, StringComparison.OrdinalIgnoreCase)) == true);
    }

    private bool IsWanted(Spell spell, Unit? foe)
    {
        if (foe is null || bot.ManaShare < LowMana || bot.HealthShare < .4f && spell.Name == "Enrage") return false;
        var distance = bot.DistanceTo(foe);
        if (spell.Name == "Powerball") return foe.Kind == UnitKind.Hero && distance is > 400 and < 1200;
        var reach = spell.Aim == Aim.Area ? spell.Range : Auras.Contains(spell.Name) ? spell.Radius : Math.Max(Hero.AttackRange, 250) + 150;
        return distance <= reach && (foe.Kind == UnitKind.Hero || bot.ManaShare > (foe.Kind == UnitKind.Monster ? ManaForMonsters : ManaForMinions));
    }

    /// <summary>Switches off what costs mana with every second or blow, once there is nothing left to fight.</summary>
    public void EndToggles()
    {
        for (var slot = 0; slot < 4; slot++)
            if (Me.Slots[slot].Spell is { } spell && IsToggle(spell) && IsOn(spell) && spell.Name is not ("Powerball" or "InjectSpiderlings") && IsReady(slot)
                && (bot.ManaShare < LowMana / 2 || Auras.Contains(spell.Name) && !World.Units.Any(u => World.CanTarget(Hero, u) && bot.DistanceTo(u) <= spell.Radius + 150) || !bot.Enemies(UnitKind.Hero, FightRadius).Any() && !bot.Enemies(UnitKind.Minion, FightRadius).Any()))
                Cast(slot, Hero.Position, Hero);
    }

    private bool Cast(int slot, Vector2 at, Unit? target)
    {
        var before = Me.Slots[slot].ReadyAt;
        World.Spells.Request(Hero, slot, at, at, target?.Id ?? 0);
        return World.Spells.IsCasting(Hero) || Me.Slots[slot].ReadyAt != before;
    }
}
