using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>
/// Items in the hands of a champion: their spells, and the effects that are more than a plain value (ItemPassives has the constant ones).
/// The numbers are those of the beta's texts (game_item_description in DATA/Menu/fontconfig_en_US.txt). What the texts leave out, such as
/// the radius of an aura, comes from the item scripts of 30 September 2009 and is marked with "Sept". Buffs are those of the script archive.
/// </summary>
internal sealed partial class Spells
{
    private const int AbyssalScepter = 3001, ArchangelsStaff = 3003, AtmasImpaler = 3005, CatalystTheProtector = 3010, FrozenMallet = 3022, GuardianAngel = 3026,
        RodOfAges = 3027, ChaliceOfHarmony = 3028, InnervatingLocket = 3032, ManaManipulator = 3037, SoulStealer = 3041, Phage = 3044, StarksFervor = 3050,
        RenewalTunic = 3051, Sheen = 3057, SunfireCape = 3068, TearOfTheGoddess = 3070, BlackCleaver = 3071, Bloodthirster = 3072, Thornmail = 3075, Tiamat = 3077,
        WardensMail = 3082, WarmogsArmor = 3083, WitsEnd = 3091, EmblemOfValor = 3097, SoulShroud = 3099, LichBane = 3100, BansheesVeil = 3102, ZephyrisPendant = 3104,
        AegisOfTheLegion = 3105, MadredsRazors = 3106, ForceOfNature = 3109, FrozenHeart = 3110, MercurysTreads = 3111, Malady = 3114, RylaisScepter = 3116, Mourning = 3123;

    private const float AuraPeriod = .9f, AuraTime = 1; // Sept

    /// <summary>Items that work through a buff on their owner for as long as it has them.</summary>
    private static readonly (string Buff, string Type, int[] Items, string? Counter)[] KeptBuffs =
    [
        ("TearOfTheGoddessTrack", "BUFF_Internal", [ArchangelsStaff, TearOfTheGoddess], "TearBonusMana"),
        ("AtmasImpaler", "BUFF_Internal", [AtmasImpaler], null),
        ("Soulsteal", "BUFF_Internal", [SoulStealer], "MagicDamageMod"),
        ("WitsEnd", "BUFF_Internal", [WitsEnd], null),
        ("ForceofNature", "BUFF_Aura", [ForceOfNature], null),
        ("Malady", "BUFF_Internal", [Malady], null),
    ];
    private const float KeptTime = 10;

    private sealed class Bag(Inventory inventory)
    {
        public Inventory Inventory { get; } = inventory;
        public HashSet<string> Kept { get; } = [];
        public float NextAura { get; set; }
        public float NextBurn { get; set; }
        public float NextLocket { get; set; }
    }

    private readonly Dictionary<Fighter, Bag> _bags = [];

    /// <summary>Links a champion to its items: they become spells it can cast, and their effects work.</summary>
    public void Carry(Unit champion, Inventory inventory)
    {
        _library.ChangeItems(UseBetaTexts);
        var fighter = Of(champion);
        _bags[fighter] = new(inventory);
        fighter.ItemUsed = slot =>
        {
            inventory.Used(slot - Fighter.ItemSlots);
            if (inventory[slot - Fighter.ItemSlots] is null) fighter.Slots.Remove(slot);
        };
        inventory.Changed += (slot, stack) =>
        {
            var index = Fighter.ItemSlots + slot;
            if (stack?.Item.SpellName is not { } name || _library.Find(name) is not { } spell) { fighter.Slots.Remove(index); return; }
            // One more of the same: the wait goes on, but the client forgets it when it hears of the item.
            if (!fighter.Slots.TryGetValue(index, out var known) || known.Spell != spell) fighter.Slots[index] = new(spell) { Level = 1 };
            else if (known.ReadyAt > _host.Time) _host.TellOwner(champion, CooldownPacket(champion, index, known));
        };
        inventory.Swapped += (from, to) =>
        {
            var (first, second) = (Fighter.ItemSlots + from, Fighter.ItemSlots + to);
            fighter.Slots.Remove(first, out var one);
            fighter.Slots.Remove(second, out var other);
            if (one is not null) fighter.Slots[second] = one;
            if (other is not null) fighter.Slots[first] = other;
        };
    }

    /// <summary>For a player who enters the game: the items that a champion must still wait for.</summary>
    public IEnumerable<Packet> ItemCooldowns(Unit champion) => Of(champion).Slots
        .Where(s => s.Key is >= Fighter.ItemSlots and < Fighter.ItemSlots + Fighter.ItemSlotCount && s.Value.ReadyAt > _host.Time)
        .Select(s => CooldownPacket(champion, s.Key, s.Value));

    private Packet CooldownPacket(Unit champion, int index, SpellSlot slot) => new Packet(PacketId.SetCooldown, champion.Id).U8(index).F32(slot.ReadyAt - _host.Time);

    /// <summary>
    /// The scripts of September are newer than the beta: elixirs grow with the level there, while the beta writes one number,
    /// and Banshee's Veil comes back after 30 seconds instead of 25.
    /// </summary>
    private void UseBetaTexts()
    {
        Replace("PotionOfGiantStrength", "OnBuffActivate", "Math", "Src2Value", 10, 0);
        Replace("PotionOfGiantStrength", "OnBuffActivate", "Math", "Src2Value", 220, 350);
        Replace("PotionOfElusiveness", "OnBuffActivate", "Math", "Src2Value", .005f, 0);
        Replace("PotionOfElusiveness", "OnBuffActivate", "Math", "Src2Value", .12f, .20f);
        Replace("PotionOfBrilliance", "OnBuffActivate", "Math", "Src2Value", 2, 0);
        Replace("PotionOfBrilliance", "OnBuffActivate", "Math", "Src2Value", 29, 65);
        Replace("BansheesVeil", "BuffOnUpdateStats", "SpellBuffAdd", "Duration", 30, 25);
        // Tear of the Goddess had no limit: the patch of 2 September 2009 "[text not copied]", 600 came later (0.9.25.21).
        Replace("TearOfTheGoddessTrack", "BuffOnSpellCast", "Math", "Src2Value", 600, 1e6f);
        // "Upon killing a Champion": in the beta an assist gives nothing yet. The September text adds it.
        if (_library.ScriptOf("Soulsteal")?.Events.Remove("BuffOnAssist") == true) _library.Changes.Add("Soulsteal BuffOnAssist: in September 2009, not in the beta");

        void Replace(string script, string name, string kind, string parameter, float live, float beta)
        {
            if (_library.ScriptOf(script)?.Events.GetValueOrDefault(name) is not { } blocks) return;
            foreach (var block in All(blocks).Where(b => b.Kind == kind && b.Params.GetValueOrDefault(parameter) is float value && MathF.Abs(value - live) < .0001f))
            {
                block.Params[parameter] = beta;
                _library.Changes.Add($"{script} {kind} {parameter}: {Show(live)} in September 2009, {Show(beta)} in the beta");
            }
        }
        static IEnumerable<Block> All(List<Block> blocks) => blocks.SelectMany(b => All(b.Inner).Prepend(b));
        static string Show(float number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    // Effects that come with time

    /// <summary>To call at each step of the game.</summary>
    public void UpdateItems()
    {
        var now = _host.Time;
        foreach (var (fighter, bag) in _bags)
        {
            // The scripts of September stop only Soul Shroud and Sunfire Cape for a dead owner. Aegis works from the corpse until the patch of 1 December 2010.
            if (!fighter.Unit.IsDead) KeepBuffs(fighter, bag, now);
            Grow(fighter, bag.Inventory, now);
            if (now >= bag.NextAura) { bag.NextAura = now + AuraPeriod; Radiate(fighter, bag, id => id != InnervatingLocket); }
            if (now >= bag.NextLocket && bag.Inventory.CountOf(InnervatingLocket) > 0) { bag.NextLocket = now + 3; Radiate(fighter, bag, id => id == InnervatingLocket); }
            if (now >= bag.NextBurn && !fighter.Unit.IsDead) { bag.NextBurn = now + 1; Burn(fighter, bag); }
        }
    }

    private void KeepBuffs(Fighter fighter, Bag bag, float now)
    {
        var unit = fighter.Unit;
        foreach (var (buff, type, items, counter) in KeptBuffs)
        {
            if (!items.Any(bag.Inventory.Has))
            {
                if (bag.Kept.Remove(buff)) RemoveBuffs(unit, buff, unit, int.MaxValue);
                continue;
            }
            // The count belongs to the item: a new one starts at zero, death changes nothing.
            if (bag.Kept.Add(buff) && counter is not null) fighter.Vars[counter] = 0f;
            Keep(buff, type);
        }

        if (bag.Inventory.Has(GuardianAngel))
        {
            bag.Kept.Add("WillRevive");
            if (fighter.CountBuffs("HasBeenRevived") == 0 && fighter.CountBuffs("GuardianAngel") == 0) Keep("WillRevive", "BUFF_Aura");
        }
        else if (bag.Kept.Remove("WillRevive")) RemoveBuffs(unit, "WillRevive", unit, int.MaxValue);

        if (bag.Inventory.Has(BansheesVeil))
        {
            bag.Kept.Add("BansheesVeil");
            if (fighter.CountBuffs("BansheesVeilTimer") == 0) Keep("BansheesVeil", "BUFF_Aura", new() { ["WillRemove"] = false });
        }
        else if (bag.Kept.Remove("BansheesVeil")) RemoveBuffs(unit, "BansheesVeil", unit, int.MaxValue);

        void Keep(string name, string type, Table? vars = null)
        {
            if (!fighter.Buffs.Any(b => !b.Removed && b.Name == name && b.Caster == unit && b.EndsAt > now + 1)) AddBuff(unit, unit, name, "BUFF_RENEW_EXISTING", type, 1, 1, KeptTime, 0, 1, vars ?? []);
        }
    }

    private void Grow(Fighter fighter, Inventory inventory, float now)
    {
        var changed = false;
        foreach (var (_, stack) in inventory.All)
        {
            var memory = stack.Memory;
            switch (stack.Item.Id)
            {
                case ArchangelsStaff: Set("FlatMagicDamageMod", .02f * fighter.MaxMana); break;
                case ChaliceOfHarmony: Set("PercentMPRegenMod", fighter.MaxMana > 0 ? MathF.Floor(100 * (1 - fighter.Mana / fighter.MaxMana)) / 100 : 0); break;
                case CatalystTheProtector:
                    if (memory.Level != 0 && fighter.Level > memory.Level)
                    {
                        HealAndTell(fighter.Unit, 425);
                        fighter.Mana = Math.Min(fighter.MaxMana, fighter.Mana + 325);
                    }
                    memory.Level = fighter.Level;
                    break;
                // "[text not copied]": the September scripts, under the same text, keep up to two uses and add one every three seconds.
                case Sheen or LichBane or InnervatingLocket:
                    memory.NextCharge ??= now;
                    if (now < memory.NextCharge) break;
                    memory.NextCharge += 3;
                    memory.Charges = Math.Min(2, memory.Charges + 1);
                    break;
                case RodOfAges:
                    memory.NextGrowth ??= now + 60;
                    if (now < memory.NextGrowth) break;
                    memory.NextGrowth += 60;
                    if (memory.Grown.GetValueOrDefault("FlatHPPoolMod") < 300) ShowEffect("RodofAges_itm.troy", 0, fighter.Unit, fighter.Unit, null, "", "");
                    Add("FlatHPPoolMod", 20, 300); Add("FlatMPPoolMod", 20, 300); Add("FlatMagicDamageMod", 2, 30);
                    break;
            }
            void Set(string stat, float value) { if (memory.Grown.GetValueOrDefault(stat) != value) { memory.Grown[stat] = value; changed = true; } }
            void Add(string stat, float amount, float most) => Set(stat, Math.Min(most, memory.Grown.GetValueOrDefault(stat) + amount));
        }
        if (changed) inventory.Refresh();
    }

    private void Radiate(Fighter fighter, Bag bag, Func<int, bool> which)
    {
        const Affects friends = Affects.Friends | Affects.Heroes, enemies = Affects.Enemies | Affects.Heroes, minions = Affects.Minions;
        // The beta writes "nearby enemies" for Abyssal Scepter, Stark's Fervor and Frozen Heart alike, and "allied Champions" where it means champions only.
        // The scripts of September spare minions with the first two, but their texts had then changed to "enemy champions".
        foreach (var item in bag.Inventory.All.Select(s => s.Stack.Item.Id).Where(which).Distinct())
            switch (item) // every radius: Sept
            {
                case AbyssalScepter:
                    Aura(1000, enemies | minions | Affects.Neutral, "AbyssalScepterAura", new() { ["MagicResistanceMod"] = -30f });
                    Aura(100, Affects.Friends | Affects.AlwaysSelf, "AbyssalScepterAuraSelf", []); // the sign on the owner, and on whoever of its side stands on it
                    break;
                case InnervatingLocket: // Sept: given every 3 s for 3.1 s, unlike the others
                    Aura(800, friends, "ManaManipulatorAuraFriend", new() { ["ManaRegenBonus"] = 9 / 5f }, "ManaManipulatorAuraSelf", 3.1f);
                    break;
                case ManaManipulator: Aura(800, friends, "ManaManipulatorAuraFriend", new() { ["ManaRegenBonus"] = 7.2f / 5 }, "ManaManipulatorAuraSelf"); break;
                case StarksFervor:
                    Aura(1200, friends, "RallyingBannerAura", new() { ["LifeStealMod"] = .20f, ["AttackSpeedMod"] = .25f, ["HealthRegenMod"] = 30 / 5f });
                    Aura(1200, enemies | minions | Affects.Neutral, "RallyingBanner", new() { ["ArmorMod"] = -25f });
                    break;
                case EmblemOfValor: Aura(1200, friends, "EmblemOfValor", [], "EmblemOfValorParticle"); break;
                case SoulShroud when !fighter.Unit.IsDead: Aura(1000, friends, "Apocalypse", new() { ["CooldownReduction"] = -.15f, ["ManaRegenMod"] = 12 / 5f }); break;
                case ZephyrisPendant: Aura(800, friends | minions, "PendantofZephirisAuraFriend", new() { ["ArmorBonus"] = 25f, ["MagicResistBonus"] = 30f }, "PendantofZephirisAuraSelf"); break;
                case AegisOfTheLegion:
                    // The beta has two texts for it. This is the one of the shop, which the script agrees with; the other says 25, 30 and 12.
                    Aura(800, friends | minions, "AegisoftheLegionAuraFriend", new() { ["ArmorBonus"] = 35f, ["MagicResistBonus"] = 40f, ["DamageBonus"] = 8f }, "AegisoftheLegionAuraSelf");
                    break;
                case FrozenHeart: Aura(1000, enemies | minions | Affects.Neutral, "FrozenHeartAura", []); break;
            }

        // Unique: the same aura from two champions counts once. Some have one buff for the owner and another for its friends (Sept), so an owner has
        // its own and that of one friend. Players still describe it so in 2013 (mobafire, "Auras").
        void Aura(float radius, Affects affects, string buff, Table vars, string? own = null, float seconds = AuraTime)
        {
            foreach (var unit in Around(fighter.Unit, fighter.Unit.Position, radius, affects))
            {
                var given = unit == fighter.Unit && own is not null ? own : buff;
                if (Of(unit).Buffs.Any(b => !b.Removed && b.Caster != fighter.Unit && b.Name == given)) continue;
                AddBuff(unit, fighter.Unit, given, "BUFF_RENEW_EXISTING", "BUFF_Aura", 1, 1, seconds, 0, 1, vars);
            }
        }
    }

    private void Burn(Fighter fighter, Bag bag)
    {
        var capes = bag.Inventory.CountOf(SunfireCape);
        if (capes == 0) return;
        var unit = fighter.Unit;
        for (var i = 0; i < capes; i++)
            foreach (var near in Around(unit, unit.Position, 400, Affects.Enemies | Affects.Neutral | Affects.Minions | Affects.Heroes)) // Sept: 400
                AddBuff(near, unit, "SunfireCapeAura", "BUFF_REPLACE_EXISTING", "BUFF_Damage", 1, 1, 1.05f, 0, 1, new() { ["DamageAmount"] = 40f });
        AddBuff(unit, unit, "SunfireCloakParticle", "BUFF_RENEW_EXISTING", "BUFF_Internal", 1, 1, 1.1f, 0, 1, []);
    }

    // Effects that answer an event

    private void ItemsHear(Fighter fighter, string name, Action<Context> fill, Cast? cast, Action<Context>? after)
    {
        if (!_bags.TryGetValue(fighter, out var bag)) return;
        if (name is not ("BuffOnHitUnit" or "BuffOnBeingHit" or "BuffOnPreDamage" or "BuffOnSpellCast" or "BuffOnKill" or "BuffOnDeath")) return;
        var context = new Context("items", fighter.Unit, fighter) { Cast = cast, CasterFighter = fighter };
        fill(context);
        var met = new HashSet<int>();
        foreach (var (_, stack) in bag.Inventory.All.ToArray())
        {
            var isFirst = met.Add(stack.Item.Id); // for the effects marked UNIQUE
            switch (name)
            {
                case "BuffOnHitUnit": Hits(fighter, stack, isFirst, context); break;
                case "BuffOnBeingHit": IsHit(fighter, stack, isFirst, context); break;
                case "BuffOnPreDamage":
                    if (isFirst && stack.Item.Id == Thornmail) Reflect(fighter, context);
                    if (isFirst && stack.Item.Id == GuardianAngel) Survive(fighter, context);
                    break;
                case "BuffOnSpellCast": Casts(fighter, stack, isFirst, cast!); break;
                case "BuffOnKill": Kills(stack, context); break;
                case "BuffOnDeath": if (stack.Item.Id == Bloodthirster) stack.Memory.Grown.Clear(); break;
            }
        }
        if (name is "BuffOnKill" or "BuffOnDeath") bag.Inventory.Refresh();
        if (name == "BuffOnDeath") RemoveBuffs(fighter.Unit, "TrueSight", null, int.MaxValue); // "until you die"
        // A ward cannot be thrown further than its spell allows. The client says where; it is not to be believed.
        if (name == "BuffOnSpellCast" && cast is { Slot: >= Fighter.ItemSlots and < Fighter.ItemSlots + Fighter.ItemSlotCount, Spell.Aim: Aim.Location }
            && cast.At - fighter.Unit.Position is var way && way.Length() > cast.Range) cast.At = fighter.Unit.Position + Vector2.Normalize(way) * cast.Range;
        after?.Invoke(context);
    }

    private static bool Landed(Context context) => context.Get("HitResult") is ScriptName { Text: not ("HIT_Miss" or "HIT_Dodge") };

    private void Hits(Fighter fighter, Inventory.Stack stack, bool isFirst, Context context)
    {
        if (!Landed(context) || context.Get("Target") is not Unit { IsBuilding: false } target || context.Get("DamageAmount") is not float amount) return;
        var unit = fighter.Unit;
        var isMelee = unit.MissileSpeed == 0;
        switch (stack.Item.Id)
        {
            case FrozenMallet when isFirst:
                Slow("FrozenMalletSlow", "BUFF_RENEW_EXISTING", isMelee ? -.4f : -.3f); // Sept: the text gives the time only
                break;
            case Phage when Random.Shared.NextSingle() < .25f:
                AddBuff(target, unit, "Hamstring", "BUFF_RENEW_EXISTING", "BUFF_Slow", 1, 1, 2.5f, 0, 1, new() { ["MoveSpeedMod"] = -.4f });
                Give(target, unit, "Phage", 2.5f, "FlatArmorMod", -15);
                break;
            case BlackCleaver:
                AddBuff(target, unit, "BlackCleaver", "BUFF_STACKS_AND_RENEWS", "BUFF_CombatDehancer", 1, 5, 5, 0, 1, new() { ["ArmorReduction"] = -12f });
                ShowEffect("BlackCleave_itm.troy", 0, target, target, null, "", "");
                break;
            case Tiamat:
                ShowEffect("TiamatMelee_itm.troy", 0, target, target, null, "", "");
                foreach (var near in Around(unit, target.Position, 175, Affects.Enemies | Affects.Neutral | Affects.Minions | Affects.Heroes)) // 0.9.22.16: "185 from 175"; shares: Sept; magic until 10 October 2009, though the text says physical
                    if (near != target) Damage(unit, near, amount * (isMelee ? .5f : .35f), "MAGIC_DAMAGE", "DAMAGESOURCE_PROC");
                break;
            case MadredsRazors when target.Kind is UnitKind.Minion or UnitKind.Monster && // Sept: all but champions and turrets
                Random.Shared.NextSingle() < .15f:
                context.Set("DamageAmount", amount + 500);
                break;
            case Mourning when isFirst && target.Kind == UnitKind.Hero:
                AddBuff(target, unit, "Mourning", "BUFF_RENEW_EXISTING", "BUFF_CombatDehancer", 1, 1, 8, 0, 1, []);
                break;
        }
        void Slow(string buff, string how, float speed) => AddBuff(target, unit, buff, how, "BUFF_Slow", 1, 1, 2.5f, 0, 1, new() { ["MovementSpeedMod"] = speed, ["AttackSpeedMod"] = 0f });
    }

    private void IsHit(Fighter fighter, Inventory.Stack stack, bool isFirst, Context context)
    {
        if (!Landed(context) || context.Get("Attacker") is not Unit attacker || context.Get("DamageAmount") is not float amount) return;
        var unit = fighter.Unit;
        switch (stack.Item.Id)
        {
            case RenewalTunic when isFirst: AddBuff(unit, unit, "RenewalTunic", "BUFF_RENEW_EXISTING", "BUFF_Heal", 1, 1, 5, 0, 1, []); break;
            case WardensMail when !attacker.IsBuilding && Random.Shared.NextSingle() < .2f:
                AddBuff(attacker, unit, "Slow", "BUFF_REPLACE_EXISTING", "BUFF_Slow", 1, 1, 3, 0, 1, new() { ["MoveSpeedMod"] = -.35f, ["AttackSpeedMod"] = -.35f });
                break;
        }
    }

    /// <summary>Thornmail: "20% of damage taken", so after armor. The patch of 29 September 2009 made it "damage calculated before armor".</summary>
    private void Reflect(Fighter fighter, Context context)
    {
        if (context.DamageSource != "DAMAGESOURCE_ATTACK" || context.Get("Attacker") is not Unit { IsBuilding: false } attacker || context.Get("DamageAmount") is not float amount) return;
        ShowEffect("Thornmail_tar.troy", 0, attacker, fighter.Unit, null, "", "");
        Damage(fighter.Unit, attacker, Math.Max(15, .2f * amount), "MAGIC_DAMAGE", "DAMAGESOURCE_REACTIVE");
    }

    private void Casts(Fighter fighter, Inventory.Stack stack, bool isFirst, Cast cast)
    {
        if (cast.Spell.Script?.Is("DoesntTriggerSpellCasts") == true || cast.IsAttack) return;
        var (unit, memory) = (fighter.Unit, stack.Memory);
        switch (stack.Item.Id)
        {
            // 0.9.22.15: no wait between two uses, and 6 seconds to strike instead of 4. The buff slows and ends itself.
            case RylaisScepter: AddBuff(unit, unit, "Rylais", "BUFF_REPLACE_EXISTING", "BUFF_CombatEnchancer", 1, 1, 6, 0, 1, []); break;
            case Sheen when isFirst && memory.Charges > 0:
                memory.Charges--;
                AddBuff(unit, unit, "Sheen", "BUFF_REPLACE_EXISTING", "BUFF_CombatEnchancer", 1, 1, 10, 0, 1, new() { ["BaseDamage"] = unit.AttackDamage - fighter["FlatPhysicalDamageMod"] });
                break;
            case LichBane when isFirst && memory.Charges > 0:
                memory.Charges--;
                AddBuff(unit, unit, "LichBane", "BUFF_REPLACE_EXISTING", "BUFF_CombatEnchancer", 1, 1, 10, 0, 1, new() { ["AbilityPower"] = fighter.AbilityPower });
                break;
            case InnervatingLocket when isFirst && memory.Charges > 0:
                foreach (var near in Around(unit, unit.Position, 900, Affects.Friends | Affects.Minions | Affects.Heroes)) // Sept: 900
                {
                    // Like the script: nothing for those who lack nothing, and each champion helped costs one use.
                    var champion = near.Kind == UnitKind.Hero ? Known(near) : null;
                    if (near.Health >= near.MaxHealth && (champion is null || champion.Mana >= champion.MaxMana)) continue;
                    if (champion is not null) memory.Charges--;
                    ShowEffect("InnervatingLocket_itm.troy", 0, near, near, null, "", "");
                    AddBuff(near, unit, "InnervatingLocketBuff", "BUFF_RENEW_EXISTING", "BUFF_CombatEnchancer", 1, 1, 1.9f, 0, 1, []);
                }
                break;
        }
    }

    private static void Kills(Inventory.Stack stack, Context context)
    {
        if (context.Get("Target") is not Unit { Kind: UnitKind.Hero or UnitKind.Minion or UnitKind.Monster } victim) return;
        var isHero = victim.Kind == UnitKind.Hero;
        switch (stack.Item.Id)
        {
            case Bloodthirster: Add("FlatPhysicalDamageMod", 1, 40); Add("PercentLifeStealMod", .0025f, .10f); break;
            case WarmogsArmor: Add("FlatHPPoolMod", isHero ? 40 : 4, 500); Add("FlatHPRegenMod", (isHero ? 5 : .5f) / 5, 62.5f / 5); break;
        }
        void Add(string stat, float amount, float most) => stack.Memory.Grown[stat] = Math.Min(most, stack.Memory.Grown.GetValueOrDefault(stat) + amount);
    }

    /// <summary>Guardian Angel: what would have killed leaves one point of health, and four seconds later half of it is back.</summary>
    private void Survive(Fighter fighter, Context context)
    {
        var unit = fighter.Unit;
        if (context.DamageSource == "DAMAGESOURCE_INTERNALRAW" || !Landed(context) || fighter.CountBuffs("WillRevive") == 0 || fighter.CountBuffs("GuardianAngel") > 0) return;
        // Armor and resistance are already taken off here, and like the script this compares with what is left.
        if (context.Get("DamageAmount") is not float amount || amount < unit.Health) return;
        context.Set("DamageAmount", Math.Max(0, unit.Health - 1)); // Sept: so the blow counts and is shown for what it really took
        AddBuff(unit, unit, "GuardianAngel", "BUFF_REPLACE_EXISTING", "BUFF_Internal", 1, 1, 4, 0, 1, []);
    }

    private void HealAndTell(Unit unit, float amount)
    {
        Heal(unit, amount);
        _host.Tell(unit, new Packet(PacketId.ApplyHeal, unit.Id).F32(unit.MaxHealth).F32(amount));
    }

    /// <summary>A change of one value for some seconds that no script of the archive describes. The client does not show it.</summary>
    private void Give(Unit target, Unit source, string name, float seconds, string stat, float amount)
    {
        RemoveBuffs(target, name, null, int.MaxValue);
        var script = new Script(name);
        script.Events["BuffOnUpdateStats"] = [new("IncStat", new() { ["Stat"] = new ScriptName("Inc" + stat), ["TargetVar"] = "Owner", ["Delta"] = amount }, [])];
        var fighter = Of(target);
        fighter.Buffs.Add(new(name, script, target, source, "BUFF_CombatDehancer", 1, []) { EndsAt = _host.Time + seconds, NextUpdate = _host.Time });
        fighter.StatsChanged = true;
    }

    /// <summary>
    /// Utility Mastery (135): the buffs of the elders and of Baron Nashor last 15 % longer for each rank, as the beta's text says. Its script of September
    /// only lengthens what a neutral unit gives, while the elders' own scripts name the killer as the giver, so there it would do nothing.
    /// </summary>
    private float LengthenedByMastery(Unit owner, string name, float duration) =>
        name.ToLowerInvariant() is "crestoftheancientgolem" or "blessingofthelizardelder" or "exaltedwithbaronnashor" && Known(owner)?.Talents.Find(t => t.Id == 135) is { } mastery
            ? duration * (1 + .15f * mastery.Rank) : duration;

    /// <summary>Mercury's Treads: effects that hold an enemy of their caster end sooner.</summary>
    private float ShortenedByItems(Unit owner, Unit caster, string type, float duration) =>
        owner.Team != caster.Team && Known(owner) is { } fighter && _bags.TryGetValue(fighter, out var bag) && bag.Inventory.Has(MercurysTreads)
        && type is "BUFF_Snare" or "BUFF_Slow" or "BUFF_Fear" or "BUFF_Net" or "BUFF_Sleep" or "BUFF_Stun" or "BUFF_Taunt" ? duration * (1 - .35f) : duration;
}
