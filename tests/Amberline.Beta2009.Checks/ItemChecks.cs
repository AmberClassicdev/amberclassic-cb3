using System.Numerics;
using System.Text.RegularExpressions;
using Amberline.Beta2009;

/// <summary>Effects of the items on champions in a game, without clients. Needs the archive of spell scripts.</summary>
internal static class ItemChecks
{
    public static void Run(ClientData data, string gameFolder, Func<(World World, Recorder Seen)> newGame, Action<string, bool, string> check)
    {
        var catalog = new ItemCatalog(data);
        Scene New() => new(data, catalog, newGame());
        bool Near(float a, float b, float by = .5f) => MathF.Abs(a - b) <= by;

        {
            var s = New();
            var (health, power) = (s.Annie.MaxHealth, s.Me.AbilityPower);
            s.Give(3027);
            s.Wait(.5f);
            check("a bought item changes the champion", Near(s.Annie.MaxHealth, health + 450) && Near(s.Me.AbilityPower, power + 50), $"health {health:0} to {s.Annie.MaxHealth:0}, power {power:0} to {s.Me.AbilityPower:0}");
            s.Wait(121);
            check("Rod of Ages grows every minute", Near(s.Annie.MaxHealth, health + 490) && Near(s.Me.AbilityPower, power + 54), $"after 2 minutes: health +{s.Annie.MaxHealth - health:0}, power +{s.Me.AbilityPower - power:0}");
            s.Bag.Sell(0);
            s.Wait(.5f);
            check("a sold item takes back all it gave", Near(s.Annie.MaxHealth, health) && Near(s.Me.AbilityPower, power), $"health {s.Annie.MaxHealth:0}, power {s.Me.AbilityPower:0}");
        }
        foreach (var (item, what) in new[] { (2003, "health"), (2004, "mana") })
        {
            var a = New(); var b = New();
            foreach (var s in new[] { a, b }) { s.Give(item); s.Give(item); s.Annie.Health = 100; s.Me.Mana = 10; }
            a.Use(0);
            a.Wait(21); b.Wait(21);
            var gained = item == 2003 ? a.Annie.Health - b.Annie.Health : a.Me.Mana - b.Me.Mana;
            check($"a potion gives {what} and is used up", a.Bag[0]?.Count == 1 && b.Bag[0]?.Count == 2 && gained >= (item == 2003 ? 185 : 90) && gained <= (item == 2003 ? 201 : 101), $"{gained:0} more than without, {a.Bag[0]?.Count} left");
        }
        {
            var s = New();
            s.Give(2003);
            s.Use(0);
            check("a potion at full health is refused and kept", s.Bag[0]?.Count == 1, "");
            s.Annie.Health = 100;
            s.Use(0);
            s.Use(0);
            check("the last potion empties the slot", s.Bag[0] is null && !s.Me.Slots.ContainsKey(4), "");
        }
        {
            var s = New();
            var (health, damage, power, crit) = (s.Annie.MaxHealth, s.Annie.AttackDamage, s.Me.AbilityPower, s.Me.CritChance);
            foreach (var elixir in new[] { 2037, 2038, 2039 }) s.Give(elixir);
            for (var i = 0; i < 3; i++) { s.Use(i); s.Wait(.5f); }
            check("elixirs give the numbers of the beta", Near(s.Annie.MaxHealth, health + 350) && Near(s.Annie.AttackDamage, damage + 20) && Near(s.Me.AbilityPower, power + 65) && Near(s.Me.CritChance, crit + .2f, .001f) && Near(s.Me.CooldownFactor, .9f, .001f),
                $"health +{s.Annie.MaxHealth - health:0}, damage +{s.Annie.AttackDamage - damage:0}, power +{s.Me.AbilityPower - power:0}, critical +{s.Me.CritChance - crit:0.00}, cooldowns x{s.Me.CooldownFactor:0.00}");
            s.Wait(241);
            check("elixirs end after 4 minutes", Near(s.Annie.MaxHealth, health) && Near(s.Me.AbilityPower, power) && Near(s.Me.CooldownFactor, 1, .001f), "");
        }
        {
            var s = New();
            s.Bag.GiveRecall();
            s.Use(6);
            s.Wait(5);
            var early = s.Annie.Position == s.Place;
            s.Wait(5);
            check("recall takes 8 s and leads home", early && Vector2.Distance(s.Annie.Position, s.World.SpawnOf(Team.Order)) < 100 && s.Bag.Has(2001), $"{Vector2.Distance(s.Annie.Position, s.World.SpawnOf(Team.Order)):0} from the spawn");
        }
        {
            var s = New();
            s.Bag.GiveRecall();
            s.World.Spells.Abandon(s.Annie);
            s.Wait(5);
            var early = s.Annie.Position == s.Place;
            s.Wait(5);
            check("a champion whose player is gone recalls", early && Vector2.Distance(s.Annie.Position, s.World.SpawnOf(Team.Order)) < 100, $"{Vector2.Distance(s.Annie.Position, s.World.SpawnOf(Team.Order)):0} from the fountain");
        }
        {
            // The client stops with an error when the number of an effect that it is ending comes again.
            var s = New();
            s.Bag.GiveRecall();
            s.Use(6);
            s.Wait(2);
            var (numbers, ended) = (new List<uint>(), new List<uint>());
            void Look() => s.World.Spells.ShowLasting(s.Annie, s.Annie, afresh: false, packet =>
            {
                var bytes = packet.ToArray();
                if (bytes[0] == (byte)PacketId.CreateEffects) numbers.Add(BitConverter.ToUInt32(bytes, bytes.Length - 32));
                if (bytes[0] == (byte)PacketId.KillEffect) ended.Add(BitConverter.ToUInt32(bytes, 8));
            });
            for (var i = 0; i < 3; i++) Look();
            check("the light of a recall seen again has a new number each time", numbers.Count == 3 && numbers.Distinct().Count() == 3 && ended.Count == 3 && ended.Skip(1).SequenceEqual(numbers.Take(2)) && !numbers.Contains(ended[0]),
                $"{string.Join(", ", numbers.Select(n => $"{n:x}"))}");
            s.Wait(8);
            Look();
            check("the light of a recall that succeeded is not shown again", numbers.Count == 3, "");
        }
        {
            var s = New();
            s.Bag.GiveRecall();
            s.Use(6);
            s.Wait(2);
            s.World.Spells.Damage(s.Ryze, s.Annie, 10, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL");
            s.Wait(9);
            check("damage ends a recall", s.Annie.Position == s.Place, "");
        }
        {
            var s = New();
            s.Give(2043);
            s.World.Spells.Request(s.Annie, 4, s.Place + new Vector2(700, 0), s.Place + new Vector2(700, 0), 0);
            s.Wait(.5f);
            check("a ward too far away waits for its owner to walk there", s.Bag[0] is not null, "");
            s.Wait(2);
            var ward = s.World.Units.FirstOrDefault(u => u.Character == "SightWard");
            check("and stands at most 300 away", ward is not null && Vector2.Distance(ward.Position, s.Annie.Position) is > 200 and < 310 && s.Bag[0] is null, ward is null ? "no ward" : $"{Vector2.Distance(ward.Position, s.Annie.Position):0}");
            s.Wait(4);
            check("the ward becomes invisible to the enemy", ward is not null && ward.IsSeenBy(Team.Order) && !ward.IsSeenBy(Team.Chaos), "");
            var oracle = s.Bag2;
            oracle.Buy(2042);
            s.World.Spells.Request(s.Ryze, 4, s.Ryze.Position, s.Ryze.Position, 0);
            s.Wait(.5f);
            check("Oracle's Elixir reveals it", ward?.IsSeenBy(Team.Chaos) == true, "");
            s.World.Spells.Damage(s.Annie, s.Ryze, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_SPELL");
            s.Wait(.5f);
            check("Oracle's Elixir ends with death", s.World.Spells.Of(s.Ryze).CountBuffs("TrueSight") == 0, "");
            s.Wait(180);
            check("the ward lasts 3 minutes", ward is not null && !s.World.Units.Contains(ward), "");
        }
        {
            // The client gives the ward its own sight, 1350 like any unit without a value of its own (Game.cfg); the 1100 of the script are for what is hidden.
            var s = New();
            s.Give(2043);
            var place = s.Place + new Vector2(200, 0);
            s.World.Spells.Request(s.Annie, 4, place, place, 0);
            s.Wait(1);
            var ward = s.World.Units.First(u => u.Character == "SightWard");
            s.World.Spells.GiveBuff(s.Ryze, s.Ryze, "Stun", 100);
            var way = Vector2.Normalize(new Vector2(1, 1));
            bool Seen(float distance)
            {
                s.Annie.Path.Clear(); s.Annie.Position = s.Friend.Position = s.World.SpawnOf(Team.Order);
                s.Ryze.Path.Clear(); s.Ryze.Position = ward.Position + way * distance; s.Wait(.3f);
                return s.Ryze.IsSeenBy(Team.Order);
            }
            var plain = (Seen(1320), Seen(1380));
            s.World.Spells.GiveBuff(s.Ryze, s.Ryze, "Stealth", 100); s.Wait(.3f);
            var hidden = (Seen(1070), Seen(1130));
            check("Vision Ward sees at 1350, and the hidden at 1100", plain == (true, false) && hidden == (true, false), $"{plain} {hidden}");
        }
        {
            var s = New();
            s.Give(3057);
            s.Wait(.5f);
            s.World.Spells.Upgrade(s.Annie, 0);
            s.Hit(1);
            var plain = s.LastHit;
            s.World.Spells.Request(s.Annie, 0, s.Ryze.Position, s.Ryze.Position, s.Ryze.Id);
            s.Wait(1);
            s.Hit(1);
            check("Sheen doubles the base damage of the next blow", s.LastHit > plain * 1.7f && s.LastHit < plain * 2.3f, $"{plain:0.0} then {s.LastHit:0.0}");
            s.Hit(1);
            check("and only of that one", Near(s.LastHit, plain, 1), $"{s.LastHit:0.0}");
        }
        {
            var s = New();
            s.Give(3071);
            s.Wait(.5f);
            var armor = s.Ryze.Armor;
            s.Hit(7);
            s.Wait(.5f);
            check("Black Cleaver takes 12 armor five times", Near(s.Ryze.Armor, armor - 60), $"{armor:0} to {s.Ryze.Armor:0}");
            s.Wait(5.5f);
            check("for 5 seconds", Near(s.Ryze.Armor, armor), "");
        }
        {
            var s = New();
            s.Give(3022);
            s.Wait(.5f);
            var speed = s.Ryze.Speed;
            s.Hit(1);
            s.Wait(.5f);
            check("Frozen Mallet slows", s.Ryze.Speed < speed * .75f, $"{speed:0} to {s.Ryze.Speed:0}");
            s.Bag2.Buy(3111);
            s.Wait(4);
            s.Hit(1);
            s.Wait(1.8f);
            check("Mercury's Treads shorten it by 35 %", Near(s.Ryze.Speed, speed + 70), $"{s.Ryze.Speed:0} after 1.8 s of 2.5");
        }
        {
            var s = New();
            s.Give(3075);
            s.Wait(.5f);
            var count = s.Seen.Hits.Count;
            s.World.Spells.AttackLands(s.Ryze, s.Annie);
            var back = s.Seen.Hits.Skip(count).Where(h => h.Source == s.Annie).Sum(h => h.Damage);
            var resist = 100 / (100 + s.World.Spells.Of(s.Ryze).MagicResist);
            check("Thornmail gives back 15 at least", Near(back, 15 * resist, .3f), $"{back:0.0} after resistance, blow of {s.Ryze.AttackDamage:0}");
            s.World.Spells.Of(s.Annie).AddForever("FlatHPPoolMod", 5000);
            s.Wait(.5f);
            s.Annie.Health = s.Annie.MaxHealth;
            count = s.Seen.Hits.Count;
            s.World.Spells.Damage(s.Ryze, s.Annie, 1000, "PHYSICAL_DAMAGE", "DAMAGESOURCE_ATTACK");
            var (taken, given) = (s.Seen.Hits.Skip(count).First(h => h.Target == s.Annie).Damage, s.Seen.Hits.Skip(count).First(h => h.Target == s.Ryze).Damage);
            check("Thornmail gives back 20 % of what is left after armor", taken < 700 && Near(given, .2f * taken * resist, .5f), $"{taken:0} taken, {given:0} given back");
        }
        {
            var s = New();
            s.Give(3116);
            s.World.Spells.Upgrade(s.Annie, 0);
            s.Wait(.5f);
            var speed = s.Ryze.Speed;
            bool Armed() => s.Me.CountBuffs("Rylais") > 0;
            void Cast() { s.Me.Mana = s.Me.MaxMana; s.Me.Slots[0].ReadyAt = 0; s.World.Spells.Request(s.Annie, 0, s.Ryze.Position, s.Ryze.Position, s.Ryze.Id); s.Wait(1); }
            Cast();
            var ready = Armed();
            s.Hit(1);
            s.Wait(.3f);
            check("Rylai's Scepter: a spell, then the next blow slows by 35 %", ready && !Armed() && Near(s.Ryze.Speed, speed * .65f, 2), $"ready {ready}, {speed:0} to {s.Ryze.Speed:0}");
            s.Wait(4);
            Cast();
            ready = Armed();
            s.Wait(5.5f);
            check("Rylai's Scepter: six seconds to strike", ready && !Armed(), $"ready {ready}, after 6.5 s {Armed()}");
        }
        {
            var s = New();
            s.Give(3077);
            var near = s.World.AddHero(Team.Chaos, "Annie");
            float Splash(float distance) { near.Position = s.Ryze.Position + new Vector2(0, distance); s.Wait(.1f); var count = s.Seen.Hits.Count; s.Hit(1); return s.Seen.Hits.Skip(count).Where(h => h.Target == near).Sum(h => h.Damage); }
            var (inside, outside) = (Splash(150), Splash(190 + near.Radius));
            check("Tiamat splashes in a radius of 175", inside > 0 && outside == 0, $"{inside:0} at 150, {outside:0} at 190 from its edge");
        }
        {
            var s = New();
            s.Give(3001); s.Give(3105); s.Give(3099); s.Give(3027);
            s.Wait(2);
            check("Abyssal Scepter shows its sign on the owner", s.Me.CountBuffs("AbyssalScepterAuraSelf") == 1, "");
            var health = s.Bag.All.First(i => i.Stack.Item.Id == 3027).Stack.Memory.Grown.GetValueOrDefault("FlatHPPoolMod");
            s.World.Spells.Damage(s.Ryze, s.Annie, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_SPELL");
            s.Wait(3);
            var friend = s.World.Spells.Of(s.Friend);
            check("a dead owner still gives Aegis and Abyssal Scepter, not Soul Shroud",
                s.Annie.IsDead && friend.CountBuffs("AegisoftheLegionAuraFriend") == 1 && s.World.Spells.Of(s.Ryze).CountBuffs("AbyssalScepterAura") == 1 && friend.CountBuffs("Apocalypse") == 0,
                $"dead {s.Annie.IsDead}: {string.Join(" ", friend.Buffs.Select(b => b.Name))}; {string.Join(" ", s.World.Spells.Of(s.Ryze).Buffs.Select(b => b.Name))}");
        }
        {
            float Hidden(float distance)
            {
                var s = New();
                s.Give(2043); s.Give2(s.Ryze, 2043);
                s.World.Spells.Request(s.Annie, 4, s.Annie.Position, s.Annie.Position, 0);
                s.Wait(1);
                var ward = s.World.Units.First(u => u.Character == "SightWard");
                s.Ryze.Position = ward.Position + Vector2.Normalize(new(1, 1)) * distance; // along the lane
                s.World.Spells.Request(s.Ryze, 4, s.Ryze.Position, s.Ryze.Position, 0);
                s.Wait(3);
                var other = s.World.Units.First(u => u.Character == "SightWard" && u.Team == Team.Chaos);
                return other.IsSeenBy(Team.Order) ? Vector2.Distance(other.Position, ward.Position) : -Vector2.Distance(other.Position, ward.Position);
            }
            var (near, far) = (Hidden(1050), Hidden(1170));
            check("a Vision Ward shows what is hidden within 1100", near is > 0 and < 1100 && far < -1100, $"{near:0} and {far:0}, less than zero when unseen");
        }
        {
            var s = New();
            s.Give(2043); s.Give(2043);
            void Place() => s.World.Spells.Request(s.Annie, 4, s.Annie.Position, s.Annie.Position, 0);
            int Wards() => s.World.Units.Count(u => u.Character == "SightWard");
            Place(); s.Wait(18); Place(); s.Wait(1);
            var early = Wards();
            s.Wait(2); Place(); s.Wait(1);
            check("20 s between two Vision Wards", early == 1 && Wards() == 2, $"{early} then {Wards()}");
        }
        {
            float Loss(bool whisper)
            {
                var s = New();
                if (whisper) s.Give(3035);
                var turret = s.World.Units.First(u => u.Kind == UnitKind.Turret && u.Team == Team.Chaos);
                turret.Invulnerable = false; turret.Health = turret.MaxHealth;
                s.World.Spells.Damage(s.Annie, turret, 100, "PHYSICAL_DAMAGE", "DAMAGESOURCE_ATTACK");
                return (turret.MaxHealth - turret.Health) * (100 + turret.Armor * (whisper ? .6f : 1)) / 100;
            }
            var (bare, with) = (Loss(false), Loss(true));
            check("Last Whisper ignores 40 % of a turret's armor", bare > 1 && Near(bare, with, .5f), $"{bare:0.0} and {with:0.0} before armor");
        }
        {
            var s = New();
            s.Give(3068);
            s.Wait(.2f);
            var count = s.Seen.Hits.Count;
            s.Wait(5);
            var burns = s.Seen.Hits.Skip(count).Where(h => h.Source == s.Annie && h.Target == s.Ryze).Select(h => h.Damage).ToArray();
            check("Sunfire Cape burns once a second", burns.Length is 5 or 4, string.Join(" ", burns.Select(b => $"{b:0}")));
        }
        {
            var s = New();
            s.Give(3105); s.Give(3110);
            var (armor, haste) = (s.Friend.Armor, s.Ryze.AttackDelay);
            s.Wait(1.5f);
            check("auras reach friends and enemies", Near(s.Friend.Armor, armor + 35) && s.Ryze.AttackDelay > haste * 1.2f, $"armor {armor:0} to {s.Friend.Armor:0}, attack every {haste:0.00} to {s.Ryze.AttackDelay:0.00} s");
            s.Give2(s.Friend, 3105);
            var other = s.World.AddHero(Team.Order, "Annie");
            other.Position = s.Place - new Vector2(200, 100);
            var bare = other.Armor;
            s.Wait(3);
            check("two of the same aura count once, and twice for those who carry it", Near(other.Armor, bare + 35) && Near(s.Friend.Armor, armor + 70), $"{bare:0} to {other.Armor:0}, {armor:0} to {s.Friend.Armor:0}");
            s.Friend.Position = s.World.SpawnOf(Team.Order);
            s.Bag.Sell(0); s.Bag.Sell(1);
            s.Wait(3);
            check("an aura ends with the item", Near(s.Ryze.AttackDelay, haste, .01f), "");
        }
        {
            var s = New();
            s.Give(3026);
            s.Wait(.5f);
            s.Me.Mana = 50;
            s.World.Spells.Damage(s.Ryze, s.Annie, 1e5f, "PHYSICAL_DAMAGE", "DAMAGESOURCE_ATTACK");
            var alive = !s.Annie.IsDead;
            s.World.Spells.Damage(s.Ryze, s.Annie, 1e5f, "PHYSICAL_DAMAGE", "DAMAGESOURCE_ATTACK");
            alive &= !s.Annie.IsDead;
            s.Wait(4.5f);
            check("Guardian Angel gives half of the health back", alive && s.Annie.Health / s.Annie.MaxHealth is > .49f and < .53f && s.Me.CanMove, $"{s.Annie.Health:0} of {s.Annie.MaxHealth:0}");
            s.World.Spells.Damage(s.Ryze, s.Annie, 1e5f, "PHYSICAL_DAMAGE", "DAMAGESOURCE_ATTACK");
            check("but not twice in 5 minutes", s.Annie.IsDead, "");
        }
        {
            var s = New();
            s.Bag2.Buy(3102);
            s.Wait(.5f);
            s.World.Spells.Upgrade(s.Annie, 0);
            void Burn() { s.World.Spells.Request(s.Annie, 0, s.Ryze.Position, s.Ryze.Position, s.Ryze.Id); s.Wait(1.5f); }
            var full = s.Ryze.Health = s.Ryze.MaxHealth;
            Burn();
            var blocked = s.Ryze.Health >= full - 1;
            s.Me.Slots[0].ReadyAt = 0; s.Me.Mana = s.Me.MaxMana;
            Burn();
            check("Banshee's Veil blocks one spell", blocked && s.Ryze.Health < s.Ryze.MaxHealth - 20, $"then {s.Ryze.MaxHealth - s.Ryze.Health:0} lost");
            s.Wait(24);
            check("and comes back after 25 s", s.World.Spells.Of(s.Ryze).CountBuffs("BansheesVeil") == 1, "");
        }
        {
            var s = New();
            s.Give(3070);
            s.Wait(1);
            s.World.Spells.Upgrade(s.Annie, 0);
            var mana = s.Me.MaxMana;
            s.World.Spells.Request(s.Annie, 0, s.Ryze.Position, s.Ryze.Position, s.Ryze.Id);
            s.Wait(1.5f);
            check("Tear of the Goddess adds 4 mana for a cast", Near(s.Me.MaxMana, mana + 4), $"{mana:0} to {s.Me.MaxMana:0}");
        }
        {
            var s = New();
            s.Give(3072); s.Give(3083); s.Give(3041);
            s.Wait(1);
            var (damage, health, power) = (s.Annie.AttackDamage, s.Annie.MaxHealth, s.Me.AbilityPower);
            s.World.Spells.Damage(s.Annie, s.Ryze, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_SPELL");
            s.Wait(.5f);
            check("a champion kill feeds Bloodthirster, Warmog and Soulstealer", Near(s.Annie.AttackDamage, damage + 1) && Near(s.Annie.MaxHealth, health + 40) && Near(s.Me.AbilityPower, power + 10), $"damage +{s.Annie.AttackDamage - damage:0}, health +{s.Annie.MaxHealth - health:0}, power +{s.Me.AbilityPower - power:0}");
            s.World.Spells.Damage(s.Ryze, s.Annie, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_SPELL");
            s.Wait(.5f);
            check("death empties Bloodthirster only", Near(s.Annie.AttackDamage, damage) && Near(s.Annie.MaxHealth, health + 40), "");
        }
        {
            var s = New();
            s.Give(3010);
            s.Wait(.5f);
            s.Annie.Health = 50;
            s.World.Spells.RaiseTo(s.Annie, 2);
            s.Wait(.1f);
            check("Catalyst gives 425 health at a new level", s.Annie.Health is > 470 and < 620, $"50 to {s.Annie.Health:0}");
        }
        {
            var s = New();
            s.Give(3057);
            s.Wait(4); // two uses are ready
            s.World.Spells.Upgrade(s.Annie, 0);
            s.Hit(1);
            var plain = s.LastHit;
            var strong = new List<bool>();
            foreach (var pause in new[] { 0f, 0, 0, 3.1f })
            {
                s.Wait(pause);
                s.Me.Mana = s.Me.MaxMana;
                s.Me.Slots[0].ReadyAt = 0;
                s.World.Spells.Request(s.Annie, 0, s.Ryze.Position, s.Ryze.Position, s.Ryze.Id);
                s.Wait(.6f);
                s.Hit(1);
                strong.Add(s.LastHit > plain * 1.5f);
            }
            check("Sheen keeps two uses and gets one back in 3 s", strong is [true, true, _, true], string.Join(" ", strong));
        }
        {
            var s = New();
            s.Give(3032);
            s.Wait(1);
            s.World.Spells.Upgrade(s.Annie, 0);
            s.Friend.Health = 100;
            var before = s.Friend.Health;
            s.World.Spells.Request(s.Annie, 0, s.Ryze.Position, s.Ryze.Position, s.Ryze.Id);
            s.Wait(3);
            check("Innervating Locket heals a friend 50", s.Friend.Health - before is > 45 and < 65, $"{s.Friend.Health - before:0}");
        }
        {
            var s = New();
            s.Give(3032); s.Wait(.2f);
            var lapses = 0;
            for (var i = 0; i < 400; i++) { s.Wait(.05f); if (!s.Me.Buffs.Any(b => !b.Removed && b.Name == "ManaManipulatorAuraSelf")) lapses++; }
            check("the aura of Innervating Locket never lapses in 20 s", lapses == 0, $"{lapses}");
        }
        {
            var s = New();
            s.Give(3001); s.Give(3050);
            s.Wait(1.5f);
            var (armor, resist) = (s.Ryze.Armor, s.World.Spells.Of(s.Ryze).MagicResist);
            var other = New();
            other.Wait(1.5f);
            check("Abyssal Scepter takes 30 resistance, Stark's Fervor 25 armor", Near(other.Ryze.Armor - armor, 25) && Near(other.World.Spells.Of(other.Ryze).MagicResist - resist, 30), $"{other.Ryze.Armor - armor:0} armor, {other.World.Spells.Of(other.Ryze).MagicResist - resist:0} resistance");
        }
        {
            var s = New();
            s.Give(3083); s.Give(3106);
            s.Wait(Monsters.Start + 1); // for the camps
            var (health, camp) = (s.Annie.MaxHealth, s.World.Units.Where(u => u.Kind == UnitKind.Monster).ToArray());
            var strong = camp.MaxBy(u => u.MaxHealth)!;
            for (var i = 0; i < 100; i++) { strong.Health = strong.MaxHealth; s.World.Spells.AttackLands(s.Annie, strong); }
            var most = s.Seen.Hits.Where(h => h.Target == strong).Max(h => h.Damage);
            s.World.Spells.Damage(s.Annie, camp.First(u => u != strong), 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_SPELL");
            s.Wait(.5f);
            check("Madred's Razors and Warmog's Armor count monsters", most > 150 && Near(s.Annie.MaxHealth, health + 4), $"best blow {most:0}, health +{s.Annie.MaxHealth - health:0}");
        }
        {
            // DATA/Globals/bounty.inibin and HeroBounty::GetBounty of the beta.
            var bounty = new Spells.Bounty(data.Table("HeroPak_client.zip", "DATA/Globals/bounty.inibin"));
            float[] gold = [bounty.Of(0, 0, false), bounty.Of(0, 0, true), bounty.Of(1, 0, false), bounty.Of(2, 0, false), bounty.Of(3, 0, false), bounty.Of(20, 0, false), bounty.Of(0, 1, false), bounty.Of(0, 2, false), bounty.Of(0, 9, false)];
            check("a champion is worth what the beta says", gold.Zip([200f, 350, 200, 250, 312.5f, 1400, 160, 128, 100]).All(g => Near(g.First, g.Second, .01f)), string.Join(" ", gold));
        }
        {
            var s = New();
            s.Give(3041);
            s.Wait(1);
            var (mine, friends, power) = (s.Me.Gold, s.World.Spells.Of(s.Friend).Gold, s.Me.AbilityPower);
            s.World.Spells.Damage(s.Annie, s.Ryze, 40, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL");
            s.World.Spells.Damage(s.Friend, s.Ryze, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_SPELL");
            var (kill, assist) = (s.World.Spells.Of(s.Friend).Gold - friends, s.Me.Gold - mine);
            var known = s.World.Spells.AssistsOn(s.Ryze);
            check("the first kill gives 350, its assist three quarters of it", Near(kill, 350, 1) && Near(assist, 262.5f, 1) && known.Count == 1 && known[0].Champion == s.Annie && known[0].Magical > 20 && known[0].Physical == 0, $"{kill:0} and {assist:0}, {known.Count} assist");
            s.Wait(.5f);
            check("Soulstealer gets nothing from an assist", Near(s.Me.AbilityPower, power), "");
        }
        {
            var s = New();
            var third = s.World.AddHero(Team.Order, "Annie");
            s.World.Spells.Damage(third, s.Ryze, 90, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL");
            s.World.Spells.Damage(s.Annie, s.Ryze, 30, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL");
            var (mine, others) = (s.Me.Gold, s.World.Spells.Of(third).Gold);
            s.World.Spells.Damage(s.Friend, s.Ryze, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_SPELL");
            var (one, two) = (s.Me.Gold - mine, s.World.Spells.Of(third).Gold - others);
            check("two who assist share by the damage they dealt", Near(one + two, 262.5f, 1) && Near(two / one, 3, .05f), $"{one:0} and {two:0}");
        }
        {
            var s = New();
            s.Give(3026); s.Give(3075);
            s.Wait(.5f);
            var before = s.Annie.Health;
            var blow = before * (100 + s.Annie.Armor) / 100;
            s.World.Spells.Damage(s.Ryze, s.Annie, blow * .97f, "PHYSICAL_DAMAGE", "DAMAGESOURCE_SPELL");
            var waits = s.Me.CountBuffs("GuardianAngel") == 0 && s.Annie.Health > 1;
            s.Annie.Health = before;
            s.World.Spells.Damage(s.Ryze, s.Annie, blow * 1.03f, "PHYSICAL_DAMAGE", "DAMAGESOURCE_SPELL");
            check("Guardian Angel answers the blow that kills, armor counted, and no other", waits && !s.Annie.IsDead && s.Me.CountBuffs("GuardianAngel") == 1, "");
        }
        {
            var s = New();
            s.Give(3022);
            s.Wait(.5f);
            s.World.Spells.Of(s.Ryze).AddForever("FlatDodgeMod", 1);
            var (speed, count) = (s.Ryze.Speed, s.Seen.Hits.Count(h => h.Damage > 0));
            s.Hit(1);
            s.Wait(.3f);
            check("an effect on hit works on a dodged attack, as before 2 September 2009", s.Ryze.Speed < speed * .8f && s.Seen.Hits.Count(h => h.Damage > 0) == count, $"{speed:0} to {s.Ryze.Speed:0}");
        }
        {
            var s = New();
            s.World.Spells.Damage(s.Annie, s.Ryze, 40, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL");
            s.Wait(11);
            var gold = s.Me.Gold;
            s.World.Spells.Damage(s.Friend, s.Ryze, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_SPELL");
            check("an assist counts for 10 s", s.World.Spells.AssistsOn(s.Ryze).Count == 0 && s.Me.Gold - gold < 1, "");
        }
        {
            var s = New();
            var turret = s.World.Units.First(u => u.Kind == UnitKind.Turret && u.Team == Team.Order);
            s.World.Spells.Damage(s.Friend, s.Ryze, 40, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL");
            s.World.Spells.Damage(s.Annie, s.Ryze, 40, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL");
            var gold = s.Me.Gold;
            s.World.Spells.Damage(turret, s.Ryze, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
            check("a champion whom a turret finishes belongs to the last who hurt it", s.Ryze.IsDead && Near(s.Me.Gold - gold, 350, 1) && s.World.Spells.AssistsOn(s.Ryze) is [var one] && one.Champion == s.Friend, $"{s.Me.Gold - gold:0}");
        }
        {
            var s = New();
            var spells = s.World.Spells;
            void Kill(Unit victim) => spells.Damage(s.Annie, victim, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_SPELL");
            var others = Enumerable.Range(0, 2).Select(_ => s.World.AddHero(Team.Chaos, "Ryze")).ToArray();
            Kill(s.Ryze);
            var first = spells.KillsInARow(s.Annie);
            s.Wait(7);
            Kill(others[0]);
            var second = spells.KillsInARow(s.Annie);
            s.Wait(9);
            Kill(others[1]);
            check("a second kill within 8 s is a double kill, a later one is not", (first, second, spells.KillsInARow(s.Annie)) == (1, 2, 1), $"{first} {second} {spells.KillsInARow(s.Annie)}");
        }
        {
            var s = New();
            s.Give(1055); s.Wait(4); s.Give(3096);
            var income = s.Me.Gold;
            s.Wait(7);
            var blade = s.Me.Gold - income;
            s.Wait(4);
            check("an item earns its gold ten seconds after it was bought, also before the game pays", blade == 1 && s.Me.Gold - income == 6, $"{blade} after 11 s, {s.Me.Gold - income} after 15 s");
        }
        Texts(data, gameFolder, New, check);
        {
            // Everything that the shop sells, in the hands of two champions that fight: nothing may fail or be unknown.
            var s = New();
            var before = s.World.Spells.UnknownBlocks.ToHashSet();
            var bad = 0;
            var sold = Enumerable.Range(1000, 3000).Count(i => catalog.Find(i) is { InStore: true });
            check("the shop sells the 85 items that the client lists", sold == 85, $"{sold}");
            foreach (var item in Enumerable.Range(1000, 3000).Where(i => catalog.Find(i) is { InStore: true }))
            {
                foreach (var (hero, bag) in new[] { (s.Annie, s.Bag), (s.Ryze, s.Bag2) })
                {
                    s.World.Spells.Of(hero).Gold = 1e6f;
                    if (!bag.Buy(item)) bad++;
                    hero.Health = hero.MaxHealth * .7f;
                    s.World.Spells.Request(hero, 4, hero.Position, hero.Position, hero.Id);
                }
                s.Wait(1);
                for (var i = 0; i < 5; i++) { s.World.Spells.AttackLands(s.Annie, s.Ryze); s.World.Spells.AttackLands(s.Ryze, s.Annie); }
                s.Wait(.2f);
                foreach (var bag in new[] { s.Bag, s.Bag2 }) for (var i = 0; i < 6; i++) while (bag.Sell(i)) { }
            }
            s.Wait(400);
            string Stats(Unit u) => $"{u.MaxHealth:0.0} {u.AttackDamage:0.0} {u.Armor:0.0} {u.Speed:0.0} {s.World.Spells.Of(u).AbilityPower:0.0} {u.AttackDelay:0.00}";
            var clean = New();
            var same = Stats(s.Annie) == Stats(clean.Annie) && Stats(s.Ryze) == Stats(clean.Ryze);
            check("all items of the shop, bought, used and sold: nothing stays", bad == 0 && same, $"{bad} refused; {Stats(s.Annie)} / {Stats(clean.Annie)}; {Stats(s.Ryze)} / {Stats(clean.Ryze)}");
            Console.WriteLine($"     script blocks met and not carried out: {string.Join(", ", s.World.Spells.UnknownBlocks.Except(before))}");
        }
    }

    /// <summary>What each item of the shop adds to a champion, against the first lines of its text: those before its passive and its aura.</summary>
    private static void Texts(ClientData data, string gameFolder, Func<Scene> newScene, Action<string, bool, string> check)
    {
        var texts = Regex.Matches(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(gameFolder, "DATA/Menu/fontconfig_en_US.txt"))), "game_item_description_(\\d+)\" = \"([^\"]*)\"").ToDictionary(m => int.Parse(m.Groups[1].Value), m => m.Groups[2].Value);
        (string Text, Func<Fighter, float> Read, float Scale)[] kinds =
        [
            ("Health Regen", f => f.HealthRegen, 5), ("Mana Regen", f => f.ManaRegen, 5), ("Health", f => f.Unit.MaxHealth, 1), ("Mana", f => f.MaxMana, 1), ("Armor", f => f.Unit.Armor, 1),
            ("Magic Resist", f => f.MagicResist, 1), ("Ability Power", f => f.AbilityPower, 1), ("Attack Damage", f => f.Unit.AttackDamage, 1),
            ("Attack Speed", f => f.AttackHaste, 100), ("Critical Strike", f => f.CritChance, 100), ("Lifesteal", f => f["PercentLifeStealMod"], 100), ("Dodge", f => f.Dodge, 100),
            ("Movement Speed", f => f["PercentMovementSpeedMod"], 100), ("Cooldown Reduction", f => -f["PercentCooldownMod"], 100),
        ];
        // What an item adds by its passive or its aura to the same values.
        float Beside(int item, int kind, Fighter f) => (item, kinds[kind].Text) switch
        {
            (3032, "Mana Regen") => 9 / 5f, // its aura, given at once
            (3003, "Ability Power") => .02f * f.MaxMana,
            (3089, "Ability Power") => f.AbilityPower / 5,
            (3005, "Attack Damage") => .02f * f.Unit.MaxHealth,
            _ => 0,
        };
        var (right, wrong, unread) = (0, new List<string>(), new List<string>());
        foreach (var item in Enumerable.Range(1000, 3000).Select(new ItemCatalog(data).Find).OfType<Item>().Where(i => i.InStore))
        {
            var text = Regex.Replace(texts[item.Id], "<[^>]+>", " ");
            var s = newScene();
            var before = kinds.Select(k => k.Read(s.Me)).ToArray();
            s.Give(item.Id);
            s.Wait(.1f);
            var given = kinds.Select((k, i) => (k.Read(s.Me) - Beside(item.Id, i, s.Me) - before[i]) * k.Scale).ToArray();
            var said = new float[kinds.Length];
            if (item.Id == 3105) text = text.Replace("+300 Health", "+250 Health"); // the file says 250, here and in the next two versions, until the note of 19 September made both 285
            if (Regex.Match(text, @"Reduces ability cooldowns by (\d+)%") is { Success: true } rest) said[^1] = float.Parse(rest.Groups[1].Value);
            foreach (Match m in Regex.Matches(Regex.Split(text, "UNIQUE|Unique|Passive|Aura|Click")[0], @"\+([\d.]+)%? ([A-Z][A-Za-z ]+)"))
                if (Array.FindIndex(kinds, k => (m.Groups[2].Value.StartsWith("Damage", StringComparison.Ordinal) ? "Attack Damage" : m.Groups[2].Value).StartsWith(k.Text, StringComparison.OrdinalIgnoreCase)) is >= 0 and var kind) said[kind] += float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                else unread.Add($"{item.Id} {m.Value}");
            for (var i = 0; i < kinds.Length; i++)
                if (MathF.Abs(said[i] - given[i]) <= .011f * MathF.Max(1, said[i])) { if (said[i] != 0) right++; }
                else wrong.Add($"{item.Id} {kinds[i].Text}: {given[i]:0.##} instead of {said[i]:0.##}");
        }
        check("each item of the shop adds what its text says", wrong.Count == 0 && unread.Count == 0, $"{right} right; {string.Join("; ", wrong)}; {string.Join("; ", unread)}");
    }

    /// <summary>Annie and Ryze face to face in the middle lane, with a friend of Annie, and their bags.</summary>
    private sealed class Scene
    {
        public readonly World World;
        public readonly Recorder Seen;
        public readonly Unit Annie, Ryze, Friend;
        public readonly Shop Shop;
        public readonly Vector2 Place;

        public Scene(ClientData data, ItemCatalog catalog, (World World, Recorder Seen) game)
        {
            (World, Seen) = game;
            Annie = World.AddHero(Team.Order, "Annie");
            Friend = World.AddHero(Team.Order, "Annie");
            Ryze = World.AddHero(Team.Chaos, "Ryze");
            Shop = new Shop(catalog, data, World.Spells, _ => { });
            foreach (var hero in new[] { Annie, Friend, Ryze }) { Shop.Open(hero); World.Spells.Of(hero).Gold = 1e6f; }
            // No critical hit by chance: these checks compare blows.
            foreach (var hero in new[] { Annie, Friend, Ryze }) World.Spells.Of(hero).AddForever("FlatCritChanceMod", -World.Spells.Of(hero).CritChance);
            Wait(1);
            Place = World.Nearest(new(7000, 7000));
            (Annie.Position, Friend.Position, Ryze.Position) = (Place, Place - new Vector2(200, 0), Place + new Vector2(250, 0));
            Wait(.5f);
        }

        public Fighter Me => World.Spells.Of(Annie);
        public Inventory Bag => Shop.Of(Annie)!;
        public Inventory Bag2 => Shop.Of(Ryze)!;
        public float LastHit => Seen.Hits.Last(h => h.Source == Annie && h.Target == Ryze).Damage;
        public void Give(int item) { if (!Bag.Buy(item)) throw new InvalidOperationException($"item {item} refused"); }
        public void Give2(Unit hero, int item) => Shop.Of(hero)!.Buy(item);
        public void Use(int slot) => World.Spells.Request(Annie, 4 + slot, Annie.Position, Annie.Position, Annie.Id);
        public void Hit(int times) { for (var i = 0; i < times; i++) { Ryze.Health = Ryze.MaxHealth; World.Spells.AttackLands(Annie, Ryze); } }
        public void Wait(float seconds) { for (var end = World.Time + seconds; World.Time < end;) { World.Update(); Shop.Update(World.Time); } }
    }
}
