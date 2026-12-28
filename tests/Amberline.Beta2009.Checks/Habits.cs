using System.Numerics;
using Amberline.Beta2009;

/// <summary>Every spell of every champion the way people play: orders during the gesture of a spell, keys pressed again and again, no cooldowns, levels gained at once.</summary>
internal sealed partial class BetaChecks
{
    private static readonly Vector2 Away = Vector2.Normalize(new Vector2(-1, 1));

    /// <summary>Someone the spell can be cast at, or nobody.</summary>
    private Unit? SomeoneFor(Spell spell) => new[] { _enemy, _friend, _hero }.FirstOrDefault(u => _world.Spells.Suits(spell, _hero, u));

    private void Refresh() { foreach (var u in new[] { _hero, _friend, _enemy }) { u.Health = u.MaxHealth; Of(u).Mana = Of(u).MaxMana; } }

    /// <summary>The gesture of a spell has begun, or this spell has none, waits for something or found no target.</summary>
    private bool Begins(int slot)
    {
        if (_fighter.Slots[slot].Spell is not { } spell || SomeoneFor(spell) is not { } at) return false;
        _world.Spells.Request(_hero, slot, at.Position, at.Position, at.Id);
        return _world.Spells.IsCasting(_hero);
    }

    public void Habits()
    {
        foreach (var champion in Catalog.Champions.Select(c => c.Skin))
        {
            for (var slot = 0; slot < 4; slot++)
            {
                Scene(champion, enemy: champion == "Annie" ? "Ryze" : "Annie");
                for (var s = 0; s < 4; s++) Learn(s);
                _world.Spells.ConditionsMet = true; _world.HeroesActAlone = false; Wait(.6f);
                // Gate holds the one who casts it for its second, and Bandage Toss pulls Amumu to its target.
                if (_fighter.Slots[slot].Spell is not { ChannelTime: 0, Name: not ("Gate" or "BandageToss") } spell) continue;
                var name = $"{champion} {spell.Name}";

                // The click comes while the arm is still up.
                var from = _hero.Position;
                if (!Begins(slot)) continue;
                Wait(.07f); _world.MoveHero(_hero, from + Away * 900); Wait(3.5f);
                var walked = Vector2.Dot(_hero.Position - from, Away);
                check($"{name}: a click during the gesture is not lost", walked > 250, $"{walked:0} walked");

                // On its way somewhere, it stops for the spell and goes on. Who leaps does not go back.
                _world.Spells.SetNoCooldowns(_hero, true); Refresh();
                _world.StopHero(_hero); _hero.Position = from; _world.MoveHero(_hero, from + Away * 900); Wait(.2f);
                var at = _hero.Position; var moves = _seen.Moves.Count;
                if (Begins(slot))
                {
                    Wait(.05f); var stopped = _hero.Path.Count == 0;
                    // Anivia has to go around her own wall.
                    Wait(spell.Name == "Crystallize" ? 5 : 3); walked = Vector2.Distance(_hero.Position, from + Away * 900);
                    var leaps = champion is "Armsmaster" && slot == 0 || champion is "MasterYi" && slot == 0 || champion is "Tristana" && slot == 1 || champion is "Voidwalker" && slot == 3;
                    if (!leaps) check($"{name}: walks on after the spell", stopped && walked < 300, $"stopped {stopped}, {walked:0} from the place");
                }

                // It attacks someone, though another enemy stands nearer.
                _world.StopHero(_hero); (_hero.Position, _enemy.Position) = (from, from + new Vector2(Math.Min(_hero.AttackRange, 300), 0)); Refresh(); Wait(.5f);
                _world.AttackWithHero(_hero, _enemy); Wait(1.2f);
                if (_hero.Target == _enemy && Begins(slot) && SomeoneFor(spell) is not null)
                {
                    Wait(.1f); check($"{name}: the attack goes on after the spell", _hero.Target == _enemy, $"{_hero.Target?.Character}");
                }
            }
            Hammer(champion);
            Steady(champion);
        }
    }

    /// <summary>
    /// The client starts the effect of a buff from its beginning at BuffReplace, and at BuffRemove then BuffAdd: what a script gives again and again must
    /// not come that way, or the effect blinks. The buff of the drain of FiddleSticks has no effect, and ends at each of its beats.
    /// </summary>
    private void Steady(string champion)
    {
        Scene(champion, enemy: champion == "Annie" ? "Ryze" : "Annie");
        foreach (var slot in new[] { 0, 1, 2, 3 }) Learn(slot);
        _world.Spells.ConditionsMet = true; _world.HeroesActAlone = false; Wait(6);
        var gone = new Dictionary<(Unit, byte, uint), float>(); var again = new Dictionary<uint, int>(); var restarts = 0;
        _seen.Told = (about, packet) =>
        {
            var bytes = packet.ToArray();
            if ((PacketId)bytes[0] == PacketId.BuffReplace) restarts++;
            if (about.Kind != UnitKind.Hero || (PacketId)bytes[0] is not (PacketId.BuffRemove or PacketId.BuffAdd)) return;
            var isAdded = (PacketId)bytes[0] == PacketId.BuffAdd;
            var hash = BitConverter.ToUInt32(bytes, isAdded ? 11 : 9);
            if (!isAdded) gone[(about, bytes[8], hash)] = _world.Time;
            else if (gone.TryGetValue((about, bytes[8], hash), out var at) && _world.Time - at < .05f && hash != SpellLibrary.Hash("GlobalDrain")) again[hash] = again.GetValueOrDefault(hash) + 1;
        };
        foreach (var slot in new[] { 0, 1, 2, 3 })
        {
            Refresh();
            if (_fighter.Slots[slot].Spell is { } spell && SomeoneFor(spell) is { } at) _world.Spells.Request(_hero, slot, at.Position, at.Position, at.Id);
            Wait(5);
        }
        _seen.Told = null;
        check($"{champion}: no effect of a buff starts again and again", restarts == 0 && again.Values.All(n => n < 3), $"{restarts} restarts, {string.Join(' ', again.Select(a => $"{a.Key:x8} x{a.Value}"))}");
    }

    /// <summary>Teemo leaves his mushrooms, and Singed his trail until he stops it. All keys, one after the other without a pause, with no cooldowns. Once all has worn off the champion must be what it was.</summary>
    private void Hammer(string champion)
    {
        Scene(champion, level: 1, enemy: champion == "Annie" ? "Ryze" : "Annie");
        _world.Spells.RaiseTo(_hero, 18); _world.Spells.SetNoCooldowns(_hero, true);
        foreach (var slot in new[] { 0, 1, 2, 3 }) Learn(slot);
        _world.HeroesActAlone = false; Wait(6);
        var (hero, enemy, buffs, others) = (State(_hero), State(_enemy), Lasting(_hero), _world.Units.Count);
        var random = new Random(7);
        for (var i = 0; i < 150; i++)
        {
            var slot = random.Next(4);
            Refresh(); if (_enemy.IsDead) _world.Raise(_enemy); if (_hero.IsDead) _world.Raise(_hero);
            if (_fighter.Slots[slot].Spell is { } spell && SomeoneFor(spell) is { } at) _world.Spells.Request(_hero, slot, at.Position, at.Position, at.Id);
            Wait(.1f);
            if (random.Next(6) == 0) _world.MoveHero(_hero, _hero.Position + Away * 100);
        }
        _world.StopHero(_hero); Refresh(); Wait(65); Refresh(); Wait(1);
        // Alpha Strike leaves Master Yi attacking, and Double Strike may be ready for his next blow.
        var after = champion == "MasterYi" ? State(_hero).Replace("attack 41", "attack ") : State(_hero);
        check($"{champion}: the same as before once all has worn off", after == hero || champion is "Sivir" or "Teemo" or "Bowmaster" or "Voidwalker", $"\n   {hero}\n   {State(_hero)}");
        check($"{champion}: its enemy is the same as before", State(_enemy) == enemy, $"\n   {enemy}\n   {State(_enemy)}");
        check($"{champion}: no buff stays", Lasting(_hero) == buffs, $"\n   {buffs}\n   {Lasting(_hero)}");
        check($"{champion}: no helper stays on the map", _world.Units.Count <= others || champion is "Teemo" or "ChemicalMan", $"{others}, then {_world.Units.Count}: {string.Join(' ', _world.Units.Skip(others).Select(u => u.Character))}");
    }

    /// <summary>Spells that stay on until the key is pressed again, charges that wait for their spell, and Focus of Ashe, which grows as long as she does not attack.</summary>
    private static readonly string[] Own = ["Ricochet", "MoveQuick", "AuraofDespair", "BurningAgony", "FrostShot", "PoisonTrail", "Defile", "ToxicShot", "Pyromania", "Pyromania_particle", "Bloodlust", "CounterStrikeCanCast", "MaliceandSpiteCanCast", "PoisonTrailTarget", "RebirthReady", "RebirthCooldown", "GlacialStorm", "Radiance", "ForcePulseCanCast"];
    private string State(Unit u)
    {
        var f = Of(u);
        var marks = new[] { "Stealthed", "Ghosted", "NoRender", "Silenced", "Stunned", "Feared", "Taunted", "Rooted", "Netted", "Pacified", "MagicImmune", "Invulnerable" }.Where(m => f.Is(m));
        return $"armor {u.Armor:0.0} resist {f.MagicResist:0.0} attack {u.AttackDamage:0} power {f.AbilityPower:0} speed {u.Speed:0} haste {f.AttackHaste:0.00} range {u.AttackRange:0} size {f.Size:0.00} health {u.MaxHealth:0} mana {f.MaxMana:0} crit {f.CritChance:0.00} dodge {f.Dodge:0.00} can {f.CanMove} {f.CanAttack} {f.CanCast} {f.Targetable} {string.Join(' ', marks)} attack {f.AttackSlot} sealed {string.Join("", f.Slots.Where(s => s.Value.Sealed).Select(s => s.Key))}";
    }
    private string Lasting(Unit u) => string.Join(' ', Of(u).Buffs.Where(b => !b.Removed).Select(b => b.Name).Except(Own).Order());
}
