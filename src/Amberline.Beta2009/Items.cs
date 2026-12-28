namespace Amberline.Beta2009;

/// <summary>An item as the files of the client describe it (DATA/Items/*.inibin).</summary>
internal sealed class Item
{
    /// <summary>What the client takes when the file does not say it (ItemData_Common in its symbols).</summary>
    private const float DefaultSellBack = .7f;
    private const int DefaultPrice = 100, RecipeParts = 6;

    /// <summary>The values that an item adds to its owner, under the names that the scripts of 2009 give them.</summary>
    private static readonly string[] StatNames =
    [
        "FlatHPPoolMod", "PercentHPPoolMod", "FlatMPPoolMod", "PercentMPPoolMod",
        "FlatHPRegenMod", "PercentHPRegenMod", "FlatMPRegenMod", "PercentMPRegenMod",
        "FlatArmorMod", "PercentArmorMod", "FlatSpellBlockMod", "PercentSpellBlockMod",
        "FlatPhysicalDamageMod", "PercentPhysicalDamageMod", "FlatMagicDamageMod", "PercentMagicDamageMod",
        "FlatMovementSpeedMod", "PercentMovementSpeedMod", "PercentAttackSpeedMod",
        "FlatCritChanceMod", "FlatCritDamageMod", "PercentCritDamageMod", "FlatDodgeMod",
        "PercentLifeStealMod", "PercentCooldownMod",
        "FlatArmorPenetrationMod", "PercentArmorPenetrationMod", "FlatMagicPenetrationMod", "PercentMagicPenetrationMod",
    ];

    private static readonly string[] Categories =
        ["Armor", "AttackSpeed", "Consumable", "CriticalStrike", "Damage", "Health", "HealthRegen", "LifeSteal", "Mana", "ManaRegen", "Movement", "SpellBlock", "SpellDamage"];

    public Item(int id, CharacterData data)
    {
        Id = id;
        Price = (int)data.Number("Data*Price", DefaultPrice);
        MaxStack = Math.Max(1, (int)data.Number("Data*MaxStack", 1));
        // Runes and masteries are items too, without this field. The client would let them through; the shop must not sell them.
        // Renewal Shell and the Pendant of Zephiris keep the field but have lost every category, so the client lists them nowhere: "Removed", 10 July 2009.
        InStore = data.Number("Data*InStore") != 0 && Categories.Any(name => data.Number("Categories*" + name) != 0);
        CanBeSold = data.Number("Data*CanBeSold", 1) != 0;
        IsConsumed = data.Number("Data*Consumed") != 0;
        SellBack = data.Number("Data*SellBackModifier", DefaultSellBack);
        SpellName = data.Text("Data*SpellName") is { Length: > 0 } name ? name : null;
        if (data.Number("Data*IsRecipe") != 0)
            Parts = [.. Enumerable.Range(1, RecipeParts).Select(i => (int)data.Number($"Data*RecipeItem{i}")).Where(part => part != 0)];
        Stats = StatNames.Select(name => (name, data.Number("Data*" + name))).Where(stat => stat.Item2 != 0).ToDictionary();
    }

    public int Id { get; }
    /// <summary>The price; for a recipe, what is left to pay once its parts are there.</summary>
    public int Price { get; }
    public int MaxStack { get; }
    public bool InStore { get; }
    public bool CanBeSold { get; }
    /// <summary>One is lost each time the item is used.</summary>
    public bool IsConsumed { get; }
    /// <summary>Share of the full price that the shop gives back.</summary>
    public float SellBack { get; }
    /// <summary>The spell cast by using the item.</summary>
    public string? SpellName { get; }
    public IReadOnlyList<int> Parts { get; } = [];
    public IReadOnlyDictionary<string, float> Stats { get; }
}

/// <summary>All the items of the client, and what they cost.</summary>
internal sealed class ItemCatalog
{
    private readonly Dictionary<int, Item> _items = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, float> _most = []; // several games share this
    private Item[]? _finished;

    public ItemCatalog(ClientData data)
    {
        foreach (var (name, file) in data.Tables("HeroPak_client.zip", "DATA/Items/"))
            if (int.TryParse(name, out var id)) _items[id] = new Item(id, file);
        // A broken recipe, or one that contains itself, must not reach the shop.
        foreach (var item in _items.Values.Where(item => !IsSound(item, [])).ToArray()) _items.Remove(item.Id);
    }

    public int Count => _items.Count;
    /// <summary>What the shop sells and builds from parts, and that is no part itself.</summary>
    public IReadOnlyList<Item> Finished => _finished ??= [.. _items.Values.Where(item => item is { InStore: true, Parts.Count: > 0 } && !_items.Values.Any(other => other.InStore && other.Parts.Contains(item.Id))).OrderBy(item => item.Id)];
    /// <summary>The highest value of its kind that an item of the shop gives.</summary>
    public float Most(string stat) =>
        _most.GetOrAdd(stat, name => _items.Values.Where(item => item.InStore).Max(item => item.Stats.GetValueOrDefault(name, 0)) is > 0 and var most ? most : 1);
    public Item? Find(int id) => _items.GetValueOrDefault(id);

    private bool IsSound(Item item, HashSet<int> above) =>
        above.Add(item.Id) && item.Parts.All(part => Find(part) is { } found && IsSound(found, [.. above]));

    /// <summary>
    /// What an item costs to someone who has these items, counted as the client counts it (ItemShopHelper::RecursiveGetCost).
    /// The parts that it uses are taken out of the list.
    /// </summary>
    public int Cost(Item item, List<int> owned)
    {
        var cost = item.Price;
        foreach (var part in item.Parts)
            if (!owned.Remove(part)) cost += Cost(_items[part], owned);
        return cost;
    }

    public int FullPrice(Item item) => Cost(item, []);
    /// <summary>Cut to a whole number, as the client shows it (loadItemIntoXML).</summary>
    public int SellPrice(Item item) => (int)(FullPrice(item) * item.SellBack);
}
