using System.Numerics;
using Amberline.Beta2009;

/// <summary>What the patch notes around the beta say of spells: each line names what was so in the beta.</summary>
internal sealed partial class BetaChecks
{
    public void PatchNotes()
    {
        Scene("CardMaster", apart: 500); Learn(0, 5); var from = _seen.Hits.Count; Cast(0); Wait(3);
        Is("Twisted Fate: Wild Cards do 260 at rank 5", _seen.Hits.Skip(from).Where(h => h.Target == _enemy).Select(h => h.Damage).FirstOrDefault(), 260);

        foreach (var (apart, stun) in new[] { (100, .5f), (325, 1.25f), (640, 2.46f) })
        {
            Scene("GemKnight", apart: apart); Learn(2); Cast(2); WaitFor(() => Of(_enemy).Buffs.Exists(b => b.Type == "BUFF_Stun"), 3);
            var held = Of(_enemy).Buffs.Find(b => b.Type == "BUFF_Stun") is { } b ? b.EndsAt - b.StartedAt : 0;
            check($"Taric: Dazzle from {apart} away stuns for {stun} s", Math.Abs(held - stun) < .06f, $"{held:0.00}");
        }

        var bonus = new float[2];
        foreach (var chance in new[] { 0, 1 })
        {
            Scene("Armsmaster", apart: 100); Learn(0, 5); _fighter.AddForever("FlatCritChanceMod", chance); Cast(0); Wait(3.5f); from = _seen.Hits.Count;
            _world.AttackWithHero(_hero, _enemy); WaitFor(() => _seen.Hits.Count >= from + 2, 3);
            bonus[chance] = _seen.Hits.Skip(from).Take(2).Max(h => h.Damage);
        }
        check("Jax: the bonus of Empower is critical with the attack", bonus[0] > 20 && Math.Abs(bonus[1] / bonus[0] - 2) < .05f, $"{bonus[0]:0.0}, {bonus[1]:0.0} of {string.Join(" ", _seen.Hits.Skip(from).Select(h => $"{h.Damage:0.0}"))}; {string.Join(" ", _fighter.Buffs.Select(b => b.Name))}");

        Scene("DarkChampion"); Learn(0, 5); Learn(3, 3); Cast(3, _hero); Wait(.5f);
        var lusts = _fighter.CountBuffs("Bloodlust");
        check("Tryndamere: the Bloodlusts of Undying Rage give 7 % each", lusts > 0 && Math.Abs(_fighter["PercentAttackSpeedMod"] - lusts * .07f) < .001f, $"{lusts} give {_fighter["PercentAttackSpeedMod"]:0.000}");

        Scene("Cryophoenix"); Hit(_enemy, _hero, 1e6f, "TRUE_DAMAGE"); Wait(1); var egg = !_hero.IsDead && _fighter.CountBuffs("Rebirth") > 0; Hit(_enemy, _hero, 1e6f, "TRUE_DAMAGE"); Wait(.2f);
        check("Anivia: Rebirth is ready again when she died as an egg", egg && _hero.IsDead && _fighter.CountBuffs("RebirthReady") == 1 && _fighter.CountBuffs("RebirthCooldown") == 0, $"egg {egg}, {string.Join(" ", _fighter.Buffs.Select(b => b.Name))}");
        Scene("Cryophoenix"); Hit(_enemy, _hero, 1e6f, "TRUE_DAMAGE"); Wait(7);
        check("Anivia: Rebirth rests when it worked", !_hero.IsDead && _fighter.CountBuffs("RebirthReady") == 0 && _fighter.CountBuffs("RebirthCooldown") == 1, string.Join(" ", _fighter.Buffs.Select(b => b.Name)));

        foreach (var hidden in new[] { false, true })
        {
            Scene("Bowmaster", apart: 600); Learn(3, 3); if (hidden) Of(_enemy).SetState("Stealthed", true); Wait(.5f); if (hidden) Of(_enemy).SetState("Stealthed", true); from = _seen.Hits.Count; CastAt(3, _enemy.Position); Wait(2);
            check($"Ashe: her arrow {(hidden ? "goes through an invisible champion" : "hits a visible one")}", _seen.Hits.Skip(from).Any(h => h.Target == _enemy) != hidden, $"hidden {_world.Spells.IsHidden(_enemy)}, seen {_enemy.IsSeenBy(_hero.Team)}");
        }

        Scene("Annie"); _fighter.AddForever("FlatDodgeMod", 1); Wait(.3f);
        var turret = _world.Units.First(u => u.Kind == UnitKind.Turret && u.Team == _enemy.Team); var before = _hero.Health; Hit(turret, _hero, 50, "PHYSICAL_DAMAGE");
        check("The shot of a turret can be dodged", _hero.Health >= before, $"{before - _hero.Health:0} damage");

        foreach (var state in new[] { "Silenced", "Stunned" })
        {
            Scene("Lich"); Learn(3, 3); Cast(3, _hero); Wait(1); var before2 = _world.Spells.IsCasting(_hero); _fighter.SetState(state, true); Wait(.2f);
            check($"Karthus: Requiem {(state == "Silenced" ? "goes on under a silence" : "ends with a stun")}", before2 && _world.Spells.IsCasting(_hero) == (state == "Silenced"), "");
        }

        Scene("Lich"); Learn(3, 3); Cast(3, _hero); Wait(1); _world.MoveHero(_hero, _hero.Position + new Vector2(300, 0)); Wait(.2f);
        check("Karthus: another order does not end Requiem", _world.Spells.IsCasting(_hero) && _hero.Path.Count == 0, "");

        foreach (var away in new[] { 50, 400 })
        {
            Scene("Annie", apart: 600); Learn(0); from = _seen.Hits.Count; var mana = _fighter.Mana; Cast(0); _world.Update(); _enemy.Position += new Vector2(away, 0); Wait(1.5f);
            check($"Annie: Disintegrate {(away == 50 ? "leaves for one who is a little too far" : "does not leave, and costs nothing, when its target got away")}",
                _seen.Hits.Skip(from).Any(h => h.Target == _enemy) == (away == 50) && _fighter.Mana < mana == (away == 50), $"mana {mana:0} then {_fighter.Mana:0}");
        }

        Scene("Annie", apart: 800); Learn(0); from = _seen.Hits.Count; Cast(0); Wait(.1f); Of(_enemy).SetState("Stealthed", true); Wait(3);
        check("Annie: gives up walking to one who becomes invisible, and cannot choose them", _seen.Hits.Skip(from).All(h => h.Target != _enemy), $"seen {_enemy.IsSeenBy(_hero.Team)}, {Vector2.Distance(_hero.Position, _enemy.Position):0} away");
        Of(_enemy).SetState("Stealthed", false); Wait(.5f); Cast(0); Wait(4);
        check("Annie: walks to one she sees, then casts", _seen.Hits.Skip(from).Any(h => h.Target == _enemy), "");

        Scene("Pirate", apart: 600); Learn(3, 3); var at = _enemy.Position; CastAt(3, at); Wait(9.5f);
        var balls = _seen.Hits.Count(h => h.Target == _enemy);
        check("Gangplank: some balls of Cannon Barrage fall on one who stands in the middle", balls is > 0 and < 32, $"{balls} of 32");
    }
}
