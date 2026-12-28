using System.Numerics;
using Amberline.Beta2009;

/// <summary>From Ryze to Nunu: rules of the spells that no other check brings about, with the source of what is expected.</summary>
internal sealed partial class BetaChecks
{
    private float Last(int from, Unit on) => _seen.Hits.Skip(from).LastOrDefault(h => h.Target == on && h.Source == _hero).Damage;
    private int Blows(int from, Unit on) => _seen.Hits.Skip(from).Count(h => h.Target == on && h.Damage > 0);

    private void RyzeToNunu()
    {
        // The scripts say which spells end the hiding; those that say nothing do, unless they do not count as spells: potions, wards, summoner spells.
        // "[text not copied]" (1.0.0.101) shows that the poisons of Twitch did.
        foreach (var slot in new[] { 1, 2, 3 })
        {
            Scene("Twitch"); Learn(0); Learn(slot, slot == 3 ? 3 : 5); Hide(); var (mana, was) = (_fighter.Mana, _fighter.Is("Stealthed")); Cast(slot, slot == 1 ? null : _hero); Wait(.8f);
            check($"Twitch comes out of hiding when he casts {"QWER"[slot]}", was && _fighter.Mana < mana && !_fighter.Is("Stealthed"), "");
        }
        Scene("Twitch"); Learn(0); Hide(); Hit(_enemy, _hero, 20); Wait(.5f);
        check("a blow does not bring Twitch out of hiding", _fighter.Is("Stealthed"), "");
        foreach (var (hidden, bonus) in new[] { (4f, 4f), (14f, 10f) })
        {
            Scene("Twitch"); Learn(0); Hide(); Wait(hidden); _world.AttackWithHero(_hero, _enemy); WaitFor(() => Has(_hero, "HideInShadowsBuff"), 4);
            var from = _world.Time; WaitFor(() => !Has(_hero, "HideInShadowsBuff"), 15);
            Is($"hidden {hidden:0} s, Twitch attacks faster for as long, 10 s at most", _world.Time - from, bonus, .15f);
        }

        // "[text not copied]".
        Scene("Voidwalker"); Learn(3, 3); Of(_enemy).AddForever("FlatHPPoolMod", 1e4f); Wait(.3f);
        for (var i = 1; i <= 3; i++)
        {
            var (mana, from) = (_fighter.Mana, _seen.Hits.Count); CastAt(3, _enemy.Position + new Vector2(0, 60)); Wait(.6f);
            Is($"Riftwalk number {i} in a row, damage", Last(from, _enemy), 120 * i); Is($"Riftwalk number {i} in a row, mana", mana - _fighter.Mana, 110 * i); Wait(3.7f);
        }
        Wait(8.5f); { var mana = _fighter.Mana; CastAt(3, _hero.Position + new Vector2(0, 60)); Wait(.6f); Is("Riftwalk is back to its first price after 8 s", mana - _fighter.Mana, 110); }

        // 0.9.25.24: "Slow increased to 45% from 40%". Two waves are on the enemy at the first look.
        Scene("Yeti"); Learn(3, 3); { var walks = _enemy.Speed; Cast(3); WaitFor(() => _enemy.Speed < walks * .7f, 2); check("Absolute Zero slows by 40 % for each wave", Near(_enemy.Speed, walks * .6f) || Near(_enemy.Speed, walks * .36f), $"{walks:0} to {_enemy.Speed:0}"); }
        // Stopped, it still hurts, less: a part of 1000 for the time it was held.
        Scene("Yeti"); Learn(3, 3); { var from = _seen.Hits.Count; Cast(3); Wait(2.4f); _world.Spells.GiveBuff(_hero, _enemy, "Stun", 1); Wait(.5f); var hurt = Last(from, _enemy); check("Absolute Zero stopped half way hurts, but less", hurt is > 300 and < 800, $"{hurt:0} of 1000"); }

        // "halves healing", "each unit killed explodes" while the spell is ready.
        Scene("Tristana", enemy: "Sion"); Learn(2); Cast(2); Wait(1); _enemy.Health = 5000; _world.Spells.Heal(_enemy, 100); Is("healing is halved on the target of Explosive Shot", _enemy.Health - 5000, 50);
        Scene("Tristana"); Learn(2, 5); { var mana = _fighter.Mana; Cast(2); Wait(.4f); Is("Explosive Shot is paid for, as its text says", mana - _fighter.Mana, 90, .04f); }
        // The slow stops at 525, the blast at 650.
        foreach (var (away, slows, hurts) in new[] { (515f, true, true), (540f, false, true), (640f, false, true), (665f, false, false) })
        {
            Scene("Yeti", apart: away); Learn(3, 3); var (walks, from) = (_enemy.Speed, _seen.Hits.Count); Cast(3); Wait(2); var slowed = _enemy.Speed < walks - 1; Wait(3);
            check($"Absolute Zero at {away}: {(slows ? "slows" : "no slow")}, {(hurts ? "hurts" : "no damage")}", slowed == slows && Blows(from, _enemy) > 0 == hurts, $"{walks:0} to {_enemy.Speed:0}, {Dealt(_hero, _enemy, from):0}");
        }
        foreach (var waits in new[] { false, true })
        {
            Scene("Tristana", enemy: "Sion"); Learn(2); var beside = Beside(); Wait(.3f); if (waits) { Cast(2, beside); Wait(9); }
            _enemy.Health = 20; var from = _seen.Hits.Count; _world.AttackWithHero(_hero, _enemy); Wait(1.5f);
            Is($"what Tristana kills explodes{(waits ? ", but not while Explosive Shot recharges" : "")}", Last(from, beside), waits ? 0 : 110);
        }

        // 300 around the landing, 180 for Kassadin, to the middle of the one who is hit: his size does not count.
        foreach (var (away, isHit) in new[] { (290f, true), (310f, false) })
        { Scene("Tristana", apart: 900); Learn(1); var land = _hero.Position + new Vector2(200, 200); _enemy.Position = land + new Vector2(0, away); var from = _seen.Hits.Count; CastAt(1, land); Wait(1.5f); check($"Rocket Jump {(isHit ? "hurts" : "spares")} an enemy {away:0} from the landing", Blows(from, _enemy) > 0 == isHit, ""); }
        foreach (var (away, isHit) in new[] { (170f, true), (190f, false) })
        { Scene("Voidwalker", apart: 900); Learn(3); var land = _hero.Position + new Vector2(200, 200); _enemy.Position = land + new Vector2(0, away); var from = _seen.Hits.Count; CastAt(3, land); Wait(.8f); check($"Riftwalk {(isHit ? "hurts" : "spares")} an enemy {away:0} from the landing", Blows(from, _enemy) > 0 == isHit, ""); }
        // The head of the beta's own script: CanHitCaster 1, CanHitSameTarget 1, never twice in a row, 6 hits. Alone with Ryze the enemy takes every other one, and Ryze nothing.
        Scene("Ryze"); Learn(3, 1); Of(_enemy).AddForever("FlatHPPoolMod", 1e4f); Wait(.3f);
        { var from = _seen.Hits.Count; Cast(3); Wait(6); Is("Spell Flux goes back and forth between Ryze and a lone enemy", Blows(from, _enemy), 3); Is("Spell Flux does not hurt Ryze", Blows(from, _hero), 0); }
        // "every second [...]. Lasts 12 seconds": at once, then after each second, and nothing more as it ends.
        Scene("Soraka"); Learn(1, 5); _hero.Health = 100; Cast(1, _hero);
        { var (heals, was) = (0, _hero.Health); for (var i = 0; i < 300; i++) { Wait(.05f); if (_hero.Health - was > 15) heals++; was = _hero.Health; } Is("Astral Blessing heals 13 times", heals, 13); }
        AreasOfTheClient();
        // The knock back of Buster Shot, on open ground.
        for (var rank = 1; rank <= 3; rank++)
        { Scene("Tristana"); Learn(3, rank); _hero.Position = _world.Nearest(new(5500, 5500)); _enemy.Position = _hero.Position + new Vector2(140, 140); Wait(.2f); var stood = _enemy.Position; Cast(3); Wait(2.5f); Is($"Buster Shot of rank {rank} throws the enemy", Vector2.Distance(stood, _enemy.Position), 400 + 200 * rank); }

        foreach (var (from, name, stays) in new[] { ("DAMAGESOURCE_ATTACK", "an attack", false), ("DAMAGESOURCE_SPELL", "a spell", false), ("DAMAGESOURCE_PERIODIC", "a poison", true) })
        { Scene("Teemo"); _fighter.AddForever("FlatDodgeMod", -_fighter.Dodge); Learn(1); Cast(1, _hero); Wait(1); Hit(_enemy, _hero, 5, from: from); Wait(.3f); check($"Move Quick {(stays ? "goes on" : "ends")} when {name} hurts Teemo", Has(_hero, "MoveQuick") == stays, ""); }

        Scene("Sion"); Learn(2); Cast(2, _hero); Wait(1); { var most = _hero.MaxHealth; Kill(_hero, _enemy); Wait(.5f); Is("a kill with Enrage gives health for good", _hero.MaxHealth - most, 3); }
        foreach (var state in new[] { "Stun", "Silence" })
        {
            Scene("Ryze"); Learn(0, 1); var from = _seen.Hits.Count; Cast(0); Wait(.1f); _world.Spells.GiveBuff(_hero, _enemy, state, 1); var casting = _world.Spells.IsCasting(_hero); Wait(.8f);
            check($"{state} in the gesture of a spell does not end it", casting && Dealt(_hero, _enemy, from) > 0 && _fighter.Slots[0].ReadyAt > _world.Time, $"{Dealt(_hero, _enemy, from):0} of damage");
            Scene("Yeti"); Learn(3, 1); from = _seen.Hits.Count; Cast(3); Wait(.1f); _world.Spells.GiveBuff(_hero, _enemy, state, 1); Wait(.7f); var holds = _world.Spells.IsChanneling(_hero);
            check($"{state} in the gesture of a channel: {(state == "Stun" ? "it ends as it begins" : "it goes on")}", holds == (state == "Silence") && _fighter.Slots[3].ReadyAt > _world.Time, $"channeling {holds}");
        }
        Scene("Chronokeeper", enemy: "Ryze"); { Learn(3, 3); Cast(3, _hero); Wait(.6f); Hit(_enemy, _hero, 1e6f); Wait(1.5f); var least = _hero.Health; Hit(_enemy, _hero, 100); Wait(.1f); var lives = !_hero.IsDead; Wait(2);
            check("the body under Chrono Shift does not die of the blows that follow", lives && least >= 1 && !_hero.IsDead && _hero.Health > 900, $"{least:0.#} of health, then {_hero.Health:0}"); }
        Scene("Wolfman", apart: 900); { Hit(_friend, _enemy, 7000, from: "DAMAGESOURCE_SPELL"); Learn(2, 1); Wait(3); Is("Blood Scent of the first level, in %", _fighter["PercentMovementSpeedMod"] * 100, 20); Learn(2, 4);
            Is("levels learned while Blood Scent is on, in %", _fighter["PercentMovementSpeedMod"] * 100, 40); }
        Scene("Sion"); { var bare = _fighter["FlatPhysicalDamageMod"]; Learn(2, 1); Cast(2, _hero); Wait(.6f); Is("Enrage of the first level", _fighter["FlatPhysicalDamageMod"] - bare, 25); Learn(2, 4);
            Is("levels learned while Enrage is on", _fighter["FlatPhysicalDamageMod"] - bare, 65); Cast(2, _hero); Wait(1.5f); Is("Enrage turned off takes all of it back", _fighter["FlatPhysicalDamageMod"] - bare, 0); }
        Scene("Sion"); Learn(3, 3); Cast(3, _hero); Wait(.6f);
        foreach (var unit in new[] { _hero, _friend }) { Of(unit).AddForever("FlatHPRegenMod", -Of(unit).HealthRegen); unit.Health = 100; }
        { var from = _seen.Hits.Count; _world.AttackWithHero(_hero, _enemy); WaitFor(() => _seen.Hits.Count > from, 4); Wait(.05f); var hit = Last(from, _enemy); Is("Cannibalism heals Sion for all of a blow", _hero.Health - 100, hit); Is("and his friends for half", _friend.Health - 100, hit / 2); }

        Scene("Wolfman", apart: 100); _fighter.AddForever("FlatHPRegenMod", -_fighter.HealthRegen); _hero.Health = 300; _world.AttackWithHero(_hero, _enemy);
        for (var i = 1; i <= 5; i++) { var (health, from) = (_hero.Health, _seen.Hits.Count); WaitFor(() => Blows(from, _enemy) > 0, 3); Wait(.05f); Is($"attack {i} in a row heals Warwick, four times 16 at most", _hero.Health - health, 16 * Math.Min(i, 4)); }
        Scene("Wolfman", apart: 100); Learn(3, 3); { var from = _seen.Hits.Count; Cast(3); Wait(3.5f); _world.StopHero(_hero); Is("Infinite Duress strikes six times", _seen.Hits.Skip(from).Take(6).Count(h => h.Target == _enemy), 6); }

        // Its file gives no health: the client then takes 100, and 10 a level.
        {
            Scene("Teemo", apart: 550); Learn(3, 3); Cast(3, _hero); Wait(1);
            var trap = _world.Units.FirstOrDefault(u => u.Character == "BantamTrap"); Is("Teemo's mushroom: health", trap?.Health ?? 0, 110);
            if (trap is not null)
            {
                _world.Hurt(_enemy, trap, 100, HitResult.Normal); Wait(.3f); check("the mushroom stands after 100 damage", !trap.IsDead, $"{trap.Health:0} left");
                _world.Hurt(_enemy, trap, 11, HitResult.Normal); Wait(.3f); check("and dies after 111", trap.IsDead, "");
            }
        }

        // CantCancelWhileChanneling, in the beta's file of the spell. Seen on a film of September 2009: a yellow message refuses the order.
        foreach (var (name, order, tries) in new (string, string, Action)[] {
            ("Wolfman", "to walk", () => _world.MoveHero(_hero, _hero.Position + new Vector2(0, 400))), ("Wolfman", "to stop", () => _world.StopHero(_hero)),
            ("Wolfman", "to cast", () => Cast(1, _hero)), ("Yeti", "to walk", () => _world.MoveHero(_hero, _hero.Position + new Vector2(0, 400))) })
        {
            Scene(name, apart: 100); Learn(1); Learn(3, 3); var from = _seen.Hits.Count; Cast(3); Wait(1); tries(); Wait(4); var count = Blows(from, _enemy);
            if (name == "Wolfman") check($"Infinite Duress goes on when Warwick is told {order}", count >= 6, $"{count} blows");
            else check("but Nunu can leave Absolute Zero", Last(from, _enemy) is > 0 and < 900, $"{Last(from, _enemy):0} of 1000");
        }
        {
            Scene("FiddleSticks", apart: 400); Learn(3, 3); var from = _seen.Hits.Count; Cast(3); Wait(.5f); _world.MoveHero(_hero, _hero.Position + new Vector2(0, 400)); Wait(3);
            check("Crowstorm still lands when Fiddlesticks is told to walk", Blows(from, _enemy) > 0, $"{Blows(from, _enemy)} blows");
        }

        for (var rank = 1; rank <= 5; rank++)
        {
            Scene("SadMummy"); Learn(2, rank); var count = 0;
            while (count < 20) { var from = _seen.Hits.Count; Cast(2); Wait(.7f); if (Blows(from, _enemy) > 0) break; Hit(_enemy, _hero, 5, "PHYSICAL_DAMAGE"); count++; }
            Is($"Tantrum of rank {rank} is ready after so many blows", count, 15 - 2 * rank);
        }

        // Sivir, Twitch: what an attack does to those behind the first one is a spell, without the effects of items on hit (scripts of September).
        foreach (var name in new[] { "Sivir", "Twitch" })
        {
            Scene(name); _fighter.AddForever("PercentLifeStealMod", 1); _fighter.AddForever("FlatHPRegenMod", -_fighter.HealthRegen); var beside = Beside(); var slot = name == "Sivir" ? 1 : 3;
            Learn(slot, name == "Sivir" ? 5 : 3); Cast(slot, _hero); Wait(.6f); _hero.Health = 300; var from = _seen.Hits.Count; _world.AttackWithHero(_hero, _enemy); WaitFor(() => Blows(from, _enemy) > 0, 4); _world.StopHero(_hero); Wait(.5f);
            check($"{name} steals life from the first one hit only", Blows(from, beside) > 0 && Near(_hero.Health - 300, Last(from, _enemy)), $"{_hero.Health - 300:0} of {Last(from, _enemy):0} and {Last(from, beside):0}");
        }
    }

    private void Hide() { Cast(0, _hero); WaitFor(() => _fighter.Is("Stealthed"), 8); }

    private Unit Beside() { var other = _world.AddHero(Team.Chaos, "Annie"); Wait(.3f); Bare(other); other.Position = _enemy.Position + new Vector2(150, 0); return other; }
}
