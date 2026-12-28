using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>How well a bot plays. The numbers are those that the lobby client sends; its list does not offer the third one, "hard".</summary>
internal enum BotLevel { Easy = 0, Medium = 1 }

/// <summary>
/// The champions that the server plays. They give the same orders as a player, through the same checks: nothing here changes health, gold,
/// mana or cooldowns, and a bot only knows the units that its team sees.
/// Easy follows the script of the beta (DATA/Scripts/Bot.luaobj and Task*.luaobj). Medium keeps the same tasks and adds rules of our own;
/// those are marked "careful" in the code.
/// </summary>
internal sealed class Bots
{
    /// <summary>Bot.luaobj starts after 1 s and thinks every 0.25 s.</summary>
    public const float FirstThought = 1, ThinkPeriod = .25f;

    private readonly Bot[] _bots;
    private readonly Dictionary<Unit, float> _health = [];
    private readonly Dictionary<Unit, float> _hurtAt = [];
    private readonly Dictionary<Lane, Vector2[]> _lanes;
    private readonly Dictionary<Team, TeamCamps> _camps;
    private readonly Dictionary<MonsterCamp, (float Health, float Damage, int Count)> _campStrength;
    private float _nextCampLook;

    public Bots(World world, ClientData data, Shop shop, ItemCatalog items, IEnumerable<(Unit Hero, BotLevel Level)> bots)
    {
        (World, Shop, Items) = (world, shop, items);
        _lanes = Enum.GetValues<Lane>().ToDictionary(lane => lane, lane => SummonersRift.LanePoints(data, lane));
        foreach (var unit in world.Units.Where(u => u.IsBuilding)) _health[unit] = unit.Health;
        // GetMaxTravelDistSquared is a function of the lost server: the distance between the two spawn points is our reading of it.
        MaxTravel = Vector2.Distance(world.SpawnOf(Team.Order), world.SpawnOf(Team.Chaos));
        _camps = SummonersRift.PlayerTeams.ToDictionary(team => team, team => new TeamCamps(this, team));
        _campStrength = Monsters.Camps.ToDictionary(camp => camp, camp => camp.Groups.Select(group => group.Select(name => new Unit(0, UnitKind.Monster, Team.Neutral, default, name, data.Character(name))).ToArray())
            .Select(group => (group.Sum(TimeToWear), group.Sum(u => u.AttackDamage / u.AttackDelay), group.Length)).MaxBy(g => g.Item1 * g.Item2));
        _bots = [.. bots.Select((bot, i) => new Bot(this, bot.Hero, bot.Level, data, FirstThought + i * ThinkPeriod / 10))];
    }

    public World World { get; }
    public Shop Shop { get; }
    public ItemCatalog Items { get; }
    public float MaxTravel { get; }
    public IReadOnlyList<Bot> All => _bots;

    /// <summary>For trials: the bots stay where they are, as targets.</summary>
    public bool Still { get; set; }
    /// <summary>Turrets, inhibitors and nexuses of both teams.</summary>
    public IEnumerable<Unit> Structures => _health.Keys;

    /// <summary>To call after each step of the world.</summary>
    public void Update()
    {
        if (World.Ended || _bots.Length == 0 || Still) return;
        foreach (var (unit, before) in _health.ToArray())
        {
            if (unit.Health < before) _hurtAt[unit] = World.Time;
            _health[unit] = unit.Health;
        }
        if (World.Time >= _nextCampLook)
        {
            _nextCampLook = World.Time + ThinkPeriod;
            foreach (var camps in _camps.Values) camps.Update();
        }
        foreach (var bot in _bots) bot.Update();
    }

    public TeamCamps CampsOf(Team team) => _camps[team];

    /// <summary>Health, counted as many times more as the armor makes it last.</summary>
    private static float TimeToWear(Unit unit) => unit.Health * (100 + Math.Max(0, unit.Armor)) / 100;

    /// <summary>
    /// Ours: whether these champions kill a camp for no more than this share of the health they have left. What the monsters gain with time and level comes from the notes of 2009;
    /// a player knew it by experience. The damage of spells is the guess of <see cref="Bot.DamageOf"/>.
    /// </summary>
    public bool IsWorthIt(MonsterCamp camp, IReadOnlyCollection<Unit> party, float mayCost, Unit[]? seen = null)
    {
        if (party.Count == 0) return false;
        var (health, damage, count) = seen is { Length: > 0 } ? (seen.Sum(TimeToWear), seen.Sum(u => u.AttackDamage / u.AttackDelay), seen.Length) : _campStrength[camp];
        if (seen is not { Length: > 0 })
        {
            var level = party.Max(u => World.Spells.LevelOf(u));
            health += camp.Groups[0][0] switch { "Dragon" => 220 * level, "Worm" => 125 * World.Time / 60 * 2, "AncientGolem" or "LizardElder" => 175 * level, _ => 50 * count };
        }
        // The first of several to fall no longer strikes: on average a little more than half of them do.
        var strikes = damage * (count + 1) / (2 * count);
        var seconds = health / party.Sum(u => Bot.DamageOf(World, u));
        return strikes * seconds * party.Average(u => 100 / (100 + Math.Max(0, u.Armor))) < mayCost * party.Sum(u => u.Health);
    }

    /// <summary>
    /// Ours: the lane that careful bots push together, or null while each keeps its own. It is the one where the fewest turrets of both teams are left,
    /// from the moment one inhibitor of the other team is open, or after 30 minutes. The teams meet there; when each took the lane that suits it,
    /// they traded inhibitors for an hour.
    /// </summary>
    public Lane? CommonLane(Team team)
    {
        const float together = 30 * 60;
        var lanes = World.Turrets.Where(t => t.Turret.Position <= 3).GroupBy(t => t.Turret.Lane)
            .Select(g => (Lane: g.Key, Left: g.Count(t => !t.Unit.IsDead), Theirs: g.Count(t => !t.Unit.IsDead && t.Turret.Team != team))).OrderBy(l => l.Left).ThenBy(l => l.Lane != Lane.Center).ToArray();
        return lanes.Length > 0 && (lanes.Any(l => l.Theirs == 0) || World.Time > together) ? lanes[0].Lane : null;
    }

    public float SinceHurt(Unit structure) => World.Time - _hurtAt.GetValueOrDefault(structure, float.NegativeInfinity);

    /// <summary>The living minions of a team in a lane, no further than 500 from its line (MAX_DIST_TO_LANE of TaskPushLane).</summary>
    public IEnumerable<Unit> MinionsOf(Team team, Lane lane) =>
        World.Units.Where(u => u is { Kind: UnitKind.Minion, IsDead: false, Birth: not null } && u.Team == team && u.LanePoints.Contains(_lanes[lane][4]) && DistanceToLane(u.Position, lane) < 500);

    private float DistanceToLane(Vector2 position, Lane lane)
    {
        var (points, nearest) = (_lanes[lane], float.MaxValue);
        for (var i = 1; i < points.Length; i++)
        {
            var way = points[i] - points[i - 1];
            var along = Math.Clamp(Vector2.Dot(position - points[i - 1], way) / way.LengthSquared(), 0, 1);
            nearest = Math.Min(nearest, Vector2.Distance(position, points[i - 1] + way * along));
        }
        return nearest;
    }
}

/// <summary>One champion played by the server: a list of tasks, of which the one with the highest priority acts.</summary>
internal sealed class Bot
{
    private const float FountainRadius = 1000;
    /// <summary>Health at which a careful bot goes home, and what it waits for there.</summary>
    private const float GoHomeHealth = .3f, HealthyAgain = .95f, ManaAgain = .8f;
    /// <summary>A careful bot brings this much gold to the shop, when it can buy something with it and is hurt a little.</summary>
    private const float GoldToSpend = 1500;
    /// <summary>And this much in any case: more would lie idle while the others already fight with theirs.</summary>
    private const float MuchGold = 2500;
    /// <summary>From here on the dead stay away long enough for a building to fall.</summary>
    internal const float LongDeaths = 20 * 60;
    private const int Potion = 2003;
    private const float PotionHealth = .6f, PotionPeriod = 20;

    private readonly List<BotTask> _tasks = [];
    private readonly int[] _wanted;
    private readonly HashSet<int> _replaced = [];
    private readonly Dictionary<string, float> _tastes = [];
    private readonly Lane _ownLane;
    private readonly CampTask _campTask;
    private float _nextThought, _nextPotion;

    public Bot(Bots bots, Unit hero, BotLevel level, ClientData data, float firstThought)
    {
        (Bots, Hero, Level, _nextThought) = (bots, hero, level, firstThought);
        Me = World.Spells.Of(hero);
        Bag = bots.Shop.Of(hero)!;
        Casts = new BotSpells(this);
        var place = World.Units.Where(u => u.Kind == UnitKind.Hero && u.Team == hero.Team).ToList().IndexOf(hero);
        _ownLane = ((Lane[])[Lane.Center, Lane.Left, Lane.Right, Lane.Left, Lane.Right])[place % 5];
        var file = data.Character(hero.Character);
        _wanted = [.. Enumerable.Range(1, 6).Select(i => (int)file.Number($"RecItems*RecItem{i}")).Where(id => bots.Items.Find(id) is { InStore: true })];
        foreach (var (stat, amount) in _wanted.SelectMany(id => bots.Items.Find(id)!.Stats))
            if (amount > 0) _tastes[stat] = _tastes.GetValueOrDefault(stat) + amount / bots.Items.Most(stat);

        // The order of Bot.luaobj. Among equals, the last of the list wins.
        _tasks.Add(new CastSpellTask(this));
        _tasks.Add(new RetreatTask(this));
        _tasks.Add(new KillMinionTask(this));
        _tasks.Add(new KillStructureTask(this));
        _tasks.Add(_campTask = new CampTask(this));
        _tasks.Add(new AmbushTask(this));
        foreach (var lane in Enum.GetValues<Lane>()) _tasks.Add(new PushLaneTask(this, lane));
        foreach (var structure in bots.Structures.Where(s => s.Team == hero.Team)) _tasks.Add(new DefendTask(this, structure));
        _tasks.Add(new BuyItemTask(this));
        foreach (var enemy in World.Units.Where(u => u.Kind == UnitKind.Hero && u.Team != hero.Team)) _tasks.Add(new KillHeroTask(this, enemy));
    }

    public Bots Bots { get; }
    public World World => Bots.World;
    public Unit Hero { get; }
    public Fighter Me { get; }
    public BotLevel Level { get; }
    public Inventory Bag { get; }
    public BotSpells Casts { get; }
    /// <summary>The lane a careful bot prefers: one champion in the middle, two on each side.</summary>
    public Lane HomeLane => IsCareful && World.Units.Count(u => u.Kind == UnitKind.Hero && u.Team == Hero.Team) > 1 && Bots.CommonLane(Hero.Team) is { } common ? common : _ownLane;
    /// <summary>Plays by our own additions to the script.</summary>
    public bool IsCareful => Level != BotLevel.Easy;
    public BotTask? Active { get; private set; }
    /// <summary>The camp it is at or on its way to.</summary>
    public MonsterCamp? Camp => Active == _campTask ? _campTask.Camp : null;
    /// <summary>A careful bot decided to go home, and does nothing else before it is healthy again.</summary>
    public bool IsGoingHome { get; private set; }

    /// <summary>How many more champions of its team are alive. Every player sees the deaths announced.</summary>
    public int Advantage => World.Units.Where(u => u is { Kind: UnitKind.Hero, IsDead: false }).Sum(u => u.Team == Hero.Team ? 1 : -1);

    public Vector2 Home => World.SpawnOf(Hero.Team);
    public Vector2 TheirHome => World.SpawnOf(Hero.Team == Team.Order ? Team.Chaos : Team.Order);
    /// <summary>The foremost minion of its side in a lane.</summary>
    public Unit? FrontOf(Lane lane) => Bots.MinionsOf(Hero.Team, lane).MinBy(u => Vector2.Distance(u.Position, TheirHome));
    public float DistanceHome => Vector2.Distance(Hero.Position, Home);
    public float HealthShare => Hero.Health / Hero.MaxHealth;
    /// <summary>A champion without mana counts as one with full mana: the script divides by the maximum, which only makes sense with some.</summary>
    public float ManaShare => Me.MaxMana > 0 ? Me.Mana / Me.MaxMana : 1;
    public float DistanceTo(Unit unit) => DistanceTo(unit.Position);
    public float DistanceTo(Vector2 place) => Vector2.Distance(Hero.Position, place);

    public void Update()
    {
        if (World.Time < _nextThought) return;
        _nextThought = World.Time + Bots.ThinkPeriod;
        LearnSpells();
        if (IsCareful) GoShopping();
        if (Hero.IsDead) { (Active, IsGoingHome) = (null, false); return; }
        if (IsCareful) { DecideToGoHome(); Drink(); }

        if (IsCareful && !IsGoingHome && DistanceHome < FountainRadius && !World.Spells.IsCasting(Hero) && FrontOf(HomeLane) is { } front && Casts.Travel(front.Position)) return;

        var best = _tasks[^1];
        for (var i = _tasks.Count - 1; i >= 0; i--)
        {
            var task = _tasks[i];
            task.Update();
            if (task.IsDone)
            {
                if (Active == task) Active = null;
                _tasks.RemoveAt(i);
            }
            else if (task.Priority > best.Priority) best = task;
        }

        // A spell on its way is only given up to run away.
        var isBusy = World.Spells.IsCasting(Hero);
        if (isBusy && best is not RetreatTask) return;
        Casts.EndToggles();
        if (best != Active && (Active is null || best.Priority > Active.Priority))
        {
            Active = best;
            best.Begin();
        }
        if (IsCareful && !isBusy && Active is not RetreatTask && Casts.Act(Active!.Prey)) return;
        Active!.Tick();
    }

    // Orders, the same ones that a player's client sends

    /// <summary>
    /// Ours, for a careful bot: who follows a unit that is still far away need not turn with each of its steps. With a new way four times a second, champions who
    /// run in a group were put back against each other each time on the screens of the players, and stayed behind their place there for up to twelve seconds.
    /// </summary>
    private const float SameWay = .2f;

    public void Go(Vector2 to)
    {
        var same = IsCareful ? Math.Max(100, SameWay * DistanceTo(to)) : 100;
        if (Hero.Target is null && Hero.Path.Count > 0 && Vector2.Distance(Hero.Destination, to) < same) return;
        World.MoveHero(Hero, to);
    }

    public void Attack(Unit target)
    {
        if (World.CanTarget(Hero, target)) World.AttackWithHero(Hero, target);
    }

    public void Stop() => World.StopHero(Hero);

    // What it knows

    /// <summary>The living enemies of a kind that its team sees, within a distance.</summary>
    public IEnumerable<Unit> Enemies(UnitKind kind, float within) =>
        World.Units.Where(u => u.Kind == kind && DistanceTo(u) <= within && World.CanTarget(Hero, u) && (kind != UnitKind.Minion || u.Birth is not null));

    public IEnumerable<Unit> Friends(float within) =>
        World.Units.Where(u => u is { Kind: UnitKind.Hero, IsDead: false } && u.Team == Hero.Team && DistanceTo(u) <= within);

    /// <summary>An enemy turret reaches this place and nobody takes its shots: two minions of ours or three champions. Or it already shoots at the bot.</summary>
    public bool IsUnderTurret(Vector2 place)
    {
        foreach (var turret in Bots.Structures)
        {
            if (turret is not { Kind: UnitKind.Turret, IsDead: false } || turret.Team == Hero.Team) continue;
            var reach = turret.AttackRange + turret.Radius + Hero.Radius + 50;
            if (Vector2.Distance(turret.Position, place) > reach) continue;
            // Three healthy champions share the shots.
            if (Hero.Health > .5f * Hero.MaxHealth && World.Units.Count(u => u is { Kind: UnitKind.Hero, IsDead: false } && u.Team == Hero.Team && u.Health > .5f * u.MaxHealth && Vector2.Distance(u.Position, turret.Position) <= reach + 400) >= 3) continue;
            if (turret.Target == Hero || World.Units.Count(u => u is { Kind: UnitKind.Minion, IsDead: false } && u.Team == Hero.Team && Vector2.Distance(u.Position, turret.Position) <= reach) < 2) return true;
        }
        return false;
    }

    /// <summary>Where the bot would stand to attack a unit.</summary>
    public Vector2 PlaceToAttack(Unit target)
    {
        var reach = Hero.AttackRange + Hero.Radius + target.Radius;
        return DistanceTo(target) <= reach ? Hero.Position : target.Position + Vector2.Normalize(Hero.Position - target.Position) * reach;
    }

    /// <summary>
    /// How the champions around stand against each other: health times damage of our side, over that of theirs. 1 is even.
    /// </summary>
    public float Odds()
    {
        const float around = 1200;
        var them = Enemies(UnitKind.Hero, around).ToArray();
        return them.Length == 0 ? float.PositiveInfinity : Strength(Friends(around)) / Strength(them);

        float Strength(IEnumerable<Unit> side)
        {
            float health = 0, damage = 0;
            foreach (var unit in side)
            {
                health += unit.Health;
                damage += DamageOf(World, unit);
            }
            return Math.Max(1, health * damage);
        }
    }

    /// <summary>What a champion does in a second. The weight of level and ability power is a guess of ours.</summary>
    public static float DamageOf(World world, Unit unit)
    {
        var fighter = world.Spells.Of(unit);
        return unit.AttackDamage / unit.AttackDelay + fighter.AbilityPower * .3f + fighter.Level * 8;
    }

    // Between fights

    private void LearnSpells()
    {
        while (Me.Points > 0)
        {
            // OnLevelUp of Bot.luaobj: UpgradeSpellsInOrder(4, 2, 3, 1). A careful bot first wants to have each spell once.
            int[] order = IsCareful ? [3, .. new[] { 0, 1, 2 }.OrderBy(slot => Me.Slots[slot].Level > 0)] : [3, 1, 2, 0];
            var slot = Array.Find(order, Me.CanLearn);
            if (!Me.CanLearn(slot)) return;
            World.Spells.Upgrade(Hero, slot);
        }
    }

    private void DecideToGoHome()
    {
        if (IsGoingHome) IsGoingHome = DistanceHome > FountainRadius || HealthShare < HealthyAgain || ManaShare < ManaAgain;
        // After a fight that was won, the buildings come first.
        else if (Advantage >= 2 && World.Time > LongDeaths) IsGoingHome = HealthShare < GoHomeHealth / 2;
        else IsGoingHome = HealthShare < GoHomeHealth || (Me.Gold >= MuchGold || Me.Gold >= GoldToSpend && HealthShare < .7f) && DistanceHome > FountainRadius && NextItem() is not null && !Enemies(UnitKind.Hero, 1500).Any();
    }

    private void Drink()
    {
        if (HealthShare > PotionHealth || World.Time < _nextPotion || DistanceHome < FountainRadius || World.Spells.IsCasting(Hero)) return;
        foreach (var (slot, stack) in Bag.All)
        {
            if (stack.Item.Id != Potion) continue;
            World.Spells.Request(Hero, Fighter.ItemSlots + slot, Hero.Position, Hero.Position, Hero.Id);
            _nextPotion = World.Time + PotionPeriod;
            return;
        }
    }

    public void Recall() => World.Spells.Request(Hero, Fighter.ItemSlots + Inventory.RecallSlot, Hero.Position, Hero.Position, Hero.Id);

    /// <summary>The items that the beta recommends for the champion, in their order, part by part.</summary>
    private void GoShopping()
    {
        if (!Bots.Shop.IsNear(Hero)) return;
        while (NextItem() is { } next)
            if (!Bag.Buy(next.Id))
            {
                // No room: the potions go first.
                if (Bag.All.FirstOrDefault(s => s.Stack.Item.Id == Potion) is not { Stack: not null } potion || !Bag.Sell(potion.Slot)) break;
            }
        if (Exchange() is var (sold, better) && Bag.Sell(sold)) Bag.Buy(better.Id);
        if (Bag.All.Count(s => s.Slot < Inventory.Size && s.Stack.Item.Id != Potion) < Inventory.Size - 1) while (Bag.CountOf(Potion) < 2 && Bag.Buy(Potion)) { }
    }

    private Item? NextItem()
    {
        var owned = Bag.All.SelectMany(s => Enumerable.Repeat(s.Stack.Item.Id, s.Stack.Count)).ToList();
        foreach (var id in _wanted)
            if (!owned.Remove(id) && !_replaced.Contains(id)) return Affordable(Bots.Items.Find(id)!, owned);
        return null;
    }

    /// <summary>
    /// Ours: the lists of the beta end with cheap items. Once a list is complete, the cheapest item makes room for a finished one that gives what the
    /// list gives, as soon as there is gold for it.
    /// </summary>
    private (int Slot, Item Better)? Exchange()
    {
        var bag = Bag.All.Where(s => s.Slot < Inventory.Size).ToArray();
        if (bag.Length < Inventory.Size || _wanted.Any(id => !Bag.Has(id) && !_replaced.Contains(id))) return null;
        var (slot, cheapest) = bag.Where(s => s.Stack.Item.CanBeSold && s.Stack.Item.Stats.GetValueOrDefault("FlatMovementSpeedMod") == 0).MinBy(s => Bots.Items.FullPrice(s.Stack.Item));
        if (cheapest is null) return null;
        var gold = Me.Gold + Bots.Items.SellPrice(cheapest.Item);
        var better = Bots.Items.Finished.Where(i => !Bag.Has(i.Id) && Bots.Items.FullPrice(i) > Bots.Items.FullPrice(cheapest.Item) * 1.5f && i.Stats.GetValueOrDefault("FlatMovementSpeedMod") == 0).MaxBy(Worth);
        if (better is null || Worth(better) <= 0 || Bots.Items.FullPrice(better) > gold) return null;
        _replaced.Add(cheapest.Item.Id);
        return (slot, better);
    }

    /// <summary>How much an item gives of what the recommended ones give, each value measured by the most that any item has of it.</summary>
    private float Worth(Item item) => item.Stats.Sum(stat => stat.Value <= 0 ? 0 : stat.Value / Bots.Items.Most(stat.Key) * _tastes.GetValueOrDefault(stat.Key));

    private Item? Affordable(Item item, List<int> owned)
    {
        if (item.InStore && Bots.Items.Cost(item, [.. owned]) <= Me.Gold) return item;
        // Parts that are already there are not bought twice.
        return item.Parts.Where(part => !owned.Remove(part)).Select(part => Affordable(Bots.Items.Find(part)!, owned)).FirstOrDefault(part => part is not null);
    }
}
