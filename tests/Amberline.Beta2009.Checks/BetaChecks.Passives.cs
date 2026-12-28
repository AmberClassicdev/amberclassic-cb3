using System.Numerics;
using Amberline.Beta2009;

/// <summary>What the champions from Ryze to Nunu do without being asked. The numbers are those of game_character_passiveDescription_* in the beta's own texts.</summary>
internal sealed partial class BetaChecks
{
    private void PassivesOfRyzeToNunu()
    {
        // "[text not copied]": as often as he goes under, and not a point is left afterwards.
        foreach (var (level, power) in new[] { (1, 40), (10, 80), (18, 120) })
        {
            Scene("Ryze", level); _fighter.AddForever("FlatHPRegenMod", -_fighter.HealthRegen); var bare = _fighter.AbilityPower; var seen = new List<float>();
            for (var i = 0; i < 3; i++) foreach (var part in new[] { .39f, .6f }) { _hero.Health = _hero.MaxHealth * part; Hit(_enemy, _hero, 1); Wait(.8f); seen.Add(_fighter.AbilityPower - bare); }
            check($"Desperate Power at level {level}: {power} of power under 40 %, none above, three times", seen.Chunk(2).All(s => Near(s[0], power) && MathF.Abs(s[1]) < .1f), string.Join(' ', seen.Select(s => $"{s:0}")));
        }

        // "[text not copied]": renewed by each attack, never added.
        foreach (var (level, less) in new[] { (1, 20), (10, 30), (18, 40) })
        {
            Scene("SadMummy", level); _world.AttackWithHero(_hero, _enemy); Wait(6); Is($"Cursed Touch at level {level}, after several attacks", -Of(_enemy).MagicResist, less);
            _world.StopHero(_hero, true); Wait(5.3f); Is("and nothing 5 s after the last", Of(_enemy).MagicResist, 0);
        }

        // "[text not copied]": attacks only, and before his armor.
        foreach (var (level, most) in new[] { (1, 30f), (10, 40f), (18, 50f) })
        {
            Scene("Sion", level); _fighter.AddForever("FlatArmorMod", -_hero.Armor); _fighter.AddForever("FlatSpellBlockMod", -_fighter.MagicResist); Of(_enemy).AddForever("FlatCritChanceMod", -Of(_enemy).CritChance); Wait(.3f);
            float[] Taken(string from) => [.. Enumerable.Range(0, 600).Select(_ => { _hero.Health = _hero.MaxHealth; var at = _seen.Hits.Count; Hit(_enemy, _hero, 100, "PHYSICAL_DAMAGE", from); return Dealt(_enemy, _hero, at); })];
            var (blows, spells) = (Taken("DAMAGESOURCE_ATTACK"), Taken("DAMAGESOURCE_SPELL")); var held = blows.Count(d => Near(d, 100 - most));
            check($"Feel No Pain at level {level}: {most} less on a fifth of the attacks", held is > 80 and < 160 && blows.All(d => Near(d, 100) || Near(d, 100 - most)), $"{held} of 600");
            check("and never on a spell", spells.All(d => Near(d, 100)), "");
        }

        // "[text not copied]".
        foreach (var (level, chance) in new[] { (1, 10), (6, 15), (11, 20), (16, 25) })
        {
            Scene("Sivir", level); var still = _fighter.Dodge; _world.MoveHero(_hero, _hero.Position - new Vector2(900, 0)); Wait(1); var walking = _fighter.Dodge; _world.StopHero(_hero, true); Wait(.8f);
            check($"Fleet of Foot at level {level}: {chance} % while she walks", still == 0 && Near(walking * 100, chance) && _fighter.Dodge == 0, $"{still * 100:0} {walking * 100:0} {_fighter.Dodge * 100:0} %");
        }

        // "[text not copied]".
        {
            Scene("Soraka"); var resist = new List<float>();
            foreach (var away in new[] { 3000, 300, 3000 }) { _friend.Position = _hero.Position + new Vector2(0, away); Wait(4); resist.Add(Of(_friend).MagicResist); }
            Is("Consecration gives 16 to a friend nearby", resist[1] - resist[0], 16); Is("and takes it back when he leaves", resist[2] - resist[0], 0);
        }

        // "[text not copied]": a friend on it gains Teemo's speed over 2500, 12 % for 300. The effect outlives his last step on it by 2.1 s.
        foreach (var (level, lasts) in new[] { (1, 6), (18, 16) })
        {
            Scene("Teemo", level); var start = _hero.Position; _friend.Position = start + new Vector2(0, 3000); Wait(3); var walks = _friend.Speed;
            _world.MoveHero(_hero, start - new Vector2(1500, 0)); Wait(4); var part = _hero.Speed / 2500;
            var trail = _world.Units.Last(u => u.Character == "TestCube"); _friend.Position = trail.Position; var from = _world.Time; Wait(.5f); var gain = _friend.Speed / walks - 1;
            WaitFor(() => _friend.Speed < walks + 1, 25); var until = _world.Time - from;
            check($"Trailblazer at level {level}: a friend goes {part * 100:0} % faster", Near(gain * 100, part * 100, .02f), $"{gain * 100:0.0} %");
            check($"and the trail is gone after {lasts} s", until > lasts - 1.2f && until < lasts + 2.4f, $"{until:0.0} s with what is left of the haste");
        }

        // "[text not copied]": 2/4/6/8 for each attack, as the texts of the spell say.
        foreach (var (level, each) in new[] { (1, 2), (6, 4), (11, 6), (16, 8) })
        {
            Scene("Twitch", level); _world.AttackWithHero(_hero, _enemy); Wait(14);
            _world.StopHero(_hero, true); Wait(.4f); Is("Deadly Venom goes up to six", Of(_enemy).CountBuffs("DeadlyVenom"), 6);
            var from = _seen.Hits.Count; Wait(12); var ticks = _seen.Hits.Skip(from).Where(h => h.Target == _enemy).ToList();
            check($"six venoms of level {level}: {each * 6} a second, for 8 s", ticks.Count is 7 or 8 && ticks.All(t => Near(t.Damage, each * 6)), string.Join(' ', ticks.Select(t => $"{t.Damage:0}")));
        }

        // "[text not copied]".
        {
            Scene("Voidwalker"); _fighter.AddForever("FlatSpellBlockMod", -_fighter.MagicResist); _fighter.AddForever("FlatArmorMod", -_hero.Armor); Wait(.3f); var delay = _hero.AttackDelay;
            foreach (var (type, taken, faster) in new[] { ("PHYSICAL_DAMAGE", 200, 0), ("MAGIC_DAMAGE", 170, 30) })
            {
                var from = _seen.Hits.Count; Hit(_enemy, _hero, 200, type, "DAMAGESOURCE_SPELL"); Wait(.6f);
                Is($"Void Stone: what is left of 200, {type}", Dealt(_enemy, _hero, from), taken); Is("and what it gives, in % of attack speed", (delay / _hero.AttackDelay - 1) * 100, faster);
            }
            Wait(5); Is("for 5 s", (delay / _hero.AttackDelay - 1) * 100, 0);
        }

        // "[text not copied]": whatever the spell and its rank, one only, and he pays again for the next.
        for (var slot = 1; slot < 4; slot++)
        {
            Scene("Yeti", apart: 100); for (var s = 1; s < 4; s++) Learn(s, s == 3 ? 3 : 5); var from = _seen.Hits.Count;
            _world.AttackWithHero(_hero, _enemy); WaitFor(() => Has(_hero, "Visionary"), 30); var blows = Blows(from, _enemy); _world.StopHero(_hero, true); Wait(.5f); _fighter.AddForever("FlatMPRegenMod", -_fighter.ManaRegen); _fighter.Mana = 400;
            Cast(slot, slot == 1 ? _friend : _enemy); Wait(.7f);
            check($"Visionary: {"QWER"[slot]} is free after 8 attacks", blows == 8 && Near(_fighter.Mana, 400) && _fighter.Slots[slot].ReadyAt > _world.Time && !Has(_hero, "Visionary"), $"{blows} attacks, {400 - _fighter.Mana:0} of mana");
            if (slot == 3) continue;
            Wait(1); Cast(3 - slot, slot == 2 ? _friend : _enemy); Wait(.7f); check("and the next one is not", _fighter.Mana < 399, $"{400 - _fighter.Mana:0} of mana");
        }
    }
}
