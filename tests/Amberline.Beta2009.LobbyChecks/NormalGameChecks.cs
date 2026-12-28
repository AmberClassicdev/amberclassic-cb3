using System.Collections;
using Amberline.Beta2009;
using RtmpSharp.IO;

/// <summary>The normal games, the winter map, and what is kept of a player from one game to the next.</summary>
internal static class NormalGameChecks
{
    private const string Secret = "secret de test 1", Queues = "matchmakerService", Games = "practiceGameService";

    private static bool Is(object? message, string type) => message is AsObject { TypeName: { } name } && name.EndsWith("." + type, StringComparison.Ordinal);
    private static string? State(object? game) => Wire.Get(game, "gameState") as string;
    private static List<object> List(object? value) => [.. ((IList)value!).Cast<object>()];
    private static AsObject Champion(string skin) => Wire.Obj("catalog.champion.Champion", ("skinName", skin));
    private static object[] Spells(int a, int b) => [Wire.Obj("summoner.Spell", ("spellId", a)), Wire.Obj("summoner.Spell", ("spellId", b))];

    public static void Rules()
    {
        foreach (var (text, sizes) in new[] { ("5", "5"), ("3, 5", "3,5"), ("5,3,3", "3,5"), ("", ""), ("6", "?"), ("0", "?"), ("cinq", "?"), ("55", "?") })
            Checks.That($"team sizes \"{text}\"", (Online.Settings.Default with { NormalTeamSizes = text }).TeamSizes() is { } read ? string.Join(",", read) == sizes : sizes == "?");
        Checks.That("normal games are five against five unless the settings say otherwise", Online.Settings.Default.TeamSizes() is [5]);

        var career = Career.New;
        foreach (var (normal, won) in new (bool, bool?)[] { (true, true), (true, true), (true, false), (true, null), (false, true), (false, null) }) career = career.With(new(1, DateTime.UtcNow, normal, 1, true, won, 60));
        Checks.That("normal games count, practice games are only listed", career is { Wins: 2, Losses: 1, Leaves: 1, Recent.Count: 6, Sound: true });
        for (var i = 2; i < 20; i++) career = career.With(new(i, DateTime.UtcNow, false, 1, true, true, 60));
        Checks.That("the list stays short, with the last ones", career.Recent is { Count: Career.RecentGames } && career.Recent[^1].Id == 19 && career.Sound);
        Checks.That("a damaged result is not used", !(career with { Wins = -1 }).Sound && !(career with { Spell1 = 99 }).Sound && !Career.New.With(new(1, DateTime.UtcNow, true, 0, true, true, 1)).Sound);

        var kept = Path.Combine(Checks.NewFolder("beta2009-alone-"), "resultats.json");
        var alone = new AccountStore(null, localCareers: kept);
        alone.SetSpells(alone.LogIn("Testeur", "x")!, 4, 12);
        Checks.That("alone, the last spells are kept by name", new AccountStore(null, localCareers: kept) is var again && again.CareerOf(again.LogIn("testeur", "x")!) is { Spell1: 4, Spell2: 12 });
        File.WriteAllText(kept, """{"testeur":{"Spell1":99,"Spell2":1}}""");
        Checks.That("not when they do not exist", new AccountStore(null, localCareers: kept) is var third && third.CareerOf(third.LogIn("testeur", "x")!) == Career.New);
        string[] Aside() => [.. Directory.GetFiles(Path.GetDirectoryName(kept)!, "resultats.json.illisible-*").Select(File.ReadAllText)];
        Checks.That("and what was there is kept beside", Aside() is ["{\"testeur\":{\"Spell1\":99,\"Spell2\":1}}"]);
        File.WriteAllText(kept, "{\"testeur\":");
        var fourth = new AccountStore(null, localCareers: kept);
        fourth.SetSpells(fourth.LogIn("testeur", "x")!, 4, 12);
        Checks.That("a file cut short too, and only once", new AccountStore(null, localCareers: kept) is not null && Aside() is { Length: 2 } both && both.Contains("{\"testeur\":"));
        KeptResults();
    }

    /// <summary>The accounts are read before the list of the champions, and an unreleased champion is not in it then.</summary>
    private static void KeptResults()
    {
        var folder = Checks.NewFolder("beta2009-results-");
        var accounts = Online.AccountsFolder(folder);
        int Do(params string[] args) => Administration.Run(folder, args) ?? -1;
        Account Of(AccountStore store, string login) => store.FindLogin(login)!;
        string Without(string login) { var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(accounts, $"compte-{login}.json")))!.AsObject(); file.Remove("Career"); return file.ToJsonString(); }
        var start = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        PastGame Game(int number, int champion = 101, bool normal = false, bool? won = true) => new(number % 3, start.AddHours(number), normal, champion, true, won, 600);

        var store = new AccountStore(accounts);
        foreach (var login in new[] { "ancien", "autre", "parti" }) store.TryRegister(login, "", Secret, out _, out _);
        store.SetRunes(Of(store, "ancien"), new Dictionary<int, int> { [5001] = 2 });
        foreach (var id in new[] { 101, 102, 103, 104, 106, 107 }) Checks.That($"a game with the unreleased champion {id} is kept", store.SetCareer(Of(store, "ancien"), store.CareerOf(Of(store, "ancien")).With(Game(id - 100, id))));
        store.SetCareer(Of(store, "parti"), Career.New.With(Game(1)));
        Checks.That("the list of the champions has none of them", !Catalog.IsKnown(101));
        store = new AccountStore(accounts);
        Checks.That("they are still there after a new start", store.CareerOf(Of(store, "ancien")).Recent is { Count: 6 });
        store.SetSpells(Of(store, "ancien"), 4, 12);
        Checks.That("and after the next change", new AccountStore(accounts) is var again && again.CareerOf(Of(again, "ancien")) is { Spell1: 4, Recent.Count: 6 });

        // An older copy, then the results lost and two games played since.
        var backup = Backup.Make(folder, Path.Combine(folder, "avant.zip"));
        store.SetCareer(Of(store, "ancien"), Career.New.With(Game(8, 1, normal: true)).With(Game(9, 107, normal: true, won: null)));
        store.Erase(Of(store, "parti"));
        store.TryRegister("parti", "", Secret, out _, out _);
        store.SetPassword(Of(store, "ancien"), Secret + "2");
        var rest = Without("ancien");
        Checks.That("to look changes nothing", Do("--voir-historiques=" + backup) == 0 && new AccountStore(accounts) is var looked && looked.CareerOf(Of(looked, "ancien")).Recent is { Count: 2 });
        using (new FileStream(Path.Combine(folder, "en-marche"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            Checks.That("no results come back while the server runs", Do("--remettre-historiques=" + backup) == 1);
        Checks.That("the results come back from a backup", Do("--remettre-historiques=" + backup) == 0);
        var after = new AccountStore(accounts);
        Checks.That("in the order they were played, with the games since", after.CareerOf(Of(after, "ancien")) is { Wins: 1, Losses: 0, Leaves: 1, Recent: { } games } && games.Select(g => g.Ended).SequenceEqual(new[] { 1, 2, 3, 4, 6, 7, 8, 9 }.Select(n => start.AddHours(n))));
        Checks.That("and nothing else of the account changes", Without("ancien") == rest && after.LogIn("ancien", Secret + "2") is not null);
        Checks.That("nor another account that took the name", after.CareerOf(Of(after, "parti")) == Career.New);
        Checks.That("the state before is kept", Directory.GetFiles(Backup.FolderOf(folder), "avant-historiques-*.zip").Length == 1);
        var file = File.ReadAllText(Path.Combine(accounts, "compte-ancien.json"));
        Checks.That("a second time changes nothing", Do("--remettre-historiques=" + backup) == 0 && File.ReadAllText(Path.Combine(accounts, "compte-ancien.json")) == file && Directory.GetFiles(Backup.FolderOf(folder), "avant-historiques-*.zip").Length == 1);
        var many = Career.New;
        for (var i = 10; i < 18; i++) many = many.With(Game(i, normal: true));
        Checks.That("the last ten are listed, and the totals count them all", many.Rejoin(after.CareerOf(Of(after, "ancien"))) is { Wins: 9, Leaves: 1, Recent: { Count: 10 } last } && last[0].Ended == start.AddHours(8) && last[^1].Ended == start.AddHours(17));

        // Results that are damaged for good.
        var path = Path.Combine(accounts, "compte-ancien.json");
        File.WriteAllText(path, file.Replace("\"Wins\": 1", "\"Wins\": -1", StringComparison.Ordinal));
        for (var i = 0; i < 2; i++) store = new AccountStore(accounts);
        store.SetSpells(Of(store, "ancien"), 7, 12);
        Checks.That("damaged results are kept beside, once", Directory.GetFiles(accounts, "illisible-*") is [var aside] && System.Text.Json.JsonSerializer.Deserialize<Career>(File.ReadAllText(aside)) is { Wins: -1, Recent.Count: 8 });
        Checks.That("no account is made out of it, and the backups take it", new AccountStore(accounts).Count == 3 && Backup.AccountsIn(Backup.Make(folder, Path.Combine(folder, "apres.zip"))).Any(f => f.Name.StartsWith("illisible-", StringComparison.Ordinal)));
        store.Erase(Of(store, "ancien"));
        Checks.That("it goes with its account", Directory.GetFiles(accounts, "illisible-*").Length == 0);
    }

    /// <summary>As players have it: the spells of the last player start nothing, the runes and masteries come after them.</summary>
    public static async Task FullCount(RuneShelf runes)
    {
        var folder = Checks.NewFolder("beta2009-count-");
        var games = new List<StandIn>();
        await using var server = new OnlineServer(folder, Online.Settings.Default with { PublicAddress = "192.0.2.1", ListenAddress = "127.0.0.1", TcpPort = 0 },
            (_, players) => { var game = new StandIn(40000, players); games.Add(game); return game; }, runes: runes);
        server.Accounts.TryRegister("seul", "", Secret, out _, out _);
        await server.StartAsync();
        await using var tunnel = new Tunnel(server.Card with { Address = "127.0.0.1" }, 0, 0);
        tunnel.Start();
        var player = await Player.Connect(tunnel); await player.LogIn("seul", Secret);
        var game = await player.Call(Games, "createPracticeGame", "Runes", Wire.Obj("game.map.GameMap", ("mapId", 1)), 1, "");
        await player.Call(Games, "startChampionSelection", Wire.Get(game, "id"), 0);
        await player.Call(Games, "selectChampion", Champion("Annie")); await player.Call(Games, "selectSpells", Spells(4, 11));
        await Task.Delay(7500);
        Checks.That("there is time for runes and masteries after the spells", games.Count == 0);
        player.Client.Close();
    }

    /// <summary>A game without the files of an unreleased champion crashes when one is there: nobody can have one until every launcher says it has them.</summary>
    public static async Task Unreleased(RuneShelf runes)
    {
        var folder = Checks.NewFolder("beta2009-unreleased-");
        var settings = Online.Settings.Default with { PublicAddress = "192.0.2.1", ListenAddress = "127.0.0.1", TcpPort = 0, NormalTeamSizes = "1" };
        var games = new List<StandIn>();
        Catalog.Offer(_ => true);
        try
        {
            await using var server = new OnlineServer(folder, settings, (_, players) => { var game = new StandIn(40000 + games.Count, players); games.Add(game); return game; }, 1, runes);
            foreach (var login in new[] { "avec", "sans" }) server.Accounts.TryRegister(login, "", Secret, out _, out _);
            await server.StartAsync();
            var card = server.Card with { Address = "127.0.0.1" };
            await using var with = new Tunnel(card, 0, 0, hasOldChampions: true);
            await using var without = new Tunnel(card, 0, 0);
            with.Start(); without.Start();
            var first = await Player.Connect(with); await first.LogIn("avec", Secret);
            foreach (var (tunnel, may) in new[] { (without, false), (with, true) })
            {
                var second = await Player.Connect(tunnel); await second.LogIn("sans", Secret);
                var offered = List(await second.Call(Games, "getAvailableChampionsForUser")).Select(c => Wire.Get(c, "skinName") as string).ToArray();
                Checks.That(may ? "the menu offers them to who has the files" : "the menu does not offer them to who lacks the files", offered.Contains("Annie") && offered.Contains("Averdrian") == may);
                foreach (var player in new[] { first, second }) { player.Heard.Clear(); await player.Call(Queues, "attachToGame", 1d); }
                await Selection(first); await Selection(second);
                var before = games.Count;
                await first.Call(Games, "selectChampion", Champion("Averdrian")); await first.Call(Games, "selectSpells", Spells(4, 11));
                if (!may)
                {
                    await second.Call(Games, "selectChampion", Champion("Averdrian")); await second.Call(Games, "selectSpells", Spells(7, 6));
                    await Task.Delay(1500);
                    Checks.That("nobody gets one while a player lacks the files", games.Count == before);
                    await first.Call(Games, "selectChampion", Champion("Annie")); await first.Call(Games, "selectSpells", Spells(4, 11));
                }
                await second.Call(Games, "selectChampion", Champion("Ryze")); await second.Call(Games, "selectSpells", Spells(7, 6));
                await Checks.Soon(() => games.Count > before);
                Checks.That(may ? "with the files on both sides, it plays" : "and the game starts with others", games.Count > before && games[^1].Players.Any(p => p.Champion == "Averdrian") == may);
                foreach (var player in new[] { first, second }) await player.Call(Games, "quitGame");
                second.Client.Close();
                await Task.Delay(500);
            }

            // A bot was chosen before a player without the files joined.
            var third = await Player.Connect(without); await third.LogIn("sans", Secret);
            var game = await first.Call(Games, "createPracticeGame", "Avec bot", Wire.Obj("game.map.GameMap", ("mapId", 1)), 2, "");
            await first.Call(Games, "selectBotChampion", Champion("Averdrian"), Wire.Obj("game.BotParticipant", ("summonerName", "Averdrian bot"), ("summonerInternalName", "bot_Averdrian_200"), ("champion", Champion("Averdrian")), ("teamId", "200"), ("botSkillLevel", 1)));
            await third.Call(Games, "joinGame", Wire.Get(game, "id"), "");
            await first.Call(Games, "startChampionSelection", Wire.Get(game, "id"), 0);
            var count = games.Count;
            await first.Call(Games, "selectChampion", Champion("Annie")); await first.Call(Games, "selectSpells", Spells(4, 11));
            await third.Call(Games, "selectChampion", Champion("Ryze")); await third.Call(Games, "selectSpells", Spells(7, 6));
            Checks.That("a bot that not everybody can show is replaced", await Checks.Soon(() => games.Count > count) && games[^1].Players is { Count: 3 } all && all.Count(x => x.Bot is not null) == 1 && all.All(x => !Catalog.IsUnreleased(x.Champion)));
            third.Client.Close();
            first.Client.Close();
        }
        finally { Catalog.Offer(_ => false); }
    }

    public static async Task Run(RuneShelf runes)
    {
        var folder = Checks.NewFolder("beta2009-normal-");
        var settings = Online.Settings.Default with { PublicAddress = "192.0.2.1", ListenAddress = "127.0.0.1", TcpPort = 0, NormalTeamSizes = "1,3" };
        var games = new List<StandIn>();
        var full = false;
        OnlineServer NewServer() => new(folder, settings, (map, players) => { if (full) return null; var game = new StandIn(40000 + games.Count, players) { Map = map }; games.Add(game); return game; }, 1, runes);
        string[] logins = ["un_", "deux_", "trois_", "quatre_", "cinq_", "six_"];
        await using (var server = NewServer())
        {
            foreach (var login in logins) server.Accounts.TryRegister(login, "", Secret, out _, out _);
            await server.StartAsync();
            await using var tunnel = new Tunnel(server.Card with { Address = "127.0.0.1" }, 0, 0);
            tunnel.Start();
            var p = new List<Player>();
            foreach (var login in logins) { p.Add(await Player.Connect(tunnel)); await p[^1].LogIn(login, Secret); }

            Checks.That("the client is told that there are normal games", Wire.Get(await p[0].Call("clientFacadeService", "getLoginDataPacketForUser"), "matchMakingEnabled") is true);
            var queues = List(await p[0].Call(Queues, "getAvailableQueues"));
            Checks.That("one queue for each team size", queues.Count == 2 && Is(queues[1], "GameQueueConfig") && Wire.Int(Wire.Get(queues[1], "numPlayersPerTeam")) == 3 && Wire.Get(queues[1], "type") as string == "NORMAL");
            Checks.That("a queue that does not exist", Joined(await p[0].Call(Queues, "attachToGame", 2d)).Count == 0);

            // One against one.
            var info = Joined(await p[0].Call(Queues, "attachToGame", 1d));
            Checks.That("one waits alone", info.Count == 1 && Wire.Int(Wire.Get(info[0], "queueLength")) == 1 && Wire.Int(Wire.Get(info[0], "queueId")) == 1);
            await p[0].Call(Queues, "purgeFromQueues");
            await p[1].Call(Queues, "attachToGame", 1d);
            await Task.Delay(300);
            Checks.That("who stopped waiting is not taken", !p[1].Heard.Any(m => Is(m, "GameDTO")));
            await p[0].Call(Queues, "attachToGame", 1d);
            var (one, two) = (await Selection(p[0]), await Selection(p[1]));
            Checks.That("two who wait go to the champion selection", one is not null && two is not null && Wire.Get(one, "gameType") as string == "NORMAL_GAME" && Teams(one) == "1-1" && Wire.Get(one, "ownerSummary") is null);
            Checks.That("a normal game is not in the list of custom games", List(await p[2].Call(Games, "listAllPracticeGames")).Count == 0 && await p[2].Fails(Games, "joinGame", Wire.Get(one, "id"), ""));

            // Somebody leaves the selection: the other goes home and hears who is missing.
            await p[1].Call(Games, "quitGame");
            var over = await p[0].Hears(m => State(m) == "TERMINATED");
            Checks.That("a selection that somebody leaves is over for all", over is not null && Teams(over) is "1-0" or "0-1");
            Checks.That("and nobody is in a game any more", await p[0].Call(Games, "getGameForUser") is null);

            // A whole game, with its result.
            foreach (var player in p) player.Heard.Clear();
            await p[0].Call(Queues, "attachToGame", 1d);
            await p[1].Call(Queues, "attachToGame", 1d);
            await Selection(p[0]);
            await p[0].Call(Games, "selectChampion", Champion("Annie")); await p[0].Call(Games, "selectSpells", Spells(4, 11));
            await p[1].Call(Games, "selectChampion", Champion("Ryze")); await p[1].Call(Games, "selectSpells", Spells(7, 6));
            Checks.That("the game starts", await Checks.Soon(() => games.Count == 1) && games[0].Map == 1);
            var keys = new[] { await Key(p[0]), await Key(p[1]) };
            var blue = games[0].Players[0].Team == Team.Order ? games[0].Players[0] : games[0].Players[1];
            games[0].Winner = Team.Order;
            for (var i = 0; i < 2; i++) await tunnel.GameClosed($"192.0.2.1 1 {keys[i]} {i + 1}");
            await p[0].Hears(m => Is(m, "EndOfGameStats"));
            var (winner, loser) = ((int)blue.PlayerId, 3 - (int)blue.PlayerId);
            var stats = await p[2].Call("playerStatsService", "retrievePlayerStatsByAccountId", (double)winner);
            Checks.That("the winner has a victory, for all to see", Totals(stats) == "3:1 2:0 52:0" && await Summary(p[2], winner) == "1 0 0");
            stats = await p[2].Call("playerStatsService", "retrievePlayerStatsByAccountId", (double)loser);
            var past = List(Wire.Get(stats, "gameStatistics"));
            Checks.That("the loser a defeat", Totals(stats) == "3:0 2:1 52:0" && await Summary(p[2], loser) == "0 1 0");
            Checks.That("and the game is among the last ones", past.Count == 1 && Is(past[0], "PlayerGameStats") && Wire.Get(past[0], "gameType") as string == "MATCHED_GAME" && Codes(past[0]) == "25 40"
                && Wire.Int(Wire.Get(past[0], "championId")) == (loser == 1 ? 1 : 13) && Wire.Get(past[0], "createDate") is DateTime);
            var spells = Wire.Get(await p[0].Call("summonerService", "getAllSummonerData"), "summonerDefaultSpells");
            Checks.That("the last spells are there again", Wire.Int(Wire.Get(Wire.Get(spells, "spellDefault1"), "spellId")) == 4 && Wire.Int(Wire.Get(Wire.Get(spells, "spellDefault2"), "spellId")) == 11);

            // Who closes the game before its end has left it; the other may still win.
            foreach (var player in p) player.Heard.Clear();
            await p[0].Call(Queues, "attachToGame", 1d);
            await p[1].Call(Queues, "attachToGame", 1d);
            await Selection(p[0]);
            await p[0].Call(Games, "selectChampion", Champion("Annie")); await p[0].Call(Games, "selectSpells", Spells(4, 11));
            await p[1].Call(Games, "selectChampion", Champion("Ryze")); await p[1].Call(Games, "selectSpells", Spells(7, 6));
            await Checks.Soon(() => games.Count == 2);
            games[1].Quit.Add(1);
            await tunnel.GameClosed($"192.0.2.1 1 {await Key(p[0])} 1");
            stats = await p[2].Call("playerStatsService", "retrievePlayerStatsByAccountId", 1d);
            Checks.That("a game left before its end", Totals(stats).EndsWith("52:1", StringComparison.Ordinal) && Codes(List(Wire.Get(stats, "gameStatistics"))[^1]) == "40");
            await p[1].Call(Games, "quitGame");

            // No port left.
            foreach (var player in p) player.Heard.Clear();
            full = true;
            await p[0].Call(Queues, "attachToGame", 1d);
            await p[1].Call(Queues, "attachToGame", 1d);
            await Selection(p[0]);
            await p[0].Call(Games, "selectChampion", Champion("Annie")); await p[0].Call(Games, "selectSpells", Spells(4, 11));
            await p[1].Call(Games, "selectChampion", Champion("Ryze")); await p[1].Call(Games, "selectSpells", Spells(7, 6));
            Checks.That("a game that cannot start says so in the client's own way", await p[0].Hears(m => State(m) == "FAILED_TO_START") is not null
                && string.Join(" ", p[0].Heard.Select(State).Where(s => s is not null).Distinct()) == "CHAMP_SELECT START_REQUESTED FAILED_TO_START" && await p[0].Call(Games, "getGameForUser") is null);
            full = false;

            await ArrangedTeams(p);

            // A connection that is lost keeps its place.
            await Task.Delay(300); // the last messages of the game before
            foreach (var player in p) player.Heard.Clear();
            await p[0].Call(Queues, "attachToGame", 1d);
            var before = p[0];
            before.Client.Close();
            await Task.Delay(300);
            await p[1].Call(Queues, "attachToGame", 1d);
            await Task.Delay(1500);
            Checks.That("nobody plays against somebody who is away", !p[1].Heard.Any(m => Is(m, "GameDTO")));
            p[0] = await Player.Connect(tunnel, $"un_:{before.Token}");
            p[0].Keep(before);
            Checks.That("who comes back waits as before", await Selection(p[0]) is not null && await Selection(p[1]) is not null);
            await p[1].Call(Games, "quitGame");
            foreach (var player in p) player.Client.Close();
        }
        await using (var server = NewServer())
        {
            Checks.That("the results and the spells are kept with the account", server.Accounts.CareerOf(server.Accounts.Find(1)!) is { Spell1: 4, Spell2: 11, Leaves: 1, Recent.Count: 2 });
            server.Accounts.Erase(server.Accounts.Find(1)!);
            server.Accounts.TryRegister("un_", "", Secret, out var next, out _);
            Checks.That("and go with it", next is not null && server.Accounts.CareerOf(next) == Career.New);
        }
    }

    private static async Task ArrangedTeams(List<Player> p)
    {
        const string invitation = "123456789";
        foreach (var player in p) player.Heard.Clear();
        Checks.That("nobody is put in a team without having accepted", Joined(await p[0].Call(Queues, "attachTeamToGame", 3d, new object[] { 1d, 2d }, invitation)).Count == 0 && p[1].Heard.IsEmpty);
        await p[1].Call(Queues, "acceptInviteForMatchmakingGame", "987");
        Checks.That("nor with another invitation", Joined(await p[0].Call(Queues, "attachTeamToGame", 3d, new object[] { 1d, 2d }, invitation)).Count == 0);
        await p[1].Call(Queues, "acceptInviteForMatchmakingGame", invitation);
        Checks.That("a team waits together", Joined(await p[0].Call(Queues, "attachTeamToGame", 3d, new object[] { 1d, 2d }, invitation)) is [var queue] && Wire.Int(Wire.Get(queue, "queueLength")) == 2
            && await p[1].Hears(m => Is(m, "SearchingForMatchNotification")) is not null);
        await p[1].Call(Queues, "purgeFromQueues");
        Checks.That("when one leaves, the team hears who", await p[0].Hears(m => Is(m, "GameNotification")) is { } gone && Wire.Get(gone, "type") as string == "PLAYER_QUIT" && Wire.Get(gone, "messageArgument") as string == "2");
        Checks.That("an accepted invitation is good for one time", Joined(await p[0].Call(Queues, "attachTeamToGame", 3d, new object[] { 1d, 2d }, invitation)).Count == 0);

        // Three alone, then a pair, then one more: the pair stays together.
        for (var i = 2; i < 5; i++) await p[i].Call(Queues, "attachToGame", 3d);
        await p[1].Call(Queues, "acceptInviteForMatchmakingGame", invitation);
        await p[0].Call(Queues, "attachTeamToGame", 3d, new object[] { 1d, 2d }, invitation);
        await Task.Delay(200);
        Checks.That("five are not enough for three against three", !p.Any(player => player.Heard.Any(m => Is(m, "GameDTO"))));
        await p[5].Call(Queues, "attachToGame", 3d);
        var game = await Selection(p[0]);
        var ours = new[] { "teamOne", "teamTwo" }.Select(team => List(Wire.Get(game, team)).Select(m => Wire.Int(Wire.Get(m, "accountId"))).ToArray()).First(team => team.Contains(1));
        Checks.That("the sixth makes a game, and a team is not split", Teams(game) == "3-3" && ours.Contains(2) && await Selection(p[5]) is not null);
        await p[0].Call(Games, "quitGame");
        await p[5].Hears(m => State(m) == "TERMINATED");
    }

    /// <summary>The winter map is there when its file is.</summary>
    public static async Task Winter(RuneShelf runes)
    {
        await using var lobby = new Lobby(new AccountStore(null), new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0), 1) { StartGame = (_, _) => null, Runes = runes, Maps = [1, 2] };
        await lobby.StartAsync();
        var player = new Player(new RtmpSharp.Net.RtmpClient(new Uri($"rtmp://{lobby.EndPoint}"), new SerializationContext(), ObjectEncoding.Amf3));
        await player.Client.ConnectAsync();
        await player.LogIn("Testeur", "x");
        Checks.That("both maps are offered", List(await player.Call("gameMapService", "getGameMapList")).Select(m => Wire.Int(Wire.Get(m, "mapId"))).SequenceEqual([1, 2]));
        Checks.That("a custom game opens in winter", Wire.Int(Wire.Get(await player.Call(Games, "createPracticeGame", "Hiver", Wire.Obj("game.map.GameMap", ("mapId", 2)), 5, ""), "mapId")) == 2);
        Checks.That("not on a map that does not exist", await player.Fails(Games, "createPracticeGame", "Ailleurs", Wire.Obj("game.map.GameMap", ("mapId", 3)), 5, ""));
        Checks.That("alone, there are no normal games", await player.Call(Queues, "isMatchmakingEnabled") is false && List(await player.Call(Queues, "getAvailableQueues")).Count == 0);
        player.Client.Close();
    }

    private static List<object> Joined(object? answer) => List(Wire.Get(answer, "joinedQueues"));
    private static Task<object?> Selection(Player player) => player.Hears(m => State(m) == "CHAMP_SELECT");
    private static string Teams(object? game) => $"{List(Wire.Get(game, "teamOne")).Count}-{List(Wire.Get(game, "teamTwo")).Count}";
    private static async Task<object?> Key(Player player) => Wire.Get(await player.Hears(m => Is(m, "PlayerCredentialsDto")), "encryptionKey");
    private static string Totals(object? stats) => string.Join(" ", List(Wire.Get(stats, "lifetimeStatistics")).Select(s => $"{Wire.Int(Wire.Get(Wire.Get(s, "statType"), "id"))}:{Wire.Int(Wire.Get(s, "value"))}"));
    private static string Codes(object? game) => string.Join(" ", List(Wire.Get(game, "statistics")).Select(s => Wire.Int(Wire.Get(Wire.Get(s, "statType"), "code"))));
    private static async Task<string> Summary(Player player, int number) => await player.Call("statisticsService", "getSummonerSummaryByInternalName", "sum" + number) is var seen
        ? $"{Wire.Int(Wire.Get(seen, "wins"))} {Wire.Int(Wire.Get(seen, "losses"))} {Wire.Int(Wire.Get(seen, "leaves"))}" : "";
}
