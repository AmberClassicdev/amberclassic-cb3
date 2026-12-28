using Amberline.Beta2009;

/// <summary>A server where everybody is a friend of everybody.</summary>
internal static class EverybodyChecks
{
    private const string Secret = "secret de test 1", There = "<presence><status>Online</status></presence>", List = "<iq type='get' id='liste'><query xmlns='jabber:iq:roster'/></iq>";

    public static async Task Run(RuneShelf runes)
    {
        var folder = Checks.NewFolder("beta2009-friends-");
        var settings = Online.Settings.Default with { PublicAddress = "192.0.2.1", ListenAddress = "127.0.0.1", TcpPort = 0 };
        Checks.That("it is so unless the settings say otherwise", settings.EverybodyIsFriends);
        // Two of them were friends before, in a group; the third had asked the first, who never answered.
        Directory.CreateDirectory(Path.Combine(folder, "amis"));
        File.WriteAllText(Path.Combine(folder, "amis", "amis-1.json"), """{"Friends":{"2":"Clan"},"Asked":{},"Requests":[3]}""");
        await using (var server = new OnlineServer(folder, settings, (_, _) => null, 1, runes))
        {
            foreach (var (login, name) in new[] { ("un", "Camille"), ("deux", "Marie Lou"), ("trois", "Zoe"), ("banni", "Banni") }) server.Accounts.TryRegister(login + "_", name, Secret, out _, out _);
            server.Accounts.SetBanned(server.Accounts.Find("Banni")!, true);
            await server.StartAsync();
            await using var tunnel = new Tunnel(server.Card with { Address = "127.0.0.1" }, 0, 0);
            tunnel.Start();

            var (one, a) = await Enter(tunnel, "un_");
            Checks.That("the list has everybody, in the groups of before", await a.Hears("id=\"liste\"><query xmlns=\"jabber:iq:roster\"><item jid=\"sum2@pvp.net\" name=\"Marie Lou\" subscription=\"both\"><group>Clan</group></item>"
                + "<item jid=\"sum3@pvp.net\" name=\"Zoe\" subscription=\"both\"></item></query>"));
            var (two, b) = await Enter(tunnel, "deux_");
            Checks.That("who comes in is seen by the others, and sees them", await a.Hears("<presence from=\"sum2@pvp.net/xiff\" to=\"sum1@pvp.net/xiff\"><status>Online</status>")
                && await b.Hears("<presence from=\"sum1@pvp.net/xiff\" to=\"sum2@pvp.net/xiff\"><status>Online</status>"));
            Checks.That("an old request asks nothing any more", !a.All.Contains("subscribe\"", StringComparison.Ordinal));

            var (status, _) = await Hosting.Ask(server.Card.Port, Hosting.Post(WebSite.SignUpPath, "", ("username", "nouveau"), ("summoner", "Nouveau"), ("password", Secret)));
            const string added = "<query xmlns=\"jabber:iq:roster\"><item jid=\"sum5@pvp.net\" name=\"Nouveau\" subscription=\"both\"></item></query>";
            Checks.That("a new account appears at once in the open lists", status == 200 && await a.Hears(added) && await b.Hears(added));
            var (five, e) = await Enter(tunnel, "nouveau");
            Checks.That("and is there once it logs in, with its own list full", await a.Hears("<presence from=\"sum5@pvp.net/xiff\"") && await e.Hears("jid=\"sum1@pvp.net\"") && await e.Hears("jid=\"sum3@pvp.net\"")
                && await e.Hears("<presence from=\"sum2@pvp.net/xiff\""));

            a.Send("<iq type='set' id='retire'><query xmlns='jabber:iq:roster'><item jid='sum2@pvp.net' subscription='remove'/></query></iq><presence to='sum2@pvp.net' type='unsubscribed'/>");
            a.Send("<iq type='set' id='groupe'><query xmlns='jabber:iq:roster'><item jid='sum3@pvp.net' name='Zoe'><group>Midi</group></item></query></iq>");
            Checks.That("nobody can be taken out", await a.Hears("id=\"groupe\"") && !a.All.Contains("subscription=\"remove\"", StringComparison.Ordinal) && !b.All.Contains("subscription=\"remove\"", StringComparison.Ordinal));
            b.Send("<presence><show>dnd</show></presence>");
            Checks.That("a change of state is seen", await a.Hears("<show>dnd</show>") && await e.Hears("<show>dnd</show>"));

            two.Client.Close();
            Checks.That("who leaves is seen as gone", await a.Hears("type=\"unavailable\" from=\"sum2@pvp.net/xiff\""));
            (status, _) = await Hosting.Ask(server.Card.Port, Hosting.Post(WebSite.AccountPath, "", ("action", "delete"), ("username", "deux_"), ("password", Secret), ("confirm", "yes")));
            Checks.That($"a deleted account leaves the open lists", status == 200 && await a.Hears("<item jid=\"sum2@pvp.net\" subscription=\"remove\"/>"));
            one.Client.Close(); five.Client.Close();
            foreach (var talker in new[] { a, b, e }) talker.Dispose();
        }
        await using (var server = new OnlineServer(folder, settings, (_, _) => null, 1, runes))
        {
            await server.StartAsync();
            await using var tunnel = new Tunnel(server.Card with { Address = "127.0.0.1" }, 0, 0);
            tunnel.Start();
            var (one, a) = await Enter(tunnel, "un_");
            Checks.That("the groups are kept", await a.Hears("name=\"Zoe\" subscription=\"both\"><group>Midi</group>") && !a.All.Contains("sum2@", StringComparison.Ordinal));
            one.Client.Close(); a.Dispose();
        }
    }

    private static async Task<(Player, Talker)> Enter(Tunnel tunnel, string login)
    {
        var player = await Player.Connect(tunnel);
        await player.LogIn(login, Secret);
        var talker = await Talker.LogIn(tunnel, player.Token);
        talker.Send(List);
        talker.Send(There);
        return (player, talker);
    }
}
