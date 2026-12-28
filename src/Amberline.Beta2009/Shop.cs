using System.Buffers.Binary;
using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>The shop of the map: reads what the players ask, and tells everyone what each champion carries.</summary>
internal sealed class Shop(ItemCatalog catalog, ClientData data, Spells spells, Action<Packet> tellAll)
{
    // The client opens its shop within 1000 of the shop, or when dead. It sees its champion a little ahead of the server or behind.
    private const float Range = 1000, Tolerance = 150;

    private readonly Dictionary<Team, Vector2> _places = new()
    {
        [Team.Order] = data.SceneObject(1, "orderShop01"),
        [Team.Chaos] = data.SceneObject(1, "chaosShop01"),
    };

    private readonly Dictionary<Unit, Inventory> _inventories = [];

    public Inventory? Of(Unit hero) => _inventories.GetValueOrDefault(hero);

    public Inventory Open(Unit hero)
    {
        var inventory = _inventories[hero] = new Inventory(catalog, spells.Of(hero));
        inventory.Changed += (slot, stack) => tellAll(Content(hero, slot, stack));
        inventory.Swapped += (from, to) => tellAll(new Packet(PacketId.SwapItemAns, hero.Id).U8(from).U8(to));
        // After the packets above, because the client takes a new item as ready to use.
        spells.Carry(hero, inventory);
        inventory.GiveRecall();
        return inventory;
    }

    /// <summary>Items that act with time, and those that earn gold.</summary>
    public void Update(float time)
    {
        spells.UpdateItems();
        foreach (var inventory in _inventories.Values) inventory.Earn(time);
    }

    private static Packet Content(Unit hero, int slot, Inventory.Stack? stack) => stack is null
        ? new Packet(PacketId.RemoveItemAns, hero.Id).U8(slot).U8(0)
        : new Packet(PacketId.BuyItemAns, hero.Id).U8(slot).I32(stack.Item.Id).U8(stack.Count);

    /// <summary>What every champion carries, for a player who enters the game.</summary>
    public IEnumerable<Packet> Everything() =>
        (from entry in _inventories from item in entry.Value.All select Content(entry.Key, item.Slot, item.Stack)).Concat(_inventories.Keys.SelectMany(spells.ItemCooldowns));

    public bool IsNear(Unit hero) => hero.IsDead || Vector2.Distance(hero.Position, _places[hero.Team]) <= Range + Tolerance;

    /// <summary>Handles a packet of the shop. False when it is about something else.</summary>
    public bool Receive(Unit hero, ReadOnlySpan<byte> packet)
    {
        var id = packet.Length > 0 ? (PacketId)packet[0] : default;
        if (id is not (PacketId.BuyItemReq or PacketId.RemoveItemReq or PacketId.SwapItemReq)) return false;
        if (Of(hero) is not { } inventory) return true;
        var done = id switch
        {
            PacketId.BuyItemReq when packet.Length >= 12 => IsNear(hero) && inventory.Buy(BinaryPrimitives.ReadInt32LittleEndian(packet[8..])),
            PacketId.RemoveItemReq when packet.Length >= 10 => packet[9] != 0 && IsNear(hero) && inventory.Sell(packet[8]),
            PacketId.SwapItemReq when packet.Length >= 10 => inventory.Swap(packet[8], packet[9]),
            _ => false,
        };
        if (!done) Log.Write("shop", $"{hero.Character}: {id} refused: {Convert.ToHexString(packet[..Math.Min(packet.Length, 12)])}, {hero.Gold:0} gold{(IsNear(hero) ? "" : ", too far from the shop")}");
        return true;
    }
}
