using System.Globalization;
using System.Numerics;
using Amberline.Beta2009;

/// <summary>
/// Writes down what each attack, passive and spell of a champion really does in the rules: damage, how long and how strong every effect is, on the
/// enemy it is aimed at, on another one beside it, on the champion and on a friend. The enemies have no armor and no resistance, so the numbers can be
/// read next to those of the beta's texts. First rank without ability power, then last rank with 100; with "ranks", every rank with both.
/// </summary>
internal static class Measures
{
    private const float Step = 1 / 30f, Long = 14;
    private static readonly string[] OnMinion = ["Consume"], OnFriendlyMinion = ["RaiseMorale"], OnFriend = ["BlackShield", "DivineBlessing", "AstralBlessing", "Infuse", "Imbue", "BloodBoil", "ChronoShift"];

    public static void Run(ClientData data, Func<float, (World World, Recorder Seen)> newGame, string name, bool everyRank = false)
    {
        Console.WriteLine($"=== {name}");
        Attack(newGame, name, everyRank ? Enumerable.Range(1, 18) : [1, 18]);
        for (var slot = 0; slot < 4; slot++)
        {
            if (everyRank)
                for (var rank = 1; rank <= (slot == 3 ? 3 : 5); rank++) { Cast(data, newGame, name, slot, rank, 0); Cast(data, newGame, name, slot, rank, 100); }
            else
            {
                Cast(data, newGame, name, slot, 1, 0);
                Cast(data, newGame, name, slot, slot == 3 ? 3 : 5, 100);
                Fight(newGame, name, slot);
            }
        }
    }

    private sealed class Watch(World world, Unit unit, string who)
    {
        private readonly Dictionary<string, (float First, float Worst, float Seconds)> _seen = [];
        public float Healed { get; private set; }
        private float _health = unit.Health;
        private readonly Dictionary<string, float> _start = Read(world, unit);

        private static Dictionary<string, float> Read(World world, Unit unit)
        {
            var f = world.Spells.Of(unit);
            var values = new Dictionary<string, float>
            {
                ["speed %"] = unit.Speed, ["attack speed %"] = f.AttackHaste, ["attack damage"] = unit.AttackDamage, ["armor"] = unit.Armor, ["magic resist"] = f.MagicResist, ["ability power"] = f.AbilityPower,
                ["max health"] = unit.MaxHealth, ["max mana"] = f.MaxMana, ["crit chance"] = f.CritChance * 100, ["crit damage"] = f.CritDamage * 100, ["dodge"] = f.Dodge * 100, ["life steal"] = f["PercentLifeStealMod"] * 100,
                ["miss chance"] = f["FlatMissChanceMod"] * 100, ["health regen"] = f.HealthRegen, ["range"] = unit.AttackRange, ["magic reduction"] = f["PercentMagicReduction"] * 100, ["physical reduction"] = f["PercentPhysicalReduction"] * 100,
                ["cannot move"] = f.CanMove ? 0 : 1, ["cannot attack"] = f.CanAttack ? 0 : 1, ["cannot cast"] = f.CanCast ? 0 : 1, ["led"] = f.IsLed ? 1 : 0, ["hidden"] = f.Is("Stealthed") ? 1 : 0, ["untouchable"] = f.Is("Invulnerable") || !f.Targetable ? 1 : 0,
            };
            return values;
        }

        public void Look()
        {
            foreach (var (name, now) in Read(world, unit))
            {
                var before = _start[name];
                var change = name.EndsWith('%') ? before == 0 ? 0 : (now / before - 1) * 100 : now - before;
                if (Math.Abs(change) < (name is "health regen" ? .2f : .4f) && !name.StartsWith("cannot", StringComparison.Ordinal) || change == 0) continue;
                var (first, worst, seconds) = _seen.GetValueOrDefault(name, (change, change, 0));
                _seen[name] = (first, Math.Abs(change) > Math.Abs(worst) ? change : worst, seconds + Step);
            }
            if (!unit.IsDead && unit.Health > _health + 1.5f) Healed += unit.Health - _health;
            _health = unit.Health;
        }

        public string Say()
        {
            var parts = _seen.Select(s => s.Key is "led" or "hidden" or "untouchable" || s.Key.StartsWith("cannot", StringComparison.Ordinal) ? $"{s.Key} {N(s.Value.Seconds)} s"
                : $"{s.Key} {(s.Value.Worst > 0 ? "+" : "")}{N(s.Value.Worst)}{(Math.Abs(s.Value.First - s.Value.Worst) > .5f ? $" (first {N(s.Value.First)})" : "")} for {N(s.Value.Seconds)} s").ToList();
            if (Healed > 0) parts.Add($"healed {N(Healed)}");
            return parts.Count == 0 ? "" : $" | {who}: {string.Join(", ", parts)}";
        }
    }

    private static string N(float value) => Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);

    private static (World, Recorder, Unit Hero, Unit Friend, Unit Enemy, Unit Other) Stage(Func<float, (World World, Recorder Seen)> newGame, string name, bool minions, int level, string against = "Annie")
    {
        var (world, seen) = newGame(minions ? 1 : 1e9f);
        var hero = world.AddHero(Team.Order, name);
        var friend = world.AddHero(Team.Order, "Sion");
        var enemy = world.AddHero(Team.Chaos, against);
        var other = world.AddHero(Team.Chaos, "Annie");
        Step1(world, 1);
        var place = world.Nearest(new(7000, 7000));
        (hero.Position, friend.Position, enemy.Position, other.Position) = (place, place - new Vector2(200, 0), place + new Vector2(200, 0), place + new Vector2(300, 0));
        world.Spells.RaiseTo(hero, level);
        foreach (var victim in new[] { enemy, other })
        {
            var f = world.Spells.Of(victim);
            Step1(world, world.Time + .3f);
            f.AddForever("FlatArmorMod", -victim.Armor);
            f.AddForever("FlatSpellBlockMod", -f.MagicResist);
            f.AddForever("FlatHPPoolMod", 1e4f - victim.MaxHealth);
            f.AddForever("FlatHPRegenMod", -f.HealthRegen);
        }
        world.Spells.Of(hero).AddForever("FlatHPPoolMod", 1e4f);
        world.Spells.Of(hero).AddForever("FlatMPPoolMod", 5000);
        world.Spells.Of(friend).AddForever("FlatHPPoolMod", 1e4f);
        return (world, seen, hero, friend, enemy, other);
    }

    private static void Step1(World world, float time) { while (world.Time < time) world.Update(); }

    private static void Attack(Func<float, (World World, Recorder Seen)> newGame, string name, IEnumerable<int> levels)
    {
        foreach (var level in levels)
        {
            var (world, seen, hero, friend, enemy, other) = Stage(newGame, name, false, level);
            var fighter = world.Spells.Of(hero);
            Step1(world, world.Time + 1.5f);
            hero.Health = hero.MaxHealth / 2;
            Watch[] watches = [new(world, enemy, "enemy"), new(world, hero, "itself"), new(world, friend, "friend")];
            var from = seen.Hits.Count;
            var start = world.Time;
            world.AttackWithHero(hero, enemy);
            while (world.Time < start + 8) { world.Update(); foreach (var w in watches) w.Look(); }
            var hits = seen.Hits.Skip(from).Where(h => h.Target == enemy).Select(h => N(h.Damage)).ToArray();
            Console.WriteLine($"  attack, level {level}: damage {N(hero.AttackDamage)}, {N(1 / hero.AttackDelay)}/s, range {N(hero.AttackRange)}; hits {hits.Length}: {string.Join(" ", hits.Take(12))}{string.Concat(watches.Select(w => w.Say()))}; buffs {string.Join(" ", fighter.Buffs.Select(b => b.Name).Distinct().Except(["APBonusDamageToTowers", "ChampionChampionDelta"]))}");
        }
    }

    /// <summary>
    /// The spell at its last rank, then six seconds of attacks on the enemy with another one behind it, then six seconds of attacks by the enemy.
    /// Next to it the same without the spell: what differs is what the spell does to attacks.
    /// </summary>
    private static void Fight(Func<float, (World World, Recorder Seen)> newGame, string name, int slot)
    {
        var lines = new string[2];
        foreach (var with in new[] { false, true })
        {
            var (world, seen, hero, friend, enemy, other) = Stage(newGame, name, false, 18);
            var fighter = world.Spells.Of(hero);
            foreach (var h in new[] { hero, enemy }) { var f = world.Spells.Of(h); f.AddForever("FlatCritChanceMod", -f.CritChance); f.AddForever("PercentAttackSpeedMod", .5f); }
            for (var i = 0; with && i < 5; i++) world.Spells.Upgrade(hero, slot);
            Step1(world, world.Time + 1);
            hero.Health = hero.MaxHealth / 2;
            var mana = fighter.Mana;
            if (with) world.Spells.Request(hero, slot, hero.Position, hero.Position, hero.Id);
            Step1(world, world.Time + 1.3f);
            Watch[] watches = [new(world, enemy, "enemy"), new(world, other, "second enemy"), new(world, hero, "itself"), new(world, friend, "friend")];
            var from = seen.Hits.Count;
            var start = world.Time;
            world.AttackWithHero(hero, enemy);
            while (world.Time < start + 6) { world.Update(); foreach (var w in watches) w.Look(); }
            string Hits(Unit by, Unit on) => string.Join(" ", seen.Hits.Skip(from).Where(h => h.Source == by && h.Target == on).Select(h => N(h.Damage)).Take(14));
            lines[with ? 1 : 0] = $"hits {Hits(hero, enemy)}; second {Hits(hero, other)}; mana {N(mana - fighter.Mana)}{string.Concat(watches.Select(w => w.Say()))}";
        }
        foreach (var with in new[] { false, true })
        {
            var (world, seen, hero, _, enemy, other) = Stage(newGame, name, false, 18, "MasterYi");
            var fighter = world.Spells.Of(hero);
            enemy.Position = hero.Position + new Vector2(110, 0);
            for (var i = 0; with && i < 5; i++) world.Spells.Upgrade(hero, slot);
            Step1(world, world.Time + 1);
            world.Spells.Damage(enemy, hero, 1e4f, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
            if (with) world.Spells.Request(hero, slot, hero.Position, hero.Position, hero.Id);
            Step1(world, world.Time + .4f);
            var from = seen.Hits.Count;
            var health = hero.Health;
            var start = world.Time;
            for (var i = 0; world.Time < start + 9; world.Update())
                if (world.Time >= start + i) world.Spells.Damage(enemy, hero, i++ % 2 == 0 ? 100 : 60, i % 2 == 1 ? "PHYSICAL_DAMAGE" : "MAGIC_DAMAGE", i % 2 == 1 ? "DAMAGESOURCE_ATTACK" : "DAMAGESOURCE_SPELL");
            string Hits(Unit by, Unit on) => string.Join(" ", seen.Hits.Skip(from).Where(h => h.Source == by && h.Target == on).Select(h => N(h.Damage)).Take(14));
            lines[with ? 1 : 0] += $"\n      hit by 100 of attacks and 60 of magic in turn: {Hits(enemy, hero)}; hits back {Hits(hero, enemy)}; health {N(health)} to {N(hero.Health)}";
        }
        Console.WriteLine($"  {"QWER"[slot]} then attacks: {lines[1]}");
        if (slot == 0) Console.WriteLine($"  - without a spell: {lines[0]}");
    }

    private static void Cast(ClientData data, Func<float, (World World, Recorder Seen)> newGame, string name, int slot, int rank, float power)
    {
        var spellName = data.Character(name).Text($"Data*Spell{slot + 1}") ?? "";
        bool In(string[] names) => names.Contains(spellName, StringComparer.OrdinalIgnoreCase);
        var minions = In(OnMinion) || In(OnFriendlyMinion);
        var (world, seen, hero, friend, enemy, other) = Stage(newGame, name, minions, rank > 1 ? 18 : slot == 3 ? 6 : 1);
        var fighter = world.Spells.Of(hero);
        for (var i = 0; i < rank; i++) world.Spells.Upgrade(hero, slot);
        if (power > 0) fighter.AddForever("FlatMagicDamageMod", power);
        Unit? minion = null;
        if (minions)
        {
            var end = world.Time + 6;
            while (minion is null && world.Time < end) { world.Update(); minion = world.Units.FirstOrDefault(u => u.Kind == UnitKind.Minion && u.Team == (In(OnFriendlyMinion) ? Team.Order : Team.Chaos) && !u.IsDead); }
            minion!.Position = hero.Position + new Vector2(150, 0);
        }
        Step1(world, world.Time + 1.5f);
        // Conditions of the beta's texts, met without waiting for them.
        fighter.Slots[slot].Charge = 99;
        if (spellName.Equals("CounterStrike", StringComparison.OrdinalIgnoreCase)) Buff("CounterStrikeCanCast", 7);
        if (spellName.Equals("ForcePulse", StringComparison.OrdinalIgnoreCase)) Buff("ForcePulseCanCast", 100);
        if (spellName.Equals("MaliceAndSpite", StringComparison.OrdinalIgnoreCase)) Buff("MaliceandSpiteCanCast", 100);
        void Buff(string buff, float seconds) => world.Spells.GiveBuff(hero, hero, buff, seconds);
        Step1(world, world.Time + .5f);
        foreach (var u in new[] { hero, friend }) u.Health = u.MaxHealth / 2;
        Step1(world, world.Time + .1f);
        Watch[] watches = [new(world, enemy, "enemy"), new(world, other, "second enemy"), new(world, hero, "itself"), new(world, friend, "friend")];
        var from = seen.Hits.Count;
        var (mana, start, health) = (fighter.Mana, world.Time, hero.Health);
        var cast = false;
        HashSet<string> worn = [], enemyWorn = [];
        var (enemyAt, heroAt) = (enemy.Position, hero.Position);
        foreach (var aim in minion is not null ? [minion] : In(OnFriend) ? [friend] : new[] { enemy, hero, friend })
        {
            world.Spells.Request(hero, slot, aim.Position, aim.Position + new Vector2(1, 0), aim.Id);
            var end = world.Time + 1;
            while (world.Time < end && !cast) { Look(); cast = fighter.Slots[slot].ReadyAt > start + .1f || fighter.Mana < mana - 1 || fighter.Buffs.Any(b => b.Name.Equals(spellName, StringComparison.OrdinalIgnoreCase)); }
            if (cast) break;
        }
        var paid = mana - fighter.Mana;
        var cooldown = fighter.Slots[slot].ReadyAt - world.Time;
        while (world.Time < start + Long) Look();
        void Look() { world.Update(); worn.UnionWith(fighter.Buffs.Select(b => b.Name)); enemyWorn.UnionWith(world.Spells.Of(enemy).Buffs.Select(b => b.Name)); foreach (var w in watches) w.Look(); }

        string Hits(Unit unit) => seen.Hits.Skip(from).Where(h => h.Target == unit && h.Damage > 0).Select(h => N(h.Damage)).ToArray() is { Length: > 0 } hits ? $"{hits.Length} hits {string.Join(" ", hits.Take(6))}, {N(seen.Hits.Skip(from).Where(h => h.Target == unit).Sum(h => h.Damage))} in all" : "none";
        var spell = fighter.Slots[slot].Spell!;
        Console.WriteLine($"  {"QWER"[slot]} {spell.Name} rank {fighter.Slots[slot].Level}{(power > 0 ? $", {N(power)} power" : "")}: {(cast ? $"mana {N(paid)}, cooldown {N(cooldown)}" : "not cast")}; damage {Hits(enemy)}; second {Hits(other)}{string.Concat(watches.Select(w => w.Say()))}"
            + $"{(Vector2.Distance(enemy.Position, enemyAt) > 30 ? $"; enemy moved {Vector2.Distance(enemy.Position, enemyAt):0}" : "")}{(Vector2.Distance(hero.Position, heroAt) > 30 ? $"; champion moved {Vector2.Distance(hero.Position, heroAt):0}" : "")}"
            + $"{(seen.Said.Count > 0 ? "; " + string.Join(" ", seen.Said.Distinct()) : "")}; buffs {string.Join(" ", worn.Except(["APBonusDamageToTowers", "ChampionChampionDelta"]))}{(enemyWorn.Count > 0 ? "; on the enemy " + string.Join(" ", enemyWorn) : "")}");
    }
}
