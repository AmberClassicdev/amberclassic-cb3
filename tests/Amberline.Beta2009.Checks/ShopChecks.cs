using System.Buffers.Binary;
using System.Numerics;
using Amberline.Beta2009;

/// <summary>Rules of the shop, on the items of the client.</summary>
internal static class ShopChecks
{
    private const int Boots = 1001, FaerieCharm = 1004, Potion = 2003, Recall = 2001, Swiftness = 3009, ManaManipulator = 3037, SoulShroud = 3099, Shroud = 3024, Rune = 5000;

    private sealed class Purse(float gold) : IItemOwner
    {
        public float Gold { get; set; } = gold;
        public readonly Dictionary<string, float> Stats = [];
        public void AddForever(string stat, float amount) => Stats[stat] = Stats.GetValueOrDefault(stat) + amount;
        public string Text => string.Join(" ", Stats.Where(s => MathF.Abs(s.Value) > 1e-3f).OrderBy(s => s.Key).Select(s => $"{s.Key}={s.Value:0.###}"));
    }

    public static void Run(ClientData data, World world, Action<string, bool, string> check)
    {
        var catalog = new ItemCatalog(data);
        (Inventory Bag, Purse Purse) New(float gold = 1e6f) { var purse = new Purse(gold); return (new Inventory(catalog, purse), purse); }

        {
            var (bag, purse) = New();
            for (var i = 0; i < 3; i++) bag.Buy(FaerieCharm);
            var before = purse.Gold;
            var bought = bag.Buy(ManaManipulator);
            check("a recipe uses its parts and asks only the rest", bought && bag[0]?.Item.Id == ManaManipulator && bag[1] is null && bag[2]?.Item.Id == FaerieCharm && before - purse.Gold == catalog.Find(ManaManipulator)!.Price, $"{before - purse.Gold:0} gold");
            before = purse.Gold;
            bag.Buy(SoulShroud);
            check("a part of a part counts", before - purse.Gold == 650 + 1100 && bag[0]?.Item.Id == SoulShroud, $"{before - purse.Gold:0} gold");
        }
        {
            var (bag, purse) = New();
            for (var i = 0; i < 6; i++) bag.Buy(Boots);
            var gold = purse.Gold;
            check("a full bag refuses, for free", !bag.Buy(Boots) && purse.Gold == gold, "");
            check("boots do not add up", purse.Stats["FlatMovementSpeedMod"] == 50, purse.Text);
            check("a recipe fits in a full bag when a part leaves", bag.Buy(Swiftness) && purse.Stats["FlatMovementSpeedMod"] == 90, purse.Text);
            while (bag.All.FirstOrDefault() is { Stack: not null } first) bag.Sell(first.Slot);
            check("selling everything takes every value back", purse.Text == "", purse.Text);
        }
        {
            var (bag, _) = New();
            check("unknown items, runes and hidden items are not sold", !bag.Buy(0) && !bag.Buy(-1) && !bag.Buy(999999) && !bag.Buy(Rune) && !bag.Buy(Recall), "");
            check("no gold, no item", !New(349).Bag.Buy(Boots) && New(350).Bag.Buy(Boots), "");
            for (var i = 0; i < 10; i++) bag.Buy(Potion);
            check("potions pile up to 9", bag[0]?.Count == 9 && bag[1]?.Count == 1, "");
            for (var i = 0; i < 12; i++) bag.Used(0);
            check("the last potion leaves its slot", bag[0] is null && bag[1]?.Count == 1, "");
        }
        {
            var (bag, purse) = New();
            bag.Buy(Shroud);
            bag.Buy(Shroud);
            check("a unique effect counts once", MathF.Abs(purse.Stats["PercentCooldownMod"] + .2f) < 1e-3f, purse.Text);
        }
        {
            var wrong = new List<int>();
            for (var id = 3000; id < 4000; id++)
            {
                if (catalog.Find(id) is not { InStore: true } item) continue;
                var (whole, wholePurse) = New();
                var (parts, partsPurse) = New();
                whole.Buy(id);
                foreach (var part in item.Parts) parts.Buy(part);
                parts.Buy(id);
                if (wholePurse.Gold != partsPurse.Gold || wholePurse.Text != partsPurse.Text || parts.All.Count() != 1) wrong.Add(id);
            }
            check("every recipe costs and gives the same, in parts or at once", wrong.Count == 0, string.Join(" ", wrong));
        }
        {
            var hero = world.AddHero(Team.Order, "Annie");
            var purse = world.Spells.Of(hero);
            purse.Gold = 1e6f;
            var shop = new Shop(catalog, data, world.Spells, _ => { });
            var bag = shop.Open(hero);
            var random = new Random(1);
            var console = Console.Out;
            Console.SetOut(TextWriter.Null);
            for (var i = 0; i < 100_000; i++)
            {
                var packet = new byte[random.Next(20)];
                random.NextBytes(packet);
                if (packet.Length > 0) packet[0] = (byte)(41 + 2 * random.Next(3));
                if (packet.Length >= 12 && random.Next(2) == 0) BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8), random.Next(1000, 3130));
                else if (packet.Length == 10) (packet[8], packet[9]) = ((byte)random.Next(8), (byte)random.Next(8));
                shop.Receive(hero, packet);
            }
            Console.SetOut(console);
            check("random packets do no harm", bag.All.All(s => s.Stack.Count >= 1 && s.Stack.Count <= s.Stack.Item.MaxStack) && purse.Gold >= 0, $"{bag.All.Count()} slots in use");
            hero.Position = new Vector2(7000, 7000);
            var gold = purse.Gold;
            var buy = new byte[12];
            buy[0] = (byte)PacketId.BuyItemReq;
            BinaryPrimitives.WriteInt32LittleEndian(buy.AsSpan(8), Potion);
            shop.Receive(hero, buy);
            check("nothing is sold far from the shop", purse.Gold == gold, "");
        }
    }
}
