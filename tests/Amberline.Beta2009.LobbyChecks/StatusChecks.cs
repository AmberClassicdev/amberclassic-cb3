using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using Amberline.Beta2009;
using RtmpSharp.IO;

/// <summary>What the owner's Discord bot reads: who is there and which games run.</summary>
internal static class StatusChecks
{
    public static async Task Run(RuneShelf runes)
    {
        const string service = "practiceGameService", login = "identifiant_cache", secret = "secret de test 1", address = "192.0.2.77";
        var folder = Checks.NewFolder("beta2009-status-");
        var (port, web) = (FreePort(), FreePort());
        var games = new List<StandIn>();
        var settings = Online.Settings.Default with { PublicAddress = address, ListenAddress = "127.0.0.1", TcpPort = 0, WebPort = web, StatusPort = port };
        await using var server = new OnlineServer(folder, settings, (_, players) => { var game = new StandIn(40000, players); games.Add(game); return game; }, 1, runes);
        await server.StartAsync();
        server.Accounts.TryRegister(login, "Camille", secret, out _, out _);
        server.Accounts.TryRegister("autre_cache", "Marie_Lou", secret, out _, out _);

        var (status, text) = await Read(port);
        Checks.That("nobody is there", status == 200 && text.Contains("Content-Type: application/json\r\n", StringComparison.Ordinal)
            && Body(text) == """{"state":"running","online":[],"gamesRunning":0,"cards":[]}""");
        Checks.That("only this computer can ask", IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(e => e.Port == port).All(e => e.Address.Equals(IPAddress.Loopback)));
        Checks.That("no other page there", (await Ask(port, StatusPage.Path + "x")).Status == 404 && (await Ask(port, "/register")).Status == 404);
        Checks.That("a request passed on by a web server is refused", (await Hosting.Ask(port, Request(StatusPage.Path, "beta.exemple.fr"), false)).Status == 403
            && (await Hosting.Ask(port, $"GET {StatusPage.Path} HTTP/1.1\r\nHost: 127.0.0.1\r\nX-Forwarded-For: 192.0.2.9\r\n\r\n", false)).Status == 403);
        Checks.That("the public pages do not have it", (await Ask(web, StatusPage.Path)).Status == 404 && (await Hosting.Ask(server.Card.Port, Request(StatusPage.Path, "127.0.0.1"))).Status == 404);

        await using var tunnel = new Tunnel(server.Card with { Address = "127.0.0.1" }, 0, 0);
        tunnel.Start();
        var one = await Player.Connect(tunnel); await one.LogIn(login, secret);
        var two = await Player.Connect(tunnel); await two.LogIn("autre_cache", secret);
        Checks.That("two players in the menu", await Doing(port) == "Camille: Home, Marie\\_Lou: Home");

        var game = await one.Call(service, "createPracticeGame", "@all (9/10 players)", Wire.Obj("game.map.GameMap", ("mapId", 1)), 5, "mot-de-passe");
        var id = Wire.Get(game, "id");
        await two.Call(service, "joinGame", id, "mot-de-passe");
        Checks.That("a lobby, never with its number of players, even through its name", await Doing(port) == "Camille: custom game \"all 910 players\" (#1), Marie\\_Lou: custom game \"all 910 players\" (#1)");
        Checks.That("whatever cookie is sent", (await Hosting.Ask(port, $"GET {StatusPage.Path} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nCookie: local=1\r\n\r\n", false)).Status == 200);

        // The bot must find no size in a name, no mention and no mark.
        var three = await Player.Connect(tunnel); server.Accounts.TryRegister("troisieme", "Zoe", secret, out _, out _); await three.LogIn("troisieme", secret);
        foreach (var (name, shown) in new[] { ("Room 1/10 players", "custom game \"Room 110 players\" (#2)"), ("“a” [b](c) #d &e\u2028f", "custom game \"a bc d ef\" (#3)"), ("()/_*", "Custom game") })
        {
            await three.Call(service, "createPracticeGame", name, Wire.Obj("game.map.GameMap", ("mapId", 1)), 5, "");
            Checks.That($"a lobby shown as {shown}", (await Doing(port)).EndsWith($"Zoe: {shown}", StringComparison.Ordinal));
        }
        three.Client.Close();
        await Checks.Soon(() => !Doing(port).GetAwaiter().GetResult().Contains("Zoe", StringComparison.Ordinal));

        await one.Call(service, "selectBotChampion", Wire.Obj("catalog.champion.Champion", ("skinName", "Bowmaster")), Bot("Bowmaster", 200));
        await one.Call(service, "startChampionSelection", id, 0);
        Checks.That("champion selection, no card yet", await Doing(port) == "Camille: Champion select, Marie\\_Lou: Champion select" && Body((await Read(port)).Text).Contains("\"cards\":[]", StringComparison.Ordinal));
        foreach (var (player, skin) in new[] { (one, "Annie"), (two, "GreenTerror") })
        {
            await player.Call(service, "selectChampion", Wire.Obj("catalog.champion.Champion", ("skinName", skin)));
            await player.Call(service, "selectSpells", Wire.Obj("summoner.Spell", ("spellId", 6)), Wire.Obj("summoner.Spell", ("spellId", 7)));
        }
        await Checks.Soon(() => games.Count == 1);
        Checks.That("in game", await Doing(port) == "Camille: In game, Summoner's Rift, Marie\\_Lou: In game, Summoner's Rift");
        var body = Body((await Read(port)).Text);
        using (var read = JsonDocument.Parse(body))
        {
            var card = read.RootElement.GetProperty("cards")[0];
            Checks.That("the card of the game", read.RootElement.GetProperty("gamesRunning").GetInt32() == 1 && card.GetProperty("id").GetString()!.StartsWith($"{DateTime.UtcNow.Year}", StringComparison.Ordinal) && card.GetProperty("id").GetString()!.EndsWith("-1", StringComparison.Ordinal)
                && card.GetProperty("map").GetString() == "Summoner's Rift" && card.GetProperty("mode").GetString() == "" && card.GetProperty("elapsedSeconds").GetInt32() == 1234);
            Checks.That("teams with the names of the champions", card.GetProperty("blue").GetRawText() == """[{"player":"Camille","champion":"Annie"}]"""
                && card.GetProperty("red").EnumerateArray().Select(s => $"{s.GetProperty("player")} {s.GetProperty("champion")}").SequenceEqual(["Marie_Lou Cho'Gath", "Bot Ashe"]));
        }
        Checks.That("no login, password, token or address", !new[] { login, "autre_cache", secret, "mot-de-passe", one.Token, two.Token, address, "127.0.0.1" }.Any(s => body.Contains(s, StringComparison.OrdinalIgnoreCase)));

        // Somebody who connects and says nothing, or too much, holds it up for two seconds at most.
        using (var silent = new TcpClient("127.0.0.1", port)) Checks.That("a silent connection does not block it", (await Read(port)).Status == 200);
        Checks.That("nor does a request without end", (await Hosting.Ask(port, "GET / HTTP/1.1\r\nX: " + new string('x', 7000), false)).Status == 0 && (await Read(port)).Status == 200);

        games[0].Winner = Team.Order;
        Checks.That("a finished game is no longer shown", await Doing(port) == "Camille: End of game, Marie\\_Lou: End of game" && Body((await Read(port)).Text).Contains("\"gamesRunning\":0,\"cards\":[]", StringComparison.Ordinal));

        // The port is taken: the rest of the server does not notice.
        var elsewhere = Checks.NewFolder("beta2009-status2-");
        await using var beside = new OnlineServer(elsewhere, settings with { WebPort = 0 }, (_, _) => null, 1, runes);
        await beside.StartAsync();
        Checks.That("a taken port stops nothing else", (await Hosting.Ask(beside.Card.Port, Hosting.Get(WebSite.SignUpPath))).Status == 200 && (await Read(port)).Status == 200);
    }

    private static AsObject Bot(string skin, int team) => Wire.Obj("game.BotParticipant", ("summonerInternalName", $"bot_{skin}_{team}"), ("teamId", $"{team}"), ("botSkillLevel", 1d));

    private static string Request(string path, string host) => $"GET {path} HTTP/1.1\r\nHost: {host}\r\n\r\n";
    private static Task<(int Status, string Text)> Ask(int port, string path) => Hosting.Ask(port, Request(path, $"127.0.0.1:{port}"), false);
    private static Task<(int Status, string Text)> Read(int port) => Ask(port, StatusPage.Path);
    private static string Body(string answer) => answer[(answer.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..];

    private static async Task<string> Doing(int port)
    {
        using var read = JsonDocument.Parse(Body((await Read(port)).Text));
        return string.Join(", ", read.RootElement.GetProperty("online").EnumerateArray().Select(p => $"{p.GetProperty("summoner")}: {p.GetProperty("doing")}"));
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
