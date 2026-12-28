namespace Amberline.Beta2009;

/// <summary>What the shop needs from a champion: gold to spend, and values that items change.</summary>
internal interface IItemOwner
{
    float Gold { get; set; }
    void AddForever(string stat, float amount);
}

/// <summary>The items of one champion. Every rule is checked here; the client only asks.</summary>
internal sealed class Inventory(ItemCatalog catalog, IItemOwner owner)
{
    /// <summary>The slots that a player fills. The client has one more, for the recall item.</summary>
    public const int Size = 6;
    public const int RecallSlot = 6;
    public const int RecallItem = 2001;
    private const float IncomePeriod = 10;

    private readonly Stack?[] _slots = new Stack?[Size + 1];
    private readonly Dictionary<string, float> _applied = [];

    public sealed record Stack(Item Item, int Count)
    {
        /// <summary>Goes with the item from its purchase to its sale.</summary>
        public Memory Memory { get; init; } = new();
    }

    /// <summary>What an item keeps in mind for its effects.</summary>
    public sealed class Memory
    {
        /// <summary>Values that the item gives beside those of its file, and that change with the game.</summary>
        public Dictionary<string, float> Grown { get; } = [];
        public float? NextGrowth { get; set; }
        /// <summary>Uses of its effect that are ready, for the effects "with a 3 second cooldown".</summary>
        public int Charges { get; set; }
        public float? NextCharge { get; set; }
        public int Level { get; set; }
        public float? NextIncome { get; set; }
    }

    /// <summary>A slot has new content; null when it is now empty.</summary>
    public event Action<int, Stack?>? Changed;
    public event Action<int, int>? Swapped;

    public Stack? this[int slot] => slot >= 0 && slot < _slots.Length ? _slots[slot] : null;
    public IEnumerable<(int Slot, Stack Stack)> All => _slots.Select((stack, slot) => (slot, stack!)).Where(s => s.Item2 is not null);
    public bool Has(int item) => _slots.Any(stack => stack?.Item.Id == item);
    public int CountOf(int item) => _slots.Sum(stack => stack?.Item.Id == item ? stack.Count : 0);

    public void GiveRecall() { if (catalog.Find(RecallItem) is { } recall) Set(RecallSlot, new(recall, 1)); }

    /// <summary>Buys an item, using the parts that are already there. False when it is not possible.</summary>
    public bool Buy(int id)
    {
        if (catalog.Find(id) is not { InStore: true } item) return false;
        var before = _slots.Take(Size).Where(stack => stack is not null).Select(stack => stack!.Item.Id).ToList();
        var left = before.ToList();
        var cost = catalog.Cost(item, left);
        if (owner.Gold < cost) return false;

        var used = before.ToList();
        foreach (var kept in left) used.Remove(kept);
        var stacked = Array.FindIndex(_slots, 0, Size, stack => stack?.Item == item && stack.Count < item.MaxStack);
        var free = stacked >= 0 ? stacked : Array.FindIndex(_slots, 0, Size, stack => stack is null || used.Contains(stack.Item.Id) && stack.Count == 1);
        if (free < 0) return false;

        owner.Gold -= cost;
        foreach (var part in used) TakeOne(Array.FindIndex(_slots, 0, Size, stack => stack?.Item.Id == part));
        Set(free, new(item, (_slots[free]?.Count ?? 0) + 1));
        return true;
    }

    /// <summary>Sells one item of a slot.</summary>
    public bool Sell(int slot)
    {
        if (slot is < 0 or >= Size || _slots[slot] is not { Item.CanBeSold: true } stack) return false;
        owner.Gold += catalog.SellPrice(stack.Item);
        TakeOne(slot);
        return true;
    }

    public bool Swap(int from, int to)
    {
        if (from is < 0 or >= Size || to is < 0 or >= Size || from == to || _slots[from] is null) return false;
        (_slots[from], _slots[to]) = (_slots[to], _slots[from]);
        Swapped?.Invoke(from, to);
        return true;
    }

    /// <summary>To call after a change of what items have in mind.</summary>
    public void Refresh() => ApplyStats();

    /// <summary>After a use. The client takes the item away by itself, so nothing is told.</summary>
    public void Used(int slot)
    {
        if (this[slot] is not { Item.IsConsumed: true } stack) return;
        _slots[slot] = stack.Count > 1 ? stack with { Count = stack.Count - 1 } : null;
        ApplyStats();
    }

    /// <summary>Each item that earns gold does so every ten seconds from its own purchase on (scripts of September 2009), also for the dead.</summary>
    public void Earn(float time)
    {
        foreach (var (_, stack) in All)
        {
            if (ItemPassives.Income(stack.Item.Id) is var gold && gold == 0) continue;
            stack.Memory.NextIncome ??= time + IncomePeriod;
            if (time < stack.Memory.NextIncome) continue;
            stack.Memory.NextIncome += IncomePeriod;
            owner.Gold += gold * stack.Count;
        }
    }

    private void TakeOne(int slot) => Set(slot, _slots[slot] is { Count: > 1 } stack ? stack with { Count = stack.Count - 1 } : null);

    private void Set(int slot, Stack? stack)
    {
        _slots[slot] = stack;
        ApplyStats();
        Changed?.Invoke(slot, stack);
    }

    private void ApplyStats()
    {
        var totals = new Dictionary<string, float>();
        foreach (var (_, stack) in All)
            foreach (var (stat, amount) in stack.Item.Stats)
                // "UNIQUE Passive: Enhanced Movement": the fastest boots count, the others do not add up.
                totals[stat] = stat == "FlatMovementSpeedMod" ? Math.Max(totals.GetValueOrDefault(stat), amount) : totals.GetValueOrDefault(stat) + amount * stack.Count;
        foreach (var (stat, amount) in All.SelectMany(s => s.Stack.Memory.Grown)) totals[stat] = totals.GetValueOrDefault(stat) + amount;
        foreach (var item in All.Select(s => s.Stack.Item.Id).Distinct())
            if (ItemPassives.Of(item) is var (name, bonus)) totals[name] = totals.GetValueOrDefault(name) + bonus;
        foreach (var stat in totals.Keys.Union(_applied.Keys).ToArray())
        {
            var (now, then) = (totals.GetValueOrDefault(stat), _applied.GetValueOrDefault(stat));
            if (now == then) continue;
            owner.AddForever(stat, now - then);
            _applied[stat] = now;
        }
    }
}
