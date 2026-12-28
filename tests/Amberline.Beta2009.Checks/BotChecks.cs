using System.Numerics;
using Amberline.Beta2009;

/// <summary>Champions played by the server, in whole games without clients. Needs the archive of spell scripts.</summary>
internal static class BotChecks
{
    private sealed class Match
    {
        public World World { get; }
        public Recorder Seen { get; }
        public Shop Shop { get; }
        public Bots Bots { get; }

        public Match(ClientData data, (World World, Recorder Seen) game, params (Team Team, string Champion, BotLevel? Level)[] champions)
        {
            (World, Seen) = game;
            var items = new ItemCatalog(data);
            Shop = new Shop(items, data, World.Spells, _ => { });
            var heroes = champions.Select(c => (Hero: World.AddHero(c.Team, c.Champion), c.Level)).ToArray();
            foreach (var (hero, _) in heroes) { World.Spells.SetSummonerSpells(hero, "SummonerHeal", "SummonerHaste"); Shop.Open(hero); }
            Bots = new Bots(World, data, Shop, items, heroes.Where(h => h.Level is not null).Select(h => (h.Hero, h.Level!.Value)));
        }

        public Unit Hero(int number) => World.Units.Where(u => u.Kind == UnitKind.Hero).ElementAt(number);

        public void Run(float until, Func<bool>? stop = null)
        {
            while (World.Time < until && !World.Ended && stop?.Invoke() != true) { World.Update(); Bots.Update(); Shop.Update(World.Time); }
        }
    }

    public static void Run(ClientData data, Func<(World World, Recorder Seen)> newGame, Action<string, bool, string> check)
    {
        // The unreleased champions too, where their files are.
        Catalog.Offer(data.HasCharacter);
        try { Play(data, newGame, check); }
        finally { Catalog.Offer(_ => false); }
    }

    private static void Play(ClientData data, Func<(World World, Recorder Seen)> newGame, Action<string, bool, string> check)
    {
        {
            // Lich attacks Annie from 559, and Defile hurts nobody beyond 550.
            var m = new Match(data, newGame(), (Team.Order, "Annie", null), (Team.Chaos, "Lich", BotLevel.Medium));
            var (annie, lich) = (m.Hero(0), m.Bots.All[0]);
            m.World.Spells.RaiseTo(lich.Hero, 9); m.World.Spells.Upgrade(lich.Hero, 2);
            lich.Hero.Position = m.World.Nearest(new(7000, 7100));
            bool IsOn(float apart, Action act)
            {
                for (var end = m.World.Time + 2; m.World.Time < end; m.World.Update()) annie.Position = lich.Hero.Position + new System.Numerics.Vector2(apart, 0);
                act();
                for (var end = m.World.Time + .5f; m.World.Time < end; m.World.Update()) { }
                return m.World.Spells.Of(lich.Hero).CountBuffs("Defile") > 0;
            }
            var seen = new[] { IsOn(559, () => lich.Casts.TryCast(2, annie)), IsOn(500, () => lich.Casts.TryCast(2, annie)), IsOn(600, lich.Casts.EndToggles), IsOn(800, lich.Casts.EndToggles) };
            check("a bot has Defile on only where it hurts somebody", seen is [false, true, true, false], $"on at 559, 500, 600, 800: {string.Join(' ', seen)}");
        }
        foreach (var level in Enum.GetValues<BotLevel>())
        {
            var m = new Match(data, newGame(), (Team.Order, "Annie", null), (Team.Chaos, "Ryze", level));
            var bot = m.Bots.All[0];
            m.Run(60);
            check($"{level}: the bot shops with its 475 gold and waits for the minions", bot.Bag.All.Any(s => s.Slot < Inventory.Size) && bot.Me.Gold is >= 0 and < 475 && bot.DistanceHome < 1000,
                $"{string.Join(", ", bot.Bag.All.Select(s => s.Stack.Item.Id))}, {bot.Me.Gold:0} gold left");
            m.Run(135);
            check($"{level}: alone, it goes to the middle lane with them", Vector2.Distance(bot.Hero.Position, new(7000, 7100)) < 3500 && bot.Hero.Position.Length() < 14500, $"{bot.Hero.Position:0}");
            m.Run(420);
            var points = Enumerable.Range(0, 4).Sum(i => bot.Me.Slots[i].Level) + bot.Me.Points;
            check($"{level}: it fights, gains levels and spends no more points than it has", bot.Me.Level > 2 && points == bot.Me.Level && m.Seen.Attacks.Any(a => a.By == bot.Hero), $"level {bot.Me.Level}, {m.Seen.Deaths.Count(d => d.Killer == bot.Hero)} kills");

            m.Run(1200, () => !bot.Hero.IsDead && bot.DistanceHome > 4000 && !m.World.Spells.IsCasting(bot.Hero));
            bot.Hero.Health = bot.Hero.MaxHealth * .15f;
            var (far, since) = (bot.DistanceHome, m.World.Time);
            m.Run(since + 60, () => bot.DistanceHome < 1500);
            check($"{level}: badly hurt, it goes home", bot.DistanceHome < 1500 || m.Seen.Deaths.Any(d => d.Unit == bot.Hero), $"from {far:0} to {bot.DistanceHome:0} away in {m.World.Time - since:0} s");
        }
        {
            // The enemy stands 900 away, hidden: within reach of both kinds of bot, if they knew.
            var m = new Match(data, newGame(), (Team.Order, "Annie", null), (Team.Chaos, "Bowmaster", BotLevel.Easy), (Team.Chaos, "Ryze", BotLevel.Medium));
            var annie = m.Hero(0);
            m.World.Spells.GiveBuff(annie, annie, "HideInShadows", 1000);
            m.World.Spells.Of(annie).SetState("Stealthed", true);
            foreach (var bot in m.Bots.All) bot.Hero.Position = m.World.Nearest(annie.Position + new Vector2(600, 600));
            var known = 0;
            m.Run(20, () => { if (m.World.Spells.IsHidden(annie) && (annie.IsSeenBy(Team.Chaos) || m.Bots.All.Any(b => b.Hero.Target == annie))) known++; return false; });
            check("a hidden champion is not attacked", known == 0 && m.World.Spells.IsHidden(annie), $"{known} steps");
        }
        {
            // Rich and at home: it completes its list, then changes its cheap items for finished ones, and never holds more than the bag takes.
            var m = new Match(data, newGame(), (Team.Order, "Annie", null), (Team.Chaos, "Ryze", BotLevel.Medium));
            var bot = m.Bots.All[0];
            int Value() => bot.Bag.All.Where(s => s.Slot < Inventory.Size).Sum(s => m.Bots.Items.FullPrice(s.Stack.Item));
            var ends = new List<int>();
            foreach (var gold in new[] { 12000, 25000 })
            {
                bot.Me.Gold += gold;
                m.Run(m.World.Time + 15);
                ends.Add(Value());
            }
            check("Medium: with much gold it replaces the cheap items of its list", ends[1] > ends[0] * 1.3f && bot.Me.Gold >= 0, $"worth {ends[0]}, then {ends[1]}: {string.Join(", ", bot.Bag.All.Select(s => s.Stack.Item.Id))}");
        }
        {
            // Nobody has seen the camp: the bot goes there because it knows the hour, and nothing brings it back before the time of the camp.
            var m = new Match(data, newGame(), (Team.Order, "MasterYi", BotLevel.Medium), (Team.Chaos, "Annie", null));
            var bot = m.Bots.All[0];
            m.World.Spells.RaiseTo(bot.Hero, 14);
            var camp = Monsters.Camps[1];
            m.Run(150);
            foreach (var monster in m.World.Units.Where(u => u.Kind == UnitKind.Monster && u.Monster!.Camp != camp).ToArray()) m.World.Hurt(bot.Hero, monster, 1e6f, HitResult.Normal);
            m.World.Update();
            var isKnown = m.Bots.CampsOf(Team.Chaos).IsUp(camp);
            bot.Hero.Position = m.World.Nearest(new(3000, 5600));
            bot.Hero.Health = bot.Hero.MaxHealth;
            float? fell = null;
            m.Run(230, () => { if (!m.World.Units.Any(u => u.Monster?.Camp == camp && !u.IsDead)) fell ??= m.World.Time; return fell is not null && m.World.Time > fell + 1; });
            check("Medium: a champion on its way to the lane clears a camp, and its team knows that it is empty", isKnown && fell is not null && !m.Bots.CampsOf(Team.Order).IsUp(camp), $"fell at {fell:0} s");
            check("the other team, who did not see it, still takes the camp for full", m.Bots.CampsOf(Team.Chaos).IsUp(camp), "");
        }
        {
            (Team, string, BotLevel?)[] teams = [.. new[] { "Annie", "Sivir", "Minotaur", "Soraka", "MasterYi" }.Select(c => (Team.Order, c, (BotLevel?)BotLevel.Medium)), (Team.Chaos, "Ryze", null)];
            var m = new Match(data, newGame(), teams);
            foreach (var bot in m.Bots.All) m.World.Spells.RaiseTo(bot.Hero, 9);
            bool IsUp() => m.World.Units.Any(u => u is { Character: "Dragon", IsDead: false });
            m.Run(400, () => m.World.Time > 170 && !IsUp());
            var (at, dead) = (m.World.Time, m.Seen.Deaths.Count(d => d.Unit.Kind == UnitKind.Hero));
            check("Medium: the team kills the dragon together while the others are away", at < 400 && dead <= 1, $"at {at:0} s, {dead} champions fell");
        }
        foreach (var level in Enum.GetValues<BotLevel>())
        {
            // Before the first minions: Annie comes along the lane, past the grass beside it.
            var m = new Match(data, newGame(), (Team.Order, "Annie", null), (Team.Chaos, "Sivir", level));
            var (annie, bot) = (m.Hero(0), m.Bots.All[0]);
            m.World.HeroesActAlone = false;
            m.World.Spells.RaiseTo(bot.Hero, 5);
            m.Run(20);
            bot.Hero.Health = bot.Hero.MaxHealth;
            m.World.Halt(bot.Hero);
            (annie.Position, bot.Hero.Position) = (m.World.Nearest(new(7600, 1300)), m.World.Nearest(new(8930, 1400)));
            m.World.MoveHero(annie, m.World.Nearest(new(11000, 1300)));
            var (hid, struck) = (false, 0f);
            m.Run(35, () =>
            {
                if (struck == 0 && m.Seen.Attacks.Any(a => a.By == bot.Hero)) struck = Vector2.Distance(annie.Position, bot.Hero.Position);
                hid |= struck == 0 && bot.Active?.Name == "Ambush" && !bot.Hero.IsSeenBy(Team.Order);
                return struck > 0;
            });
            check($"{level}: {(level == BotLevel.Easy ? "never waits" : "waits")} in the grass for who comes along", level == BotLevel.Easy ? !hid : hid && struck > 0, $"hidden {hid}, first blow from {struck:0} away");
        }
        {
            // Twisted Fate at his fountain, his minions far away.
            var m = new Match(data, newGame(), (Team.Order, "CardMaster", BotLevel.Medium), (Team.Chaos, "Ryze", null));
            var bot = m.Bots.All[0];
            m.World.Spells.RaiseTo(bot.Hero, 9);
            m.Run(200);
            foreach (var t in m.World.Turrets.Where(t => t.Turret.Team == Team.Chaos && t.Turret.Lane == Lane.Center)) m.World.Hurt(bot.Hero, t.Unit, 1e6f, HitResult.Normal);
            m.Run(260);
            m.World.Halt(bot.Hero); bot.Hero.Position = bot.Home; bot.Hero.Health = bot.Hero.MaxHealth; bot.Me.Mana = bot.Me.MaxMana;
            m.Run(m.World.Time + 7);
            check("Medium: Twisted Fate leaves his fountain with Gate", bot.DistanceHome > 4000, $"{bot.DistanceHome:0} away after 7 s");
        }
        if (Catalog.Champions.Any(c => c.Skin == "RobBlackblade"))
        {
            Match Meet(string champion, float apart)
            {
                var m = new Match(data, newGame(), (Team.Order, "Sion", null), (Team.Chaos, champion, BotLevel.Medium));
                m.World.Spells.Of(m.Hero(0)).AddForever("FlatHPPoolMod", 3000);
                m.World.Spells.RaiseTo(m.Hero(1), 9);
                m.World.HeroesActAlone = false;
                m.Hero(0).Position = m.World.Nearest(new(7000, 7100));
                m.Hero(1).Position = m.World.Nearest(m.Hero(0).Position + Vector2.Normalize(new(1, 1)) * apart);
                return m;
            }
            var rob = Meet("RobBlackblade", 700);
            var (hid, stunned) = (false, false);
            rob.Run(12, () => { hid |= rob.World.Spells.IsHidden(rob.Hero(1)); stunned |= rob.World.Spells.Of(rob.Hero(0)).CountBuffs("Stun") > 0; return stunned; });
            check("Medium: Rob comes hidden and stuns with Vital Blow", hid && stunned, $"hidden {hid}, stunned {stunned}");

            var gavd = Meet("Plantking", 200);
            for (var i = 0; i < 4; i++) while (gavd.World.Spells.Of(gavd.Hero(1)).CanLearn(i) && gavd.World.Spells.Of(gavd.Hero(1)).Slots[i].Level == 0) gavd.World.Spells.Upgrade(gavd.Hero(1), i);
            bool Rooted() => gavd.World.Spells.Of(gavd.Hero(1)).CountBuffs("Entrench") > 0;
            var early = false;
            gavd.Run(3, () => early |= Rooted());
            (gavd.Hero(1).Health, gavd.Bots.All[0].Me.Mana) = (gavd.Hero(1).MaxHealth * .45f, gavd.Bots.All[0].Me.MaxMana);
            gavd.Run(gavd.World.Time + 5, Rooted);
            check("Medium: Gavd keeps Entrench until he is hurt", !early && Rooted(), $"whole {early}, hurt {Rooted()}");
        }
        {
            var silent = new List<string>();
            foreach (var (_, champion) in Catalog.Champions)
            {
                var m = new Match(data, newGame(), (Team.Order, "Sion", null), (Team.Chaos, champion, BotLevel.Medium));
                var (sion, bot) = (m.Hero(0), m.Bots.All[0]);
                m.World.Spells.Of(sion).AddForever("FlatHPPoolMod", 5000);
                m.World.Spells.RaiseTo(bot.Hero, 9);
                (sion.Position, bot.Hero.Position) = (m.World.Nearest(new(7000, 7100)), m.World.Nearest(new(7350, 7450)));
                var used = new HashSet<int>();
                // Tabu's spells have no cooldown: only his mana tells.
                var mana = bot.Me.Mana;
                m.Run(25, () => { for (var i = 0; i < 4; i++) if (bot.Me.Slots[i].ReadyAt > 0 || bot.Me.Mana < mana - 40) used.Add(i); mana = bot.Me.Mana; return false; });
                if (used.Count == 0 || !m.Seen.Attacks.Any(a => a.By == bot.Hero)) silent.Add($"{champion} (spells {string.Join(",", used)}, attacks {m.Seen.Attacks.Count(a => a.By == bot.Hero)}, mana {bot.Me.Mana:0})");
            }
            check($"all {Catalog.Champions.Length} champions fight with their spells", silent.Count == 0, string.Join(", ", silent));
        }
        {
            (Team, string, BotLevel?)[] teams = [.. new[] { "Annie", "Sivir", "Minotaur", "Soraka", "MasterYi" }.Select(c => (Team.Order, c, (BotLevel?)BotLevel.Medium)),
                .. new[] { "Ryze", "Tristana", "Sion", "FallenAngel", "Wolfman" }.Select(c => (Team.Chaos, c, (BotLevel?)BotLevel.Easy))];
            var m = new Match(data, newGame(), teams);
            // How often a bot goes back within a second to what it had just left.
            var (turns, tasks) = (0, new Dictionary<Bot, (string? Now, string? Before, float Since)>());
            m.Run(3000, () =>
            {
                foreach (var bot in m.Bots.All.Where(b => b.IsCareful))
                {
                    var was = tasks.GetValueOrDefault(bot);
                    if (bot.Active?.Name == was.Now) continue;
                    if (bot.Active?.Name == was.Before && m.World.Time - was.Since < 1) turns++;
                    tasks[bot] = (bot.Active?.Name, was.Now, m.World.Time);
                }
                return false;
            });
            check("Medium does not waver between two tasks", turns < m.World.Time / 60 * 6, $"{turns} times in {m.World.Time / 60:0} minutes, five bots");
            check("five against five play until a nexus falls, and Medium beats Easy", m.World.Ended && m.Seen.Winner == Team.Order, $"{m.World.Time / 60:0.0} minutes, {m.Seen.Winner} wins, {m.Seen.Deaths.Count(d => d.Unit.Kind == UnitKind.Hero)} champions fell");
        }
    }
}
