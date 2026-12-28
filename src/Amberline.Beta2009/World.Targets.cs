using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>
/// Whom a unit attacks. The rules are those of the beta's own scripts, DATA/Scripts/Minion, Turret and Hero of its HeroPak;
/// the distances come from Constants.var of the map (ar_*, cfh_*, ai_Target*).
/// </summary>
internal sealed partial class World
{
    private const float MinionThought = .1f, TurretThought = .15f, HeroThought = .2f, PetThought = .25f;
    private const float MaxEngageDistance = 2500; // MAX_ENGAGE_DISTANCE of Minion
    private const float AntiKiteTime = 4, IgnoreTime = .1f, BlockedAgain = .5f; // TimerAntiKite and AddToIgnore of Minion
    public const float StopAttackMargin = 100; // ar_StopAttackRangeModifier
    private const float HeroCostForMinions = 150, CostPerAttacker = .8f, RangeFactor = .7f, PathFactor = .5f; // ai_MinionTargetingHeroBoost, ai_TargetDistanceFactorPerAttacker, ai_TargetRangeFactor, ai_TargetPathFactor
    private const int MaxAttackers = 5; // ai_TargetMaxNumAttackers
    private const float HelpDelay = 1, HelpStick = 1.5f, HelpRadius = 800, HelpMelee = 420, HelpRanged = 170; // cfh_*
    private const float RevealTime = 1.5f, RevealRange = 400; // ca_RevealAttackerTimeOut, ca_RevealAttackerRange

    /// <summary>
    /// Monsters have no sight of their own: the client's script lets them follow whoever hurt them. One who hides is lost to them as to everybody else, and
    /// Leashed.lua looks for the next (OnTargetLost). That hiding counts for them is deduced: the script says what follows, not what the server took for lost.
    /// </summary>
    private bool Knows(Unit unit, Unit target) => unit.Team == Team.Neutral ? !Spells.IsHidden(target) : target.IsSeenBy(unit.Team);

    public bool CanTarget(Unit unit, Unit target) => target.Team != unit.Team && !target.IsDead && !target.Invulnerable && Knows(unit, target) && Spells.MayBeTarget(target);

    /// <summary>Keeps or changes the target, and walks towards it.</summary>
    private void Choose(Unit unit)
    {
        switch (unit)
        {
            case { Kind: UnitKind.Turret }: unit.NextThought = Time + TurretThought; ChooseForTurret(unit); break;
            case { Kind: UnitKind.Hero }: unit.NextThought = Time + HeroThought; ChooseForHero(unit); break;
            case { Summoning: not null }: unit.NextThought = Time + PetThought; ChooseForPet(unit); break;
            default: unit.NextThought = Time + MinionThought; ChooseForMinion(unit); break;
        }
    }

    /// <summary>
    /// A turret keeps its target as long as it can hit it, and turns to a champion when no minion is there. Among minions it weighs the allies already on each,
    /// as lane minions do: its script asks the same FindTargetInAcR. Seen in a game filmed on 17 October 2009, with the turret script and the numbers of August:
    /// it left a champion alone who struck it at its foot, and shot a minion far off while its own side fought a nearer one.
    /// </summary>
    private void ChooseForTurret(Unit turret)
    {
        if (turret.Target is { } target && CanTarget(turret, target) && InRange(turret, target, turret.AttackRange)) return;
        var near = Prey(turret, turret.AttackRange).ToArray();
        var attackers = near.Length > 1 ? AttackersBeside(turret) : [];
        turret.Target = near.MinBy(u =>
        {
            var others = attackers.GetValueOrDefault(u);
            return (u.Kind == UnitKind.Hero, others >= MaxAttackers, Vector2.Distance(u.Position, turret.Position) * (1 + CostPerAttacker * others));
        });
    }

    /// <summary>How many lane minions of its side are already on each target.</summary>
    private Dictionary<Unit, int> AttackersBeside(Unit unit)
        => _units.Where(u => u != unit && u.Team == unit.Team && u is { Birth: not null, IsDead: false, Target: not null }).CountBy(u => u.Target!).ToDictionary();

    private void ChooseForMinion(Unit minion)
    {
        var target = minion.Target;
        if (target is not null)
        {
            if (!CanTarget(minion, target) || Vector2.Distance(target.Position, minion.Position) > MaxEngageDistance) target = null;
            else if (InRange(minion, target, minion.AttackRange)) minion.GivesUpAt = Time + AntiKiteTime;
            else if (Time >= minion.GivesUpAt && (minion.Path.Count > 0 || Spells.MayMove(minion)))
            {
                minion.Ignored = (target, Time + IgnoreTime);
                target = null;
            }
        }
        if (target is null && BestForMinion(minion) is { } next)
        {
            target = next;
            minion.GivesUpAt = Time + AntiKiteTime;
        }
        var lost = minion.Target is not null && target is null;
        minion.Target = target;
        if (!Spells.MayMove(minion)) { WayIsBlocked(minion); return; }
        if (target is not null) Approach(minion, target);
        else if (lost || minion.Path.Count == 0) WalkLane(minion);
    }

    /// <summary>
    /// The nearest target, in a straight line and on foot, champions counted 150 farther, and each ally already on a target making it farther too, up to five.
    /// The names and values are in Constants.var; how the game put them together is not, so the formula is ours.
    /// </summary>
    private Unit? BestForMinion(Unit minion)
    {
        var near = Prey(minion, minion.AcquisitionRange).Where(u => minion.Ignored.Unit != u || Time >= minion.Ignored.Until).ToArray();
        if (near.Length <= 1) return near.FirstOrDefault();
        var attackers = AttackersBeside(minion);
        return near.MinBy(u =>
        {
            var others = u.IsBuilding ? 0 : attackers.GetValueOrDefault(u);
            var cost = Far(u) * (1 + CostPerAttacker * others) + (u.Kind == UnitKind.Hero ? HeroCostForMinions : 0);
            return (others >= MaxAttackers, cost);
        });

        float Far(Unit u)
        {
            var straight = Vector2.Distance(u.Position, minion.Position);
            if (_grid.CanWalkStraight(minion.Position, u.Position)) return straight;
            var way = _grid.FindPath(minion.Position, u.Position);
            var walked = way.Zip(way.Skip(1), Vector2.Distance).Sum();
            return (RangeFactor * straight + PathFactor * Math.Max(walked, straight)) / (RangeFactor + PathFactor);
        }
    }

    /// <summary>OnCollisionEnemy and OnCollisionOther of Minion: a lane minion that walks into an enemy turns to it, and into anyone else looks again for the best target.</summary>
    private void Bumped(Unit minion)
    {
        if (minion.Birth is null || Time < minion.NextBump || Spells.IsLed(minion)) return;
        if (minion.Target is { } near && CanTarget(minion, near) && InRange(minion, near, minion.AttackRange)) return; // it only waits for its next blow: in the scripts it would stand by now
        minion.NextBump = Time + MinionThought;
        var next = _colliders.Where(u => u.Kind != UnitKind.Monster && CanTarget(minion, u)).MinBy(u => Vector2.DistanceSquared(u.Position, minion.Position)) ?? BestForMinion(minion);
        if (next is null || next == minion.Target) return;
        (minion.Target, minion.NextThought, minion.GivesUpAt) = (next, Time, Time + AntiKiteTime);
    }

    /// <summary>
    /// OnPathToTargetBlocked of Minion: a lane minion that cannot get to its target leaves it aside for a moment and looks for another. Ours: somebody already within reach comes
    /// first, with nobody else it keeps its target, and it asks at most twice a second, or two targets that are both closed off would take turns at each thought.
    /// </summary>
    private void WayIsBlocked(Unit minion)
    {
        if (minion.Birth is null || minion.Target is not { } old || Time < minion.NextBlocked || Spells.IsLed(minion) || InRange(minion, old, minion.AttackRange)) return;
        minion.NextBlocked = Time + BlockedAgain;
        minion.Ignored = (old, Time + IgnoreTime);
        var next = Prey(minion, minion.AttackRange).MinBy(u => (u.Kind == UnitKind.Hero, Vector2.DistanceSquared(u.Position, minion.Position))) ?? BestForMinion(minion);
        if (next is null || next == old) return;
        (minion.Target, minion.NextThought, minion.GivesUpAt) = (next, Time, Time + AntiKiteTime);
    }

    private void ChooseForPet(Unit pet)
    {
        if (pet.Target is { } old && (!CanTarget(pet, old) || !InRange(pet, old, pet.AcquisitionRange + 100))) pet.Target = null;
        var isPet = pet.Summoning!.IsPet;
        if (isPet && !pet.Stays && Vector2.Distance(pet.Position, pet.Summoning.Master.Position) > PetLeash) pet.Target = null;
        else pet.Target ??= Prey(pet, pet.AcquisitionRange).MinBy(u => Vector2.Distance(u.Position, pet.Position));
        if (!Spells.MayMove(pet)) return;
        if (pet.Target is { } target) Approach(pet, target);
        else if (isPet) FollowMaster(pet, pet.Summoning.Master);
    }

    /// <summary>False leaves idle champions passive, for checks that need one to stand still.</summary>
    public bool HeroesActAlone { get; set; } = true;

    /// <summary>Whether a champion lets somebody who runs away get closer before it strikes: see <see cref="StrikingRange"/>. False for the old way, from the edge of its range.</summary>
    public bool ClosesInOnRunners { get; set; } = true;

    /// <summary>
    /// A champion told nothing attacks the enemies that come close, unless they do not see it. On an attack-move it does so on its way, then walks on.
    /// When the target it was given is dead it takes the next one; when that one is out of sight it goes where it was last seen.
    /// With nobody left it stays. TimerCheckAttack of Hero.lua would attack-move to a stored point, but Ashe, filmed on 17 October 2009, stands still
    /// after both kills where this shows (348 s and 355 s): the point must be gone by then, perhaps through OnStopMove when she stops to shoot.
    /// </summary>
    private void ChooseForHero(Unit hero)
    {
        if (hero.Order == HeroOrder.Move)
        {
            if (hero.Path.Count > 0) return;
            hero.Order = HeroOrder.Stand;
        }
        if (hero.Target is { } old && !CanTarget(hero, old))
        {
            if (hero.Order == HeroOrder.Attack && !old.IsDead && !Knows(hero, old))
            {
                if (hero.GoesBack)
                {
                    if (!Spells.MayMove(hero)) return; // the stun of a throw can last a moment longer than the flight
                    hero.GoesBack = false;
                    hero.Follow(WayTo(hero, hero.Goal));
                    _events.Moved(hero);
                }
                if (hero.Path.Count > 0) return;
            }
            hero.Target = null;
            if (hero.Order == HeroOrder.Attack) hero.Order = HeroOrder.Stand;
        }
        hero.GoesBack = false;
        if (hero.Target is null && HeroesActAlone && Spells.MayAttack(hero)) hero.Target = NearestFoe(hero, hero.Order == HeroOrder.AttackMove);
        if (hero.Target is { } target) { if (hero.Order != HeroOrder.Hold) Approach(hero, target); }
        else if (hero.Order == HeroOrder.AttackMove && hero.Path.Count == 0)
        {
            if (Vector2.Distance(hero.Position, hero.Goal) <= 10) hero.Order = HeroOrder.Stand;
            else if (Spells.MayMove(hero))
            {
                Walk(hero, hero.Goal);
                hero.Order = hero.Path.Count > 0 ? HeroOrder.AttackMove : HeroOrder.Stand;
            }
        }
    }

    /// <summary>
    /// Whom a champion attacks by itself. After an order to walk or to hold it only looks as far as it strikes, after one to attack farther:
    /// obj_AI_Base::GetAquisitionRange of the client (0x724360).
    /// Hero.lua asks CanSeeMe before a champion that was told nothing turns to somebody, so that it does not give itself away; on an attack-move it does not ask,
    /// and the champion strikes out of the grass.
    /// </summary>
    private Unit? NearestFoe(Unit hero, bool isAttackMove) => Prey(hero, hero.HoldsPosition ? hero.AttackRange : hero.AcquisitionRange)
        .Where(u => isAttackMove || (u.Kind == UnitKind.Monster ? !Spells.IsHidden(hero) : hero.IsSeenBy(u.Team))).MinBy(u => Vector2.Distance(u.Position, hero.Position));

    private IEnumerable<Unit> Prey(Unit unit, float reach) => _units.Where(u => (u.Monster is not { } monster || MayTurnTo(unit, monster)) && CanTarget(unit, u) && InRange(unit, u, reach));

    /// <summary>
    /// Patch of May 29, 2009: "[text not copied]"
    /// Leashed keeps a state for this, INACTIVE at rest and HOSTILE from the first blow until it is home again. For lane minions and turrets nothing says so; they leave monsters alone.
    /// </summary>
    private static bool MayTurnTo(Unit unit, MonsterMind monster) => monster.Mood != MonsterMood.Idle && (unit.Kind == UnitKind.Hero || unit.Summoning is not null);

    /// <summary>An attack is called off when its target gets this far out of range before the blow. A turret has no such rule.</summary>
    private static bool Escaped(Unit unit, Unit target) => unit.Kind != UnitKind.Turret && !InRange(unit, target, unit.AttackRange + StopAttackMargin);

    /// <summary>
    /// Whom a minion had better hit, lowest first. Constants.var speaks of priorities ("ignore lower prioty calls") and the client knows a table of them for minions and one for
    /// turrets, but their content was in the server alone. This order is that of the oldest player's page that lists it (Chinese wiki, revision 7304, not dated, after the beta),
    /// and a developer wrote later that minions hear their neighbours, champions and minions alike.
    /// </summary>
    private static int UrgencyOf(Unit victim, Unit aggressor) => (victim.Kind, aggressor.Kind) switch
    {
        (UnitKind.Hero, UnitKind.Hero) => 1,
        (UnitKind.Hero, UnitKind.Minion) => 2,
        (UnitKind.Minion, UnitKind.Minion) => 3,
        (UnitKind.Minion, UnitKind.Turret) => 4,
        (UnitKind.Minion, UnitKind.Hero) => 5,
        _ => NoUrgency,
    };

    private const int NoUrgency = 6;
    /// <summary>
    /// Calls beyond this one are about a hurt minion, and do not take anybody off a target that is already within reach. A guess: without it a minion whose target
    /// had not struck for 1.5 s, because it still walked, left the front line for a ranged one far behind, about once in two minutes of its life.
    /// </summary>
    private const int LastAboutChampions = 2;

    /// <summary>How much a unit's target asks for: what it last did counts for the time of cfh_Stick, then calls about anybody else win.</summary>
    private int UrgencyOf(Unit target) => Time < target.Threat.Until ? target.Threat.Urgency : NoUrgency;

    /// <summary>
    /// A unit that is hurt calls for help, once a second. Minions near it turn to the aggressor when that is more urgent than what they do.
    /// Turrets only do so for a champion hurt by a champion: the client's own hint, and shown in a video of 14 August 2009.
    /// </summary>
    private void CallForHelp(Unit victim, Unit aggressor)
    {
        var urgency = UrgencyOf(victim, aggressor);
        if (urgency == NoUrgency || victim.Team == aggressor.Team) return;
        // The egg of Anivia and who comes back to life: the scripts say so, and 1.0.0.74 of 9 February 2010 is the first where the egg is helped.
        if (Spells.Has(victim, "SuppressCallForHelp") || Spells.Has(aggressor, "CallForHelpSuppresser")) return;
        aggressor.Threat = (Math.Min(urgency, UrgencyOf(aggressor)), Time + HelpStick);
        // A champion that hurts another is heard even when a minion made it call just before: a guess.
        if (Time < victim.NextCallForHelp && urgency >= victim.LastCall) return;
        (victim.NextCallForHelp, victim.LastCall) = (Time + HelpDelay, urgency);
        foreach (var unit in _units)
        {
            if (unit.Team != victim.Team || unit.Kind is not (UnitKind.Minion or UnitKind.Turret) || unit.IsDead || unit.Target == aggressor) continue;
            if (unit.Kind == UnitKind.Turret && urgency != 1 || unit.Target is { } busy && UrgencyOf(busy) <= urgency) continue;
            if (urgency > LastAboutChampions && unit.Target is { } near && InRange(unit, near, unit.AttackRange)) continue;
            var reach = unit.AttackRange + (unit.Kind == UnitKind.Turret ? 0 : unit.MissileSpeed > 0 ? HelpRanged : HelpMelee);
            if (Vector2.Distance(unit.Position, victim.Position) > HelpRadius || !InRange(unit, aggressor, reach) || !CanTarget(unit, aggressor)) continue;
            unit.Target = aggressor;
            unit.NextThought = Time;
            unit.GivesUpAt = Time + AntiKiteTime;
        }
    }

    private readonly Dictionary<(Unit Attacker, Team Viewer), float> _revealed = [];

    /// <summary>
    /// The client does the same for each attack and spell with a target (SpellCaster_Client::CreateBubble): when a champion is on either side,
    /// a bubble of 400 on the attacker shows it to the team of the target for 1.5 s, even in the fog.
    /// </summary>
    public void Reveal(Unit attacker, Unit target)
    {
        if (attacker.Team == target.Team || attacker.Kind != UnitKind.Hero && target.Kind != UnitKind.Hero) return;
        _revealed[(attacker, target.Team)] = Time + RevealTime;
        if (!attacker.IsSeenBy(target.Team)) LookAt([attacker]);
    }

    /// <summary>The bubble hangs on the attacker, so those who stand beside it are seen too, as far as walls and grass let through.</summary>
    private bool IsRevealed(Unit unit, Team viewer) => !Spells.IsHidden(unit) && _revealed.Any(r => r.Key.Viewer == viewer && Time < r.Value
        && (r.Key.Attacker == unit || Vector2.Distance(r.Key.Attacker.Position, unit.Position) <= RevealRange && HasClearSight(r.Key.Attacker, unit)));
}
