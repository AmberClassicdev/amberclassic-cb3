using System.Numerics;
using Amberline.Beta2009;

/// <summary>Rules of the game that come from the patch notes of 2009 and from the beta's own files.</summary>
internal sealed class RuleChecks(Func<float, (World World, Recorder Seen)> newGame, Action<string, bool, string> check)
{
    private World _world = null!;
    private Recorder _seen = null!;
    private Unit _hero = null!, _enemy = null!;

    private void Scene(string champion, string enemy = "Annie", float apart = 300)
    {
        (_world, _seen) = newGame(1e9f);
        _hero = _world.AddHero(Team.Order, champion);
        _enemy = _world.AddHero(Team.Chaos, enemy);
        _world.HeroesActAlone = false;
        Wait(1);
        var place = _world.Nearest(new(7000, 7000));
        (_hero.Position, _enemy.Position) = (place, place + new Vector2(apart, 0));
        foreach (var unit in new[] { _hero, _enemy }) { _world.Spells.RaiseTo(unit, 18); Of(unit).AddForever("FlatHPPoolMod", 1e4f); Of(unit).AddForever("FlatMPPoolMod", 3000); }
        Wait(.5f);
    }

    private Fighter Of(Unit unit) => _world.Spells.Of(unit);
    private void Wait(float seconds) { var end = _world.Time + seconds; while (_world.Time < end) _world.Update(); }
    private void Learn(int slot) { for (var i = 0; i < 5; i++) _world.Spells.Upgrade(_hero, slot); Wait(.6f); }
    private void Cast(int slot, Unit at) => _world.Spells.Request(_hero, slot, at.Position, at.Position + new Vector2(1, 0), at.Id);
    private Unit Turret(Team team) => _world.Turrets.First(t => t.Turret.Team == team && t.Turret.Lane == Lane.Center && t.Turret.Position == 3).Unit;

    public void Run()
    {
        Scene("Annie");
        var early = _world.DeathTime(18);
        Wait(30 * 60 + 61 - _world.Time); var after31 = _world.DeathTime(18);
        Wait(50 * 60 + 1 - _world.Time); var after50 = _world.DeathTime(18);
        check("death takes 64 s at level 18, 2.5 % more a minute after 30 minutes, 92 s at most", early == 64 && MathF.Abs(after31 - 64 * 1.025f) < .01f && MathF.Abs(after50 - 64 * 1.44f) < .01f, $"{early}, {after31:0.00}, {after50:0.00}");

        Scene("Annie");
        var turret = Turret(Team.Chaos);
        Of(_hero).AddForever("FlatDodgeMod", 1); var hits = _seen.Hits.Count;
        _world.Spells.Damage(turret, _hero, 100, "PHYSICAL_DAMAGE", "DAMAGESOURCE_ATTACK");
        check("a turret's shot can be dodged, until October 2009", _seen.Hits.Skip(hits).All(h => h.Damage == 0) && _seen.Hits.Count > hits, $"{_seen.Hits.Count - hits} hits");

        turret.Armor = 0; turret.Invulnerable = false;
        Of(_hero).AddForever("FlatCritChanceMod", -Of(_hero).CritChance); hits = _seen.Hits.Count;
        void Blow() { Wait(.5f); _world.Spells.Damage(_hero, turret, 100, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK", critical: false); }
        Blow(); var plain = _seen.Hits[^1].Damage;
        Of(_hero).AddForever("FlatMagicDamageMod", 200); Blow();
        check("a champion's attack on a building gains 25 % of the ability power", MathF.Abs(_seen.Hits[^1].Damage - plain - 50) < .1f, $"{plain:0.0} then {_seen.Hits[^1].Damage:0.0} by {_seen.Hits[^1].Source.Character}, power {Of(_hero).AbilityPower}");

        foreach (var (level, worth) in new[] { (10, 855f), (13, 1012.5f), (14, 1023f) })
        {
            var (world, _) = newGame(1e9f); var killer = world.AddHero(Team.Order, "Annie"); var victim = world.AddHero(Team.Chaos, "Ryze");
            for (var k = 0; k < 30; k++) world.Update();
            victim.Position = killer.Position; world.Spells.RaiseTo(victim, level); var had = world.Spells.Of(killer).Experience;
            world.Spells.Damage(killer, victim, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
            var got = world.Spells.Of(killer).Experience - had;
            check($"a champion of level {level} is worth what the videos of 2009 show", MathF.Abs(got - worth) < 8, $"{got:0.0}, they show about {worth:0}");
        }

        foreach (var (state, goesOn) in new[] { ("Silence", true), ("Stun", false) })
        {
            Scene("Yeti"); Learn(3); Cast(3, _hero); Wait(1);
            var began = _world.Spells.IsChanneling(_hero);
            _world.Spells.GiveBuff(_hero, _enemy, state, 1); Wait(.4f);
            check($"a {state.ToLowerInvariant()} {(goesOn ? "does not stop" : "stops")} a channel", began && _world.Spells.IsChanneling(_hero) == goesOn, $"began {began}, {string.Join(" ", Of(_hero).Buffs.Select(b => b.Name + " " + b.Type))}, may cast {Of(_hero).CanCast}");
        }

        foreach (var flees in new[] { false, true })
        {
            Scene("Annie"); Learn(0); hits = _seen.Hits.Count; Cast(0, _enemy); Wait(.05f);
            if (flees) _enemy.Position += new Vector2(1500, 0);
            Wait(2);
            check($"a spell {(flees ? "fails when its target got away" : "leaves when its target stays")} during the gesture", _seen.Hits.Skip(hits).Any(h => h.Target == _enemy) != flees, $"{_seen.Hits.Count - hits} hits");
        }

        Scene("FiddleSticks"); Learn(0); Cast(0, _enemy); var place = _enemy.Position; var farthest = 0f;
        for (var i = 0; i < 40; i++) { Wait(.05f); farthest = Math.Max(farthest, Vector2.Distance(place, _enemy.Position)); }
        check("fear lets a champion wander within 500", farthest is > 20 and < 560, $"{farthest:0} away");

        Scene("Annie");
        var mate = _world.AddHero(Team.Order, "Sion"); Wait(100 - _world.Time);
        float Earned() { var gold = Of(_hero).Gold; Wait(5); return Of(_hero).Gold - gold; }
        var usual = Earned(); mate.IsAway = true; var alone = Earned();
        var experience = Of(_enemy).Experience;
        (_world, _seen) = newGame(1e9f); _hero = _world.AddHero(Team.Order, "Annie"); _world.AddHero(Team.Order, "Sion").IsAway = true; Wait(1);
        experience = Of(_hero).Experience; _world.Spells.GiveExperience(Of(_hero), 100);
        check("when a mate has left the others get 5 gold and 10 % experience more", usual == 7 && alone == 12 && MathF.Abs(Of(_hero).Experience - experience - 110) < .01f, $"{usual}, {alone} gold, {Of(_hero).Experience - experience:0.0} experience");

        // An eye on a unit is stopped by walls, an eye on a place is not: the client draws its fog this way.
        Scene("Annie");
        var ward = _world.Summon("SightWard", Team.Order, _hero.Position, new("ward", _hero, false, 1e9f, 1, 0, 0));
        var hidden = Enumerable.Range(0, 72).SelectMany(i => new[] { 500f, 700, 900 }.Select(d => ward.Position + d * new Vector2(MathF.Cos(i * MathF.PI / 36), MathF.Sin(i * MathF.PI / 36))))
            .First(p => _world.Nearest(p) == p && !_world.HasClearSight(ward, new Unit(1, UnitKind.Nexus, Team.Chaos, p)));
        _hero.Position = _world.SpawnOf(Team.Order); _enemy.Position = hidden; Wait(2); var before = _enemy.IsSeenBy(Team.Order);
        var eye = _world.AddEye(Team.Order, ward, ward.Position, 1100, 60, true); Wait(.5f); var byWard = _enemy.IsSeenBy(Team.Order); _world.RemoveEye(eye);
        _world.AddEye(Team.Order, null, ward.Position, 1100, 60, false); Wait(.5f);
        check("walls and grass stop the eye of a ward but not one on a place", !before && !byWard && _enemy.IsSeenBy(Team.Order), $"{before}, {byWard}, {_enemy.IsSeenBy(Team.Order)}");

        // An attack on a champion shows who strikes, and a circle of 400 around: SpellCaster_Client::CreateBubble.
        Scene("Annie", "Annie", 5000);
        var near = _world.AddHero(Team.Chaos, "Ryze"); var far = _world.AddHero(Team.Chaos, "Sion"); Wait(.3f);
        _enemy.Position = _world.Nearest(new(9500, 9500)); near.Position = _enemy.Position + new Vector2(120, 0); far.Position = _enemy.Position + new Vector2(600, 0); Wait(.3f);
        var hiddenBefore = !_enemy.IsSeenBy(Team.Order) && !near.IsSeenBy(Team.Order);
        _world.Reveal(_enemy, _hero); Wait(.3f);
        var shown = (_enemy.IsSeenBy(Team.Order), near.IsSeenBy(Team.Order), far.IsSeenBy(Team.Order)); Wait(1.5f);
        check("who strikes a champion is seen for 1.5 s with those beside", hiddenBefore && shown == (true, true, false) && !_enemy.IsSeenBy(Team.Order) && !near.IsSeenBy(Team.Order), $"{hiddenBefore}, {shown}");

        var (fresh, _) = newGame(1e9f); var summoner = fresh.AddHero(Team.Order, "Annie"); fresh.Spells.SetSummonerSpells(summoner, "SummonerPromote", "SummonerHeal");
        var waits = new[] { 0, 1 }.Select(i => fresh.Spells.Of(summoner).Slots[Fighter.SummonerSlots + i].ReadyAt).ToArray();
        check("Promote waits 300 s at the start of the game, the other summoner spells do not", waits[0] == 300 && waits[1] == 0, string.Join(", ", waits));

        // Turrets grow, then decay to nothing once they are done growing.
        Scene("Annie"); _hero.Position = _world.SpawnOf(Team.Order); _enemy.Position = _world.SpawnOf(Team.Chaos);
        var outer = Turret(Team.Chaos); var story = new List<string>(); float most = 0, last = 0;
        for (var minute = 1; minute <= 60; minute += 3) { Wait(minute * 60 - _world.Time); last = Of(outer)["FlatArmorMod"]; most = Math.Max(most, last); story.Add($"{minute}: {outer.Armor:0}/{outer.AttackDamage:0}"); }
        check("a turret loses its armor once it has stopped growing", outer.Armor < 60 && last < most, string.Join(", ", story));

        // Calls for help: the more urgent one wins, and what a target last did counts for 1.5 s.
        foreach (var (what, distant, busy, bait, turns) in new[] { ("a minion on its way to a target that does nothing turns to the champion that hurts its neighbour", true, false, false, true),
            ("one whose target hits minions does not", true, true, false, false), ("nor one that has its target within reach", false, false, false, false), ("but both do when the champion hurts a champion", false, true, true, true) })
        {
            (_world, _) = newGame(1); _hero = _world.AddHero(Team.Order, "Annie"); _enemy = _world.AddHero(Team.Chaos, "Annie"); _world.HeroesActAlone = false; Wait(8);
            var ours = _world.Units.Where(u => u is { Team: Team.Order, Birth.Kind: MinionKind.Archer }).Take(2).ToArray();
            var theirs = _world.Units.First(u => u is { Team: Team.Chaos, Birth.Kind: MinionKind.Melee });
            var spot = _world.Nearest(new(7000, 7000));
            (ours[0].Position, ours[1].Position, _hero.Position, theirs.Position, _enemy.Position) = (spot, spot + new Vector2(0, 80), spot + new Vector2(0, -80), spot + new Vector2(distant ? 680 : 200, 0), spot + new Vector2(250, 80));
            Wait(.05f); ours[1].Target = theirs; if (busy) _world.Hurt(theirs, ours[1], 1, HitResult.Normal);
            _world.Hurt(_enemy, bait ? _hero : ours[0], 1, HitResult.Normal);
            check(what, (ours[1].Target == _enemy) == turns, $"it goes for {ours[1].Target?.Character}");
        }

        // A base under attack: the minions fight where they are made, and the next ones must not be made on top of them.
        (_world, _seen) = newGame(1); _world.AddHero(Team.Order, "Annie"); _world.HeroesActAlone = false;
        foreach (var tower in _world.Turrets.Where(t => t.Turret.Team == Team.Order)) tower.Unit.IsDead = true;
        while (!_world.Units.Any(u => u is { Team: Team.Order, Birth: not null })) _world.Update();
        var born = _world.Units.Where(u => u is { Team: Team.Order, Birth: not null }).MinBy(u => Math.Abs(u.Position.X - u.Position.Y))!.Position;
        var besiegers = _world.Units.Where(u => u is { Team: Team.Chaos, Birth: not null }).Take(2).ToArray();
        void Besiege() { for (var k = 0; k < 2; k++) { var b = besiegers[k]; b.Path.Clear(); (b.Position, b.Health, b.MaxHealth, b.NextThought, b.NextAttack, b.Target) = (_world.Nearest(born + new Vector2(170 + 60 * k, 150 - 60 * k)), 1e7f, 1e7f, 1e9f, 1e9f, null); } }
        var pinned = 0; var fighting = 0; float waited = 0; var told = 0; var still = new Dictionary<Unit, (Vector2 At, float Since)>();
        for (var i = 0; i < 700; i++)
        {
            Besiege(); _seen.Moves.Clear(); Wait(.1f);
            var crowd = _world.Units.Where(u => u is { Team: Team.Order, Birth: not null, IsDead: false } && Vector2.Distance(u.Position, born) < 700).ToArray();
            foreach (var unit in crowd)
            {
                if (unit.Path.Count == 0 || !still.TryGetValue(unit, out var was) || Vector2.Distance(was.At, unit.Position) > 12) still[unit] = (unit.Position, _world.Time);
                else if (_world.Time - was.Since > 1) { waited += .1f; told += _seen.Moves.Count(m => m == unit); }
            }
            fighting = Math.Max(fighting, crowd.Count(u => u.Path.Count == 0 && besiegers.Contains(u.Target)));
            pinned = Math.Max(pinned, crowd.Max(u => (int?)crowd.Count(o => Vector2.Distance(o.Position, u.Position) < 5)) ?? 0);
        }
        check("minions made in a base under attack do not pile up", fighting > 6 && pinned == 1, $"{fighting} fighting, {pinned} on one spot");
        check("nor is one that waits its turn sent the same way over and over", told <= 4 * waited, $"{told} ways in {waited:0} s of waiting");

        // The order of a wave: an official video of 17 September 2009 shows the cannon and the super minion last.
        (_world, _) = newGame(1); _world.AddHero(Team.Order, "Annie");
        string Wave(int wave) => string.Join(" ", _world.Units.Where(u => u is { Team: Team.Order, Birth: { } b } && b.Wave == wave && u.LanePoints[0] == _world.Units.First(o => o is { Team: Team.Order, Birth: not null }).LanePoints[0]).OrderBy(u => u.Id).Select(u => u.Birth!.Kind));
        Wait(8); foreach (var unit in _world.Units.Where(u => u is { Kind: UnitKind.Inhibitor, Team: Team.Chaos })) unit.IsDead = true;
        Wait(31); var super = Wave(2);
        check("the super minions close their wave", super == "Melee Melee Melee Archer Archer Archer Super Super", super);
    }
}
