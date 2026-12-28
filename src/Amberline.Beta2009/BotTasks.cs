using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>One thing a bot may do. The numbers without another remark are those of the Task*.luaobj files of the beta.</summary>
internal abstract class BotTask(Bot bot, string name)
{
    protected Bot Bot { get; } = bot;
    protected Unit Hero => Bot.Hero;
    public string Name { get; } = name;
    public float Priority { get; protected set; }
    /// <summary>The task has no object any more and leaves the list.</summary>
    public bool IsDone { get; protected set; }
    /// <summary>Whom the bot fights in this task.</summary>
    public virtual Unit? Prey => null;

    public abstract void Update();
    public virtual void Begin() => Bot.World.StopAttack(Hero);
    public virtual void Tick() { }
}

/// <summary>
/// The script gives this task a priority but leaves it empty, except for four champions (Annie, Sivir, Soraka, Tristana), for whom it casts
/// a spell drawn by lot when the task begins. Here all champions do as those four.
/// </summary>
internal sealed class CastSpellTask(Bot bot) : BotTask(bot, "CastSpell")
{
    private const int Tries = 22;

    public override Unit? Prey => Hero.Target;

    // A careful bot casts during its other tasks.
    public override void Update() => Priority = !Bot.IsCareful && Hero.Target is { IsDead: false } ? Bot.ManaShare * .8f * 2 * .3f : 0;

    public override void Begin()
    {
        for (var i = 0; i < Tries; i++) if (Bot.Casts.TryCast(Random.Shared.Next(4), Hero.Target)) return;
    }
}

/// <summary>Goes back to the spawn point: the more it is hurt, the more it wants to.</summary>
internal sealed class RetreatTask(Bot bot) : BotTask(bot, "Retreat")
{
    private const float ByDistance = .25f, BurstDamage = 110, BurstSeconds = 2, CloseToHome = .9f;
    // Ours, for a careful bot.
    private const float Calm = .6f, BurstShare = .25f, Outnumbered = .35f, SafeToRecall = 1200, NotWorthRecall = 3000;
    /// <summary>It keeps running this long after the danger: one step out of it, it turned back into it, up to four times a second.</summary>
    private const float KeepsRunning = 2;
    private const float CalmHeroes = 2000, CalmMinions = 1300, StopMinions = 500;

    /// <summary>The highest health of each second.</summary>
    private readonly Dictionary<int, float> _health = [];
    private float _runsUntil;

    public override void Update()
    {
        var closeness = Math.Max(1 - Bot.DistanceHome / Bot.Bots.MaxTravel, 0);
        var hurt = Math.Max(1 - Bot.HealthShare, 0);
        if (closeness > CloseToHome && hurt > 0) hurt = 1;
        Priority = (ByDistance * closeness + 1 - ByDistance) * hurt;

        var second = (int)Bot.World.Time;
        foreach (var old in _health.Keys.Where(s => s < second - BurstSeconds).ToArray()) _health.Remove(old);
        _health[second] = Math.Max(_health.GetValueOrDefault(second), Hero.Health);
        var lost = _health.GetValueOrDefault(second - (int)BurstSeconds) - Hero.Health;
        if (Bot.IsCareful)
        {
            Priority *= Calm;
            if (Bot.IsUnderTurret(Hero.Position)) Priority = .9f;
            if (Bot.IsGoingHome) Priority = .95f;
            if (lost > BurstShare * Hero.MaxHealth || Bot.Odds() < Outnumbered) Priority = 1;
            if (Priority >= .9f) _runsUntil = Bot.World.Time + KeepsRunning;
            else if (Bot.Active == this && Bot.World.Time < _runsUntil) Priority = .9f;
        }
        else if (lost > BurstDamage) Priority = 1;
    }

    public override void Begin()
    {
        base.Begin();
        Bot.Go(Bot.Home);
    }

    public override void Tick()
    {
        var isCasting = Bot.World.Spells.IsCasting(Hero);
        if (Bot.IsCareful)
        {
            var isChased = Bot.Enemies(UnitKind.Hero, SafeToRecall).Any() || Bot.Enemies(UnitKind.Minion, isCasting ? StopMinions : 700).Any() || Bot.IsUnderTurret(Hero.Position);
            if (isCasting) { if (isChased) Bot.Go(Bot.Home); return; }
            if (isChased) { if (Bot.Casts.Escape()) return; }
            // Begun with room to spare: at the edge of what stops it, two recalls out of three were given up.
            else if (Bot.IsGoingHome && Bot.DistanceHome > NotWorthRecall && !Bot.Enemies(UnitKind.Hero, CalmHeroes).Any() && !Bot.Enemies(UnitKind.Minion, CalmMinions).Any()) { Bot.Recall(); if (Bot.World.Spells.IsCasting(Hero)) return; }
        }
        // The server of the time kept a champion going to its goal; here an order is lost when the champion cannot move at that moment.
        if (!isCasting && Hero.Path.Count == 0 && Bot.DistanceHome > 200) Bot.Go(Bot.Home);
    }
}

/// <summary>Attacks the weakest enemy minion near by.</summary>
internal sealed class KillMinionTask(Bot bot) : BotTask(bot, "KillLowHPMinion")
{
    private const float Engage = 500, Fight = 50;
    /// <summary>Ours: a careful bot holds its blow for a minion that others will have brought this low within so many seconds, and shifts its feet meanwhile.</summary>
    private const float Patience = 1, SideStep = 60;
    private Unit? _prey;
    private bool _waits;

    public override Unit? Prey => _waits ? null : _prey;

    public override void Update()
    {
        // The arm is already raised: another target would lose the blow.
        if (Bot.IsCareful && _prey is { IsDead: false } && Hero.Target == _prey && !float.IsPositiveInfinity(Hero.HitAt)) { Priority = .45f; return; }
        _waits = false;
        _prey = Find();
        Priority = _prey is null ? 0 : .45f;
    }

    private Unit? Find()
    {
        var near = Bot.Enemies(UnitKind.Minion, Hero.AttackRange + Engage);
        if (!Bot.IsCareful) return near.MinBy(u => u.Health);
        // Ours: no walk under a turret, and first those that one blow kills, counted at the moment when it lands.
        var prey = near.Where(u => !Bot.IsUnderTurret(Bot.PlaceToAttack(u))).Select(u => (Unit: u, Left: u.Health - Wear(u) * BlowIn(u), Wear: Wear(u), Blow: Hero.AttackDamage * 100 / (100 + Math.Max(0, u.Armor)))).ToArray();
        if (prey.Where(p => p.Left <= p.Blow && p.Left > 0).OrderBy(p => p.Left).FirstOrDefault() is { Unit: { } ripe }) return ripe;
        if (prey.Where(p => p.Wear > 0 && p.Left > 0 && (p.Left - p.Blow) / p.Wear < Patience).OrderBy(p => (p.Left - p.Blow) / p.Wear).FirstOrDefault() is { Unit: { } soon }) { _waits = true; return soon; }
        return prey.OrderBy(p => p.Unit.Health).FirstOrDefault().Unit;
    }

    /// <summary>What the units that attack a minion take from it in a second.</summary>
    private float Wear(Unit minion) => Bot.World.Units.Where(u => u.Target == minion && u != Hero && !u.IsDead && Vector2.Distance(u.Position, minion.Position) <= u.AttackRange + u.Radius + minion.Radius + 50)
        .Sum(u => u.AttackDamage / u.AttackDelay * World.DamageRatio(u, minion)) * 100 / (100 + Math.Max(0, minion.Armor));

    /// <summary>Seconds until a blow at this minion lands: the walk, the rest of the last blow, the arm and the missile.</summary>
    private float BlowIn(Unit minion)
    {
        var walk = Math.Max(0, Bot.DistanceTo(minion) - Hero.AttackRange - Hero.Radius - minion.Radius) / Math.Max(1, Hero.Speed);
        return Math.Max(walk, Hero.NextAttack - Bot.World.Time) + Hero.AttackWindup + (Hero.MissileSpeed > 0 ? Math.Min(Bot.DistanceTo(minion), Hero.AttackRange) / Hero.MissileSpeed : 0);
    }

    /// <summary>In reach of the minion, from one foot to the other: a champion that stands still strikes by itself.</summary>
    private void Wait(Unit minion)
    {
        var way = Hero.Position - minion.Position;
        if (way.LengthSquared() < 1) way = Vector2.UnitX;
        way = Vector2.Normalize(way);
        var side = new Vector2(-way.Y, way.X) * ((int)(Bot.World.Time * 2) % 2 == 0 ? SideStep : -SideStep);
        Bot.World.MoveHero(Hero, minion.Position + way * (Hero.AttackRange + Hero.Radius) + side);
    }

    public override void Begin() { base.Begin(); Tick(); }

    public override void Tick()
    {
        if (_prey is null) return;
        if (_waits) Wait(_prey);
        else if (Bot.DistanceTo(_prey) < Hero.AttackRange + Fight) Bot.Attack(_prey);
        else Bot.Go(_prey.Position);
    }
}

/// <summary>Attacks the nearest enemy building.</summary>
internal sealed class KillStructureTask(Bot bot) : BotTask(bot, "KillNearbyStruct")
{
    private const float Engage = 800, Fight = 200, AlmostDown = .2f;
    private Unit? _prey;

    public override void Update()
    {
        // The script does not look whether the building can be hurt; without that a bot would stand before a closed one for ever.
        _prey = Bot.Bots.Structures.Where(s => Bot.DistanceTo(s) < Hero.AttackRange + Engage && Bot.World.CanTarget(Hero, s)).MinBy(Bot.DistanceTo);
        if (_prey is not null && Bot.IsCareful && Bot.IsUnderTurret(Bot.PlaceToAttack(_prey))) _prey = null;
        var left = _prey is null ? 0 : _prey.Health / _prey.MaxHealth;
        Priority = _prey is null ? 0 : left < AlmostDown ? 1 - left : .4f;
        // Ours: before the minions, which come first in the script, while the other team is short of champions or none of them is near.
        if (_prey is not null && Bot.IsCareful && (Bot.Advantage > 0 || !Bot.Enemies(UnitKind.Hero, 1500).Any())) Priority = Math.Max(Priority, .47f);
    }

    public override void Tick()
    {
        if (_prey is null) return;
        if (Bot.DistanceTo(_prey) < Hero.AttackRange + Fight) Bot.Attack(_prey); else Bot.Go(_prey.Position);
    }
}

/// <summary>Follows the minions of a lane. Bots of a team spread, because a lane is worth less when others are in it.</summary>
internal sealed class PushLaneTask(Bot bot, Lane lane) : BotTask(bot, $"Push Lane {(int)lane}")
{
    private const float TooNear = 75, Stop = 150, GoAgain = 300;
    /// <summary>
    /// Ours: a careful bot keeps to one lane, where the script changes with every small difference. A champion alone in its team plays in the
    /// middle, at every level.
    /// </summary>
    private const float OtherLane = .08f;

    /// <summary>The script takes the nearest minion. Ours, for a careful bot: the foremost one, or it stood behind the last of them while the others fought.</summary>
    private Unit? Nearest() => Bot.IsCareful ? Bot.FrontOf(lane) : Bot.Bots.MinionsOf(Hero.Team, lane).Where(u => Bot.DistanceTo(u) > TooNear).MinBy(Bot.DistanceTo);

    public override void Update()
    {
        Priority = 0;
        if (Nearest() is not { } minion) return;
        var team = Bot.World.Units.Count(u => u.Kind == UnitKind.Hero && u.Team == Hero.Team);
        var others = Bot.Bots.All.Count(b => b != Bot && b.Hero.Team == Hero.Team && b.Active?.Name == Name);
        Priority = .3f * (1 - Bot.DistanceTo(minion) / Bot.Bots.MaxTravel) * .2f + .24f + (float)(team - others) / team * .04f + (Bot.Active == this ? .05f : 0) + Random.Shared.NextSingle() * .03f;
        // Taken from the others rather than given to this one: the fight against a minion is worth 0.45, and must stay above any lane.
        if (lane != Bot.HomeLane && (team == 1 || Bot.IsCareful)) Priority -= OtherLane;
    }

    public override void Begin() { base.Begin(); Follow(Nearest()); }

    private void Follow(Unit? minion)
    {
        if (minion is null) return;
        // Ours: waits outside while a turret has nobody else to shoot at.
        if (Bot.IsCareful && Bot.IsUnderTurret(minion.Position)) { if (Hero.Path.Count > 0) Bot.Stop(); return; }
        Bot.Go(minion.Position);
    }

    public override void Tick()
    {
        var minion = Nearest();
        var distance = minion is null ? Bot.Bots.MaxTravel : Bot.DistanceTo(minion);
        if (Hero.Path.Count == 0) { if (distance > GoAgain) Follow(minion); }
        else if (distance < Stop) Bot.Stop();
        else if (Bot.IsCareful) Follow(minion);
    }
}

/// <summary>Goes to a building of its own team that was hurt in the last 20 seconds.</summary>
internal sealed class DefendTask(Bot bot, Unit structure) : BotTask(bot, $"Defend {structure.Id:x}")
{
    private const float Worth = .3f, WorthWhenThere = .5f, Lasts = 20, Near = 150, Far = 750;
    /// <summary>Ours: the script's value is always lower than that of a lane.</summary>
    private const float CarefulWorth = .6f;
    /// <summary>Ours: a building is worth half to who is there. A careful bot that has been there remembers it, or it left and came back at each step over the line.</summary>
    private const float Remembers = 5, KeepsTo = .05f;
    private float _wasThere = float.NegativeInfinity;

    public override void Update()
    {
        // An inhibitor comes back; the others leave the script's list when they fall.
        if (structure.IsDead && structure.Kind != UnitKind.Inhibitor) { IsDone = true; Priority = 0; return; }
        Priority = 0;
        var age = Bot.Bots.SinceHurt(structure);
        if (age > Lasts || structure.IsDead) return;
        var distance = Bot.DistanceTo(structure);
        if (distance < Far) _wasThere = Bot.World.Time;
        var isThere = Bot.IsCareful ? Bot.World.Time - _wasThere < Remembers : distance < Far;
        var worth = (Bot.IsCareful ? CarefulWorth : Worth) * (isThere ? WorthWhenThere : 1);
        Priority = worth * (Bot.Bots.MaxTravel - distance) / Bot.Bots.MaxTravel * (1 - age / Lasts) + (Bot.IsCareful && Bot.Active == this ? KeepsTo : 0);
    }

    public override void Begin() { base.Begin(); Bot.Go(structure.Position); }

    public override void Tick()
    {
        var distance = Bot.DistanceTo(structure);
        if (Hero.Path.Count == 0) { if (distance > Far) Bot.Go(structure.Position); }
        else if (distance < Near) Bot.Stop();
    }
}

/// <summary>Buys six cheap items, one after the other. The script knows no others. A careful bot shops by itself whenever it is at the shop.</summary>
internal sealed class BuyItemTask(Bot bot) : BotTask(bot, "Buy Item")
{
    /// <summary>Boots, health potion, regrowth and rejuvenation items, dagger, cloth armor.</summary>
    private static readonly int[] ToBuy = [1001, 2003, 1006, 1007, 1042, 1029];
    private const float NearShop = 500, Close = 3000, Middle = 6000, Highest = .9f;
    private int _next;

    private int Price => Bot.Bots.Items.Find(ToBuy[_next]) is { } item ? Bot.Bots.Items.FullPrice(item) : 0;

    public override void Update()
    {
        Priority = 0;
        var (gold, price) = (Bot.Me.Gold, Price);
        if (Bot.IsCareful || price == 0 || gold < price || Bot.Bag.All.Count(s => s.Slot < Inventory.Size) >= Inventory.Size) return;
        var rich = gold > 2 * price ? 1.1f : 1;
        Priority = Math.Min(Highest, Bot.DistanceHome switch { < Close => .8f * rich, < Middle and var d => Middle / d * .2f * rich, _ => .2f * rich });
    }

    public override void Tick()
    {
        if (Bot.DistanceHome > NearShop) { Bot.Go(Bot.Home); return; }
        if (Hero.Path.Count > 0) Bot.Stop();
        if (Bot.Me.Gold <= Price || !Bot.Bots.Shop.IsNear(Hero) || !Bot.Bag.Buy(ToBuy[_next])) return;
        _next = (_next + 1) % ToBuy.Length;
        Update();
    }
}

/// <summary>Follows an enemy champion and attacks it.</summary>
internal sealed class KillHeroTask(Bot bot, Unit enemy) : BotTask(bot, $"Kill Hero {enemy.Character}")
{
    private const float Engage = 500, Worth = .5f, KitePeriod = 2, KiteDamage = 10;
    // Ours, for a careful bot: the odds it wants before a fight and during it, and how much more a weak enemy is worth.
    private const float OddsToStart = .9f, OddsToGoOn = .6f, WeakHealth = .35f, WeakBonus = .1f;

    private float _nextCheck, _health;
    private bool _isKited;

    public override Unit? Prey => enemy;

    public override void Update()
    {
        Priority = 0;
        CheckKiting();
        // The script never asks whether the team sees the enemy. A player has to, so a bot has to.
        if (_isKited || !Bot.World.CanTarget(Hero, enemy)) return;
        var (distance, engage) = (Bot.DistanceTo(enemy), Hero.AttackRange + Engage);
        if (distance < engage) Priority = Worth;
        else if (distance < 2 * engage) Priority = Worth * (1 - (distance - engage) / engage);
        if (!Bot.IsCareful || Priority == 0) return;
        if (Bot.Odds() < (Bot.Active == this ? OddsToGoOn : OddsToStart) || Bot.IsUnderTurret(Bot.PlaceToAttack(enemy))) Priority = 0;
        else if (enemy.Health < WeakHealth * enemy.MaxHealth) Priority += WeakBonus;
    }

    /// <summary>
    /// Every two seconds: when the enemy lost nothing although the bot runs after it, it is left alone until the next look.
    /// In the script the looks stop with the task, which would leave the bot without any fight for the rest of the game: taken as a mistake.
    /// </summary>
    private void CheckKiting()
    {
        if (Bot.World.Time < _nextCheck || Bot.Active != this && !_isKited) return;
        _nextCheck = Bot.World.Time + KitePeriod;
        _isKited = Bot.Active == this && enemy.Health >= _health - KiteDamage && Hero.Path.Count > 0;
        _health = enemy.Health;
    }

    public override void Begin()
    {
        base.Begin();
        (_health, _nextCheck) = (enemy.Health, Bot.World.Time + KitePeriod);
        Tick();
    }

    public override void Tick() { if (Bot.Casts.Stalks(enemy)) Bot.Go(enemy.Position); else Bot.Attack(enemy); }
}

/// <summary>Ours: waits in the grass for an enemy champion that comes closer, and only strikes once it is near: it sees nobody until then.</summary>
internal sealed class AmbushTask(Bot bot) : BotTask(bot, "Ambush")
{
    // Above a fight, 0.5, but below one against a weak enemy.
    private const float Worth = .55f, Sees = 1500, Alone = 800, Strikes = 350, GrassWithin = 450, Healthy = .5f, Odds = .9f, Waits = 4, Rests = 25;
    private Vector2? _grass;
    private float _until, _notBefore;

    public override void Update()
    {
        Priority = 0;
        if (!Bot.IsCareful || Bot.IsGoingHome || Bot.World.Time < _notBefore) return;
        if (Bot.Active == this && Bot.World.Time > _until) { Rest(); return; }
        var foe = Bot.Enemies(UnitKind.Hero, Sees).MinBy(Bot.DistanceTo);
        if (Bot.Active != this)
        {
            _grass = null;
            if (foe is null || Bot.DistanceTo(foe) < Near + 200 || !Comes(foe) || Bot.HealthShare < Healthy || Bot.Odds() < Odds || Bot.IsUnderTurret(Hero.Position)) return;
            _grass = Bot.World.GrassNear(Hero.Position, GrassWithin);
        }
        // Out of sight for a moment is no reason to come out.
        if (_grass is not { } grass || foe is not null && (Vector2.Distance(foe.Position, grass) < Near || foe.Health < .35f * foe.MaxHealth) || Bot.HealthShare < Healthy) { if (Bot.Active == this) Rest(); return; }
        // A minion in reach would be struck, and show where he stands.
        if (Bot.Enemies(UnitKind.Minion, Hero.AttackRange + Hero.Radius + 100).Any()) return;
        Priority = Worth;
    }

    private float Near => Math.Max(Hero.AttackRange, Strikes) + 100;
    /// <summary>On its way, and not at the minions of a lane, where it would stay.</summary>
    private bool Comes(Unit foe) => foe.Path.Count > 0 && !Bot.World.Units.Any(u => u is { Kind: UnitKind.Minion, IsDead: false, Birth: not null } && u.IsSeenBy(Hero.Team) && Vector2.Distance(u.Position, foe.Position) < Alone) && Vector2.Dot(foe.Path[0] - foe.Position, Hero.Position - foe.Position) > 0;
    private void Rest() => _notBefore = Bot.World.Time + Rests;

    public override void Begin() { base.Begin(); _until = Bot.World.Time + Waits; Tick(); }

    public override void Tick()
    {
        if (_grass is not { } grass) return;
        // To the middle of the cell: one step before it, everybody still sees it.
        if (Bot.DistanceTo(grass) > 10) Bot.Go(grass);
    }
}
