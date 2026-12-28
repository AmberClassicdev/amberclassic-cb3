using Amberline.Beta2009;

/// <summary>What the commands of the chat do in a world. Who may use them, and who reads what, is GameServer's.</summary>
internal static class CheatChecks
{
    public static void Run(Func<(World World, Recorder Seen)> newGame, Action<string, bool, string> check)
    {
        var (world, _) = newGame();
        var annie = world.AddHero(Team.Order, "Annie");
        var ryze = world.AddHero(Team.Chaos, "Ryze");
        var cheats = new Cheats(world);
        var me = world.Spells.Of(annie);
        void Wait(float seconds) { var end = world.Time + seconds; while (world.Time < end) world.Update(); }
        string Type(string text) => cheats.Run(annie, text).Lines[0];
        bool Told(string text) => cheats.Run(annie, text).Done is not null;
        void Hurt(float amount) => world.Spells.Damage(ryze, annie, amount, "TRUE_DAMAGE", "DAMAGESOURCE_SPELL");
        Wait(1);

        // The four things soft_assert_log of the client writes in the chat, and what a player may write.
        check("what the client says of a failed check stays out of the chat", new[] { "[SOFT_ASSERT]SpellName: RicochetAttack Caster: Sivir", @"C:\Builds\CB1_Build\code\HeroWars_clientServer\Sources\ObjectsCode\SPELLS_NEW\SpellChainMissile.CPP",
            "At line: 156", "Something unexpected occurred. Please report!" }.All(GameServer.IsComplaint) && !new[] { "gg", "At line: top", "C: is full", "soft" }.Any(GameServer.IsComplaint), "");
        check("the list fits the six lines of the chat box", Cheats.Help.Length == 6 && !Told("/cheats") && !Told("/help"), "");
        // Names the client would keep for itself.
        string[] kept = ["/c", "/crit", "/d", "/dance", "/j", "/joke", "/l", "/laugh", "/r", "/react", "/t", "/taunt"];
        check("the client lets every command through", Cheats.Help.Select(l => l.Split(':')[0]).All(c => !kept.Contains(c) && !c.StartsWith("/h") && !c.StartsWith("/n") && !c.StartsWith("/ann") && !c.StartsWith("/anim")), "");

        var gold = me.Gold;
        var usual = Told("/gold") && me.Gold == gold + 5000;
        var asked = Told("/GOLD 800") && me.Gold == gold + 5800;
        var before = me.Gold;
        var refused = !Told("/gold -5") && !Told("/gold 0") && !Told("/gold abc") && !Told("/gold 99999999999") && me.Gold == before;
        check("gold is given, and only a number is taken", usual && asked && refused, $"{me.Gold:0}");
        check("gold has a limit", Told("/gold 2000000000") && me.Gold <= 99999 && !Told("/gold"), $"{me.Gold:0}");

        me.AddForever("PercentEXPBonus", .08f); // as with a mastery
        check("one level more, then up to a level", Told("/level") && me.Level == 2 && Told("/level 11") && me.Level == 11 && me.Points == 11, $"level {me.Level}, {me.Points} points");
        check("never down, and 18 is the end", !Told("/level 5") && me.Level == 11 && Told("/level 60") && me.Level == 18 && !Told("/level"), $"level {me.Level}");

        for (var i = 0; i < 5; i++) world.Spells.Upgrade(annie, 1);
        Wait(1);
        Hurt(300);
        me.Mana = 10;
        check("full health and mana", annie.Health < annie.MaxHealth && Told("/full") && annie.Health == annie.MaxHealth && me.Mana == me.MaxMana, $"{annie.Health:0}, {me.Mana:0}");

        int Casts(float seconds)
        {
            var (count, end) = (0, world.Time + seconds);
            while (world.Time < end)
            {
                var mana = me.Mana;
                world.Spells.Request(annie, 1, annie.Position + new System.Numerics.Vector2(100, 0), annie.Position + new System.Numerics.Vector2(100, 0), 0);
                Wait(.1f);
                if (me.Mana < mana - 20) count++;
                me.Mana = me.MaxMana;
            }
            return count;
        }
        var with = Casts(5);
        var waits = me.Slots[1].ReadyAt > world.Time;
        Told("/cooldown");
        var free = me.Slots[1].ReadyAt <= world.Time;
        var without = Casts(5);
        Told("/cooldown");
        var again = Casts(5);
        check("no cooldowns, then cooldowns again", with == 1 && waits && free && without > 4 && again <= 2, $"{with}, {without} and {again} casts in 5 s");

        Told("/full");
        Told("/god");
        Hurt(1e6f);
        world.Spells.Damage(ryze, annie, 1e6f, "PHYSICAL_DAMAGE", "DAMAGESOURCE_ATTACK");
        world.Spells.Damage(ryze, annie, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_INTERNALRAW");
        var safe = !annie.IsDead && annie.Health == annie.MaxHealth;
        Told("/god");
        Hurt(1e6f);
        check("nothing hurts, then everything does again", safe && annie.IsDead, "");
        check("the dead stay dead", !Told("/full") && annie.IsDead && annie.Health == 0, Type("/full"));

        Wait(.3f);
        var hidden = !ryze.IsSeenBy(Team.Order);
        Told("/map");
        Wait(.3f);
        var seen = ryze.IsSeenBy(Team.Order) && !annie.IsSeenBy(Team.Chaos);
        Told("/map");
        Wait(.3f);
        check("the whole map for one team, then the fog again", hidden && seen && !ryze.IsSeenBy(Team.Order), "");
        // What a French keyboard gives in the client: Shift and 8, 0, 0; then the same keys without Shift.
        me.Gold = 0;
        var french = Told("!gold *))") && me.Gold == 800 && Told("!gold _àà") && me.Gold == 1600 && Told("!GOLD 3") && me.Gold == 1603 && !Told("!gold ,;") && !Told("!gold 8)_");
        check("\"!\" and the digits of a French keyboard", french && Type("!cheats").StartsWith("!gold"), $"{me.Gold:0}");
        check("a line that only begins with \"!\" is no command", Cheats.IsCommand("!cheats") && Cheats.IsCommand("!gold 5") && Cheats.IsCommand("/fly") && !Cheats.IsCommand("!") && !Cheats.IsCommand("!!!") && !Cheats.IsCommand("!golden") && !Cheats.IsCommand("hi"), "");
        check("anything else is unknown", !Told("/") && !Told("/fly"), Type("/fly"));
    }
}
