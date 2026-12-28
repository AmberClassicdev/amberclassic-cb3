using System.Collections.Concurrent;
using System.Numerics;
using Amberline.Beta2009;

/// <summary>Whole games of ten bots with random champions, watched step by step for what must never happen. Slow, so only when asked for: "endurance 8" plays eight games.</summary>
internal static class Endurance
{
    private const float Patience = 4;

    public static bool Run(ClientData data, Func<(World World, Recorder Seen)> newGame, int games, int first)
    {
        var faults = new ConcurrentBag<string>();
        Parallel.For(first, first + games, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, number =>
        {
            try { foreach (var fault in Play(data, newGame(), number)) faults.Add(fault); }
            catch (Exception error) { faults.Add($"game {number}: {error}"); }
        });
        foreach (var fault in faults.Order()) Console.WriteLine("  " + fault);
        return faults.IsEmpty;
    }

    private static IEnumerable<string> Play(ClientData data, (World World, Recorder Seen) game, int number)
    {
        var (world, seen) = game;
        world.HeroesActAlone = true;
        var random = new Random(number);
        var items = new ItemCatalog(data);
        var shop = new Shop(items, data, world.Spells, _ => { });
        var names = Catalog.Champions.Select(c => c.Skin).ToArray();
        random.Shuffle(names);
        var heroes = names.Take(10).Select((name, i) => world.AddHero(i < 5 ? Team.Order : Team.Chaos, name)).ToArray();
        foreach (var hero in heroes) { world.Spells.SetSummonerSpells(hero, "SummonerHeal", "SummonerHaste"); shop.Open(hero); }
        var bots = new Bots(world, data, shop, items, heroes.Select(h => (h, BotLevel.Medium)));

        var found = new Dictionary<string, (int Count, string First)>();
        void Fault(string what, string details)
        {
            var clock = $"{(int)world.Time / 60}:{world.Time % 60:00.0}";
            found[what] = found.TryGetValue(what, out var known) ? (known.Count + 1, known.First) : (1, $"{clock} {details}");
        }

        var still = new Dictionary<Unit, (Vector2 At, float Since, int Attacks, Unit? Target, bool Walks, bool Told)>();
        var attacks = new Dictionary<Unit, int>();
        var read = 0;
        while (world.Time < 4500 && !world.Ended)
        {
            world.Update(); bots.Update(); shop.Update(world.Time);
            for (; read < seen.Attacks.Count; read++) attacks[seen.Attacks[read].By] = attacks.GetValueOrDefault(seen.Attacks[read].By) + 1;
            foreach (var high in seen.TooHigh) Fault("a throw goes higher than the client allows", high);
            seen.TooHigh.Clear();
            foreach (var unit in world.Units)
            {
                if (!float.IsFinite(unit.Health) || !float.IsFinite(unit.Position.X) || !float.IsFinite(unit.Position.Y) || !float.IsFinite(unit.Speed)) Fault("a number is broken", unit.Character);
                if (unit.IsDead) { still.Remove(unit); continue; }
                if (unit.Health <= 0) Fault("alive without health", $"{unit.Character} {unit.Health}");
                if (unit.Health > unit.MaxHealth + 1) Fault("more health than it can have", $"{unit.Character} {unit.Health} of {unit.MaxHealth}");
                if (unit.Kind == UnitKind.Hero && world.Spells.Of(unit) is { } me && (me.Mana < -1 || !float.IsFinite(me.Mana) || me.Gold < -1)) Fault("mana or gold below zero", $"{unit.Character} {me.Mana} {me.Gold}");
                if (unit.Kind is not (UnitKind.Minion or UnitKind.Hero) || unit.Summoning is not null) continue;
                var count = attacks.GetValueOrDefault(unit);
                (Vector2 At, float Since, int Attacks, Unit? Target, bool Walks, bool Told) was = still.GetValueOrDefault(unit, (unit.Position, world.Time, count, unit.Target, unit.Path.Count > 0, false));
                if (Vector2.Distance(was.At, unit.Position) > 20 || was.Attacks != count || was.Target != unit.Target || was.Walks != unit.Path.Count > 0 || !world.Spells.MayMove(unit) && !world.Spells.MayAttack(unit)) was = (unit.Position, world.Time, count, unit.Target, unit.Path.Count > 0, false);
                if (!was.Told && world.Time - was.Since > Patience)
                {
                    var target = unit.Target;
                    var apart = target is null ? 0 : Vector2.Distance(target.Position, unit.Position) - unit.Radius - target.Radius - unit.AttackRange;
                    if (unit.Kind == UnitKind.Minion)
                    {
                        was.Told = true;
                        Fault(target is null ? "a minion stands without a target" : apart <= 0 ? "a minion does not strike within reach" : "a minion waits out of reach",
                            $"{unit.Character} {unit.Id:x} at {unit.Position:0}, {target?.Character} {apart:0} too far, {unit.Path.Count} points");
                    }
                    else if (target is not null && world.Spells.MayAttack(unit) && !world.Spells.IsCasting(unit)) { was.Told = true; Fault("a champion stands before its target", $"{unit.Character} {unit.Order}, {target.Character} {apart:0} too far"); }
                    else if (unit.Path.Count > 0) { was.Told = true; Fault("a champion walks on the spot", $"{unit.Character} at {unit.Position:0}"); }
                }
                still[unit] = was;
            }
        }
        var kills = seen.Deaths.Count(d => d.Unit.Kind == UnitKind.Hero);
        Console.WriteLine($"  game {number}: {world.Time / 60:0.0} minutes, {seen.Winner} wins, {kills} champions killed, levels {string.Join(' ', heroes.Select(h => world.Spells.LevelOf(h)))}, {string.Join(' ', heroes.Select(h => h.Character))}");
        if (!world.Ended) Fault("the game does not end", "");
        return found.Select(f => $"game {number}: {f.Key}, {f.Value.Count} times, first {f.Value.First}");
    }
}
