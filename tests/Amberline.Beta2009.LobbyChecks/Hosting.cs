using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Amberline.Beta2009;
using RtmpSharp.IO;

/// <summary>What an owner and a new player go through: the pages, the player's copy of the client, coming back to a game, backups.</summary>
internal static class Hosting
{
    internal static async Task<(int Status, string Text)> Ask(int port, string request, bool encrypted = true)
    {
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port);
        Stream stream = client.GetStream();
        if (encrypted)
        {
            var tls = new SslStream(stream);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "x", RemoteCertificateValidationCallback = (_, _, _, _) => true });
            stream = tls;
        }
        await stream.WriteAsync(Encoding.UTF8.GetBytes(request));
        using var all = new MemoryStream();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await stream.CopyToAsync(all, stop.Token); } catch (IOException) { }
        var text = Encoding.UTF8.GetString(all.ToArray());
        return (text.StartsWith("HTTP/1.1 ", StringComparison.Ordinal) ? int.Parse(text[9..12]) : 0, text);
    }

    internal static string Get(string path) => $"GET {path} HTTP/1.1\r\nHost: x\r\n\r\n";
    internal static string Post(string path, string more, params (string, string)[] fields)
    {
        var body = string.Join('&', fields.Select(f => $"{f.Item1}={WebUtility.UrlEncode(f.Item2)}"));
        return $"POST {path} HTTP/1.1\r\nHost: x\r\n{more}Content-Type: application/x-www-form-urlencoded\r\nContent-Length: {body.Length}\r\n\r\n{body}";
    }

    public static async Task Pages(RuneShelf runes)
    {
        // A server of its own: the limits count every try from this address.
        var folder = Directory.CreateTempSubdirectory("beta2009-pages-").FullName;
        await using var server = new OnlineServer(folder, Online.Settings.Default with { PublicAddress = "192.0.2.1", ListenAddress = "127.0.0.1", TcpPort = 0, InvitationCode = "merle" }, (_, _) => null, 1, runes);
        await server.StartAsync();
        await using var tunnel = new Tunnel(server.Card with { Address = "127.0.0.1" }, 0, 0);
        tunnel.Start();
        var port = server.Card.Port;
        Task<(int Status, string Text)> SignUp(string login, string name, string password, string code = "merle", string more = "") =>
            Ask(port, Post("/register", more, ("username", login), ("summoner", name), ("password", password), ("code", code)));

        var form = await Ask(port, Get("/register"));
        Checks.That("the sign-up page asks for the code", form.Status == 200 && form.Text.Contains("name=code", StringComparison.Ordinal) && form.Text.Contains("Content-Security-Policy", StringComparison.Ordinal));
        Checks.That("its style", await Ask(port, Get("/style.css")) is (200, var css) && css.Contains("text/css", StringComparison.Ordinal) && css.Contains(".wordmark", StringComparison.Ordinal));
        Checks.That("the root leads to it", await Ask(port, Get("/")) is (302, var to) && to.Contains("Location: /register", StringComparison.Ordinal));
        Checks.That("a browser without https is sent to it", await Ask(port, Get("/register"), encrypted: false) is (301, var secure) && secure.Contains($"Location: https://192.0.2.1:{port}/register", StringComparison.Ordinal));
        Checks.That("nothing else is served", (await Ask(port, Get("/../reglages.json"))).Status == 404 && (await Ask(port, Get("/comptes/"))).Status == 404 && (await Ask(port, Get("/beta-2009-joueur.zip"))).Status == 404);

        var wrong = await SignUp("Ab", "x!", "court", "faux");
        Checks.That("all that is wrong is told at once", wrong.Status == 400 && new[] { "#username", "#summoner", "#password", "#code" }.All(f => wrong.Text.Contains(f, StringComparison.Ordinal)));
        var hostile = await SignUp("\"><script>alert(1)</script>", "<b>x", "court");
        Checks.That("what was typed comes back harmless, never the password", hostile.Status == 400 && !hostile.Text.Contains("<script", StringComparison.Ordinal) && !hostile.Text.Contains("court\"", StringComparison.Ordinal));
        Checks.That("an account is made", await SignUp("Le_Nouveau", "Beau Joueur", "mot de passe très long é") is (200, var made) && made.Contains("le_nouveau", StringComparison.Ordinal) && !made.Contains("très long", StringComparison.Ordinal));
        Checks.That("not twice, neither login nor summoner name", await SignUp("le_nouveau", "beaujoueur", "mot de passe très long é") is (400, var twice) && twice.Contains("#username", StringComparison.Ordinal) && twice.Contains("#summoner", StringComparison.Ordinal));
        Checks.That("another site cannot send the form", (await SignUp("intrus", "", "mot de passe long", more: "Sec-Fetch-Site: cross-site\r\n")).Status == 403);

        var player = await Player.Connect(tunnel);
        var session = await player.LogIn("le_nouveau", "mot de passe très long é");
        var summary = Wire.Get(session, "accountSummary");
        Checks.That("one logs in with the login, and shows the summoner name", Wire.Get(summary, "username") as string == "le_nouveau" && Wire.Get(summary, "summonerName") as string == "Beau Joueur");
        Checks.That("the summoner name is not a login", await player.Refused("loginService", "login", Player.Credentials("Beau Joueur", "mot de passe très long é")) is not null);
        await player.LogIn("le_nouveau", "mot de passe très long é");

        Task<(int Status, string Text)> Account(string action, string password, params (string, string)[] more) => Ask(port, Post("/account", "", [("action", action), ("username", "le_nouveau"), ("password", password), .. more]));
        Checks.That("the page of the account", (await Ask(port, Get("/account"))).Status == 200);
        Checks.That("a connected account is not deleted", await Account("delete", "mot de passe très long é", ("confirm", "yes")) is (400, var busy) && busy.Contains("logged in", StringComparison.Ordinal));
        Checks.That("a wrong password changes nothing", (await Account("password", "faux", ("new", "un nouveau mot"), ("again", "un nouveau mot"))).Status == 400);
        Checks.That("nor do two different new ones", (await Account("password", "mot de passe très long é", ("new", "un nouveau mot"), ("again", "un nouveau mor"))).Status == 400);
        Checks.That("the password changes", (await Account("password", "mot de passe très long é", ("new", "un nouveau mot"), ("again", "un nouveau mot"))).Status == 200);
        Checks.That("and the player is sent out of the menu", await Checks.Soon(() => player.Client.IsDisconnected));
        var again = await Player.Connect(tunnel);
        Checks.That("only the new password works", await again.Refused("loginService", "login", Player.Credentials("le_nouveau", "mot de passe très long é")) is not null && await again.LogIn("le_nouveau", "un nouveau mot") is not null);
        again.Client.Close();
        await Task.Delay(300);
        Checks.That("a deletion must be confirmed", (await Account("delete", "un nouveau mot")).Status == 400);
        Checks.That("the player deletes the account", (await Account("delete", "un nouveau mot", ("confirm", "yes"))).Status == 200);
        Checks.That("it is gone, its names are free, its number is not used again", server.Accounts.FindLogin("le_nouveau") is null && (await SignUp("le_nouveau", "Beau Joueur", "mot de passe 2009")).Status == 200 && server.Accounts.FindLogin("le_nouveau") is { Id: 2 });
        await Account("delete", "mot de passe 2009", ("confirm", "yes"));

        foreach (var (what, request) in new[]
        {
            ("no length", "POST /register HTTP/1.1\r\n\r\n"), ("a length that lies", "POST /register HTTP/1.1\r\nContent-Length: 99999999\r\n\r\n"), ("a negative length", "POST /register HTTP/1.1\r\nContent-Length: -5\r\n\r\n"),
            ("chunks", "POST /register HTTP/1.1\r\nTransfer-Encoding: chunked\r\nContent-Length: 3\r\n\r\nabc"), ("another verb", "DELETE /account HTTP/1.1\r\n\r\n"), ("no request", "GET\r\n\r\n"), ("a full address", "GET http://x/ HTTP/1.1\r\n\r\n"),
            ("a long head", "GET /register HTTP/1.1\r\nX: " + new string('a', 9000) + "\r\n\r\n"),
        })
            Checks.That($"refused: {what}", (await Ask(port, request)).Status is 400 or 405 or 0);
        Checks.That("strange fields", (await Ask(port, "POST /account HTTP/1.1\r\nContent-Length: 21\r\n\r\n=&&%zz=%&username&a=b")).Status is 400 or 429);
        Checks.That("tries are counted per address", (await Checks.Many(12, () => SignUp("ab", "", "x"))).Any(a => a.Status == 429) && (await Checks.Many(12, () => Account("password", "x"))).Any(a => a.Status == 429));

        // The pages behind a web server of this computer: the address it tells is the one that counts.
        var desk = new AccountDesk(new AccountStore(Path.Combine(folder, "essai")), () => new(true, "")) { ChangePassword = (_, _, _, _) => null, Delete = (_, _, _) => null };
        var site = new WebSite(desk, new PlayerPack());
        var clear = new TcpListener(IPAddress.Loopback, 0); clear.Start(); var free = ((IPEndPoint)clear.LocalEndpoint).Port; clear.Stop();
        site.StartBehindProxy(new(IPAddress.Loopback, free));
        Checks.That("behind a web server, without a code", await Ask(free, Get("/register"), false) is (200, var plain) && !plain.Contains("name=code", StringComparison.Ordinal));
        foreach (var _ in Enumerable.Range(0, 12)) await Ask(free, Post("/register", "X-Forwarded-For: 9.9.9.9, 1.2.3.4\r\n", ("username", "x")), false);
        Checks.That("limits follow the address the web server saw", (await Ask(free, Post("/register", "X-Forwarded-For: 7.7.7.7, 1.2.3.4\r\n", ("username", "x")), false)).Status == 429 && (await Ask(free, Post("/register", "X-Forwarded-For: 1.2.3.5\r\n", ("username", "x")), false)).Status == 400);
        site.Stop();
        Directory.Delete(Path.Combine(folder, "essai"), recursive: true);

        // The settings are read again while the server runs.
        Online.Write(folder, Online.Settings.Default with { SignUps = false });
        Checks.That("the owner closes the sign-ups at once", (await Ask(port, Get("/register"))).Status == 403 && !(await tunnel.Register("tard_venu", "un bon secret", null, "merle")).Ok);
        File.Delete(Path.Combine(folder, "reglages.json"));
        // An archive for the players, when the owner put the Windows program there.
        var extras = Directory.CreateDirectory(Path.Combine(folder, "joueur", "Serveur")).FullName;
        File.WriteAllText(Path.Combine(extras, "Beta2009Server.exe"), "le programme");
        server.Pack.Build(folder, server.Card, null);
        var download = await Ask(port, Get("/beta-2009-joueur.zip"));
        using (var zip = ZipFile.OpenRead(server.Pack.Path!))
            Checks.That("a player downloads the launcher, the address and the explanations, no more", download.Status == 200 && download.Text.Contains("application/zip", StringComparison.Ordinal)
                && zip.Entries.Select(e => e.FullName).Order().SequenceEqual(["Beta 2009/README.txt", "Beta 2009/Serveur/Beta2009Server.exe", "Beta 2009/Serveur/serveur.json"]));
        // On a server that is not Windows, the program for the players lies beside its own.
        var beside = Directory.CreateDirectory(Path.Combine(folder, "a-cote", "lanceur")).Parent!.FullName;
        Checks.That("no launcher to give without the program for Windows", PlayerPack.Launcher(Path.Combine(beside, "Beta2009Server"), beside) is null);
        var given = Path.Combine(beside, "lanceur", "Beta2009Server.exe");
        File.WriteAllText(given, "le lanceur");
        Checks.That("the one beside a server that is not Windows is given", PlayerPack.Launcher(Path.Combine(beside, "Beta2009Server"), beside) == given);
        Checks.That("a server on Windows gives its own program", PlayerPack.Launcher(@"C:\Beta2009\Serveur\Beta2009Server.exe", beside) == @"C:\Beta2009\Serveur\Beta2009Server.exe");
        Directory.Delete(extras, recursive: true);
        server.Pack.Build(folder, server.Card, PlayerPack.Launcher(null, beside));
        using (var zip = ZipFile.OpenRead(server.Pack.Path!))
        using (var program = new StreamReader(zip.GetEntry("Beta 2009/Serveur/Beta2009Server.exe")!.Open()))
            Checks.That("and it is what the players download", program.ReadToEnd() == "le lanceur");
        Directory.Delete(folder, recursive: true);
    }

    /// <summary>A launcher that knows the server by its address learns its name, and keeps it for the day the address changes.</summary>
    public static async Task Moves(RuneShelf runes)
    {
        const string name = "localhost"; // it leads here without any outside help
        var folder = Directory.CreateTempSubdirectory("beta2009-nom-").FullName;
        var path = Path.Combine(folder, "carte.json");
        var settings = Online.Settings.Default with { PublicAddress = "127.0.0.1", TcpPort = 0 };
        void Give(ServerCard card) => File.WriteAllText(path, $$"""{"Address":"{{card.Address}}","Port":{{card.Port}},"Fingerprint":"{{card.Fingerprint}}","NeedsInvitation":true,"Page":"https://beta.exemple.fr","Later":"kept"}""");
        async Task<(ServerCard Now, string Before, string After)> Start()
        {
            var before = File.ReadAllText(path);
            return (await ServerCard.Read(path).Follow(path), before, File.ReadAllText(path));
        }

        Checks.That("a wrong name is refused in the settings", new[] { "https://beta.exemple.fr", "beta.exemple.fr:24090", "192.0.2.1", "beta exemple" }.All(wrong => (Online.Settings.Default with { PublicAddress = "192.0.2.1", PublicName = wrong }).Problem()!.StartsWith("PublicName", StringComparison.Ordinal))
            && !(Online.Settings.Default with { PublicAddress = "192.0.2.1", PublicName = "beta.exemple.fr" }).Problem()!.StartsWith("PublicName", StringComparison.Ordinal));
        await using (var plain = new OnlineServer(folder, settings, (_, _) => null, 1, runes))
        {
            await plain.StartAsync();
            Give(plain.Card);
            var (now, before, after) = await Start();
            Checks.That("without a name nothing changes", plain.Card.Address == "127.0.0.1" && now.Address == "127.0.0.1" && before == after);
        }
        await using (var lost = new OnlineServer(folder, settings with { PublicName = "nulle-part.invalid" }, (_, _) => null, 1, runes))
        {
            await lost.StartAsync();
            Give(lost.Card with { Address = "127.0.0.1" });
            var (now, before, after) = await Start();
            Checks.That("a name that leads nowhere is not kept", now.Address == "127.0.0.1" && before == after);
        }
        await using var named = new OnlineServer(folder, settings with { PublicName = name }, (_, _) => null, 1, runes);
        await named.StartAsync();
        Checks.That("a new player gets the name", named.Card.Address == name);
        Give(named.Card with { Address = "127.0.0.1", Fingerprint = new string('0', 64) });
        var stranger = await Start();
        Checks.That("a server with another key is not believed", stranger.Now.Address == "127.0.0.1" && stranger.Before == stranger.After);
        Give(named.Card with { Address = "127.0.0.1" });
        var moved = await Start();
        var kept = ServerCard.Read(path);
        Checks.That("an earlier player gets the name too, and the rest of the file stays", moved.Now.Address == name && kept == moved.Now && kept.Page == "https://beta.exemple.fr" && kept.NeedsInvitation && moved.After.Contains("\"Later\": \"kept\"", StringComparison.Ordinal));
        var again = await Start();
        Checks.That("once is enough", again.Before == again.After);
        await using var tunnel = new Tunnel(kept, 0, 0);
        tunnel.Start();
        Checks.That("and the lobby answers at the name", (await tunnel.Register("par_nom", "secret par le nom", null, null, "Par Nom")).Ok);
        Checks.That("a lobby login goes through it", await (await Player.Connect(tunnel)).LogIn("par_nom", "secret par le nom") is not null);
        await named.DisposeAsync();
        var (still, _, end) = await Start();
        Checks.That("a server that is off changes nothing", still.Address == name && end == again.After);
        Directory.Delete(folder, recursive: true);
    }

    public static async Task GoOn(RuneShelf runes)
    {
        const string service = "practiceGameService";
        var folder = Directory.CreateTempSubdirectory("beta2009-reprise-").FullName;
        var settings = Online.Settings.Default with { PublicAddress = "127.0.0.1", ListenAddress = "127.0.0.1", TcpPort = 0, InvitationCode = "" };
        var server = new OnlineServer(folder, settings, (_, _) => null, 1, runes);
        await server.StartAsync();
        settings = settings with { TcpPort = server.Card.Port };
        await using var tunnel = new Tunnel(server.Card, 0, 0);
        tunnel.Start();
        await tunnel.Register("anna", "secret de anna", null, null, "Anna");
        await tunnel.Register("bruno", "secret de bruno", null, null, "Bruno");
        Task<bool> IsIn(Player p) => p.Call("loginService", "getLoggedInAccountView").ContinueWith(t => t.IsCompletedSuccessfully && t.Result is not null, TaskScheduler.Default);

        var anna = await Player.Connect(tunnel); await anna.LogIn("anna", "secret de anna");
        var bruno = await Player.Connect(tunnel); await bruno.LogIn("bruno", "secret de bruno");
        Checks.That("a stranger with a made-up token stays out", !await IsIn(await Player.Connect(tunnel, "anna:" + new string('0', 32))) && !await IsIn(await Player.Connect(tunnel, "bruno:" + anna.Token)));

        var game = await anna.Call(service, "createPracticeGame", "Reprise", Wire.Obj("game.map.GameMap", ("mapId", 1)), 5, "");
        await bruno.Call(service, "joinGame", Wire.Get(game, "id"));
        await Task.Delay(300);
        anna.Heard.Clear();
        bruno.Client.Close();
        await Task.Delay(300);
        bruno = await Back("bruno", bruno);
        Checks.That("a lost connection goes on without the password", await IsIn(bruno));
        Checks.That("the seat was kept", anna.Heard.IsEmpty
            && await Checks.Soon(() => bruno.Heard.Any(m => Wire.Get(m, "gameState") is "TEAM_SELECT"), 10));
        var twice = await Back("bruno", bruno);
        Checks.That("the server lets go of a connection that is only lost for the client", await IsIn(twice) && await Checks.Soon(() => bruno.Client.IsDisconnected));

        await server.DisposeAsync();
        var waiting = Back("anna", anna);
        await Task.Delay(1000);
        server = new OnlineServer(folder, settings, (_, _) => null, 1, runes);
        await server.StartAsync();
        anna = await waiting;
        Checks.That("the launcher waits for a server that starts again, and the login goes on", await IsIn(anna));
        Checks.That("the tokens are not in the file", !File.ReadAllText(Path.Combine(folder, "connexions.json")).Contains(anna.Token, StringComparison.OrdinalIgnoreCase));

        var other = new AccountStore(Online.AccountsFolder(folder));
        other.SetPassword(other.FindLogin("anna")!, "un autre secret");
        anna.Client.Close();
        await Task.Delay(300);
        Checks.That("not after a new password", !await IsIn(await Back("anna", anna)));
        var left = await Player.Connect(tunnel); await left.LogIn("anna", "un autre secret");
        await left.Call("loginService", "logout");
        await Task.Delay(300);
        Checks.That("nor after the player logged out", !await IsIn(await Back("anna", left)));
        await server.DisposeAsync();
        Directory.Delete(folder, recursive: true);

        async Task<Player> Back(string login, Player before) { var back = await Player.Connect(tunnel, $"{login}:{before.Token}"); back.Keep(before); return back; }
    }

    public static async Task ComeBack(string folder, Tunnel tunnel, List<StandIn> games)
    {
        const string service = "practiceGameService";
        static bool Is(object? m, string type) => m is AsObject { TypeName: { } name } && name.EndsWith("." + type, StringComparison.Ordinal);
        var player = await Player.Connect(tunnel); await player.LogIn("Testeur", "secret de Testeur");
        async Task<string> Play(string name)
        {
            player.Heard.Clear();
            var game = await player.Call(service, "createPracticeGame", name, Wire.Obj("game.map.GameMap", ("mapId", 1)), 1, "");
            await player.Call(service, "startChampionSelection", Wire.Get(game, "id"), 0);
            await player.Call(service, "selectChampion", Wire.Obj("catalog.champion.Champion", ("skinName", "Annie")));
            await player.Call(service, "selectSpells", Wire.Obj("summoner.Spell", ("spellId", 7)), Wire.Obj("summoner.Spell", ("spellId", 6)));
            return $"192.0.2.1 1 {Wire.Get(await player.Hears(m => Is(m, "PlayerCredentialsDto")), "encryptionKey")} 1";
        }

        var arguments = await Play("Retour");
        Checks.That("a client that crashed comes back, and nothing ends", await tunnel.GameClosed(arguments, mayComeBack: true, new(unchecked((int)0xC0000005), 1684)) && !player.Heard.Any(m => Is(m, "EndOfGameStats")) && !games[^1].Stopped);
        Checks.That("not with a wrong key", !await tunnel.GameClosed("192.0.2.1 1 fausse-cle 1", true) && !await tunnel.CanComeBack("192.0.2.1 1 fausse-cle 1"));
        player.Client.Close();
        await Task.Delay(300);
        Checks.That("nor does the end of the menu end it", await tunnel.CanComeBack(arguments) && !games[^1].Stopped);
        player = await Player.Connect(tunnel); await player.LogIn("Testeur", "secret de Testeur");
        games[^1].PutOut.Add(1);
        Checks.That("a player put out for doing nothing comes back, though the client closed as if by choice", await tunnel.GameClosed(arguments) && await tunnel.CanComeBack(arguments) && !games[^1].Stopped);
        games[^1].Quit.Add(1);
        Checks.That("whoever closes the game does not come back", !await tunnel.GameClosed(arguments, true) && await player.Hears(m => Is(m, "EndOfGameStats")) is not null && !await tunnel.CanComeBack(arguments));

        arguments = await Play("Fini");
        games[^1].Winner = Team.Order;
        Checks.That("nor to a game that is over", !await tunnel.GameClosed(arguments, true) && await player.Hears(m => Is(m, "EndOfGameStats")) is not null);

        // The owner bans from another program, while the player is in the menu.
        var other = new AccountStore(Online.AccountsFolder(folder));
        other.SetBanned(other.FindLogin("testeur")!, true);
        Checks.That("a ban ends the login that is open", await Checks.Soon(() => player.Client.IsDisconnected, 8));
        other.SetBanned(other.FindLogin("testeur")!, false);
        games.Clear();
    }

    private static void FreeTheVoices(string client)
    {
        static byte[] Bank(byte way) => [.. "x/Dialogue-Champions/cardmaster/Move2D\0"u8, way, 0, 0, 0, 6, 0, 0, 0, .. "/Dialogue-Champions/masteryi/Attack2D\0"u8, way, 0, 0, 0, .. "/Dialogue-Champions/annie/Joke3D\0"u8, 4, 0, 0, 0];
        var file = Path.Combine(client, "Game", "DATA", "Sounds", "FMOD", "LoL_Audio_en_US.fev");
        Checks.That("a copy without the sound bank stays as it is", Voices.Free(client) == 0 && !File.Exists(file));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, Bank(4));
        Checks.That("the champions who always said the same line say them all, and nothing else changes", Voices.Free(client) == 2 && File.ReadAllBytes(file).AsSpan().SequenceEqual(Bank(0)));
        Checks.That("only once", Voices.Free(client) == 0);
        File.Delete(file);
    }

    private static void WaitForTheScreen(string client)
    {
        var (game, settings) = (Path.Combine(client, "Game", "d3d9.dll"), Path.Combine(client, "Game", "DATA", "CFG", "game.cfg"));
        const string before = "; mes options\r\n[Sound]\r\nVSync=0\r\n[general]\r\nWidth=1234\r\n\r\n";
        File.WriteAllText(settings, before);
        VSync.Set(client);
        Checks.That("VSync comes to a player who has the game already, and the other options stay", File.ReadAllText(settings) == before.Replace("[general]\r\n", "[general]\r\nVSync=1\r\n", StringComparison.Ordinal)
            && File.ReadAllBytes(game).AsSpan().StartsWith("MZ"u8));
        Checks.That("the file beside the game is the one that also moves the effects with every picture", File.ReadAllBytes(game).AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes("SmoothEffects")) >= 0);
        var written = File.GetLastWriteTimeUtc(settings);
        VSync.Set(client);
        Checks.That("only once", File.GetLastWriteTimeUtc(settings) == written);
        File.WriteAllText(settings, "[General]\r\n vsync = 0\r\n");
        VSync.Set(client);
        Checks.That("VSync=0 is left as it is, and the file that also mends the typing stays", File.Exists(game) && File.ReadAllText(settings) == "[General]\r\n vsync = 0\r\n");
        var ours = File.ReadAllBytes(game);
        File.WriteAllBytes(game, ours[..^512]);
        VSync.Set(client);
        Checks.That("an older one of ours is replaced", File.ReadAllBytes(game).AsSpan().SequenceEqual(ours));
        File.WriteAllText(settings, "[General]");
        File.WriteAllText(game, "MZ, somebody else's");
        VSync.Set(client);
        Checks.That("another d3d9.dll is left alone", File.ReadAllText(game) == "MZ, somebody else's" && File.ReadAllText(settings) == "[General]");
        File.Delete(game);
        VSync.Set(client);
        Checks.That("settings of one line", VSync.Choice(File.ReadAllText(settings)) == "1" && VSync.Choice(VSync.WithChoice("")) == "1" && File.Exists(game));
    }

    public static void MakeClient()
    {
        Checks.That("a setting without a section", ClientSetup.Set("host=live.lol-europe.com\nxmpp_server_url=x", null, "host", "127.0.0.1") == "host=127.0.0.1\nxmpp_server_url=x\n" && ClientSetup.Set("", null, "a", "1") == "a=1\n");
        Checks.That("a setting in its section", ClientSetup.Set("[A]\nx = 1\n[B]\nx=2\n", "A", "X", "3") == "[A]\nX=3\n[B]\nx=2\n" && ClientSetup.Set("[A]\nx=1\n[B]\n", "A", "y", "3") == "[A]\nx=1\ny=3\n[B]\n" && ClientSetup.Set("", "C", "z", "1") == "[C]\nz=1\n");
        Checks.That("the developer keys", ClientSetup.WithoutDeveloperKeys("[GameEvents]\nevtShowTools = [Tab]\nevtCastSpell1 = [q]\n[CheatEvents]\nevtAny=[a]\n[X]\nevtDrawHud=1\n") == "[GameEvents]\n;evtShowTools = [Tab]\nevtCastSpell1 = [q]\n[CheatEvents]\n;evtAny=[a]\n[X]\nevtDrawHud=1\n");
        var root = Directory.CreateTempSubdirectory("beta2009-joueur-").FullName;
        var beta = Path.Combine(root, "Beta");
        foreach (var file in new[] { "Air/LolClient.swf", "Air/lol.properties", "Game/RiotLOL_Client_AB.exe", "Game/DATA/CFG/defaults/Input.ini", "autre.exe" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(beta, file))!);
            File.WriteAllText(Path.Combine(beta, file), file.EndsWith("lol.properties", StringComparison.Ordinal) ? "host=live.lol-europe.com\r\nxmpp_server_url=live.lol-europe.com" : "x");
        }
        Checks.That("the beta is found from its folder, one above, or one inside", ClientSetup.Find(beta) == beta && ClientSetup.Find(root) == beta && ClientSetup.Find(Path.Combine(beta, "Air")) == beta && ClientSetup.Find(Path.Combine(root, "rien")) is null);
        var client = Path.Combine(root, "Beta 2009", "Client");
        ClientSetup.Make(beta, client);
        Checks.That("the copy is set for this server, with Windows line endings", File.ReadAllText(Path.Combine(client, "Air", "lol.properties")) == "host=127.0.0.1\r\nxmpp_server_url=127.0.0.1\r\nchannel_protocol=rtmp\r\nmessaging_channel=my-rtmp\r\nxmpp_use_ssl=false\r\nstartChat=true\r\nsaveUsername=true\r\n"
            && File.ReadAllText(Path.Combine(client, "Game", "DATA", "CFG", "game.cfg")).StartsWith($"[General]\r\nWindowed={(Screen.SizeForTheGame() is null ? 1 : 0)}\r\nUserSetResolution=1\r\n", StringComparison.Ordinal));
        Checks.That("a screen that is known is filled", ClientSetup.Game((1920, 1080)).Take(4).Select(s => s.Item3).SequenceEqual(["0", "1", "1920", "1080"]));
        var settings = Path.Combine(client, "Game", "DATA", "CFG", "game.cfg");
        Checks.That("a new copy has its effects in high quality", File.ReadAllText(settings).Contains("\r\nEffectsQuality=3\r\n", StringComparison.Ordinal) && !ClientSetup.RaiseEffects(client));
        File.WriteAllText(settings, "[General]\r\nWidth=800\r\n[Performance]\r\nEffectsQuality=2\r\nShadowsEnabled=0\r\n");
        Checks.That("an older copy gets them once", ClientSetup.RaiseEffects(client) && File.ReadAllText(settings) == "[General]\r\nWidth=800\r\nEffectsRaised=1\r\n[Performance]\r\nEffectsQuality=3\r\nShadowsEnabled=0\r\n");
        File.WriteAllText(settings, File.ReadAllText(settings).Replace("Quality=3", "Quality=1", StringComparison.Ordinal));
        Checks.That("and keeps what the player chooses afterwards", !ClientSetup.RaiseEffects(client) && File.ReadAllText(settings).Contains("EffectsQuality=1", StringComparison.Ordinal));
        var sounds = Path.Combine(client, "Game", "DATA", "Sounds", "FMOD");
        const string british = "[General]\r\nLanguageLocaleRegion=en_GB\r\nWidth=800\r\n";
        File.WriteAllText(settings, british);
        Checks.That("without the American sounds the language stays", !ClientSetup.GiveTheAnnouncerItsVoice(client) && File.ReadAllText(settings) == british);
        Directory.CreateDirectory(sounds);
        File.WriteAllText(Path.Combine(sounds, "LoL_Audio_en_US.fev"), "x");
        Checks.That("the announcer speaks the only language the beta has", ClientSetup.GiveTheAnnouncerItsVoice(client) && File.ReadAllText(settings) == british.Replace("en_GB", "en_US", StringComparison.Ordinal) && !ClientSetup.GiveTheAnnouncerItsVoice(client));
        File.WriteAllText(settings, british);
        File.WriteAllText(Path.Combine(sounds, "LoL_Audio_en_GB.fev"), "x");
        Checks.That("a language that is there stays", !ClientSetup.GiveTheAnnouncerItsVoice(client) && File.ReadAllText(settings) == british);
        foreach (var bank in Directory.GetFiles(sounds)) File.Delete(bank);
        (int, int)[] modes = [(1280, 720), (1920, 1080), (1920, 1200), (1680, 1050), (2560, 1440)];
        Checks.That("the size of the screen, or a smaller one of the same shape on a very wide one", Screen.Fit((1920, 1200), modes) == (1920, 1200) && Screen.Fit((1366, 768), []) == (1366, 768)
            && Screen.Fit((2560, 1440), modes) == (1920, 1080) && Screen.Fit((2560, 1600), modes) == (1920, 1200) && Screen.Fit((3440, 1440), modes) == (3440, 1440)
            && Screen.Fit((800, 600), modes) is null && Screen.Fit((1080, 1920), modes) is null);
        MovePorts(client);
        WaitForTheScreen(client);
        FreeTheVoices(client);
        Checks.That("the player's own beta is untouched, and only what plays is copied", File.ReadAllText(Path.Combine(beta, "Air", "lol.properties")).Contains("europe", StringComparison.Ordinal) && Directory.GetFileSystemEntries(client).Length == 2 && !Directory.Exists(client + ".part"));
        Directory.Delete(root, recursive: true);
    }

    /// <summary>Beside the launcher of a later version, which has the ports of 2009.</summary>
    private static void MovePorts(string client)
    {
        var settings = Path.Combine(client, "Air", "lol.properties");
        var description = Path.Combine(Directory.CreateDirectory(Path.Combine(client, "Air", "META-INF", "AIR")).FullName, "application.xml");
        File.WriteAllText(description, "<application>\n\t<id>LolClient</id>\n<filename>LolClient</filename></application>");
        var (alone, joining) = (Options.Parse([]) with { Join = null }, Options.Parse([]) with { Join = "serveur.json" });
        var first = LocalPorts.Choose(joining);
        using var taken = new System.Net.Sockets.TcpListener(IPAddress.Loopback, first.MaestroPort);
        using var chat = new System.Net.Sockets.TcpListener(first.ChatAt, first.ChatPort);
        taken.Start();
        chat.Start();
        var (second, other) = (LocalPorts.Choose(joining), LocalPorts.Choose(alone));
        Checks.That("the launcher keeps away from the ports of the other versions", !new[] { first.LobbyPort, first.MaestroPort, first.GameMaestroPort, first.GamePort }.Intersect([2099, 2199, 2299, 5119, 5222, 8390, 8393, 8396]).Any() && !first.ChatAt.Equals(IPAddress.Loopback) && first.ChatPort == 5222);
        Checks.That("a port that is taken is replaced, and only that one", second.MaestroPort != first.MaestroPort && !second.ChatAt.Equals(first.ChatAt) && second.LobbyPort == first.LobbyPort);
        Checks.That("playing alone has other ports than playing on a server", other.LobbyPort != first.LobbyPort && other.MaestroPort != first.MaestroPort && other.GameMaestroPort != first.GameMaestroPort && other.GamePort != first.GamePort && !other.ChatAt.Equals(first.ChatAt));
        LobbySettings.Prepare(client, first);
        LobbySettings.Prepare(client, second);
        var text = File.ReadAllText(settings);
        Checks.That("the menu is told, with Windows line endings", text == $"host=127.0.0.1\r\nxmpp_server_url={second.ChatAt}\r\nchannel_protocol=rtmp\r\nmessaging_channel=my-rtmp\r\nxmpp_use_ssl=false\r\nstartChat=true\r\nsaveUsername=true\r\nremoting_port={second.LobbyPort}\r\nmessaging_port={second.LobbyPort}\r\nmaestro_port={second.MaestroPort}\r\n");
        Checks.That("the menu has a name of its own", File.ReadAllText(description) == "<application>\n\t<id>LolClient2009</id>\n<filename>LolClient</filename></application>");
        LobbySettings.Prepare(client, other);
        Checks.That("and another one alone", File.ReadAllText(description).Contains("<id>LolClient2009-Seul</id>", StringComparison.Ordinal));
    }

    public static void Keep(string folder)
    {
        int Do(params string[] args) => Administration.Run(folder, args) ?? -1;
        var accounts = new AccountStore(Online.AccountsFolder(folder));
        var count = accounts.Count;
        Backup.Daily(folder);
        Backup.Daily(folder);
        var made = Directory.GetFiles(Backup.FolderOf(folder));
        Checks.That("one backup a day, however often the server starts", made.Length == 1);
        Online.Write(folder, Online.Settings.Default with { InvitationCode = "merle" });
        Checks.That("the code and the sign-ups are changed from the command line", Do("--code=") == 0 && Do("--inscriptions=non") == 0 && Online.Read(folder) is { InvitationCode: "", SignUps: false, TcpPort: 24090 } && Do("--inscriptions=x") == 1);
        Checks.That("an account is deleted by its login", Do("--supprimer=marielou") == 0 && Do("--supprimer=marielou") == 1 && new AccountStore(Online.AccountsFolder(folder)) is var left && left.Count == count - 1 && left.FindLogin("marielou") is null);
        Checks.That("a new password by the summoner name", Do("--nouveau-mot-de-passe=Testeur") == 0 && new AccountStore(Online.AccountsFolder(folder)).LogIn("testeur", "secret de Testeur") is null);
        var key = File.ReadAllBytes(Path.Combine(folder, "cle-du-serveur.pfx"));
        File.WriteAllText(Path.Combine(folder, "cle-du-serveur.pfx"), "perdue");
        using (new FileStream(Path.Combine(folder, "en-marche"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
            Checks.That("no return while the server runs", Do("--restaurer=" + made[0]) == 1 && new AccountStore(Online.AccountsFolder(folder)).Count == count - 1);
        Checks.That("everything comes back from the backup", Do("--restaurer=" + made[0]) == 0 && new AccountStore(Online.AccountsFolder(folder)) is var back && back.Count == count && back.LogIn("testeur", "secret de Testeur") is { Id: 1 } && back.FindLogin("marielou") is { Id: 2 }
            && File.ReadAllBytes(Path.Combine(folder, "cle-du-serveur.pfx")).SequenceEqual(key) && Online.Read(folder).SignUps == false);
        Checks.That("and the state before it is kept too", Directory.GetFiles(Backup.FolderOf(folder), "avant-retour-*.zip").Length == 1);
        var bad = Path.Combine(folder, "mauvaise.zip");
        using (var zip = ZipFile.Open(bad, ZipArchiveMode.Create))
            foreach (var name in new[] { "comptes/../../dehors.json", "../dehors.json", "comptes/ok.json", "autre.exe" }) { using var entry = zip.CreateEntry(name).Open(); entry.Write("{}"u8); }
        Checks.That("an archive writes nowhere else", Do("--restaurer=" + bad) == 0 && !File.Exists(Path.Combine(folder, "..", "dehors.json")) && !File.Exists(Path.Combine(folder, "dehors.json")) && !File.Exists(Path.Combine(folder, "autre.exe")));
        File.WriteAllText(bad, "pas une archive");
        Checks.That("a damaged archive changes nothing", Do("--restaurer=" + bad) == 1 && Directory.GetFiles(Online.AccountsFolder(folder)).Length == 1);
        for (var i = 0; i < 20; i++) File.WriteAllText(Path.Combine(Backup.FolderOf(folder), $"auto-2008-01-{i + 1:00}-000000.zip"), "");
        foreach (var file in Directory.GetFiles(Backup.FolderOf(folder), "auto-*")) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-2));
        Backup.Daily(folder);
        Checks.That("the last fourteen are kept", Directory.GetFiles(Backup.FolderOf(folder), "auto-*").Length == 14);
    }
}
