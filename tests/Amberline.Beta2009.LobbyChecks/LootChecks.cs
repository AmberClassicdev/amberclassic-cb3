using System.Collections;
using Amberline.Beta2009;

/// <summary>The grab bags and the combiner of the beta, with made up tables.</summary>
internal static class LootChecks
{
    private const string Secret = "motdepasse09", Service = "lootService";

    private static RuneShelf Shelf() => new(new[] { (5001, 1), (5002, 1), (5003, 2), (5004, 3) }.Select(r => new OwnedRune(r.Item1, "Red", r.Item2, "Rune " + r.Item1, "", 1, "FlatHPPoolMod", "Yellow", 1.5)))
    {
        Loot = RuneLoot.Read("""
            <Loot><LootTables>
            <LootTable id="1" type="PERCENTAGE" minNumberofItemsReturned="1"><Item type="RUNE" refId="5001" percentage="100"/> <Item type="RUNE" refId="5002" percentage="100"/></LootTable>
            <LootTable id="4" type="WEIGHT"><Item type="RUNE" refId="5002" weight="5"/></LootTable>
            <LootTable id="5" type="WEIGHT"><Item type="RUNE" refId="5003" weight="5"/></LootTable>
            <LootTable id="6" type="WEIGHT"><Item type="RUNE" refId="5004" weight="5"/></LootTable>
            </LootTables><Combiners><Combiner id="1" inputCount="2" inputTier="1" lootTableId="4"/><Combiner id="3" inputCount="2" inputTier="3" lootTableId="6"/><Combiner id="4" inputCount="5" inputTier="1" lootTableId="5"/></Combiners>
            <GrabBags><GrabBag id="1" lootTableId="1"/></GrabBags></Loot>
            """),
    };

    private static int[] Copies(object? runes) => [.. ((IList)runes!).Cast<object>().Select(r => Wire.Int(Wire.Get(r, "summonerRuneId")))];
    private static object Placed(params int[] copies) => Wire.List(copies.Select(c => (object?)Wire.Obj("summoner.runes.SummonerRune", ("summonerRuneId", (double)c))));

    public static async Task Run()
    {
        var chances = new RuneLoot.Chance[] { new(1, 20), new(2, 20), new(3, 10) };
        var loot = new RuneLoot(new Dictionary<int, IReadOnlyList<RuneLoot.Chance>>(), new Dictionary<int, RuneLoot.Combiner>(), new Random(9));
        var bags = Enumerable.Range(0, 4000).Select(_ => loot.Open(chances)).ToArray();
        Checks.That("a bag is never empty and holds a rune once", bags.All(b => b.Count > 0 && b.Distinct().Count() == b.Count));
        var draws = Enumerable.Range(0, 5000).Select(_ => loot.Draw(chances)).CountBy(r => r).ToDictionary();
        Checks.That("a combiner draws by weight", draws[1] is > 1800 and < 2200 && draws[3] is > 850 and < 1150);

        var folder = Checks.NewFolder("beta2009-loot-");
        var settings = Online.Settings.Default with { PublicAddress = "192.0.2.1", ListenAddress = "127.0.0.1", TcpPort = 0 };
        Checks.That("everybody has the runes unless the settings say otherwise", !settings.RunesAreWon);
        var kept = Path.Combine(Checks.NewFolder("beta2009-won-"), "runes-gagnees.json");
        var alone = new AccountStore(null, localWon: kept);
        alone.SetRunes(alone.LogIn("Testeur", "x")!, new Dictionary<int, int> { [5001] = 2 });
        Checks.That("alone, the runes are kept by name", new AccountStore(null, localWon: kept) is var later && later.RunesOf(later.LogIn("testeur", "x")!) is { Count: 1 } mine && mine[5001] == 2);
        await using (var server = new OnlineServer(folder, settings with { RunesAreWon = true }, (_, _) => null, 1, Shelf()))
        {
            server.Accounts.TryRegister("un_", "", Secret, out var account, out _);
            await server.StartAsync();
            await using var tunnel = new Tunnel(server.Card with { Address = "127.0.0.1" }, 0, 0);
            tunnel.Start();
            var player = await Player.Connect(tunnel);
            await player.LogIn("un_", Secret);
            var me = account!.SummonerId;
            async Task<int[]> Owned() => Copies(Wire.Get(await player.Call("summonerRuneService", "getSummonerRuneInventory", me), "summonerRunes"));

            Checks.That("a new player has no runes", (await Owned()).Length == 0);
            Checks.That("the first bag", Copies(await player.Call(Service, "useGrabBag", me, 1d)).SequenceEqual([5001000, 5002000]));
            Checks.That("the second one gives other copies", Copies(await player.Call(Service, "useGrabBag", me, 1d)).SequenceEqual([5001001, 5002001]) && (await Owned()).Length == 4);
            Checks.That("a bag that does not exist", await player.Fails(Service, "useGrabBag", me, 7d));
            object Page(params int[] copies) => Wire.Obj("summoner.spellbook.SpellBookPage", ("pageId", 1d), ("name", "Page"), ("summonerId", me), ("spellBookPageRunes", Wire.List(copies.Select((copy, at) =>
                (object?)Wire.Obj("summoner.spellbook.SpellBookPageRune", ("runeSlot", Wire.Obj("summoner.RuneSlot", ("id", at + 1))), ("summonerRune", Wire.Obj("summoner.runes.SummonerRune", ("summonerRuneId", (double)copy))))))));
            Checks.That("a page holds what the player has", await player.Call("spellBookService", "saveSpellBookPage", Page(5001000, 5001001)) is not null);
            Checks.That("and no more", await player.Fails("spellBookService", "saveSpellBookPage", Page(5001000, 5001001, 5001002)));

            Checks.That("the combiners", ((IList)(await player.Call(Service, "getAllRuneCombiners"))!).Count == 3);
            foreach (var (what, id, runes) in new (string, double, object)[] { ("one rune for two", 1, Placed(5001000)), ("the same copy twice", 1, Placed(5001000, 5001000)), ("a copy that the player has not", 1, Placed(5001000, 5001002)),
                ("runes of another tier", 3, Placed(5001000, 5001001)), ("no such combiner", 9, Placed(5001000, 5001001)), ("no list", 1, "x") })
                Checks.That("the combiner refuses " + what, await player.Fails(Service, "useRuneCombiner", id, me, runes));
            Checks.That("a refusal takes nothing", (await Owned()).Length == 4);
            Checks.That("two runes for one", Copies(await player.Call(Service, "useRuneCombiner", 1d, me, Placed(5001000, 5002001))).SequenceEqual([5002001]) && (await Owned()).SequenceEqual([5001000, 5002000, 5002001]));
            Checks.That("a combined rune leaves the page", Wire.Get(((IList)Wire.Get(await player.Call("spellBookService", "getSpellBook", me), "spellBookPages")!)[0], "spellBookPageRunes") is IList { Count: 1 });
            while ((await Owned()).Length < RuneLoot.FullAt) await player.Call(Service, "useGrabBag", me, 1d);
            Checks.That("no more bags at 90 runes", await player.Fails(Service, "useGrabBag", me, 1d));
            Checks.That("five runes for one of the next tier", Copies(await player.Call(Service, "useRuneCombiner", 4d, me, Placed(5001000, 5001001, 5001002, 5001003, 5002000))).SequenceEqual([5003000]));
            Checks.That("the runes are kept with the account", new AccountStore(Online.AccountsFolder(folder)) is var again && again.RunesOf(again.FindLogin("un_")!).Values.Sum() is >= 85 and < 90);
        }
        await using (var server = new OnlineServer(folder, settings with { RunesAreWon = false }, (_, _) => null, 1, Shelf()))
        {
            await server.StartAsync();
            await using var tunnel = new Tunnel(server.Card with { Address = "127.0.0.1" }, 0, 0);
            tunnel.Start();
            var player = await Player.Connect(tunnel);
            await player.LogIn("un_", Secret);
            var me = server.Accounts.FindLogin("un_")!.SummonerId;
            async Task<int[]> Owned() => Copies(Wire.Get(await player.Call("summonerRuneService", "getSummonerRuneInventory", me), "summonerRunes"));
            var before = server.Accounts.RunesOf(server.Accounts.FindLogin("un_")!);
            async Task<int> OnPage() => Wire.Get(((IList)Wire.Get(await player.Call("spellBookService", "getSpellBook", me), "spellBookPages")!)[0], "spellBookPageRunes") is IList { Count: var count } ? count : -1;
            var had = server.Accounts.RunePagesOf(server.Accounts.FindLogin("un_")!)[0].Runes.Count;
            Checks.That("with every rune given, the best tier is there with those won before", (await Owned()) is var all && all.Count(c => c / 1000 == 5004) == 9 && all.Length == 9 + before.Where(r => r.Key != 5004).Sum(r => r.Value));
            Checks.That("a page keeps the lesser runes that were won", had > 0 && await OnPage() == had);
            await player.Call("spellBookService", "saveSpellBookPage", Wire.Obj("summoner.spellbook.SpellBookPage", ("pageId", 2d), ("name", "Other"), ("summonerId", me), ("spellBookPageRunes", Wire.List([]))));
            Checks.That("also once another page is saved", await OnPage() == had);
            Checks.That("the combiner answers and takes nothing", Copies(await player.Call(Service, "useRuneCombiner", 3d, me, Placed(5004000, 5004001))).SequenceEqual([5004000]) && server.Accounts.RunesOf(server.Accounts.FindLogin("un_")!).OrderBy(r => r.Key).SequenceEqual(before.OrderBy(r => r.Key)));
            Checks.That("and there is no bag", await player.Fails(Service, "useGrabBag", me, 1d));
        }
    }
}
