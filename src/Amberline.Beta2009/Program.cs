using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Amberline.Beta2009;

if (args.FirstOrDefault(a => a.StartsWith("--serveur=", StringComparison.Ordinal)) is { } online) return await Online.Run(Path.GetFullPath(online["--serveur=".Length..]), args);
if (args.FirstOrDefault(a => a.StartsWith("--essai=", StringComparison.Ordinal)) is { } trial)
    return await Trial.Run(trial["--essai=".Length..], args.FirstOrDefault(a => a.StartsWith("--code=", StringComparison.Ordinal))?["--code=".Length..]);
if (args is [GameKeys.Argument]) return OperatingSystem.IsWindows() ? KeysWindow.Run() : 1;
var options = Options.Parse(args);
if (args.Length == 0 && options is { Join: not null, Client: null } && !Console.IsInputRedirected)
{
    // A player who only has the launcher and the address of the server.
    if (!ClientSetup.Ask(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..")))) return 0;
    options = Options.Parse(args);
}
// Only the copy next to this server's folder, never another client given with --client.
var isOwnCopy = options.Client is { } copy && Path.GetFullPath(copy) == Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Client")) && LobbySettings.IsOurs(copy);
FileStream? open = null;
if (isOwnCopy)
{
    try { open = new FileStream(Path.Combine(AppContext.BaseDirectory, "ouvert"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
    catch (IOException) { return Fail("This launcher is already open. Use its window, or close it and start again."); }
    catch (UnauthorizedAccessException) { }
    Log.ToFile(Path.Combine(AppContext.BaseDirectory, "server.log"));
    if (File.Exists(OldChampions.PackPath))
        try { if (OldChampions.Put(options.Client!, OldChampions.PackPath)) Log.Write("champions", "the unreleased champions were added to the game"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write("champions", $"not added to the game: {error.Message}");
            return Fail($"The files of the unreleased champions could not be added to the game. Close the game and its menu if they are open, then start again.\n\n{error.Message}");
        }
    options = LocalPorts.Choose(options);
}
using var opened = open;
if (options.Client is not null) Log.ToFile(Path.Combine(AppContext.BaseDirectory, "server.log"));
if (options.Join is null) SpellJournal.ToFile(Path.Combine(AppContext.BaseDirectory, "sorts.log"));
try { return await Run(options, isOwnCopy); }
catch (SocketException error) when (error.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
{
    Log.Write("server", $"a port is already in use: {error.Message}");
    return Fail("Another program already uses a port that the beta needs. The details are in server.log.");
}

static int Fail(string text)
{
    Console.WriteLine();
    Console.WriteLine(text);
    if (!Console.IsInputRedirected) { Console.WriteLine("Press Enter to close."); Console.ReadLine(); }
    return 1;
}

static async Task<int> Run(Options options, bool isOwnCopy)
{
    var maestro = new Maestro(options);
    maestro.Start();
    if (options.PlayKey is { } key)
    {
        // Development: a game without the lobby, for clients started by hand with this key. --players=<1 to 10>, one side then the other; --siege=<seconds> makes the buildings fall by themselves from then on.
        // --camp=<1 to 12> puts player 1 beside a camp of monsters. --brawl makes the champions fight each other at the middle.
        // --champion=<name,name...> chooses who the players are, --level=<n> starts everyone in the middle lane at that level.
        // --friends puts them all on one side, --conditions meets the conditions of spells such as Counter Strike all the time.
        string[] usual = ["Annie", "Ryze", "Bowmaster", "Sivir", "Minotaur", "Sion", "Teemo", "Twitch", "Soraka", "Judicator"], asked = options.TestChampion.Split(',');
        GamePlayer[] players = [.. usual.Select((champion, i) => new GamePlayer(i + 1, $"Player{i + 1}", asked.ElementAtOrDefault(i) ?? champion, 7, 6, i % 2 == 0 || options.TestFriends ? Team.Order : Team.Chaos, key))];
        // --bots=<n> adds n champions played by the server to each team, up to five in all, and --bot-level=1 makes them medium instead of easy, --still makes them do nothing.
        var level = options.TestBotLevel > 0 ? BotLevel.Medium : BotLevel.Easy;
        // For player 1: --runes=<number>x<count>,... --talents=<number>:<rank>,... --items=<number>,... --health=<percent> starts it wounded, --at=<x>,<y> is its place.
        string[] Asked(string name) => Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..].Split(',') ?? [];
        players[0] = players[0] with
        {
            Runes = [.. Asked("--runes").Select(r => r.Split('x')).SelectMany(r => Enumerable.Repeat(int.Parse(r[0]), r.Length > 1 ? int.Parse(r[1]) : 1))],
            Talents = Asked("--talents").Select(t => t.Split(':')).ToDictionary(t => int.Parse(t[0]), t => t.Length > 1 ? int.Parse(t[1]) : 1),
        };
        GamePlayer[] humans = players[..options.PlayPlayers];
        // Champions of --champion beyond the players are bots too: --players=1 --champion=Annie,Ryze puts one player against one bot.
        var bots = players.Take(asked.Length).Skip(humans.Length).Select(p => (team: p.Team, skin: p.Champion)).Concat(SummonersRift.PlayerTeams.SelectMany(team => Catalog.Champions.Select(c => c.Skin).Except(players.Select(p => p.Champion)).OrderBy(_ => Random.Shared.Next())
            .Take(Math.Min(options.TestBots, 5 - humans.Count(p => p.Team == team))).Select(skin => (team, skin))))
            .Select((b, i) => new GamePlayer(1_000_000_001 + i, b.skin + " bot", b.skin, Catalog.BotSpell1, Catalog.BotSpell2, b.team, Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)), level));
        var data = new ClientData(options.GameFolder);
        data.WarmSoon();
        var trial = new GameServer(1, [.. humans, .. bots], options.GamePort, data, options.FirstWave) { MinutesAway = Asked("--away").Select(int.Parse).FirstOrDefault() / 60f }; // --away=<seconds>
        if (options.TestLevel > 0) trial.PutInLane(options.TestLevel);
        if (options.TestConditions) trial.MeetConditions();
        int[] at = [.. Asked("--at").Select(int.Parse)];
        trial.PrepareFirst(at.Length == 2 ? new(at[0], at[1]) : null, Asked("--items").Select(int.Parse), (Asked("--health").Select(int.Parse).FirstOrDefault()) / 100f);
        if (Environment.GetCommandLineArgs().Contains("--still")) trial.HoldBots();
        if (options.PlaySiege > 0) trial.Siege(options.PlaySiege);
        if (Environment.GetCommandLineArgs().Contains("--brawl")) trial.Brawl();
        if (options.PlayCamp > 0) trial.VisitCamp(options.PlayCamp);
        trial.Start();
        await Task.Delay(Timeout.Infinite);
    }
    if (options.Client is not null && !File.Exists(options.LobbyExe)) return Fail($"File not found: {options.LobbyExe}. The AIR folder comes with the launcher: ask the person who runs the server for it.");
    await using var backend = options.Join is { } card ? await Join(card) : await Local();
    if (backend is null) return 0;
    if (options.Client is null) await Task.Delay(Timeout.Infinite);

    // Started by a double click: open the lobby client, and close with it.
    if (isOwnCopy)
    {
        try
        {
            if (LobbySettings.RepairLineEndings(options.Client!)) Log.Write("server", @"Air\lol.properties had lost its Windows line endings; repaired");
            LobbySettings.Prepare(options.Client!, options);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write("server", $@"the settings of the menu cannot be written: {error.Message}");
            return Fail(@"The menu's settings (Client\Air\lol.properties) cannot be written. Close whatever is using them, or move this folder somewhere else, for example to the desktop.");
        }
        // Without these the game still plays.
        try { MenuLinks.Set(options.Client!, options.Join is { } own ? ServerCard.Read(own).Pages : null); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException) { Log.Write("server", $"the links of the login screen are not changed: {error.Message}"); }
        // Again before each game: the window of the keys can be used while the menu is open.
        void PutKeys()
        {
            try { GameKeys.Put(options.Client!); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("keys", $"not changed: {error.Message}"); }
        }
        PutKeys();
        maestro.BeforeGame = PutKeys;
        try { if (ClientSetup.RaiseEffects(options.Client!)) Log.Write("server", "the effects of the spells are now in high quality: 30 pictures a second instead of 20"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("server", $"the quality of the effects is not changed: {error.Message}"); }
        try { if (ClientSetup.GiveTheAnnouncerItsVoice(options.Client!)) Log.Write("server", "the announcer speaks: game.cfg asked for a language this beta has no sounds for"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("server", $"the announcer stays silent: {error.Message}"); }
        try { if (Voices.Free(options.Client!) > 0) Log.Write("server", "Twisted Fate, Ashe and Master Yi now say all their lines"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("server", $"the voices stay as they are: {error.Message}"); }
        try { Log.Write("server", VSync.Set(options.Client!)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("server", $"VSync not changed: {error.Message}"); }
    }
    Tether.HoldChildren();
    var start = new ProcessStartInfo(options.LobbyExe!) { WorkingDirectory = Path.Combine(options.Client!, "Air"), UseShellExecute = false };
    foreach (var argument in new[] { "-runtime", options.AirRuntime!, "-nodebug", @"META-INF\AIR\application.xml", "." }) start.ArgumentList.Add(argument);
    using var client = Process.Start(start)!;
    Log.Write("server", "lobby client started; keep this window open while you play");
    await client.WaitForExitAsync();
    Log.Write("server", $"lobby client closed, exit code {client.ExitCode}");
    await maestro.WaitForGameAsync();
    return client.ExitCode == 0 ? 0 : Fail("The menu closed with an error. The details are in server.log.");

    // A lobby of one's own, for whoever sits at this computer: any name, any password. One game at a time: the next one ends it.
    async Task<IAsyncDisposable?> Local()
    {
        var data = new ClientData(options.GameFolder);
        data.WarmSoon();
        var games = new GameHost(data, IPAddress.Loopback, options.GamePort, options.GamePort, options.FirstWave) { Siege = options.PlaySiege };
        Catalog.ReadFrom(data);
        var accounts = new AccountStore(null, Path.Combine(AppContext.BaseDirectory, "maitrises.json"), Path.Combine(AppContext.BaseDirectory, "runes.json"), Path.Combine(AppContext.BaseDirectory, "resultats.json"),
            Path.Combine(AppContext.BaseDirectory, "runes-gagnees.json"));
        Lobby lobby = new(accounts, new IPEndPoint(IPAddress.Loopback, options.LobbyPort), options.StartDelaySeconds)
        {
            Runes = new RuneShelf(data),
            RunesAreWon = false, // all runes for everybody
            Maps = data.Maps, // one player alone finds nobody for a normal game: its buttons stay closed
            StartGame = (map, players) => { games.StopAll(); return games.Start(map, players); },
        };
        maestro.GameClosed = (arguments, mayComeBack, end) => Task.FromResult(arguments.Split(' ') is [_, _, var key, var number] && int.TryParse(number, out var player)
            && lobby.GameClientClosed(player, key, mayComeBack, end));
        await lobby.StartAsync();
        var chat = new Chat(new IPEndPoint(options.ChatAt, options.ChatPort), accounts, new FriendStore(null)) { FindSession = lobby.FindSession, MayEnterRoom = lobby.MayEnterRoom };
        lobby.SessionEnded = chat.Disconnect;
        try { chat.Start(); }
        catch (SocketException error) { Log.Write("server", $"no chat, port {options.ChatPort} cannot be used: {error.Message}"); }
        Log.Write("server", $"ready: lobby 127.0.0.1:{options.LobbyPort}, chat {options.ChatAt}:{options.ChatPort}, launcher 127.0.0.1:{options.MaestroPort}, game UDP {options.GamePort}");
        return lobby;
    }

    // Somebody else's server.
    async Task<IAsyncDisposable?> Join(string path)
    {
        var card = await ServerCard.Read(path).Follow(path);
        var tunnel = new Tunnel(card, options.LobbyPort, options.ChatPort, options.ChatAt, File.Exists(OldChampions.PackPath) && options.Client is not null);
        maestro.GameClosed = tunnel.GameClosed;
        var unfinished = new UnfinishedGame(Path.Combine(AppContext.BaseDirectory, "partie-en-cours.txt"));
        var game = unfinished.Read() is { } started && await tunnel.CanComeBack(started) ? started : null;
        if (options.Client is not null)
        {
            switch (await Welcome.Run(card, tunnel, game is not null))
            {
                case Welcome.Choice.Leave: return null;
                case Welcome.Choice.Play: game = null; break;
            }
        }
        maestro.NowPlaying = unfinished.Write;
        tunnel.Start();
        if (game is not null) maestro.ComeBack(game);
        Log.Write("server", $"ready: {card.Address}:{card.Port}; here lobby {options.LobbyPort}, chat {options.ChatAt}:{options.ChatPort}, launcher {options.MaestroPort} and {options.GameMaestroPort}");
        return tunnel;
    }
}

namespace Amberline.Beta2009
{
    /// <summary>
    /// Client is the folder that holds Air and Game. Without --client it is the Client folder next to the server's own folder, if there is one:
    /// the server then opens the lobby client itself.
    /// </summary>
    internal sealed record Options(int LobbyPort, int MaestroPort, int GameMaestroPort, int GamePort, int? StartDelaySeconds, string? GameExe, string? PlayKey,
        string? Client, string? LobbyExe, string? AirRuntime, int FirstWave, int PlayPlayers, int PlaySiege, string TestChampion, int TestLevel, int PlayCamp, int ChatPort, string? Join,
        bool TestFriends, bool TestConditions, int TestBots, int TestBotLevel)
    {
        /// <summary>The address of the chat on this computer.</summary>
        public IPAddress ChatAt { get; init; } = IPAddress.Loopback;

        /// <summary>The Game folder of the beta: the one of the game that is started, else the current folder.</summary>
        public string GameFolder => GameExe is { } exe ? Path.GetDirectoryName(Path.GetFullPath(exe))! : Environment.CurrentDirectory;

        public static Options Parse(string[] args)
        {
            string? Value(string name) => args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];
            int Number(string name, int fallback) => int.TryParse(Value(name), out var value) ? value : fallback;
            var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
            var client = Value("--client") ?? (args.Length == 0 && Directory.Exists(Path.Combine(root, "Client", "Air")) ? Path.Combine(root, "Client") : null);
            var air = client is null ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(client))!, "AIR");
            return new(Number("--lobby-port", 2099), Number("--maestro-port", 8393), Number("--game-maestro-port", 8390), Number("--game-port", 5119),
                int.TryParse(Value("--start-delay"), out var delay) ? delay : null, Value("--game") ?? (client is null ? null : Path.Combine(client, "Game", "RiotLOL_Client_AB.exe")), Value("--play"),
                client, air is null ? null : Path.Combine(air, "adl.exe"), air is null ? null : Path.Combine(air, "runtime"), Number("--first-wave", 90), Math.Clamp(Number("--players", 1), 1, 10), Number("--siege", 0), Value("--champion") ?? "Annie", Number("--level", 0), Math.Clamp(Number("--camp", 0), 0, Monsters.Camps.Length),
                Number("--chat-port", 5222), Value("--rejoindre") ?? (args.Length == 0 && File.Exists(Path.Combine(AppContext.BaseDirectory, "serveur.json")) ? Path.Combine(AppContext.BaseDirectory, "serveur.json") : null),
                args.Contains("--friends"), args.Contains("--conditions"), Math.Clamp(Number("--bots", 0), 0, 5), Number("--bot-level", 0));
        }
    }

    internal static class Log
    {
        private static readonly Lock Gate = new();
        private const int MaxLine = 600, MaxFile = 20 * 1024 * 1024;
        private static StreamWriter? file;
        private static string path = "";

        /// <summary>Keeps a copy of the messages, from this run on or after those of the earlier ones. The previous file is kept as ".1".</summary>
        public static void ToFile(string to, bool append = false)
        {
            path = to;
            try { Open(append); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Write("server", $"no log file: {error.Message}"); }
        }

        private static void Open(bool append)
        {
            if (!append && File.Exists(path)) File.Move(path, path + ".1", overwrite: true);
            file = new StreamWriter(new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        }

        public static void Write(string area, string text)
        {
            // Names and messages of strangers end up here: one entry stays one line, of a sane length.
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{area}] {string.Concat(text.Take(MaxLine).Select(c => char.IsControl(c) ? ' ' : c))}";
            lock (Gate)
            {
                Console.WriteLine(line);
                if (file is null) return;
                file.WriteLine(line);
                if (file.BaseStream.Length < MaxFile) return;
                file.Dispose();
                file = null;
                try { Open(append: false); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Console.WriteLine($"no log file: {error.Message}"); }
            }
        }
    }
}
