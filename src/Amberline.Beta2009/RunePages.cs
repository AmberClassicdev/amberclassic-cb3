using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RtmpSharp.IO;
using RtmpSharp.IO.AMF3;

namespace Amberline.Beta2009;

/// <summary>A rune that players have, with what the client shows about it.</summary>
/// <param name="Tier">From 1 to 3: lesser, normal, greater.</param>
/// <param name="Effect">Name of its only value in the client's files, such as FlatHPPoolMod.</param>
internal sealed record OwnedRune(int Id, string Color, int Tier, string Name, string Description, int EffectId, string Effect, string EffectColor, double Value);

/// <summary>A page of the rune book: rune by slot, from 1 to 30.</summary>
internal sealed record RunePage(int Id, string Name, bool Current, IReadOnlyDictionary<int, int> Runes)
{
    // 20 pages was the most in later years; for 2009 it is not known. The length of a name is our own limit.
    public const int MaxPages = 20, MaxName = 40;

    /// <summary>
    /// The book of a player who has not saved anything. This client can add pages but has no button for it, so they must be given.
    /// Three pages: a page of the players' wiki of 22 September 2009 says so. The names are a guess.
    /// </summary>
    public static readonly IReadOnlyList<RunePage> NewBook =
        [new(1, "Rune Page 1", true, new Dictionary<int, int>()), new(2, "Rune Page 2", false, new Dictionary<int, int>()), new(3, "Rune Page 3", false, new Dictionary<int, int>())];

    /// <summary>The third page, for a book from when there were only two.</summary>
    public static IReadOnlyList<RunePage> Complete(IReadOnlyList<RunePage> book)
    {
        if (book.Count != 2) return book;
        var name = NewBook[2].Name;
        while (book.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) name += "'";
        return [.. book, new(book.Max(p => p.Id) + 1, name, false, new Dictionary<int, int>())];
    }

    /// <summary>What must be true of a book whatever the runes are.</summary>
    public static bool Sound(IReadOnlyList<RunePage>? book) => book is { Count: > 0 and <= MaxPages }
        && book.All(p => p is { Id: > 0, Name.Length: > 0 and <= MaxName, Runes.Count: <= RuneCatalog.Slots } && !p.Name.Any(char.IsControl))
        && book.Count(p => p.Current) == 1
        && book.Select(p => p.Id).Distinct().Count() == book.Count
        && book.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == book.Count;
}

/// <summary>
/// The runes of the lobby. Players win them as in the beta, with the bags and the combiner of RuneLoot.cs. A server can also give everybody
/// every greater rune that could be won, as many times as a page can hold it. The two lower tiers are the same runes with smaller numbers; they are left out because the
/// client lists every copy one by one, lowest tier first.
/// </summary>
internal sealed partial class RuneShelf
{
    private static readonly string[] Colors = ["Red", "Yellow", "Blue", "Black"];
    private const int CopyStep = 1000; // number of a copy: rune x 1000 + copy
    private readonly SortedDictionary<int, OwnedRune> _runes = [];
    private readonly Dictionary<int, AsObject> _shown = [];

    /// <summary>For the checks, and for a server that offers no runes.</summary>
    public RuneShelf(IEnumerable<OwnedRune> runes)
    {
        foreach (var rune in runes) (_runes[rune.Id], _shown[rune.Id]) = (rune, Shown(rune));
        var best = _runes.Values.Select(r => r.Tier).DefaultIfEmpty().Max();
        Everything = _runes.Values.Where(r => r.Tier == best).ToDictionary(r => r.Id, Copies);
    }

    public RuneShelf(ClientData data) : this(Read(data)) => Loot = RuneLoot.Read(Encoding.Latin1.GetString(data.Read(Archive, "DATA/Platform/LootData.xml")));

    /// <summary>What a player has who has everything: the number of copies by rune, of the best tier only.</summary>
    public IReadOnlyDictionary<int, int> Everything { get; }
    public RuneLoot Loot { get; init; } = RuneLoot.None;
    private const string Archive = "HeroPak_client.zip";

    public OwnedRune? Find(int id) => _runes.GetValueOrDefault(id);

    /// <summary>The colour of a slot, as in DATA/Platform/RuneSlots.xml.</summary>
    public static string ColorOf(int slot) => slot switch { > 27 => "Black", > 18 => "Blue", > 9 => "Yellow", _ => "Red" };
    public static int TypeOf(string color) => Array.IndexOf(Colors, color) * 2 + 1;
    private static AsObject Type(string color) => Wire.Obj("summoner.RuneType", ("runeTypeId", TypeOf(color)), ("name", color));
    private static int Copies(OwnedRune rune) => rune.Color == "Black" ? 3 : 9;

    public bool Fits(int slot, int rune) => slot is >= 1 and <= RuneCatalog.Slots && Find(rune)?.Color == ColorOf(slot);

    /// <summary>The runes that the game gets: those of the page in use.</summary>
    public IReadOnlyList<int> InUse(IReadOnlyList<RunePage> book) =>
        [.. book.First(p => p.Current).Runes.Where(r => Fits(r.Key, r.Value)).OrderBy(r => r.Key).Select(r => r.Value)];

    /// <summary>The same book without the runes that a page holds more times than the player has them.</summary>
    public static IReadOnlyList<RunePage> Within(IReadOnlyList<RunePage> book, IReadOnlyDictionary<int, int> owned)
    {
        static bool Holds(RunePage page, IReadOnlyDictionary<int, int> owned) => page.Runes.Values.CountBy(rune => rune).All(r => r.Value <= owned.GetValueOrDefault(r.Key));
        if (book.All(page => Holds(page, owned))) return book;
        return [.. book.Select(page => Holds(page, owned) ? page : page with
        {
            Runes = page.Runes.OrderBy(r => r.Key).GroupBy(r => r.Value).SelectMany(same => same.Take(owned.GetValueOrDefault(same.Key))).ToDictionary(r => r.Key, r => r.Value),
        })];
    }

    /// <summary>The runes that the client gives away, which must be different copies that the player has.</summary>
    public IReadOnlyList<int> Given(IList placed, IReadOnlyDictionary<int, int> owned)
    {
        int[] copies = [.. placed.Cast<object?>().Select(one => Whole(Wire.Get(one, "summonerRuneId")))];
        if (copies.Distinct().Count() != copies.Length || copies.Any(copy => Find(copy / CopyStep) is null || copy % CopyStep >= owned.GetValueOrDefault(copy / CopyStep)))
            throw new ArgumentException("a rune that the player does not have");
        return [.. copies.Select(copy => copy / CopyStep)];
    }

    public AsObject Inventory(double summoner, IReadOnlyDictionary<int, int> owned) => Wire.Obj("summoner.runes.SummonerRuneInventory", ("summonerId", summoner), ("dateString", ""),
        ("summonerRunes", Wire.List(_runes.Values.SelectMany(rune => Enumerable.Range(0, owned.GetValueOrDefault(rune.Id)).Select(copy => (object?)Copy(rune.Id, copy, summoner))))));

    public AsObject Book(double summoner, IReadOnlyList<RunePage> book) => Wire.Obj("summoner.spellbook.SpellBook", ("summonerId", summoner), ("dateString", ""),
        ("spellBookPages", Wire.List(book.Select(p => (object?)Page(summoner, p)))));

    public AsObject Page(double summoner, RunePage page)
    {
        // A page only says which rune is where: the copies are given out in the order of the slots.
        var used = new Dictionary<int, int>();
        var runes = new List<object?>();
        foreach (var (slot, id) in page.Runes.Where(r => Fits(r.Key, r.Value)).OrderBy(r => r.Key))
        {
            var copy = used.GetValueOrDefault(id);
            used[id] = copy + 1;
            runes.Add(Wire.Obj("summoner.spellbook.SpellBookPageRune",
                ("comp_id", Wire.Obj("summoner.spellbook.SpellBookPageRunePK", ("pageId", (double)page.Id), ("summonerRuneId", (double)(id * CopyStep + copy)))),
                ("runeSlot", Catalog.RuneSlot(slot)), ("summonerRune", Copy(id, copy, summoner)), ("spellBookPage", null)));
        }
        return Wire.Obj("summoner.spellbook.SpellBookPage", ("pageId", (double)page.Id), ("name", page.Name), ("summonerId", summoner), ("isCurrent", page.Current), ("spellBookPageRunes", Wire.List(runes)));
    }

    /// <summary>The book after the player saved a page, which is a new one when it has no number yet.</summary>
    public (IReadOnlyList<RunePage> Book, RunePage Page) Save(IReadOnlyList<RunePage> book, object? sent, IReadOnlyDictionary<int, int> owned)
    {
        var name = (Wire.Get(sent, "name") as string)?.Trim() ?? throw new ArgumentException("a page has no name");
        var runes = new Dictionary<int, int>();
        if (Wire.Get(sent, "spellBookPageRunes") is { } list)
        {
            if (list is not IList { Count: <= RuneCatalog.Slots * 2 } placed) throw new ArgumentException("no list of runes");
            foreach (var one in placed)
            {
                int slot = Whole(Wire.Get(Wire.Get(one, "runeSlot"), "id")), copy = Whole(Wire.Get(Wire.Get(one, "summonerRune"), "summonerRuneId")), rune = copy / CopyStep;
                if (!Fits(slot, rune)) throw new ArgumentException("a rune is not for this slot");
                runes[slot] = rune; // the client may leave the previous rune of a slot in front of the new one
            }
        }
        if (runes.Values.CountBy(rune => rune).Any(r => r.Value > owned.GetValueOrDefault(r.Key))) throw new ArgumentException("a rune that the player does not have");
        var number = Number(Wire.Get(sent, "pageId"));
        var known = book.FirstOrDefault(p => p.Id == number);
        if (known is null && number > 0) throw new ArgumentException("no such page");
        var page = known is null ? new RunePage(book.Max(p => p.Id) + 1, name, false, runes) : known with { Name = name, Runes = runes };
        return (known is null ? [.. book, page] : [.. book.Select(p => p == known ? page : p)], page);
    }

    /// <summary>The book after the player chose the page to play with.</summary>
    public static (IReadOnlyList<RunePage> Book, RunePage Page) Select(IReadOnlyList<RunePage> book, object? sent)
    {
        var page = Known(book, sent) with { Current = true };
        return ([.. book.Select(p => p.Id == page.Id ? page : p with { Current = false })], page);
    }

    /// <summary>The book without a page. Another one is used when it was in use; the last one leaves a new book.</summary>
    public static IReadOnlyList<RunePage> Delete(IReadOnlyList<RunePage> book, object? sent)
    {
        var page = Known(book, sent);
        RunePage[] left = [.. book.Where(p => p != page)];
        if (left.Length == 0) return RunePage.NewBook;
        if (page.Current) left[0] = left[0] with { Current = true };
        return left;
    }

    private static RunePage Known(IReadOnlyList<RunePage> book, object? sent) =>
        book.FirstOrDefault(p => p.Id == Number(Wire.Get(sent, "pageId"))) ?? throw new ArgumentException("no such page");

    /// <summary>The number of a page, zero when it has none yet.</summary>
    private static int Number(object? value) => value switch { int number => number, double number when number is > 0 and <= int.MaxValue => (int)number, _ => 0 };
    private static int Whole(object? value) => Number(value) is > 0 and var number ? number : throw new ArgumentException("a number is missing");

    public AsObject Copy(int rune, int copy, double summoner) => Wire.Obj("summoner.runes.SummonerRune",
        ("summonerRuneId", (double)(rune * CopyStep + copy)), ("summonerId", summoner), ("usesRem", 0), ("rune", _shown[rune]));

    private static AsObject Shown(OwnedRune r) => Wire.Obj("summoner.Rune", ("itemId", r.Id), ("gameCode", r.Id), ("name", r.Name), ("description", r.Description),
        ("toolTip", ""), ("baseType", "RUNE"), ("tier", r.Tier), ("uses", 0), ("duration", 0), ("runeType", Type(r.Color)),
        ("itemEffects", Wire.List(Wire.Obj("summoner.ItemEffect", ("itemEffectId", r.Id), ("itemId", r.Id), ("effectId", r.EffectId), ("value", r.Value),
            ("effect", Wire.Obj("summoner.Effect", ("effectId", r.EffectId), ("gameCode", r.Effect), ("name", r.Effect), ("description", ""), ("runeType", Type(r.EffectColor))))))));

    // From the client's files

    private static List<OwnedRune> Read(ClientData data)
    {
        string Text(string name) => Encoding.Latin1.GetString(data.Read(Archive, "DATA/Platform/" + name));
        var effects = EffectLine().Matches(Text("Effects.xml"))
            .Select(m => (Id: int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), Name: m.Groups[2].Value, Type: int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture))).ToArray();

        // The loot tables say which runes could be won: tables 1 and 4 hold the first tier, 2 and 5 the second, 3 and 6 the third.
        var tiers = new Dictionary<int, int>();
        foreach (Match table in LootTable().Matches(Text("LootData.xml")))
            foreach (Match rune in LootRune().Matches(table.Groups[2].Value))
                tiers[int.Parse(rune.Groups[1].Value, CultureInfo.InvariantCulture)] = (int.Parse(table.Groups[1].Value, CultureInfo.InvariantCulture) - 1) % 3 + 1;

        // The names are in a loose file, which a server without the whole game may lack.
        var texts = data.LooseText("DATA/Menu/fontconfig_en_US.txt") is { } menu
            ? RuneText().Matches(menu).ToLookup(m => (m.Groups[1].Value, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)), m => m.Groups[3].Value) : null;
        if (texts is null) Log.Write("lobby", "the runes have no names: DATA/Menu/fontconfig_en_US.txt is not in the game folder");

        var runes = new List<OwnedRune>();
        foreach (var (name, file) in data.Tables(Archive, "DATA/Items/"))
        {
            if (!int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || !tiers.TryGetValue(id, out var tier)) continue;
            if (file.Text("Data*AvatarItemType") is not { } color || !Colors.Contains(color)) continue;
            var effect = effects.FirstOrDefault(e => file.Number("Data*" + e.Name) != 0);
            if (effect.Name is null) continue;
            runes.Add(new(id, color, tier, texts?[("displayname", id)].FirstOrDefault() ?? $"Rune {id}", texts?[("description", id)].FirstOrDefault() ?? "",
                effect.Id, effect.Name, Colors[(effect.Type - 1) / 2], double.Parse(file.Text("Data*" + effect.Name)!, CultureInfo.InvariantCulture)));
        }
        return runes;
    }

    [GeneratedRegex("<Effect id=\"(\\d+)\" name=\"(\\w+)\"[^>]*runeType=\"([1357])\"")] private static partial Regex EffectLine();
    [GeneratedRegex("<LootTable id=\"([1-6])\"(.*?)</LootTable>", RegexOptions.Singleline)] private static partial Regex LootTable();
    [GeneratedRegex("type=\"RUNE\" refId=\"(\\d+)\"")] private static partial Regex LootRune();
    [GeneratedRegex("game_item_(displayname|description)_(5\\d{3})\" = \"([^\"]*)\"")] private static partial Regex RuneText();
}
