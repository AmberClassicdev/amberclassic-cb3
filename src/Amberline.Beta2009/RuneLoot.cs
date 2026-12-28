using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Amberline.Beta2009;

/// <summary>
/// How runes were obtained in the beta, from DATA/Platform/LootData.xml: "Get Runes" on the page of the runes opens a free grab bag, and the
/// combiner turns 2 runes into one of the same tier, or 5 into one of the next. The client only shows the result: the draw is the server's.
/// What the file does not explain is a guess. A bag is of type PERCENTAGE and its numbers add up to more than 900: each rune is drawn on its own
/// with its chance, which gives 9 or 10 runes a bag, and at least one. A combiner is of type WEIGHT: one rune, by weight.
/// </summary>
internal sealed partial class RuneLoot(IReadOnlyDictionary<int, IReadOnlyList<RuneLoot.Chance>> bags, IReadOnlyDictionary<int, RuneLoot.Combiner> combiners, Random? random = null)
{
    internal readonly record struct Chance(int Rune, int Share);
    internal sealed record Combiner(int Id, int Count, int Tier, IReadOnlyList<Chance> Prizes);

    /// <summary>The page of the client stops there: "Maximum Runes: 90".</summary>
    public const int FullAt = 90;
    public static readonly RuneLoot None = new(new Dictionary<int, IReadOnlyList<Chance>>(), new Dictionary<int, Combiner>());
    private readonly Random _random = random ?? Random.Shared;

    public IEnumerable<Combiner> Combiners => combiners.Values.OrderBy(c => c.Id);
    public Combiner? Find(int id) => combiners.GetValueOrDefault(id);
    public IReadOnlyList<Chance>? Bag(int id) => bags.GetValueOrDefault(id);

    public IReadOnlyList<int> Open(IReadOnlyList<Chance> bag)
    {
        int[] won = [.. bag.Where(c => _random.Next(100) < c.Share).Select(c => c.Rune)];
        return won.Length > 0 ? won : [Draw(bag)];
    }

    public int Draw(IReadOnlyList<Chance> prizes)
    {
        var left = _random.Next(prizes.Sum(p => p.Share));
        foreach (var (rune, share) in prizes) if ((left -= share) < 0) return rune;
        throw new InvalidOperationException("no prize");
    }

    public static RuneLoot Read(string xml)
    {
        static int Whole(string text) => int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        var tables = Table().Matches(xml).ToDictionary(t => Whole(t.Groups[1].Value),
            t => (IReadOnlyList<Chance>)[.. Item().Matches(t.Groups[2].Value).Select(i => new Chance(Whole(i.Groups[1].Value), Whole(i.Groups[2].Value)))]);
        return new(Bags().Matches(xml).ToDictionary(b => Whole(b.Groups[1].Value), b => tables[Whole(b.Groups[2].Value)]),
            CombinerLine().Matches(xml).Select(c => new Combiner(Whole(c.Groups[1].Value), Whole(c.Groups[2].Value), Whole(c.Groups[3].Value), tables[Whole(c.Groups[4].Value)])).ToDictionary(c => c.Id));
    }

    [GeneratedRegex("<LootTable id=\"(\\d+)\"(.*?)</LootTable>", RegexOptions.Singleline)] private static partial Regex Table();
    [GeneratedRegex("type=\"RUNE\" refId=\"(\\d+)\" (?:percentage|weight)=\"(\\d+)\"")] private static partial Regex Item();
    [GeneratedRegex("<GrabBag id=\"(\\d+)\" lootTableId=\"(\\d+)\"")] private static partial Regex Bags();
    [GeneratedRegex("<Combiner id=\"(\\d+)\" inputCount=\"(\\d+)\" inputTier=\"(\\d+)\" lootTableId=\"(\\d+)\"")] private static partial Regex CombinerLine();
}

internal sealed partial class Lobby
{
    private readonly Lock _looting = new();

    /// <summary>Players only have the runes that they got from the bags and the combiner. Otherwise everybody has every greater rune too.</summary>
    public bool RunesAreWon { get; init; }

    /// <summary>
    /// Who has everything keeps what was won before: else the lesser runes would leave the pages that hold them, for good once a page is saved.
    /// </summary>
    private IReadOnlyDictionary<int, int> OwnedBy(Account player)
    {
        var won = _accounts.RunesOf(player);
        if (RunesAreWon) return won;
        if (won.Count == 0) return Runes.Everything;
        var all = new Dictionary<int, int>(won);
        foreach (var (rune, copies) in Runes.Everything) all[rune] = Math.Max(copies, all.GetValueOrDefault(rune));
        return all;
    }

    /// <summary>The rune pages of a player, without the runes that the player does not have any more.</summary>
    private IReadOnlyList<RunePage> PagesOf(Account player) => RuneShelf.Within(_accounts.RunePagesOf(player), OwnedBy(player));

    private object? Loot(Account me, string name, object?[] args)
    {
        switch (name)
        {
            case "lootService.getAllRuneCombiners":
                return Wire.List(Runes.Loot.Combiners.Select(c => (object?)Wire.Obj("summoner.loot.RuneCombiner", ("id", (double)c.Id), ("name", ""), ("inputCount", c.Count), ("inputTier", c.Tier))));
            case "lootService.useGrabBag": // the client says who first, then which bag
                lock (_looting)
                {
                    var owned = OwnedBy(me);
                    if (!RunesAreWon || owned.Values.Sum() >= RuneLoot.FullAt) throw new ArgumentException("this player has enough runes");
                    var bag = Runes.Loot.Bag(Number(At(args, 1))) ?? throw new ArgumentException("no such bag");
                    return Win(me, owned, Runes.Loot.Open(bag));
                }
            case "lootService.useRuneCombiner":
                lock (_looting)
                {
                    var owned = OwnedBy(me);
                    var combiner = Runes.Loot.Find(Number(At(args, 0))) ?? throw new ArgumentException("no such combiner");
                    if (At(args, 2) is not IList placed || placed.Count != combiner.Count) throw new ArgumentException("not the right number of runes");
                    var given = Runes.Given(placed, owned);
                    if (given.Any(rune => Runes.Find(rune)!.Tier != combiner.Tier)) throw new ArgumentException("a rune is not of the right tier");
                    int[] prize = [Runes.Loot.Draw(combiner.Prizes)];
                    // Who has everything keeps everything: the screen works, and there is nothing to win.
                    if (!RunesAreWon) return Wire.List([.. prize.Select(rune => (object?)Runes.Copy(rune, 0, me.SummonerId))]);
                    var left = new Dictionary<int, int>(owned);
                    foreach (var rune in given) if (--left[rune] == 0) left.Remove(rune);
                    return Win(me, left, prize);
                }
        }
        throw new ArgumentException("no such call");
    }

    /// <summary>Keeps the runes that a player has with the new ones, and gives these to the client.</summary>
    private RtmpSharp.IO.AMF3.ArrayCollection Win(Account me, IReadOnlyDictionary<int, int> owned, IReadOnlyList<int> won)
    {
        var now = new Dictionary<int, int>(owned);
        List<object?> shown = [];
        foreach (var rune in won.Where(rune => Runes.Find(rune) is not null))
        {
            var copy = now.GetValueOrDefault(rune);
            now[rune] = copy + 1;
            shown.Add(Runes.Copy(rune, copy, me.SummonerId));
        }
        if (!_accounts.SetRunes(me, now)) throw new InvalidOperationException("runes not kept");
        // A rune that was combined also leaves the pages.
        var book = _accounts.RunePagesOf(me);
        if (RuneShelf.Within(book, now) is var within && !ReferenceEquals(within, book)) _accounts.SetRunePages(me, within);
        return Wire.List(shown);
    }
}
