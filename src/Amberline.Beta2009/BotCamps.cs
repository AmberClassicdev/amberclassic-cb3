using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>
/// What the careful bots of a team know of the jungle, and whether they go for the dragon or Baron Nashor together. All of it is ours: the script of the beta has no jungle.
/// A camp is only known to be empty by who saw it fall or stood in it. Its places and times are those that every player knew.
/// </summary>
internal sealed class TeamCamps(Bots bots, Team team)
{
    private const string Dragon = "Dragon", Baron = "Worm";
    /// <summary>Who stands this close to an empty camp knows that it is empty.</summary>
    private const float InTheCamp = 400;
    /// <summary>Of the time a camp takes to come back: how soon to look again after it was found empty.</summary>
    private const float LookAgain = .5f;
    /// <summary>Who takes part in a common attack, from how far, and how healthy.</summary>
    private const float ComesFrom = 6000, Gathered = 1000, HealthToCome = .65f, HealthToStay = .3f;
    private const float WaitsFor = 45, RestsFor = 60;
    /// <summary>The share of the health of all that the fight may cost.</summary>
    private const float MayCost = .45f;
    /// <summary>Another champion this far away from the pit is no danger for a while.</summary>
    private const float FarAway = 5000;

    private readonly Dictionary<MonsterCamp, float> _upAt = Monsters.Camps.ToDictionary(c => c, c => Monsters.Start + c.FirstSpawn);
    private readonly HashSet<MonsterCamp> _seenUp = [];
    private float _nextPlan, _givesUpAt;
    private Bot[] _called = [];

    /// <summary>The camp that the team attacks together, or null.</summary>
    public MonsterCamp? Goal { get; private set; }
    /// <summary>Enough of them are there: the attack is on.</summary>
    public bool IsOn { get; private set; }

    private World World => bots.World;

    public bool IsUp(MonsterCamp camp) => World.Time >= _upAt[camp];
    public static Vector2 PlaceOf(MonsterCamp camp) => new(camp.Center.X, camp.Center.Z);
    public static bool IsForAll(MonsterCamp camp) => camp.Groups[0][0] is Dragon or Baron;
    public IEnumerable<Unit> Seen(MonsterCamp camp) => World.Units.Where(u => u is { IsDead: false } && u.Monster?.Camp == camp && u.IsSeenBy(team));

    public void Update()
    {
        foreach (var camp in Monsters.Camps)
        {
            if (Seen(camp).Any()) { _seenUp.Add(camp); _upAt[camp] = Math.Min(_upAt[camp], World.Time); }
            else if (World.Units.Any(u => u is { Kind: UnitKind.Hero, IsDead: false } && u.Team == team && Vector2.Distance(u.Position, PlaceOf(camp)) < InTheCamp) && IsUp(camp))
                _upAt[camp] = World.Time + camp.Respawn * (_seenUp.Remove(camp) ? 1 : LookAgain);
        }
        if (World.Time < _nextPlan) return;
        _nextPlan = World.Time + 1;
        if (Goal is null) Begin(); else GoOn(Goal);
    }

    public bool TakesPart(Bot bot) => Goal is not null && _called.Contains(bot) && CanCome(bot, Goal);

    private bool CanCome(Bot bot, MonsterCamp camp) => !bot.Hero.IsDead && !bot.IsGoingHome && bot.HealthShare > (IsOn ? HealthToStay : HealthToCome) && Vector2.Distance(bot.Hero.Position, PlaceOf(camp)) < ComesFrom;

    /// <summary>The nearest ones, as many as it takes and one more: the others hold the lanes. Empty when all together are too weak.</summary>
    private Bot[] PartyFor(MonsterCamp camp)
    {
        var all = bots.All.Where(b => b.Hero.Team == team && b.IsCareful && CanCome(b, camp)).OrderBy(b => b.DistanceTo(PlaceOf(camp))).ToArray();
        for (var count = 1; count <= all.Length; count++)
            if (bots.IsWorthIt(camp, Heroes(all[..count]), MayCost)) return all[..Math.Min(count + 1, all.Length)];
        return [];
    }

    private static Unit[] Heroes(IEnumerable<Bot> party) => [.. party.Select(b => b.Hero)];

    private void Begin()
    {
        IsOn = false;
        foreach (var camp in Monsters.Camps.Where(IsForAll).OrderByDescending(c => c.Number))
        {
            if (!IsUp(camp)) continue;
            // Two champions short, the other team loses its buildings instead.
            var advantage = World.Units.Where(u => u is { Kind: UnitKind.Hero, IsDead: false }).Sum(u => u.Team == team ? 1 : -1);
            if (advantage < 0 || advantage > 2 && World.Time > Bot.LongDeaths) continue;
            var theirs = World.Units.Where(u => u is { Kind: UnitKind.Hero, IsDead: false } && u.Team != team).ToArray();
            var away = theirs.Count(u => u.IsSeenBy(team) && Vector2.Distance(u.Position, PlaceOf(camp)) > FarAway);
            if (advantage == 0 && away < theirs.Length - 1 || theirs.Any(u => u.IsSeenBy(team) && Vector2.Distance(u.Position, PlaceOf(camp)) < FarAway / 2)) continue;
            _called = PartyFor(camp);
            if (_called.Length == 0) continue;
            (Goal, _givesUpAt) = (camp, World.Time + WaitsFor);
            return;
        }
    }

    private void GoOn(MonsterCamp camp)
    {
        var there = World.Units.Where(u => u is { Kind: UnitKind.Hero, IsDead: false } && u.Team == team && Vector2.Distance(u.Position, PlaceOf(camp)) < Gathered).ToArray();
        if (!IsUp(camp)) { Goal = null; return; }
        if (!IsOn)
        {
            if (bots.IsWorthIt(camp, there, MayCost)) (IsOn, _givesUpAt) = (true, World.Time + 2 * WaitsFor);
            else if (World.Time > _givesUpAt || !bots.IsWorthIt(camp, Heroes(_called.Where(TakesPart)), MayCost)) GiveUp();
        }
        else if (World.Time > _givesUpAt || !bots.IsWorthIt(camp, there, 1.5f * MayCost, Seen(camp).ToArray())) GiveUp();
    }

    private void GiveUp() => (Goal, IsOn, _nextPlan) = (null, false, World.Time + RestsFor);
}

/// <summary>Kills the monsters of the jungle: alone, when the lane has nothing to do, or the dragon and Baron Nashor with the others. All of it is ours.</summary>
internal sealed class CampTask(Bot bot) : BotTask(bot, "Camp")
{
    // Between a lane, 0.42 at most, and a minion near by, 0.45. Once begun, more than a champion, 0.5, as long as none is near.
    private const float Worth = .43f, WorthBegun = .51f, WorthDisturbed = .44f, WorthTogether = .49f;
    /// <summary>How much longer a camp may make the way to the front of the lane.</summary>
    private const float Detour = 2000, AtABuilding = 1500;
    private const float Walks = 3500, Calm = 1600, LaneInDanger = 2500, MayCost = .4f, MayCostBegun = .6f, HealthToStart = .6f, WaitingPlace = 500, RefusedFor = 30;
    private MonsterCamp? _camp;
    private Unit? _prey;
    private (MonsterCamp? Camp, float Until) _refused;

    public MonsterCamp? Camp => _camp;
    public override Unit? Prey => _prey;
    private TeamCamps Camps => Bot.Bots.CampsOf(Hero.Team);
    private bool IsTogether => _camp is not null && _camp == Camps.Goal;

    public override void Update()
    {
        Priority = 0;
        if (!Bot.IsCareful || Bot.IsGoingHome) { (_camp, _prey) = (null, null); return; }
        var disturbed = Bot.Enemies(UnitKind.Hero, Calm).Any();
        if (Camps.TakesPart(Bot)) _camp = Camps.Goal;
        else if (Bot.Active != this || _camp is null || !IsStillGood(_camp))
        {
            // Given up at the sight of it: not again a moment later.
            if (Bot.Active == this && _camp is not null) _refused = (_camp, Bot.World.Time + RefusedFor);
            _camp = disturbed ? null : Choose();
        }
        _prey = null;
        if (_camp is null) return;
        if (!IsTogether || Camps.IsOn) _prey = Camps.Seen(_camp).Where(u => Bot.World.CanTarget(Hero, u) && Bot.DistanceTo(u) < 1000).OrderBy(u => u.Health > Hero.AttackDamage).ThenBy(u => u.Health).FirstOrDefault();
        Priority = IsTogether ? WorthTogether : disturbed ? WorthDisturbed : _prey is not null && Bot.Active == this ? WorthBegun : Worth;
    }

    private bool IsStillGood(MonsterCamp camp) => !TeamCamps.IsForAll(camp) && Camps.IsUp(camp) && Bot.Bots.IsWorthIt(camp, [Hero], MayCostBegun, _prey is null ? null : [.. Camps.Seen(camp)]);

    private MonsterCamp? Choose()
    {
        if (Bot.HealthShare < HealthToStart || Bot.World.Time < Monsters.Start || Bot.Enemies(UnitKind.Minion, Calm).Any()) return null;
        // Nobody leaves a lane whose turret is about to be attacked.
        var turrets = Bot.World.Turrets.Where(t => t.Turret.Team == Hero.Team && t.Turret.Lane == Bot.HomeLane && !t.Unit.IsDead).Select(t => t.Unit).ToArray();
        if (Bot.World.Units.Any(u => u is { Kind: UnitKind.Minion, IsDead: false, Birth: not null } && u.Team != Hero.Team && u.IsSeenBy(Hero.Team) && turrets.Any(t => Vector2.Distance(t.Position, u.Position) < LaneInDanger))) return null;
        // Its minions at a building are worth more than any camp, and so is the common lane once the team has one.
        var front = Bot.FrontOf(Bot.HomeLane);
        if (Bot.Bots.CommonLane(Hero.Team) is not null || front is not null && Bot.Bots.Structures.Any(s => s.Team != Hero.Team && !s.IsDead && Vector2.Distance(s.Position, front.Position) < AtABuilding)) return null;
        var goal = front?.Position ?? Hero.Position;
        return Monsters.Camps.Where(c => !TeamCamps.IsForAll(c) && Camps.IsUp(c) && (c != _refused.Camp || Bot.World.Time > _refused.Until) && Far(c) < Walks && Far(c) + Vector2.Distance(TeamCamps.PlaceOf(c), goal) - Vector2.Distance(Hero.Position, goal) < Detour && IsOnOurSide(c) && !IsTaken(c) && Bot.Bots.IsWorthIt(c, [Hero], MayCost)).MinBy(Far);
        float Far(MonsterCamp camp) => Vector2.Distance(Hero.Position, TeamCamps.PlaceOf(camp));
    }

    /// <summary>The camps of the other side only while it is short of champions.</summary>
    private bool IsOnOurSide(MonsterCamp camp) => Bot.Advantage > 0
        || Vector2.Distance(TeamCamps.PlaceOf(camp), Bot.Home) < Vector2.Distance(TeamCamps.PlaceOf(camp), Bot.TheirHome);

    private bool IsTaken(MonsterCamp camp) => Bot.Bots.All.Any(b => b != Bot && b.Hero.Team == Hero.Team && b.Camp == camp);

    public override void Begin() { base.Begin(); Tick(); }

    public override void Tick()
    {
        if (_camp is null) return;
        if (_prey is not null) { Bot.Attack(_prey); return; }
        var place = TeamCamps.PlaceOf(_camp);
        var isWaiting = IsTogether && !Camps.IsOn;
        if (!isWaiting) Bot.Go(place);
        else if (Vector2.Distance(Hero.Position, place) > WaitingPlace) Bot.Go(place);
        else if (Hero.Path.Count > 0) Bot.Stop();
    }
}
