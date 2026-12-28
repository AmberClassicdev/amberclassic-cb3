using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Amberline.Beta2009;

/// <summary>The server for several people: accounts, one encrypted TCP port, one UDP port per game, and all its files in one folder.</summary>
internal static class Online
{
    /// <summary>
    /// The settings, in "reglages.json" of the data folder. PublicAddress is what the players' computers connect to. ListenAddress is for the
    /// lobby and the games alike: with 127.0.0.1 nobody comes in from outside. WebPort is for the pages behind a web server on this computer,
    /// without encryption and only on 127.0.0.1; 0 for none.
    /// StatusPort tells who plays to a program on this computer, only on 127.0.0.1: never put a web server in front of it; 0 for none.
    /// EverybodyIsFriends puts every account in the list of friends of all others; otherwise they ask each other.
    /// NormalTeamSizes are the team sizes that players can wait for in the normal games, such as "5" or "3,5"; empty for no normal games.
    /// RunesAreWon gives each player only the runes that they take from the beta's bags and combiner; otherwise everybody has every greater rune, and keeps those won before.
    /// MinutesAway: a player who gives no order for so long is disconnected, and may come back. 0 for never.
    /// PublicName is the host name of this server, such as beta.exemple.fr, for the players' launchers: the server can then move to another address.
    /// It must lead straight to this server, for the lobby's port too. Empty to give them PublicAddress. The games always use PublicAddress.
    /// ClosesInOnRunners: a champion lets somebody who runs away get closer before it strikes, by ChasingAttackRangePercent of the beta; false to strike from the edge of its range.
    /// </summary>
    internal sealed record Settings(string PublicAddress, string ListenAddress, int TcpPort, int FirstGamePort, int LastGamePort, string GameFolder, string InvitationCode, bool SignUps = true, int WebPort = 0, string PageAddress = "", int StatusPort = 0, bool EverybodyIsFriends = true, string NormalTeamSizes = "5", bool RunesAreWon = false, int MinutesAway = 8, bool ClosesInOnRunners = true, string PublicName = "")
    {
        public static readonly Settings Default = new("", "127.0.0.1", 24090, 24100, 24109, "", "");

        /// <summary>The team sizes, smallest first; null when the text is wrong.</summary>
        public int[]? TeamSizes()
        {
            var sizes = NormalTeamSizes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(size => size is [>= '1' and <= '5'] ? size[0] - '0' : 0).Distinct().Order().ToArray();
            return sizes.Contains(0) ? null : sizes;
        }

        public string? Problem() =>
            !IPAddress.TryParse(PublicAddress, out var address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ? "PublicAddress doit être l'adresse IPv4 du serveur."
            : PublicName.Length > 0 && !ServerCard.IsName(PublicName) ? "PublicName doit être un nom comme beta.exemple.fr, sans https:// ni port, ou rester vide."
            : !IPAddress.TryParse(ListenAddress, out _) ? "ListenAddress n'est pas une adresse."
            : WebPort is < 0 or > 65535 || StatusPort is < 0 or > 65535 || TcpPort is < 1 or > 65535 || FirstGamePort is < 1 or > 65535 || LastGamePort < FirstGamePort || LastGamePort > 65535 ? "Un numéro de port est faux."
            : PageAddress.Length > 0 && !(Uri.TryCreate(PageAddress, UriKind.Absolute, out var page) && page.Scheme == Uri.UriSchemeHttps && page.PathAndQuery == "/") ? "PageAddress doit ressembler à https://beta.exemple.fr, ou rester vide."
            : !new[] { "HeroPak_client.zip", "Map1.zip" }.All(name => File.Exists(Path.Combine(GameFolder, name))) ? "GameFolder doit être un dossier de ce serveur qui contient HeroPak_client.zip et Map1.zip, pris dans le dossier Game de la bêta."
            : TeamSizes() is null ? "NormalTeamSizes doit ressembler à \"5\" ou \"3,5\", ou rester vide pour ne pas avoir de parties normales."
            : null;
    }

    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<int> Run(string folder, string[] args)
    {
        Directory.CreateDirectory(folder);
        if (Administration.Run(folder, args) is { } done) return done;
        var settingsPath = Path.Combine(folder, "reglages.json");
        if (!File.Exists(settingsPath))
        {
            File.WriteAllBytes(settingsPath, JsonSerializer.SerializeToUtf8Bytes(Settings.Default, Readable));
            Console.WriteLine($"Réglages créés : {settingsPath}. Remplis-les, puis relance.");
            return 1;
        }
        Settings settings;
        try { settings = Read(folder); }
        catch (JsonException error) { Console.WriteLine($"{settingsPath} est mal écrit : {error.Message}"); return 1; }
        if (settings.Problem() is { } problem) { Console.WriteLine($"{settingsPath} : {problem}"); return 1; }

        // Two servers on the same folder would give the same number to two accounts.
        FileStream running;
        try { running = new FileStream(Path.Combine(folder, "en-marche"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (IOException) { Console.WriteLine("Un serveur tourne déjà avec ce dossier."); return 1; }
        await using var _ = running;
        Log.ToFile(Path.Combine(folder, "serveur.log"), append: true);
        SpellJournal.ToFile(Path.Combine(folder, "sorts.log"));
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("server", $"CRASH: {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("server", $"forgotten error: {e.Exception.InnerException}"); e.SetObserved(); };
        Backup.Daily(folder);
        using var backups = new Timer(state => Backup.Daily(folder), null, TimeSpan.FromHours(1), TimeSpan.FromHours(1));

        await using var server = new OnlineServer(folder, settings);
        await server.StartAsync();
        File.WriteAllBytes(Path.Combine(folder, "serveur.json"), JsonSerializer.SerializeToUtf8Bytes(server.Card, Readable));
        var packing = Task.Run(() => server.Pack.Build(folder, server.Card, PlayerPack.Launcher(Environment.ProcessPath, AppContext.BaseDirectory), settings.PageAddress));
        Log.Write("server", $"ready: TCP {settings.ListenAddress}:{settings.TcpPort}, games UDP {settings.FirstGamePort}-{settings.LastGamePort}, {server.Accounts.Count} accounts, sign-up page https://{server.Card.Address}:{server.Card.Port}{WebSite.SignUpPath}");

        var stop = new TaskCompletionSource();
        void Stop(PosixSignalContext context) { context.Cancel = true; stop.TrySetResult(); }
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        await stop.Task;
        Log.Write("server", "stopping");
        await packing;
        return 0;
    }

    /// <summary>The settings as they are on the disk now.</summary>
    public static Settings Read(string folder)
    {
        var read = JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(Path.Combine(folder, "reglages.json"))) ?? Settings.Default;
        return read with { InvitationCode = read.InvitationCode ?? "" };
    }

    public static void Write(string folder, Settings settings) => AccountStore.WriteWhole(Path.Combine(folder, "reglages.json"), JsonSerializer.SerializeToUtf8Bytes(settings, Readable));

    public static string AccountsFolder(string folder) => Path.Combine(folder, "comptes");
}

/// <summary>Who may sign up, read again from the settings when they change, so that the owner need not stop the server.</summary>
internal sealed class LiveDoor(string folder, Door first)
{
    private readonly Lock _gate = new();
    private Door _door = first;
    private DateTime _seen;

    public Door Now()
    {
        lock (_gate)
        {
            try
            {
                var written = File.GetLastWriteTimeUtc(Path.Combine(folder, "reglages.json"));
                if (written == _seen || written.Year < 2000) return _door;
                var settings = Online.Read(folder);
                (_door, _seen) = (new(settings.SignUps, settings.InvitationCode), written);
            }
            // Half written, or being replaced: the next request reads it.
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
            return _door;
        }
    }
}

/// <summary>The parts of the online server, put together.</summary>
internal sealed class OnlineServer : IAsyncDisposable
{
    private readonly Lobby _lobby;
    private readonly Chat _chat;
    private readonly Gateway _gateway;
    private readonly Timer _notices;
    private readonly WebSite _site;
    private readonly int _webPort;
    private readonly StatusPage? _status;
    private readonly GameHost? _games;

    /// <summary>The checks give their own way to start a game: they have no game files.</summary>
    public OnlineServer(string folder, Online.Settings settings, Func<int, IReadOnlyList<GamePlayer>, IRunningGame?>? startGame = null, int? startDelay = null, RuneShelf? runes = null)
    {
        Accounts = new AccountStore(Online.AccountsFolder(folder));
        var listen = IPAddress.Parse(settings.ListenAddress);
        IReadOnlyList<int> maps = [1];
        if (startGame is null)
        {
            var data = new ClientData(settings.GameFolder);
            data.WarmSoon();
            Catalog.ReadFrom(data);
            maps = data.Maps;
            runes ??= new RuneShelf(data);
            _games = new GameHost(data, GameListenAddress(settings), settings.FirstGamePort, settings.LastGamePort, SummonersRift.FirstWave) { MinutesAway = settings.MinutesAway, ClosesInOnRunners = settings.ClosesInOnRunners };
        }
        (Pack, _webPort) = (new PlayerPack(), settings.WebPort);
        // The lobby and the chat take any free port of this computer, and only answer to the gateway.
        var inside = new IPEndPoint(IPAddress.Loopback, 0);
        _lobby = new Lobby(Accounts, inside, startDelay)
        {
            StartGame = startGame ?? _games!.Start,
            Runes = runes ?? new RuneShelf([]),
            GameAddress = settings.PublicAddress,
            Maps = maps,
            NormalTeamSizes = settings.TeamSizes() ?? [],
            RunesAreWon = settings.RunesAreWon,
            AddressOf = from => _gateway!.OriginOf(from),
            HasOldChampions = from => _gateway!.HasOldChampions(from),
            Book = new SessionBook(Path.Combine(folder, "connexions.json")),
        };
        _chat = new Chat(inside, Accounts, new FriendStore(Path.Combine(folder, "amis")))
        {
            EverybodyIsFriends = settings.EverybodyIsFriends,
            FindSession = _lobby.FindSession,
            IsExpected = token => _lobby.Book.Find(token) is not null,
            MayEnterRoom = _lobby.MayEnterRoom,
            Accepts = from => _gateway!.OriginOf(from) is not null,
        };
        _lobby.SessionEnded = _chat.Disconnect;
        _lobby.Alert = _chat.Alert;
        File.Delete(Path.Combine(folder, Administration.NoticeFile)); // an old one: nobody was told in time
        _notices = new Timer(_ => Announce(Path.Combine(folder, Administration.NoticeFile)), null, 3000, 3000);
        var certificate = Gateway.LoadCertificate(Path.Combine(folder, "cle-du-serveur.pfx"));
        var desk = new AccountDesk(Accounts, new LiveDoor(folder, new(settings.SignUps, settings.InvitationCode)).Now)
        {
            Created = _chat.Welcome,
            ChangePassword = (login, password, wanted, from) =>
            {
                var refusal = _lobby.ChangePassword(login, password, wanted, from);
                if (refusal is null) _lobby.LogOut(login, "has a new password: disconnected");
                return refusal;
            },
            Delete = (login, password, from) =>
            {
                var refusal = _lobby.DeleteAccount(login, password, from, out var gone);
                if (gone is null) return refusal;
                _chat.Forget(gone);
                Log.Write("accounts", $"account {gone.Id} deleted by its player");
                return null;
            },
        };
        _gateway = new Gateway(new IPEndPoint(listen, settings.TcpPort), certificate, desk, _site = new WebSite(desk, Pack))
        {
            LobbyAt = () => _lobby.EndPoint,
            ChatAt = () => _chat.EndPoint,
            GameClientClosed = _lobby.GameClientClosed,
            CanComeBack = _lobby.CanComeBack,
            PublicAddress = settings.PublicAddress,
            PublicName = settings.PublicName,
        };
        if (settings.StatusPort > 0) _status = new StatusPage(settings.StatusPort, _lobby.Status);
        Card = new ServerCard(settings.PublicName.Length > 0 ? settings.PublicName : settings.PublicAddress, settings.TcpPort, Link.Fingerprint(certificate), !string.IsNullOrEmpty(settings.InvitationCode));
    }

    /// <summary>
    /// On a server with several addresses, Windows and Linux may answer from another one than the player wrote to, and the game client
    /// then takes the answer for a stranger's. Games listen on the public address alone when this computer has it.
    /// </summary>
    internal static IPAddress GameListenAddress(Online.Settings settings)
    {
        var listen = IPAddress.Parse(settings.ListenAddress);
        if (!listen.Equals(IPAddress.Any)) return listen;
        var mine = NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address);
        return mine.Contains(IPAddress.Parse(settings.PublicAddress)) ? IPAddress.Parse(settings.PublicAddress) : listen;
    }

    /// <summary>What whoever runs the server wrote for the players, from another program.</summary>
    private void Announce(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var text = File.ReadAllText(path).Trim();
            File.Delete(path);
            if (text.Length > 0) Log.Write("chat", $"announcement{(_chat.Alert(null, text) ? "" : ", nobody is there")}: {text}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } // being written: next time
    }

    public AccountStore Accounts { get; }
    public PlayerPack Pack { get; }
    /// <summary>What the players need.</summary>
    public ServerCard Card { get; private set; }

    public async Task StartAsync()
    {
        await _lobby.StartAsync();
        _chat.Start();
        _gateway.Start();
        if (_webPort > 0) _site.StartBehindProxy(new IPEndPoint(IPAddress.Loopback, _webPort));
        _status?.Start();
        Card = Card with { Port = _gateway.EndPoint.Port };
    }

    public async ValueTask DisposeAsync()
    {
        await _notices.DisposeAsync();
        _site.Stop();
        _status?.Stop();
        await _gateway.DisposeAsync();
        await _chat.DisposeAsync();
        await _lobby.DisposeAsync();
        _games?.StopAll();
    }
}
