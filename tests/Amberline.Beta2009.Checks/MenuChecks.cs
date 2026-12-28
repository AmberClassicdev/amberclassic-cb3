using System.Collections;
using Amberline.Beta2009;

/// <summary>What the menu shows out of the files of the beta, and the winter map.</summary>
internal static class MenuChecks
{
    public static void Run(ClientData data, SpellLibrary library, Action<string, bool, string> check)
    {
        Catalog.ReadFrom(data);
        var cards = Catalog.Champions.Select(c => (c.Skin, c.Id, Card: Catalog.Champion(c.Id, c.Skin))).ToArray();
        string Marks(string skin) => string.Join(" ", new[] { "attack", "defense", "magic", "difficulty" }.Select(mark => Wire.Int(Wire.Get(cards.Single(c => c.Skin == skin).Card, mark + "Rank"))));
        check("menu: Annie's marks are those of her file", Marks("Annie") == "2 3 10 2", Marks("Annie"));
        check("menu: every champion has marks from 1 to 10", cards.All(c => Marks(c.Skin).Split(' ').All(mark => int.Parse(mark) is >= 1 and <= 10)), string.Join(", ", cards.Select(c => $"{c.Skin} {Marks(c.Skin)}")));
        check("menu: every champion has four ability pictures", cards.All(c => Enumerable.Range(1, 4).All(i => Wire.Get(c.Card, "abilityIcon" + i) is string icon && icon.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))), "");
        var silent = cards.Where(c => ((IList)Wire.Get(c.Card, "searchTags")!).Count == 0).Select(c => c.Skin).ToArray();
        check("menu: search words, for all but those whose file has none", silent is ["Permission", ..] && silent[1..].All(s => cards.Single(c => c.Skin == s).Id > 100), string.Join(", ", silent));
        check("menu: champion numbers are those of the files", cards.All(c => (int)data.Character(c.Skin).Number("Data*ChampionId") == c.Id), "");
        check("menu: summoner spell numbers are those of the files", Enumerable.Range(1, 12).All(id => (int)data.Table("HeroPak_client.zip", $"DATA/Spells/{Catalog.SpellName(id)}.inibin").Number("SpellData*SpellID") == id), "");

        var shelf = new RuneShelf(data);
        var bags = Enumerable.Range(1, 3).Select(id => shelf.Loot.Bag(id)!).ToArray();
        check("menu: the three grab bags hold the runes of their tier", bags.Select(b => b.Count).SequenceEqual([82, 82, 85]) && bags.Index().All(b => b.Item.All(c => shelf.Find(c.Rune)?.Tier == b.Index + 1)), string.Join(", ", bags.Select(b => b.Count)));
        check("menu: the combiners take 2 runes for the same tier, 5 for the next", string.Join(" ", shelf.Loot.Combiners.Select(c => $"{c.Count}x{c.Tier}>{shelf.Find(c.Prizes[0].Rune)!.Tier}")) == "2x1>1 2x2>2 2x3>3 5x1>2 5x2>3", "");

        if (!data.Maps.Contains(2)) { Console.WriteLine("  no Map2.zip: the winter map is not checked"); return; }
        foreach (var map in new[] { 1, 2 })
        {
            var recorder = new Recorder();
            var world = new World(data, recorder, 5, library, map);
            recorder.Clock = () => world.Time;
            var births = new Dictionary<Unit, System.Numerics.Vector2>();
            while (world.Time < 60)
            {
                world.Update();
                foreach (var minion in world.Units.Where(u => u is { Kind: UnitKind.Minion, IsDead: false })) births.TryAdd(minion, minion.Position);
            }
            // Six ways, two teams on three lanes: whoever is stuck stays near its barracks.
            var ways = births.Where(b => b.Key.Birth!.Wave == births.Keys.Min(m => m.Birth!.Wave)).GroupBy(b => b.Key.Birth!.Barracks)
                .Select(way => way.Max(b => System.Numerics.Vector2.Distance(b.Key.Position, b.Value))).ToArray();
            check($"map {map}: the first waves walk down all their lanes", ways.Length == 6 && ways.All(d => d > 4000), string.Join(", ", ways.Select(d => d.ToString("0"))));
        }
    }
}
