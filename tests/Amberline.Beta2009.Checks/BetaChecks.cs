using System.Numerics;
using Amberline.Beta2009;

/// <summary>
/// Passives and spells with a condition, each brought about once and compared with what the beta's text says. Champions stand on open ground, the
/// enemies without armor and resistance.
/// </summary>
internal sealed partial class BetaChecks(Func<float, (World World, Recorder Seen)> newGame, Action<string, bool, string> check)
{
    private World _world = null!;
    private Recorder _seen = null!;
    private Unit _hero = null!, _friend = null!, _enemy = null!;
    private Fighter _fighter = null!;

    private void Scene(string champion, int level = 18, string friend = "Sion", string enemy = "Annie", float apart = 200)
    {
        (_world, _seen) = newGame(1e9f);
        _hero = _world.AddHero(Team.Order, champion);
        _friend = _world.AddHero(Team.Order, friend);
        _enemy = _world.AddHero(Team.Chaos, enemy);
        Wait(1);
        var place = _world.Nearest(new(7000, 7000));
        (_hero.Position, _friend.Position, _enemy.Position) = (place, place - new Vector2(200, 0), place + new Vector2(apart, 0));
        _world.Spells.RaiseTo(_hero, level);
        _fighter = _world.Spells.Of(_hero);
        Wait(.3f);
        Bare(_enemy);
        _fighter.AddForever("FlatMPPoolMod", 3000);
        _fighter.AddForever("FlatCritChanceMod", -_fighter.CritChance);
        Wait(.5f);
    }

    /// <summary>10000 health, no armor, no resistance, no dodging: what hits it is what was sent.</summary>
    private void Bare(Unit unit)
    {
        var f = _world.Spells.Of(unit);
        f.AddForever("FlatArmorMod", -unit.Armor);
        f.AddForever("FlatSpellBlockMod", -f.MagicResist);
        f.AddForever("FlatHPPoolMod", 1e4f - unit.MaxHealth);
        f.AddForever("FlatHPRegenMod", -f.HealthRegen);
        f.AddForever("FlatDodgeMod", -f.Dodge);
    }

    private Fighter Of(Unit unit) => _world.Spells.Of(unit);
    private void Wait(float seconds) { var end = _world.Time + seconds; while (_world.Time < end) _world.Update(); }
    private bool WaitFor(Func<bool> done, float seconds) { var end = _world.Time + seconds; while (_world.Time < end && !done()) _world.Update(); return done(); }
    private void Learn(int slot, int rank = 5) { for (var i = 0; i < rank; i++) _world.Spells.Upgrade(_hero, slot); Wait(.6f); }
    private void Cast(int slot, Unit? at = null) => CastAt(slot, (at ?? _enemy).Position, at ?? _enemy);
    private void CastAt(int slot, Vector2 place, Unit? at = null) => _world.Spells.Request(_hero, slot, place, place + new Vector2(1, 0), at?.Id ?? 0);
    private void Hit(Unit by, Unit on, float amount, string type = "TRUE_DAMAGE", string from = "DAMAGESOURCE_ATTACK") => _world.Spells.Damage(by, on, amount, type, from);
    private void Kill(Unit by, Unit victim) => Hit(by, victim, 1e7f);
    private float Dealt(Unit by, Unit on, int from) => _seen.Hits.Skip(from).Where(h => h.Source == by && h.Target == on).Sum(h => h.Damage);
    private bool Has(Unit unit, string buff) => Of(unit).Buffs.Any(b => !b.Removed && b.Name.Equals(buff, StringComparison.OrdinalIgnoreCase));
    private static bool Near(float a, float b, float by = .02f) => MathF.Abs(a - b) <= MathF.Max(.6f, MathF.Abs(b) * by);
    private void Is(string what, float seen, float wanted, float by = .02f) => check(what, Near(seen, wanted, by), $"{seen:0.##}, the beta says {wanted:0.##}");

    /// <summary>What a critical blow shows, and who dodges by themselves.</summary>
    private void CriticalsAndDodges()
    {
        foreach (var (champion, wanted) in new[] { ("DarkChampion", ""), ("ChemicalMan", ""), ("Sivir", "named"), ("Sion", "named") })
        {
            Scene(champion); _fighter.AddForever("FlatCritChanceMod", 1); Wait(.3f);
            var from = _seen.Attacks.Count;
            _world.AttackWithHero(_hero, _enemy);
            WaitFor(() => _seen.Attacks.Count > from, 3);
            var named = _world.Spells.AttackPacket(_hero) is not null;
            check($"{champion}: the look of a critical blow", named == (wanted == "named"), $"named {named}");
            var at = _seen.Hits.Count;
            WaitFor(() => Dealt(_hero, _enemy, at) > 0, 3);
            Is($"{champion}: the blow that shows it is critical", Dealt(_hero, _enemy, at) / _hero.AttackDamage, 2, .05f);
        }
        Is("Evelynn dodges 3 % and .3 % a level", Alone("Evelynn", f => f.Dodge * 100), 3.3f, .01f);
        Is("Teemo dodges 4 % and .3 % a level", Alone("Teemo", f => f.Dodge * 100), 4.3f, .01f);
    }

    /// <summary>The first press turns the cards, the second keeps the one that is shown, and the next attack throws it, also after an attack that was broken off.</summary>
    private void CardOfTwistedFate()
    {
        foreach (var (card, damage, turn) in new[] { ("blue", 60f, 0), ("red", 125f, 2), ("gold", 250f, 4) })
        {
            Scene("CardMaster", apart: 400); Learn(1);
            float Shown() => _fighter.Buffs.First(b => b.Name.Equals("PickACard", StringComparison.OrdinalIgnoreCase)).Vars.GetValueOrDefault("Counter") as float? ?? -1;
            float Cards(int from) => _seen.Hits.Skip(from).Where(h => h.Target == _enemy && Near(h.Damage, damage, .01f)).Sum(h => h.Damage);
            var from = _seen.Hits.Count;
            Cast(1, _hero); Wait(.6f); _world.AttackWithHero(_hero, _enemy); Wait(1);
            check($"Twisted Fate, {card}: an attack before the choice is a plain one", Cards(from) == 0 && _seen.Hits.Count > from, $"{Cards(from):0} magic damage in {_seen.Hits.Count - from} hits");
            _world.StopHero(_hero, true); Wait(1);
            WaitFor(() => Shown() == turn, 6); Cast(1, _hero); Wait(.1f); var kept = Shown(); Wait(1);
            check($"Twisted Fate, {card}: the second press keeps the card", Shown() == kept && kept == turn, $"{turn} then {kept} then {Shown()}");
            from = _seen.Hits.Count; _world.AttackWithHero(_hero, _enemy); Wait(.1f); _world.StopHero(_hero, true); Wait(1);
            check($"Twisted Fate, {card}: an attack broken off keeps the card", Cards(from) == 0 && Shown() == kept, $"{Cards(from):0} damage, card {Shown()}");
            _world.AttackWithHero(_hero, _enemy); WaitFor(() => Cards(from) > 0, 2);
            Is($"Twisted Fate: the {card} card is thrown", Cards(from), damage);
            Wait(.1f); check($"Twisted Fate, {card}: the cards are gone{(turn == 0 ? ", and he can pick another at once" : "")}", !Has(_hero, "PickACard") && (_fighter.Slots[1].ReadyAt <= _world.Time) == (turn == 0), $"ready in {_fighter.Slots[1].ReadyAt - _world.Time:0.0} s");
        }
        Scene("CardMaster", apart: 400); Learn(1);
        Cast(1, _hero); Wait(.6f); _world.AttackWithHero(_hero, _enemy); WaitFor(() => _seen.Hits.Count > 0 && !float.IsPositiveInfinity(_hero.HitAt), 3);
        var hits = _seen.Hits.Count; Cast(1, _hero); WaitFor(() => _seen.Hits.Count > hits, 2); Wait(.1f);
        var thrown = string.Join(" ", _seen.Hits.Skip(hits).Select(h => $"{h.Damage:0}"));
        check("Twisted Fate: an attack that has not left yet when a card is picked starts anew with the card", _seen.Hits.Skip(hits).Any(h => Near(h.Damage, 60, .01f) || Near(h.Damage, 125, .01f) || Near(h.Damage, 250, .01f)), thrown);

        var (first, shown, since, lengths) = (new HashSet<float>(), -1, 0f, new List<(int Card, float Seconds)>());
        for (var i = 0; i < 20; i++)
        {
            Scene("CardMaster", apart: 400); Learn(1); Cast(1, _hero); Wait(.05f);
            float Counter() => _fighter.Buffs.First(b => b.Name.Equals("PickACard", StringComparison.OrdinalIgnoreCase)).Vars.GetValueOrDefault("Counter") as float? ?? -1;
            first.Add(MathF.Floor(Counter() / 2));
            if (i > 0) continue;
            for (shown = -1; _world.Time < 14; Wait(.03f))
            {
                if (!Has(_hero, "PickACard") || (int)Counter() / 2 is var card && card == shown) continue;
                if (shown >= 0) lengths.Add((shown, _world.Time - since));
                (shown, since) = (card, _world.Time);
            }
        }
        check("Twisted Fate: blue, red and gold follow each other, half a second each", lengths.Count > 6 && lengths.Skip(1).All(l => l.Seconds is > .42f and < .58f) && lengths.Zip(lengths.Skip(1)).All(p => p.Second.Card == (p.First.Card + 1) % 3),
            string.Join(" ", lengths.Take(8).Select(l => $"{l.Card}:{l.Seconds:0.00}")));
        // The player answers to what is on the screen: the server has gone on for as long as the word takes to go there and back.
        foreach (var delay in new[] { .1f, .2f })
        {
            Scene("CardMaster", apart: 400); Learn(1); _seen.Delay = delay; Cast(1, _hero);
            var cards = _fighter.Buffs.First(b => b.Name.Equals("PickACard", StringComparison.OrdinalIgnoreCase));
            int Card() => (int)(float)cards.Vars["Counter"]! / 2;
            Wait(1); var before = Card(); WaitFor(() => Card() != before, 2); Wait(delay - .05f); Cast(1, _hero); Wait(.1f);
            var early = Card() == before;
            Scene("CardMaster", apart: 400); Learn(1); _seen.Delay = delay; Cast(1, _hero);
            cards = _fighter.Buffs.First(b => b.Name.Equals("PickACard", StringComparison.OrdinalIgnoreCase));
            Wait(1); before = Card(); WaitFor(() => Card() != before, 2); Wait(delay + .08f); Cast(1, _hero); Wait(.1f);
            check($"Twisted Fate: with {delay * 1000:0} ms of delay the card on the screen is picked", early && Card() == (before + 1) % 3, $"{early}, {before} then {Card()}");
        }
        _seen.Delay = 0;
        check("Twisted Fate: the first card is drawn by lot", first.Count == 3, string.Join(" ", first));
    }

    public void Run()
    {
        RyzeToNunu();
        PassivesOfRyzeToNunu();
        // As the client asks for a cone: the place of the champion, then the place of the mouse. The champion looks the other way.
        foreach (var (champion, slot) in new[] { ("Annie", 1), ("GreenTerror", 1), ("Voidwalker", 2), ("Bowmaster", 1) })
        {
            Scene(champion); Learn(slot); _world.Spells.ConditionsMet = true; Wait(.5f);
            var hits = _seen.Hits.Count;
            _fighter.Facing = Vector2.Normalize(_hero.Position - _enemy.Position);
            _world.Spells.Request(_hero, slot, _hero.Position, _enemy.Position, 0); Wait(1.5f);
            check($"{champion}: the cone goes to the mouse", Dealt(_hero, _enemy, hits) > 0, $"{Dealt(_hero, _enemy, hits):0}");

            // While it walks, the place that the client gives is where the champion was a moment ago.
            Scene(champion); Learn(slot); _world.Spells.ConditionsMet = true; Wait(.5f);
            hits = _seen.Hits.Count;
            var toEnemy = Vector2.Normalize(_enemy.Position - _hero.Position);
            _world.Spells.Request(_hero, slot, _hero.Position - toEnemy * 15, _enemy.Position, 0); Wait(1.5f);
            check($"{champion}: also when the champion walks", Dealt(_hero, _enemy, hits) > 0, $"{Dealt(_hero, _enemy, hits):0}");
        }

        Scene("Annie"); Learn(0);
        var mana = _fighter.Mana;
        _enemy.Health = 100; Cast(0); WaitFor(() => _enemy.IsDead, 2); Wait(.2f);
        check("Annie: Disintegrate gives its mana back when it kills", _fighter.Mana >= mana - 1, $"{mana:0} to {_fighter.Mana:0}");

        Scene("Armsmaster");
        var damage = _hero.AttackDamage; _fighter.AddForever("FlatPhysicalDamageMod", 100); Wait(3);
        Is("Jax: 15 % more damage from items", _hero.AttackDamage - damage, 115);
        Learn(2); Is("Jax: Counter Strike gives 20 % dodge", _fighter.Dodge * 100 - 0, 20, .6f);

        Scene("Bowmaster"); Learn(2);
        var gold = _fighter.Gold; Kill(_hero, _enemy); var with = _fighter.Gold - gold;
        Scene("Bowmaster"); gold = _fighter.Gold; Kill(_hero, _enemy);
        Is("Ashe: Plentiful Bounty gives 5 gold more", with - (_fighter.Gold - gold), 5);

        Scene("CardMaster"); Wait(6);
        Is("Twisted Fate: 5 % critical strikes for friends", (Of(_friend).CritChance - CritAlone("Sion")) * 100, 5);

        Scene("CardMaster"); Learn(2); var goal = _hero.Position + new Vector2(700, 700); CastAt(2, goal); Wait(3.8f); var early = Vector2.Distance(_hero.Position, goal); Wait(1.2f);
        check("Twisted Fate: Gate takes him there after four seconds, not before", early > 900 && Vector2.Distance(_hero.Position, goal) < 150, $"{early:0} away after 3.8 s, {Vector2.Distance(_hero.Position, goal):0} after 5 s");

        foreach (var (when, wait, ends) in new[] { ("in its first second", .4f, false), ("in between", 1.8f, true), ("in its last moment", 2.8f, false) })
        {
            Scene("CardMaster"); Learn(2); var start = _hero.Position; goal = start + new Vector2(700, 700); CastAt(2, goal);
            WaitFor(() => _world.Spells.IsCasting(_hero) && _fighter.CountBuffs("Instagate") > 0, 3); Wait(wait); _world.MoveHero(_hero, start + new Vector2(-150, 0)); Wait(5 - wait);
            check($"Twisted Fate: an order {(ends ? "ends" : "does not end")} Gate {when}", Vector2.Distance(_hero.Position, goal) < 150 != ends && (!ends || Vector2.Distance(_hero.Position, start) > 80), $"{Vector2.Distance(_hero.Position, start):0} from where he was");
        }
        Scene("CardMaster"); Learn(2); goal = _hero.Position + new Vector2(700, 700); CastAt(2, goal); WaitFor(() => Vector2.Distance(_hero.Position, goal) < 150, 5); Wait(.1f);
        check("Twisted Fate: he can walk as soon as Gate took him there", _fighter.CanMove, string.Join(" ", _fighter.Buffs.Select(b => b.Name)));
        Scene("CardMaster"); Learn(2); Learn(3, 3); goal = _hero.Position + new Vector2(700, 700); Cast(3, _hero); Wait(1.2f); CastAt(2, goal); Wait(.9f); _world.MoveHero(_hero, _hero.Position + new Vector2(-150, 0)); Wait(1.3f);
        check("Twisted Fate: Gate during Destiny takes half the time, whatever he is told", Vector2.Distance(_hero.Position, goal) < 150, $"{Vector2.Distance(_hero.Position, goal):0} away after 2.2 s");
        CardOfTwistedFate();
        CriticalsAndDodges();
        PatchNotes();

        Scene("ChemicalMan");
        var health = _hero.MaxHealth; _fighter.AddForever("FlatMPPoolMod", 1000); Wait(3);
        Is("Singed: .3 health for each point of mana", _hero.MaxHealth - health, 300);

        Scene("Chronokeeper"); Learn(3, 3);
        Cast(3, _hero); Wait(1); Hit(_enemy, _hero, 1e6f); WaitFor(() => !_hero.IsDead && _hero.Health > 400, 6);
        check("Zilean: ChronoShift brings the dead back with 1000 health", !_hero.IsDead && Near(_hero.Health, 1000, .05f), $"{_hero.Health:0} health");
        Scene("Chronokeeper", 1); Wait(6);
        var (before, alone) = (Of(_friend).Experience, 100f); _world.Spells.GiveExperience(Of(_friend), 100);
        Is("Zilean: 8 % more experience for friends", Of(_friend).Experience - before, alone * 1.08f);

        Scene("Cryophoenix"); _hero.Health = 100; Hit(_enemy, _hero, 1e6f); Wait(1);
        check("Anivia: turns into an egg instead of dying", !_hero.IsDead, $"{string.Join(" ", _fighter.Buffs.Select(b => b.Name))}");
        Wait(6.5f); check("Anivia: is reborn after six seconds", !_hero.IsDead && _hero.Health > 500, $"{_hero.Health:0} health");
        Scene("Cryophoenix"); Learn(0); Learn(2);
        CastAt(0, _enemy.Position + new Vector2(800, 0)); WaitFor(() => _seen.Hits.Exists(h => h.Target == _enemy), 3); Wait(.1f); CastAt(0, _enemy.Position); Wait(.15f);
        check("Anivia: the second press of Flash Frost stuns .75 s", Of(_enemy).Buffs.Any(b => b.Type == "BUFF_Stun" && b.EndsAt - _world.Time is > .5f and <= .75f), $"{_world.Time:0.00}: {string.Join(" ", _seen.Hits.Select(h => $"{h.Damage:0}"))}; {string.Join(" ", _fighter.Buffs.Select(b => b.Name))}; enemy {string.Join(" ", Of(_enemy).Buffs.Select(b => $"{b.Name}:{b.EndsAt - _world.Time:0.00}"))}; ready in {_fighter.Slots[0].ReadyAt - _world.Time:0.00}, cast time {_fighter.Slots[0].Spell!.CastTime}");
        var from = _seen.Hits.Count; Cast(2); Wait(2); Is("Anivia: Frostbite is doubled on the chilled", Dealt(_hero, _enemy, from), 390);

        Scene("DarkChampion"); Learn(0); Kill(_hero, _enemy); Wait(1);
        check("Tryndamere: a kill gives a Bloodlust", _fighter.CountBuffs("Bloodlust") == 1, $"{_fighter.CountBuffs("Bloodlust")}, critical chance {_fighter.CritChance * 100:0}");
        _hero.Health = 500; Cast(0, _hero); Wait(.6f); Is("Tryndamere: one Bloodlust heals 130", _hero.Health - 500, 132, .03f);
        Scene("DarkChampion"); Learn(3, 3); Cast(3, _hero); Wait(.6f); Hit(_enemy, _hero, 1e6f, "PHYSICAL_DAMAGE");
        check("Tryndamere: nothing kills him during Undying Rage", !_hero.IsDead && _hero.Health is >= 1 and < 3, $"{_hero.Health:0.0}");
        check("Tryndamere: \"Endless Rage!\" rises above him then", _seen.Words.SequenceEqual(["game_lua_UndyingRage"]), string.Join(", ", _seen.Words));
        Wait(7); Hit(_enemy, _hero, 1e6f, "PHYSICAL_DAMAGE"); check("Tryndamere: Undying Rage ends after 7 s", _hero.IsDead, "");

        Scene("Evelynn", apart: 100); Learn(3, 3); Hit(_hero, _enemy, 10); _hero.Health = 300; health = _hero.Health; var most = _enemy.MaxHealth; Kill(_friend, _enemy); Wait(.6f);
        check("Evelynn: healed for a quarter of a champion she hurt", _hero.Health >= Math.Min(_hero.MaxHealth, health + most / 4) - 5, $"{health:0} to {_hero.Health:0} of {_hero.MaxHealth:0}");
        Cast(3, _hero); Wait(1); check("Evelynn: Malice and Spite after a champion's death", Has(_hero, "MaliceandSpite"), "");

        Scene("FallenAngel"); Learn(0); _hero.Health = 500; Cast(0); Wait(5); check("Morgana: magic damage heals her", _hero.Health > 520, $"500 to {_hero.Health:0}");

        Scene("FiddleSticks", apart: 300); Learn(2, 1); Cast(2); WaitFor(() => Has(_enemy, "DarkWind"), 3); Is("Fiddlesticks: Dark Wind silences for 2 s", Of(_enemy).Buffs.First(b => b.Name.Equals("DarkWind", StringComparison.OrdinalIgnoreCase)).EndsAt - _world.Time, 2);
        foreach (var dies in new[] { false, true })
        {
            Scene("FiddleSticks", apart: 700); Learn(2, 1); Cast(2); Wait(.6f);
            if (dies) _world.Spells.Damage(_friend, _enemy, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_RAW");
            Wait(3); check($"Fiddlesticks: the client is told where the crow goes, its target {(dies ? "dead" : "alive")}", _seen.Route == 1 && _enemy.IsDead == dies, $"{_seen.Route} targets");
        }
        Scene("Tristana"); Is("Tristana: 170 more range at level 18", _hero.AttackRange, 550 + 170);
        Scene("FallenAngel", friend: "Chronokeeper"); Learn(2, 1); _world.Spells.GiveBuff(_friend, _friend, "ChronoShift", 15); Cast(2, _friend); Wait(1); check("Morgana: Black Shield removes Chrono Shift", !Has(_friend, "ChronoShift") && Has(_friend, "BlackShield"), "");
        Scene("Twitch"); Learn(0, 1); var full = _fighter.Mana; Cast(0, _hero); Wait(3); var once = _fighter.Mana; Cast(0, _hero); Wait(1); check("Twitch: coming out of hiding costs mana too", !_fighter.Is("Stealthed") && full - once > 40 && once - _fighter.Mana > 40, $"{full:0}, {once:0}, {_fighter.Mana:0}");
        Scene("FiddleSticks", apart: 300); Wait(1); Is("Fiddlesticks: enemies around him miss 10 %", Of(_enemy)["FlatMissChanceMod"] * 100, 10);

        Scene("GemKnight", apart: 100); Learn(0); Cast(0, _hero); Wait(.5f); var ready = _fighter.Slots[0].ReadyAt; mana = _fighter.Mana; Hit(_hero, _enemy, 100); Wait(.1f);
        Is("Taric: a hit takes 3 s off Imbue", ready - _fighter.Slots[0].ReadyAt, 3); Is("Taric: 7.5 % of the damage as mana", _fighter.Mana - mana, 7.5f + _fighter.ManaRegen * .1f, .1f);

        Scene("GreenTerror"); _hero.Health = 500; Kill(_hero, _enemy); Wait(.1f); check("Cho'Gath: a kill heals him", _hero.Health is > 560 and < 590, $"500 to {_hero.Health:0}, 30 to 72 by level");
        Scene("GreenTerror"); Learn(0); Of(_hero).AddForever("FlatHPRegenMod", -_fighter.HealthRegen); _hero.Health = 500; CastAt(0, _enemy.Position); Wait(3); check("Cho'Gath: the end of Rupture is no kill", _hero.Health < 502, $"500 to {_hero.Health:0}");
        Scene("GreenTerror"); Learn(3, 3); health = _hero.MaxHealth; _enemy.Health = 700; Cast(3); Wait(1.5f); check("Cho'Gath: Feast kills under 800 health", _enemy.IsDead, ""); Is("Cho'Gath: Feast makes him grow by 150", _hero.MaxHealth - health, 150);

        Scene("Judicator"); Is("Kayle: 10 % attack speed for friends (a guess, the beta leaves the number out)", Of(_friend).AttackHaste - HasteAlone("Sion"), .1f, .2f);
        Scene("Judicator"); Learn(0, 1); from = _seen.Hits.Count; Cast(0); Wait(1.5f); var plain = Dealt(_hero, _enemy, from);
        Scene("Judicator"); Learn(0, 1); Wait(3); Kill(_enemy, _friend); Wait(.3f); from = _seen.Hits.Count; Cast(0); Wait(1.5f);
        Is("Kayle: Reckoning hits twice as hard who has just killed her ally", Dealt(_hero, _enemy, from) / plain, 2, .05f); check("Kayle: and stuns", Of(_enemy).Buffs.Any(b => b.Type == "BUFF_Stun"), ""); check("Kayle: the mark serves once", !Has(_enemy, "ReckoningTarget"), "");

        Scene("Lich"); Learn(2); Of(_hero).Mana = 1000; Kill(_hero, _enemy); Wait(.1f); check("Karthus: 220 mana for a champion while Defile is off", _fighter.Mana is > 1210 and < 1235, $"1000 to {_fighter.Mana:0}");
        Scene("Lich"); Learn(2); Learn(0, 1); Of(_hero).Mana = 1000; CastAt(0, _enemy.Position); Wait(.4f); mana = _fighter.Mana; Wait(1.5f); check("Karthus: the end of Lay Waste is no kill", _fighter.Mana - mana < 40, $"{mana:0} to {_fighter.Mana:0}");
        Scene("Lich"); Learn(0); Kill(_enemy, _hero); Wait(1); from = _seen.Hits.Count; Cast(0); Wait(2); check("Karthus: casts while dead", Dealt(_hero, _enemy, from) > 0, $"{Dealt(_hero, _enemy, from):0}");
        Wait(5.5f); from = _seen.Hits.Count; Cast(0); Wait(1); var late = Dealt(_hero, _enemy, from); Wait(1.5f); from = _seen.Hits.Count; Cast(0); Wait(2);
        check("Karthus: his spells end 10 s after his death, not after 8", late > 0 && _hero.IsDead && Dealt(_hero, _enemy, from) == 0, $"{late:0}, then {Dealt(_hero, _enemy, from):0}");
        foreach (var cleansed in new[] { false, true })
        {
            Scene("Lich"); Learn(3, 1); from = _seen.Hits.Count; Cast(3, _hero); Wait(1.5f);
            if (cleansed) { _world.Spells.SetSummonerSpells(_enemy, "SummonerBoost", null); _world.Spells.Request(_enemy, Fighter.SummonerSlots, _enemy.Position, _enemy.Position, _enemy.Id); }
            Wait(3); check(cleansed ? "Karthus: Cleanse saves from Requiem" : "Karthus: Requiem hurts whoever keeps its mark", cleansed == (Dealt(_hero, _enemy, from) == 0), $"{Dealt(_hero, _enemy, from):0}");
        }

        Scene("Teemo"); Of(_hero).AddForever("FlatMovementSpeedMod", 450 - _hero.Speed); Wait(.6f); Is("Speed above 400 counts for 0.8", _hero.Speed, 440); Of(_hero).AddForever("FlatMovementSpeedMod", 100); Wait(.6f); Is("Speed above 475 counts for half", _hero.Speed, 497.5f);

        // The wait that all spells share, by the marks in their files.
        Scene("Annie"); Learn(0, 1); Learn(1, 1); Learn(2, 1); Cast(2, _hero); WaitFor(() => _fighter.Slots[2].ReadyAt > _world.Time + 1, 2);
        check("A spell makes the others wait half a second", Near(_fighter.Slots[0].ReadyAt - _world.Time, .5f, .1f) && _fighter.Slots[3].ReadyAt <= _world.Time, $"{_fighter.Slots[0].ReadyAt - _world.Time:0.00} s");
        Scene("Lich"); Learn(0, 1); Learn(1, 1); Cast(1); WaitFor(() => _fighter.Slots[1].ReadyAt > _world.Time + 1, 2);
        check("Lay Waste does not wait for the others", _fighter.Slots[0].ReadyAt <= _world.Time, $"{_fighter.Slots[0].ReadyAt - _world.Time:0.00} s");

        Scene("MasterYi"); Learn(3, 3); Learn(0); Cast(0); Wait(2); Cast(3, _hero); Wait(.5f); Kill(_hero, _enemy); Wait(.1f);
        check("Master Yi: Highlander refreshes his spells at a champion's death", _fighter.Slots[0].ReadyAt <= _world.Time, $"{_fighter.Slots[0].ReadyAt - _world.Time:0.0} s left");

        Scene("Minotaur"); Learn(2); mana = _fighter.Mana; Cast(2, _hero); Wait(1); var refused = _fighter.Mana >= mana - 1; Kill(_friend, _enemy); Wait(1); Cast(2, _hero); Wait(1);
        check("Alistar: Triumphant Roar only after an enemy has died nearby", refused && _fighter.Mana < mana - 20, "");

        Scene("Permission"); Of(_enemy).AddForever("FlatMagicDamageMod", 100); Wait(.5f); var power = Of(_enemy).AbilityPower; _world.AttackWithHero(_hero, _enemy); Wait(2);
        Is("Veigar: his attacks take 25 % of the ability power", Of(_enemy).AbilityPower, power * .75f);
        Scene("Permission"); Learn(0); power = _fighter.AbilityPower; _enemy.Health = 50; Cast(0); Wait(2); Is("Veigar: 5 ability power for a champion", _fighter.AbilityPower - power, 5);
        Scene("Permission", apart: 350); Learn(2); CastAt(2, _hero.Position); check("Veigar: the edge of Event Horizon stuns 2.5 s", WaitFor(() => Of(_enemy).Buffs.Any(b => b.Type == "BUFF_Stun" && b.EndsAt - _world.Time > 2.4f), 4), "");

        Scene("Pirate"); Learn(0); gold = _fighter.Gold; _enemy.Health = 100; Cast(0); Wait(1.5f); with = _fighter.Gold - gold;
        Scene("Pirate"); gold = _fighter.Gold; Kill(_hero, _enemy); Wait(1.5f); Is("Gangplank: 11 gold more when Parley kills", with - (_fighter.Gold - gold), 11, .1f);
        Scene("Pirate", apart: 100); _world.AttackWithHero(_hero, _enemy); Wait(2); _enemy.Health = 5000; from = _seen.Hits.Count; _world.Spells.Heal(_enemy, 100); Is("Gangplank: 40 % less healing for the poisoned", _enemy.Health - 5000, 60);

        Scene("Ryze"); power = _fighter.AbilityPower; _hero.Health = _hero.MaxHealth * .3f; Hit(_enemy, _hero, 5); Wait(1.5f); Is("Ryze: 120 ability power under 40 % health", _fighter.AbilityPower - power, 120);

        Scene("Sion"); Learn(1); Cast(1, _hero); Wait(1); health = _hero.Health; Hit(_enemy, _hero, 300, from: "DAMAGESOURCE_SPELL"); Is("Sion: his shield takes 300 of 320", health - _hero.Health, 0); Hit(_enemy, _hero, 100, from: "DAMAGESOURCE_SPELL"); Is("Sion: then it breaks", health - _hero.Health, 80);

        Scene("Sivir"); Learn(2); Cast(2, _hero); Wait(.5f); health = _hero.Health; _world.Spells.RaiseTo(_enemy, 18); _world.Spells.Upgrade(_enemy, 0); Of(_enemy).Mana = 500; _world.Spells.Request(_enemy, 0, _hero.Position, _hero.Position, _hero.Id); Wait(2);
        check("Sivir: her shield stops one spell", _hero.Health >= health - 1 && !Has(_hero, "SpellShield"), $"{health:0} to {_hero.Health:0}");
        Scene("Sivir"); var still = _fighter.Dodge; _world.MoveHero(_hero, _hero.Position + new Vector2(0, 600)); Wait(1); check("Sivir: dodges only while moving, 25 % at level 18", Near((_fighter.Dodge - still) * 100, 25, .05f), $"{still * 100:0} % then {_fighter.Dodge * 100:0} %");

        Scene("Soraka"); Is("Soraka: 16 magic resistance for friends", Of(_friend).MagicResist - ResistAlone("Sion"), 16);
        Scene("Soraka"); Learn(2); Of(_friend).AddForever("FlatMPPoolMod", 1000); Wait(.5f); Of(_friend).Mana = 10; Cast(2, _friend); Wait(1); check("Soraka: Infuse gives 250 mana", Of(_friend).Mana is > 255 and < 280, $"10 to {Of(_friend).Mana:0}");

        Scene("Tristana"); Learn(1); CastAt(1, _hero.Position + new Vector2(0, 200)); Wait(1.5f); Hit(_hero, _enemy, 10); Kill(_friend, _enemy); Wait(.2f); check("Tristana: an assist recharges Rocket Jump", _fighter.Slots[1].ReadyAt <= _world.Time, $"{_fighter.Slots[1].ReadyAt - _world.Time:0.0} s left");
        Scene("Tristana"); Learn(1); CastAt(1, _hero.Position + new Vector2(0, 200)); Wait(1.5f); Hit(_hero, _enemy, 10); Kill(_hero, _enemy); Wait(.2f); check("Tristana: a kill recharges Rocket Jump", _fighter.Slots[1].ReadyAt <= _world.Time, $"{_fighter.Slots[1].ReadyAt - _world.Time:0.0} s left");

        Scene("Twitch"); Learn(2); _world.AttackWithHero(_hero, _enemy); WaitFor(() => Of(_enemy).CountBuffs("DeadlyVenom") >= 6, 12); var stacks = Of(_enemy).CountBuffs("DeadlyVenom"); _world.StopHero(_hero); from = _seen.Hits.Count; Cast(2); Wait(.7f);
        check("Twitch: Expunge does 150 and 60 for each of six venoms", stacks == 6 && _seen.Hits.Skip(from).Any(h => Near(h.Damage, 510)), $"{stacks} venoms, {string.Join(" ", _seen.Hits.Skip(from).Select(h => $"{h.Damage:0}"))}");

        Scene("Voidwalker"); health = _hero.Health; Hit(_enemy, _hero, 100, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL"); Is("Kassadin: 15 % less from abilities", health - _hero.Health, 85 * 100 / (100 + _fighter.MagicResist));
        var haste = _fighter.AttackHaste; Wait(.5f); check("Kassadin: and some attack speed for it", _fighter.AttackHaste > haste, $"{haste:0.00} to {_fighter.AttackHaste:0.00}");
        Scene("Voidwalker", apart: 100); Learn(1); Of(_enemy).AddForever("FlatMPPoolMod", 1000); Wait(.5f); var theirs = Of(_enemy).Mana; _fighter.Mana = 100; from = _seen.Attacks.Count; _world.AttackWithHero(_hero, _enemy); WaitFor(() => _seen.Hits.Exists(h => h.Source == _hero), 3); Wait(.1f);
        check("Kassadin: Nether Blade drains 5 % of the mana and gives him twice as much", theirs - Of(_enemy).Mana > 20 && _fighter.Mana > 100 + theirs * .08f, $"theirs {theirs:0} to {Of(_enemy).Mana:0}, his 100 to {_fighter.Mana:0}");

        Scene("Wolfman", apart: 900); Learn(2); _fighter.AddForever("FlatMovementSpeedMod", -60); Wait(.5f); var speed = _hero.Speed; _enemy.Health = _enemy.MaxHealth * .3f; Wait(2); // slower first, to stay under the 400 where speed is lost
        Is("Warwick: 40 % faster when he smells blood", _hero.Speed / speed * 100 - 100, 40);

        Scene("Yeti", apart: 90); Learn(2); _world.AttackWithHero(_hero, _enemy); WaitFor(() => _seen.Hits.Count(h => h.Source == _hero) >= 8, 25); _world.StopHero(_hero); Wait(.6f); mana = _fighter.Mana; Cast(2); Wait(.3f); check("Nunu: a free spell after eight attacks", _fighter.Mana >= mana - 1, $"{mana:0} to {_fighter.Mana:0}");

        Scene("Teemo"); _world.MoveHero(_hero, _hero.Position + new Vector2(0, 500)); Wait(1.6f); _friend.Position = _hero.Position; speed = _friend.Speed; Wait(.7f); check("Teemo: his trail makes friends faster", _friend.Speed > speed || Of(_friend).Buffs.Any(b => b.Name.StartsWith("Trail", StringComparison.OrdinalIgnoreCase)), $"{speed:0} to {_friend.Speed:0}; {string.Join(" ", Of(_friend).Buffs.Select(b => b.Name))}");
    }

    private float CritAlone(string champion) => Alone(champion, f => f.CritChance);
    private float HasteAlone(string champion) => Alone(champion, f => f.AttackHaste);
    private float ResistAlone(string champion) => Alone(champion, f => f.MagicResist);
    private float Alone(string champion, Func<Fighter, float> what)
    {
        var (world, _) = newGame(1e9f);
        var unit = world.AddHero(Team.Order, champion);
        while (world.Time < 2) world.Update();
        return what(world.Spells.Of(unit));
    }

    /// <summary>The masteries of the beta, one at a time and at the highest rank, against its own texts.</summary>
    public void Talents()
    {
        void Stat(int id, int rank, string what, Func<Fighter, float> read, float wanted, bool share = false, string champion = "Annie")
        {
            Scene(champion);
            _fighter.AddForever("FlatMagicDamageMod", 100);
            Wait(.5f);
            var before = read(_fighter);
            _world.Spells.SetTalents(_hero, new Dictionary<int, int> { [id] = rank });
            Wait(.6f);
            var after = read(_fighter);
            var seen = share ? after / before - 1 : after - before;
            check($"Mastery {id}: {what}", MathF.Abs(seen - wanted) <= MathF.Max(.0002f, MathF.Abs(wanted) * .02f), $"{seen:0.####}, the beta says {wanted:0.####}");
        }

        Stat(100, 3, "3 attack damage", f => f.Unit.AttackDamage, 3);
        Stat(101, 3, "ignores 6 armor", f => f["FlatArmorPenetrationMod"], 6);
        Stat(102, 4, "3 % off the cooldowns", f => f.CooldownFactor, -.03f);
        Stat(103, 3, "2 % critical strikes", f => f.CritChance, .02f);
        Stat(104, 3, "10 % critical damage", f => f.CritDamage, .1f);
        Stat(105, 4, "4 % attack speed", f => f.AttackHaste, .04f);
        Stat(106, 3, "0.6 ability power per level", f => f.AbilityPower, 10.8f);
        Stat(107, 1, "ignores 15 % of the magic resistance", f => f["PercentMagicPenetrationMod"], .15f);
        Stat(108, 4, "60 health", f => f.Unit.MaxHealth, 60);
        Stat(109, 3, "6 armor", f => f.Unit.Armor, 6);
        Stat(110, 3, "6 magic resistance", f => f.MagicResist, 6);
        Stat(111, 3, "4 % ability power at level 18", f => f.AbilityPower, .04f, share: true);
        Stat(112, 3, "0.3 % of the mana as health regeneration", f => f.HealthRegen, .003f * _fighter.MaxMana);
        Stat(114, 4, "2 % dodge", f => f.Dodge, .02f);
        Stat(115, 4, "5 % mana", f => f.MaxMana, .05f, share: true);
        Stat(116, 4, "5 % experience", f => f["PercentEXPBonus"], .05f);
        Stat(118, 3, "6 % off the cooldowns", f => f.CooldownFactor, -.06f);
        Stat(119, 3, "3 % speed", f => f.Unit.Speed, .03f, share: true);
        Stat(121, 3, "1 mana per second", f => f.ManaRegen, 1);
        Stat(123, 1, "5 % attack damage", f => f.Unit.AttackDamage, .05f, share: true);
        Stat(123, 1, "5 % ability power", f => f.AbilityPower, .05f, share: true);
        Stat(132, 3, "4 % health regeneration", f => f.HealthRegen, .04f, share: true);
        Stat(132, 3, "4 % mana regeneration", f => f.ManaRegen, .04f, share: true);
        Stat(134, 3, "10 % shorter deaths", f => f["PercentRespawnTimeMod"], -.1f);

        void With(params (int Id, int Rank)[] points) { _world.Spells.SetTalents(_hero, points.ToDictionary(p => p.Id, p => p.Rank)); Wait(.6f); }
        float Hurt(Unit by, float amount, string type = "PHYSICAL_DAMAGE", string from = "DAMAGESOURCE_ATTACK") { _hero.Health = _hero.MaxHealth; var health = _hero.Health; Hit(by, _hero, amount, type, from); return health - _hero.Health; }

        Scene("Sivir"); var plainAttack = _hero.AttackDamage; With((100, 3), (123, 1)); Is("Masteries 100 and 123 together: 3 attack damage, then 5 % of all", _hero.AttackDamage, (plainAttack + 3) * 1.05f, .001f);
        Scene("Annie"); Bare(_hero); Of(_enemy).AddForever("FlatCritChanceMod", -1); Wait(.5f); With((113, 3)); Is("Mastery 113: blocks 2 of an attack", Hurt(_enemy, 100), 98);
        With((125, 1)); Is("Mastery 125: 4 % less damage", Hurt(_enemy, 100), 96, .002f);
        Wait(100); With((117, 1)); var gold = _fighter.Gold; Wait(60); var earned = _fighter.Gold - gold;
        With(); gold = _fighter.Gold; Wait(60); Is("Mastery 117: 1 gold each 10 seconds", earned - (_fighter.Gold - gold), 6, .2f);
        With((127, 1)); _fighter.AddForever("FlatDodgeMod", 1); Wait(.5f); var speed = _hero.Speed; Hurt(_enemy, 10); Wait(.5f); Is("Mastery 127: 10 % faster after a dodge", _hero.Speed / speed * 100, 110, .002f);

        // The spells of the summoner: the wait after a cast, without and with a mastery.
        float Rest(string spell, params (int Id, int Rank)[] points)
        {
            Scene("Annie"); _world.Spells.SetSummonerSpells(_hero, spell, null); With(points);
            var slot = _fighter.Slots[Fighter.SummonerSlots];
            slot.ReadyAt = 0; // Promote waits at the start of a game
            var minion = spell is "SummonerPromote" or "SummonerTeleport" ? _world.Summon("Blue_Minion_MechCannon", _hero.Team, _hero.Position + new Vector2(150, 0), new("Minion", _hero, false, 0, 1, 0, 0)) : _friend;
            _hero.Health = 500; Cast(Fighter.SummonerSlots, spell is "SummonerExhaust" or "SummonerDot" ? _enemy : minion != _friend ? minion : _hero); Wait(.2f);
            return slot.ReadyAt - _world.Time;
        }
        foreach (var spell in new[] { "SummonerTeleport", "SummonerPromote", "SummonerBoost", "SummonerClairvoyance", "SummonerExhaust", "SummonerFlash", "SummonerFortify", "SummonerHaste", "SummonerHeal", "SummonerRally" })
        {
            var plain = Rest(spell);
            Is($"Mastery 120: {spell} back 15 % sooner ({plain:0} s without)", Rest(spell, (120, 1)), plain * .85f, .01f);
            var (id, less) = spell switch { "SummonerExhaust" => (136, 0), "SummonerFlash" => (140, 15), "SummonerHaste" => (130, 0), "SummonerHeal" => (133, 10), "SummonerBoost" => (131, 30), "SummonerRally" => (143, 0), _ => (0, 0) };
            if (id > 0) Is($"Mastery {id}: {spell} back {less} s sooner", Rest(spell, (id, 1)), plain - less, .01f);
        }
        Is("Mastery 131 leaves Clairvoyance alone", Rest("SummonerClairvoyance", (131, 1)), Rest("SummonerClairvoyance"), .01f);

        float HealOf(params (int, int)[] points) { Rest("SummonerHeal", points); Wait(.5f); return _hero.Health; }
        Is("Mastery 133: Heal gives 75 more", HealOf((133, 1)) - HealOf(), 75, .03f);
        float Fast(params (int, int)[] points) { Rest("SummonerHaste", points); Wait(.5f); return _fighter["PercentMovementSpeedMod"]; }
        check("Mastery 130: Ghost is 8 % faster", MathF.Abs(Fast((130, 1)) - Fast() - .08f) < .002f, "");
        float Length(string spell, string buff, bool onEnemy, params (int, int)[] points) { Rest(spell, points); return Of(onEnemy ? _enemy : _hero).Buffs.Where(b => b.Name.Equals(buff, StringComparison.OrdinalIgnoreCase)).Select(b => b.EndsAt - b.StartedAt).FirstOrDefault(); }
        Is("Mastery 130: and lasts 1.5 s longer", Length("SummonerHaste", "SummonerHaste", false, (130, 1)) - Length("SummonerHaste", "SummonerHaste", false), 1.5f);
        Is("Mastery 136: Exhaust lasts .5 s longer", (Length("SummonerExhaust", "SummonerExhaust", true, (136, 1)) - Length("SummonerExhaust", "SummonerExhaust", true)) * 10, 5);
        // The enemy stands far away from everyone, so that only the ward sees it.
        float SeenFor(params (int, int)[] points)
        {
            Scene("Annie"); _world.Spells.SetSummonerSpells(_hero, "SummonerClairvoyance", null); With(points);
            _hero.Position = new(6500, 6500); _friend.Position = _hero.Position; _enemy.Position = new(8100, 8100); Wait(.5f);
            _world.Spells.Request(_hero, Fighter.SummonerSlots, new(7300, 7300), new(7300, 7300), 0); Wait(.5f);
            var seconds = 0; while (_enemy.IsSeenBy(Team.Order) && seconds < 500) { Wait(1); seconds++; }
            return seconds;
        }
        Is("Clairvoyance sees for 6 minutes", SeenFor(), 360, .025f);
        Is("Mastery 122: 30 seconds longer", SeenFor((122, 1)), 390, .025f);
        Rest("SummonerExhaust", (136, 1)); Wait(.3f); Is("Mastery 136: and takes 25 magic resistance", Of(_enemy).MagicResist, -25);

        Unit Minion(Team team) => _world.Summon("Red_Minion_MechCannon", team, _hero.Position + new Vector2(150, 0), new("Minion", _enemy, false, 0, 1, 0, 0));
        Is("Mastery 124: Teleport back 5 s sooner", Rest("SummonerTeleport", (124, 1)), Rest("SummonerTeleport") - 5, .001f);
        Is("Mastery 139: Promote back 15 s sooner", Rest("SummonerPromote", (139, 1)), Rest("SummonerPromote") - 15, .001f);

        (float Again, float Gold, float Damage) Smite(params (int, int)[] points)
        {
            Scene("Annie"); _world.Spells.SetSummonerSpells(_hero, "SummonerSmite", null); With(points);
            var minion = Minion(_enemy.Team); Of(minion).AddForever("FlatHPPoolMod", 5000); Wait(.3f); minion.Health = minion.MaxHealth;
            var (gold, health) = (_fighter.Gold, minion.Health);
            Cast(Fighter.SummonerSlots, minion); Wait(.2f);
            return (_fighter.Slots[Fighter.SummonerSlots].ReadyAt - _world.Time, _fighter.Gold - gold, health - minion.Health);
        }
        var (smite, better) = (Smite(), Smite((126, 1)));
        Is("Smite: 420 damage and 35 per level", smite.Damage, 420 + 35 * _fighter.Level, .001f);
        Is("Mastery 126: Smite back 5 s sooner", better.Again, smite.Again - 5, .002f);
        Is("Mastery 126: and gives 5 gold", better.Gold - smite.Gold, 5);

        (float Again, float Health, bool Alive) Revive(params (int, int)[] points)
        {
            Scene("Annie"); _world.Spells.SetSummonerSpells(_hero, "SummonerRevive", null); With(points); Wait(1);
            var before = _hero.MaxHealth;
            Hit(_enemy, _hero, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_SPELL"); Wait(1);
            Cast(Fighter.SummonerSlots, _hero); Wait(1);
            return (_fighter.Slots[Fighter.SummonerSlots].ReadyAt - _world.Time, _hero.MaxHealth - before, !_hero.IsDead);
        }
        var (revive, stronger) = (Revive(), Revive((129, 1)));
        check("Revive brings a dead champion back", revive.Alive && stronger.Alive, "");
        Is("Mastery 129: Revive back 20 s sooner", stronger.Again, revive.Again - 20, .001f);
        Is("Mastery 129: and 400 more health", stronger.Health - revive.Health, 400);

        // What an attack does to a minion or a turret, or a minion's to the champion, with a mastery and without.
        float More(string? spell, bool turret, bool taken, params (int, int)[] points)
        {
            float Loss(params (int, int)[] with)
            {
                Scene("Annie"); Of(_hero).AddForever("FlatCritChanceMod", -1); if (spell is not null) _world.Spells.SetSummonerSpells(_hero, spell, null); With(with);
                if (spell is not null) _fighter.Slots[Fighter.SummonerSlots].ReadyAt = 0;
                Wait(1);
                var other = turret ? _world.Units.First(u => u.Kind == UnitKind.Turret && u.Team == _enemy.Team) : Minion(_enemy.Team);
                other.Invulnerable = false; Wait(.3f);
                var (by, on) = taken ? (other, _hero) : (_hero, other);
                on.Health = on.MaxHealth;
                Hit(by, on, 50, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
                return on.MaxHealth - on.Health;
            }
            return Loss(points) - Loss();
        }
        float Crest(params (int, int)[] points)
        {
            Scene("Annie"); With(points);
            while (_world.Time < 102) Wait(1);
            var golem = _world.Units.First(u => u.Character == "AncientGolem"); _hero.Position = _world.Nearest(golem.Position + new Vector2(0, 300));
            Hit(_hero, golem, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK"); Wait(.2f);
            return _fighter.Buffs.Where(b => b.Name.Contains("Crest", StringComparison.OrdinalIgnoreCase)).Select(b => b.EndsAt - b.StartedAt).FirstOrDefault();
        }
        var crest = Crest(); Is($"Mastery 135: the buff of a monster lasts 30 % longer ({crest:0} s without)", Crest((135, 2)), crest > 0 ? crest * 1.3f : 1, .01f);
        float Channel(params (int, int)[] points)
        {
            Rest("SummonerTeleport", points);
            var (start, before) = (_world.Time - .2f, _hero.Position);
            while (_world.Time < start + 8 && _hero.Position == before) Wait(.05f);
            return _world.Time - start;
        }
        var channel = Channel(); Is($"Mastery 124: Teleport takes half a second less ({channel:0.0} s without)", channel - Channel((124, 1)), .5f, .11f);

        float ArmorOfPromoted(params (int, int)[] points)
        {
            Rest("SummonerPromote", points); Wait(1);
            return _world.Units.Last(u => u.Character.Contains("Rider") || u.Character.Contains("MechCannon") && u.Team == _hero.Team).Armor;
        }
        Is("Mastery 139: 20 more armor for the promoted minion", ArmorOfPromoted((139, 1)) - ArmorOfPromoted(), 20);

        Unit? AimOfTurret(params (int, int)[] points)
        {
            Rest("SummonerPromote", points); Wait(1);
            var promoted = _world.Units.Last(u => u.Character.Contains("Rider") || u.Character.Contains("MechCannon") && u.Team == _hero.Team);
            var turret = _world.Units.First(u => u.Kind == UnitKind.Turret && u.Team == _enemy.Team);
            (_friend.Position, promoted.Position) = (turret.Position + new Vector2(-200, -200), turret.Position + new Vector2(-300, -300));
            _friend.Health = _friend.MaxHealth = promoted.Health = promoted.MaxHealth = 50000;
            _world.Attack(turret, _friend); Wait(1);
            Hit(promoted, turret, 10, "PHYSICAL_DAMAGE"); Wait(2);
            return turret.Target == promoted ? promoted : null;
        }
        check("Mastery 139: the turret turns to the promoted minion that strikes it", AimOfTurret() is null && AimOfTurret((139, 1)) is not null, "");

        (float Seconds, float Magic, float Physical) Beacon(params (int, int)[] points)
        {
            Rest("SummonerRally", points); Wait(1.5f);
            var (magic, physical) = (_fighter["PercentMagicDamageMod"], _fighter["PercentPhysicalDamageMod"]);
            var beacon = _world.Units.Last(u => u.Character == "SummonerBeacon");
            var start = _world.Time - 1.7f;
            while (!beacon.IsDead && _world.Time < start + 60) Wait(.05f);
            return (_world.Time - start, magic, physical);
        }
        var (rally, longer) = (Beacon(), Beacon((143, 1)));
        Is("Rally: the beacon stands 15 s", rally.Seconds, 15, .03f);
        Is("Rally: 30 % attack damage", rally.Physical * 100, 30);
        Is("Mastery 143: five seconds longer", longer.Seconds - rally.Seconds, 5, .05f);
        Is("Mastery 143: 20 % magic damage", (longer.Magic - rally.Magic) * 100, 20);

        // A hidden ward of the enemy where Clairvoyance looks: seen for 30 seconds with the mastery, never without.
        float HiddenSeen(params (int, int)[] points)
        {
            Scene("Annie"); _world.Spells.SetSummonerSpells(_hero, "SummonerClairvoyance", null); With(points);
            _hero.Position = new(6500, 6500); _friend.Position = _hero.Position; _enemy.Position = new(8100, 8100);
            _world.Spells.GiveBuff(_enemy, _enemy, "Stealth", 100); Wait(.5f);
            _world.Spells.Request(_hero, Fighter.SummonerSlots, new(7300, 7300), new(7300, 7300), 0); Wait(.5f);
            var seconds = 0; while (seconds < 90) { if (!_enemy.IsSeenBy(Team.Order)) break; Wait(1); seconds++; }
            return seconds;
        }
        Is("Clairvoyance does not show the hidden", HiddenSeen(), 0);
        Is("Mastery 122: shows them for 30 seconds", HiddenSeen((122, 1)), 30, .06f);
        Is("Mastery 137: 4 more damage to minions", More(null, false, false, (137, 2)), 4);
        Is("Mastery 144: 2 less damage from minions", More(null, false, true, (144, 2)), -2);
        Is("Mastery 139: 15 more damage to turrets while Promote waits", More("SummonerPromote", true, false, (139, 1)), 15);
        Is("Mastery 145: 9 more damage to minions while Fortify waits", More("SummonerFortify", false, false, (145, 1)), 9);
    }

    /// <summary>Each rune of the beta on a champion of level 18, against the sentence that the beta shows for it.</summary>
    public void Runes(ClientData data, string gameFolder)
    {
        var texts = System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(gameFolder, "DATA/Menu/fontconfig_en_US.txt"))), "game_item_description_(5\\d\\d\\d)\" = \"([^\"]+)\"").ToDictionary(m => int.Parse(m.Groups[1].Value), m => m.Groups[2].Value);
        (string Text, Func<Fighter, float> Read, float Scale)[] kinds =
        [
            ("ability power", f => f.AbilityPower, 1), ("armor penetration", f => f["FlatArmorPenetrationMod"], 1), ("magic penetration", f => f["FlatMagicPenetrationMod"], 1),
            ("magic resist", f => f.MagicResist, 1), ("armor", f => f.Unit.Armor, 1), ("attack damage", f => f.Unit.AttackDamage, 1), ("health regen", f => f.HealthRegen, 5), ("health", f => f.Unit.MaxHealth, 1),
            ("mana regen", f => f.ManaRegen, 5), ("mana", f => f.MaxMana, 1), ("attack speed", f => f.AttackHaste, 100), ("critical chance", f => f.CritChance, 100), ("critical damage", f => f.CritDamage, 100),
            ("dodge", f => f.Dodge, 100), ("experience", f => f["PercentEXPBonus"], 100), ("movement speed", f => f["PercentMovementSpeedMod"], 100), ("cooldowns", f => f["PercentCooldownMod"], 100),
            ("time dead", f => f["PercentRespawnTimeMod"], 100), ("gold", f => f["FlatGoldPer10Mod"], 1),
        ];
        Scene("Annie"); Wait(.5f);
        var (right, wrong) = (0, new List<string>());
        foreach (var rune in new RuneCatalog(data).All.Where(r => texts.ContainsKey(r.Id)))
        {
            var text = texts[rune.Id];
            var (_, read, scale) = kinds.First(k => text.Contains(k.Text));
            // "[text not copied]": the second number is the first one, already rounded, times 18.
            var said = System.Text.RegularExpressions.Regex.Match(text, @"^[+-][\d.]+").Value;
            _world.Spells.SetRunes(_hero, []); Wait(.1f);
            var before = read(_fighter);
            _world.Spells.SetRunes(_hero, Enumerable.Repeat(rune.Id, 10)); Wait(.1f);
            var given = (read(_fighter) - before) * scale / 10 / (text.Contains("per level") ? 18 : 1);
            var wanted = float.Parse(said, System.Globalization.CultureInfo.InvariantCulture);
            if (MathF.Abs(given - wanted) <= .0055f) right++; else wrong.Add($"{rune.Id} {text}: {given:0.###}");
        }
        check("each rune gives what the beta says", wrong.Count == 0 && right > 300, $"{right} right, {wrong.Count} not: {string.Join("; ", wrong.Take(12))}");
    }
}
