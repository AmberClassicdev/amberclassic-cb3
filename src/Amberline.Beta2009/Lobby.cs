using System.Collections;
using System.Net;
using RtmpSharp.IO;
using RtmpSharp.IO.AMF3;
using RtmpSharp.Messaging;
using RtmpSharp.Messaging.Messages;
using RtmpSharp.Net;

namespace Amberline.Beta2009;

/// <summary>A refusal the client can show: the exception class and the error code are the client's own.</summary>
internal sealed class Refusal(string exception, string code, params object[] arguments) : Exception(code)
{
    public string RootCause { get; } = exception;
    public object[] Arguments { get; } = arguments;

    /// <summary>A refused login. This class is the only one the login page shows, and this text of the client is only its argument.</summary>
    public static Refusal Login(string text) => new("login.impl.ClientVersionMismatchException", "summonerProfile_recentGame_resolution", text);
    public static Refusal Game(string code, params object[] arguments) => new("game.GameException", code, arguments);
}

/// <summary>
/// The lobby server of the 2009 closed beta client (LolClient.swf 0.25.09): login, menu, custom games, champion selection.
/// This part holds the logins and the player's own data; Lobby.Games.cs holds the custom games.
/// </summary>
internal sealed partial class Lobby : IAsyncDisposable
{
    /// <summary>Everybody has all the runes and masteries: our choice.</summary>
    private const int SummonerLevel = 30;
    private const int CallsPerSecond = 20, CallBurst = 200;

    private readonly RtmpServer _server;
    private readonly AccountStore _accounts;
    /// <summary>For trials: seconds from the last player's spells to the start. Null, as players have it: the whole count.</summary>
    private readonly int? _startDelay;
    private readonly Dictionary<RtmpClient, Session> _sessions = [];
    private readonly Lock _gate = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<RtmpClient, CallBudget> _budgets = [];
    private readonly Throttle _failuresByAddress = new(20, TimeSpan.FromMinutes(10));
    private readonly Throttle _failuresByName = new(100, TimeSpan.FromHours(1));
    private readonly Throttle _failuresByBoth = new(5, TimeSpan.FromMinutes(5));
    private readonly Timer _watch, _bans;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Account, LostRoom> _lostRooms = [];
    /// <summary>The client listens to messages again a moment after it is connected.</summary>
    private static readonly TimeSpan ResumeDelay = TimeSpan.FromSeconds(3);

    public Lobby(AccountStore accounts, IPEndPoint address, int? startDelaySeconds = null)
    {
        (_accounts, _startDelay) = (accounts, startDelaySeconds);
        _server = new RtmpServer(address, new SerializationContext()) { MaxConnections = 512 };
        _server.ClientMessageReceived += OnCall;
        _server.ClientCommandReceived += OnCommand;
        _server.ClientDisconnected += (sender, _) => End((RtmpClient)sender!, "disconnected", mayComeBack: true);
        _server.ClientConnectReceived += (sender, e) => Resume((RtmpClient)sender!, e.Credentials);
        _watch = new Timer(_ => Watch(), null, 1000, 1000);
        _bans = new Timer(_ => SendAwayTheBanned(), null, 5000, 5000);
    }

    /// <summary>Starts a game: the map and its players. Null when there is no room for one more.</summary>
    public required Func<int, IReadOnlyList<GamePlayer>, IRunningGame?> StartGame { get; init; }

    /// <summary>The address the game clients are sent to.</summary>
    public string GameAddress { get; init; } = "127.0.0.1";

    /// <summary>Where a connection really comes from, or null to refuse it. The gateway knows; without one, everybody is this computer.</summary>
    public Func<IPEndPoint?, string?> AddressOf { get; init; } = _ => "local";

    /// <summary>Whether the game of this connection has the unreleased champions. Without a gateway it is the one of this computer, which has what the menu offers.</summary>
    public Func<IPEndPoint?, bool> HasOldChampions { get; init; } = _ => true;

    /// <summary>Raised when a login ends, outside of any lock.</summary>
    public Action<Session>? SessionEnded { get; set; }

    /// <summary>The logins that outlive a lost connection.</summary>
    public SessionBook Book { get; init; } = new(null);

    public IPEndPoint EndPoint => _server.BoundEndPoint;

    public Task StartAsync() => _server.StartAsync(CancellationToken.None);

    public async ValueTask DisposeAsync()
    {
        await _watch.DisposeAsync();
        await _bans.DisposeAsync();
        await _server.DisposeAsync();
    }

    /// <summary>The login a token belongs to. The token is what the client shows to the chat server.</summary>
    public Session? FindSession(string token)
    {
        lock (_gate) return _sessions.Values.FirstOrDefault(s => System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(s.Token), System.Text.Encoding.UTF8.GetBytes(token)));
    }

    private void End(RtmpClient client, string why, bool mayComeBack = false)
    {
        Session? session;
        lock (_gate)
        {
            if (!_sessions.Remove(client, out session)) return;
            Log.Write("lobby", $"{session.Account.Name} {why}");
            mayComeBack &= !session.IsLeaving;
            if (mayComeBack) Book.Lost(session); else { Book.Close(session); LeaveQueue(session.Account); _acceptedTeam.Remove(session.Account); }
            if (!mayComeBack || GameOf(session.Account) is not { IsBeforeStart: true } game) LeaveLobby(session.Account);
            // Between the teams a seat is kept for a moment. Champion selection cannot wait.
            else if (game.State == TeamSelect && SeatKept > TimeSpan.Zero) _ = Task.Delay(SeatKept).ContinueWith(_ => { lock (_gate) if (SessionFor(session.Account) is null) LoseRoom(session.Account, game); }, TaskScheduler.Default);
            else LoseRoom(session.Account, game);
        }
        SessionEnded?.Invoke(session);
    }

    /// <summary>How long a player who lost the connection keeps the seat in a room.</summary>
    public TimeSpan SeatKept { get; init; } = TimeSpan.FromSeconds(15);

    private sealed record LostRoom(Game Game, bool InSelection);

    private void LoseRoom(Account account, Game game)
    {
        if (GameOf(account) != game || !game.IsBeforeStart) return;
        _lostRooms.AddOrUpdate(account, new(game, game.State == ChampSelect));
        LeaveLobby(account);
    }

    /// <summary>
    /// A client that lost its connection comes back: it shows its login and its token when it connects, before anything else, and goes on as before.
    /// </summary>
    private void Resume(RtmpClient client, string? credentials)
    {
        if (string.IsNullOrEmpty(credentials)) return;
        string[] parts;
        try { parts = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(credentials)).Split(':'); }
        catch (FormatException) { return; }
        if (parts is not [var login, var token] || Book.Find(token) is not var (number, mark) || _accounts.Find(number) is not { } account || account.Login != login) return;
        if (AddressOf(client.RemoteEndPoint) is null || !_accounts.MayStay(account) || _accounts.PasswordMark(account) != mark) return;
        // The server may not have noticed yet that the earlier connection is gone.
        RtmpClient? previous;
        lock (_gate) previous = _sessions.FirstOrDefault(s => s.Value.Account == account && s.Value.Token == token).Key;
        if (previous is not null)
        {
            End(previous, "lost the connection", mayComeBack: true);
            _ = Task.Run(previous.Close);
        }
        lock (_gate)
        {
            if (client.IsDisconnected || SessionFor(account) is not null) return;
            var session = _sessions[client] = new Session(account, client, token);
            Book.Open(session, mark);
            Log.Write("lobby", $"{account.Name} is back after a lost connection");
            _ = Task.Run(() => TellTheDeaf(session));
            // The client still shows the room it was in: either it missed something there, or the others went on without this player.
            _lostRooms.TryGetValue(account, out var lost);
            _lostRooms.Remove(account);
            _ = Task.Delay(ResumeDelay).ContinueWith(_ =>
            {
                lock (_gate)
                    if (GameOf(account) is { } game) { if (game.IsBeforeStart) Send(session, GameDto(game, account)); }
                    // The champion selection of the client only knows the plain end, and the teams only the other one.
                    else if (lost is not null) Send(session, GameDto(lost.Game, account, lost.InSelection ? Terminated : TerminatedInError));
                    else TellQueue(session);
            }, TaskScheduler.Default);
        }
    }

    /// <summary>
    /// After several long cuts the client connects again but no longer asks for the messages of the server: invitations and games would not
    /// show. Nothing can make it ask, so the player is told what to do.
    /// </summary>
    private async Task TellTheDeaf(Session session)
    {
        await Task.Delay(TimeSpan.FromSeconds(15));
        for (var tries = 0; tries < 24 && !session.Listens && !session.Client.IsDisconnected; tries++)
        {
            if (Alert?.Invoke(session.Account, "The connection to the server was lost. Close the game's menu and start it again to play.") == true) return;
            await Task.Delay(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>Shows a message to a player over the chat. False when the player is not there.</summary>
    public Func<Account, string, bool>? Alert { get; set; }

    // Messages

    private sealed class CallBudget
    {
        private double _left = CallBurst;
        private long _at = Environment.TickCount64;

        public bool Take()
        {
            var now = Environment.TickCount64;
            _left = Math.Min(CallBurst, _left + (now - _at) / 1000d * CallsPerSecond);
            _at = now;
            return --_left >= 0;
        }
    }

    /// <summary>False when this client sends far more than a 2009 client does; it is then disconnected.</summary>
    private bool Accept(RtmpClient client)
    {
        // The messages of one client arrive one after the other, on its own thread.
        if (_budgets.GetValue(client, _ => new()).Take()) return true;
        Log.Write("lobby", "a client sends too many messages: disconnected");
        client.Close();
        return false;
    }

    private void OnCommand(object? sender, CommandMessageReceivedEventArgs e)
    {
        var client = (RtmpClient)sender!;
        if (!Accept(client)) return;
        Session? session;
        lock (_gate) _sessions.TryGetValue(client, out session);
        // Messages are only ever sent to the connection that logged in, so a subscription opens nothing by itself.
        var allowed = e.Message.Operation switch
        {
            CommandOperation.Login => session is not null && e.Message.Body is string body && body == Credentials(session),
            CommandOperation.Subscribe => session is not null,
            CommandOperation.Unsubscribe or CommandOperation.Logout => true,
            _ => (bool?)null,
        };
        if (allowed is null) return;
        if (allowed.Value)
        {
            (e.Handled, e.Result) = (true, "success");
            if (e.Message.Operation == CommandOperation.Subscribe) session!.Listens = true;
            else if (e.Message.Operation == CommandOperation.Unsubscribe && session is not null) session.IsLeaving = true;
        }
        else
        {
            Log.Write("lobby", $"command {e.Message.Operation} refused");
            e.Error = new ErrorMessage { ClientId = "", MessageId = Guid.NewGuid().ToString(), CorrelationId = e.Message.MessageId, FaultCode = "Client.Authentication", FaultString = "Not logged in.", FaultDetail = "" };
        }
    }

    private static string Credentials(Session session) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{session.Account.Login}:{session.Token}"));

    private void OnCall(object? sender, RemotingMessageReceivedEventArgs e)
    {
        var client = (RtmpClient)sender!;
        if (!Accept(client)) return;
        var name = $"{e.Destination}.{e.Operation}";
        try
        {
            var args = Arguments(e.Body);
            if (name == "loginService.login") { client.InvokeResult(e.InvokeId, e.MessageId, LogIn(client, args)); return; }
            if (name == "accountManagementService.changePassword") { client.InvokeResult(e.InvokeId, e.MessageId, ChangePassword(client, args)); return; }
            lock (_gate)
            {
                var answer = Answer(client, name, args, out var after);
                client.InvokeResult(e.InvokeId, e.MessageId, answer);
                after?.Invoke();
            }
            if (name != "loginService.performLCDSHeartBeat") Log.Write("lobby", $"{name} answered");
        }
        catch (Refusal refusal)
        {
            Log.Write("lobby", $"{name} refused: {refusal.Message}{(refusal.Message.StartsWith("PG", StringComparison.Ordinal) ? "" : $", {string.Join(' ', refusal.Arguments)}")}");
            client.InvokeError(e.InvokeId, new ErrorMessage
            {
                ClientId = Guid.NewGuid().ToString(), MessageId = Guid.NewGuid().ToString(), CorrelationId = e.MessageId, FaultCode = "Server.Processing", FaultString = refusal.Message, FaultDetail = "",
                RootCause = Wire.Obj(refusal.RootCause, ("errorCode", refusal.Message), ("substitutionArguments", refusal.Arguments), ("rootCauseClassname", Wire.Root + refusal.RootCause)),
            });
        }
        catch (Exception exception)
        {
            // The reason stays in the server's log: it can tell more than a stranger should know.
            Log.Write("lobby", $"{name} FAILED: {exception.GetType().Name} {exception.Message}");
            client.InvokeError(e.InvokeId, e.MessageId, "Server.Processing", "The server could not do this.");
        }
    }

    private static object?[] Arguments(object? body)
    {
        var args = body switch
        {
            null => [],
            object?[] array => array,
            IEnumerable list and not string and not AsObject => list.Cast<object?>().ToArray(),
            _ => new[] { body },
        };
        // A call with one list as its only argument: the list is the arguments.
        return args is [IEnumerable only and not string and not AsObject] ? only.Cast<object?>().ToArray() : args;
    }

    private static T Argument<T>(object?[] args, int index) =>
        index < args.Length && args[index] is T value ? value : throw new ArgumentException($"argument {index} is missing or is not a {typeof(T).Name}");

    private static int Number(object? value) => value switch
    {
        int number => number,
        double number when number is >= int.MinValue and <= int.MaxValue => (int)number,
        _ => throw new ArgumentException("a number is missing"),
    };

    private static object? At(object?[] args, int index) => index < args.Length ? args[index] : null;

    // Logins

    private AsObject LogIn(RtmpClient client, object?[] args)
    {
        var name = Wire.Get(At(args, 0), "username") as string ?? "";
        var password = Wire.Get(At(args, 0), "password") as string ?? "";
        if (AddressOf(client.RemoteEndPoint) is not { } address) throw new InvalidOperationException("a connection that did not come through the gateway");
        if (name.Trim().Length is 0 or > 24) throw Refusal.Login("Enter a user name of 1 to 24 characters.");
        var (byName, byBoth) = (AccountStore.Key(name), "");
        byBoth = $"{address} {byName}";
        if (_failuresByAddress.IsOver(address) || _failuresByName.IsOver(byName) || _failuresByBoth.IsOver(byBoth))
            throw Refusal.Login("Too many failed attempts. Try again in a few minutes.");
        // Outside of the lock: checking a password takes a good part of a second, on purpose.
        if (_accounts.LogIn(name, password) is not { } account)
        {
            _failuresByAddress.Add(address);
            _failuresByName.Add(byName);
            _failuresByBoth.Add(byBoth);
            Log.Write("lobby", $"login of {name} refused, from {address}");
            throw Refusal.Login("Invalid username/password combination. Please try again.");
        }
        var session = new Session(account, client);
        RtmpClient? previous;
        lock (_gate) previous = _sessions.FirstOrDefault(s => s.Value.Account == account && s.Key != client).Key;
        if (previous is not null)
        {
            End(previous, "is replaced by a new login");
            _ = Task.Run(previous.Close);
        }
        End(client, "logs in again");
        lock (_gate)
        {
            if (client.IsDisconnected) throw new InvalidOperationException("the client left while it logged in");
            if (_sessions.Values.Any(s => s.Account == account)) throw Refusal.Login("This account is logging in somewhere else.");
            _sessions[client] = session;
            LeaveQueue(account);
            LeaveLobby(account); // a seat kept for a client that is gone
            _lostRooms.Remove(account);
            Book.CloseAll(account.Id);
            Book.Open(session, _accounts.PasswordMark(account));
        }
        Log.Write("lobby", $"{account.Name} logged in from {address}, client version {Wire.Get(args[0], "clientVersion")}");
        return Wire.Obj("login.Session", ("token", session.Token), ("password", session.Token), ("accountSummary", Summary(account)));
    }

    private object? ChangePassword(RtmpClient client, object?[] args)
    {
        Session me;
        lock (_gate) me = SessionOf(client);
        var (old, wanted) = (Wire.Get(At(args, 0), "oldPassword") as string ?? "", Wire.Get(At(args, 0), "password") as string ?? "");
        if (ChangePassword(me.Account.Login, old, wanted, AddressOf(client.RemoteEndPoint) ?? "") is { } refusal)
        {
            Log.Write("lobby", $"password of {me.Account.Name} not changed: {refusal}");
            throw new Refusal("account.management.InvalidCredentialsException", "AM-0001");
        }
        return null;
    }

    /// <summary>Changes a password for somebody who knows the present one. Returns why it is refused, or null.</summary>
    public string? ChangePassword(string name, string old, string wanted, string address)
    {
        if (_accounts.IsOpen) return "This server has no accounts.";
        if (AccountStore.CheckPassword(wanted, name) is { } wrong) return wrong;
        if (Prove(name, old, address, out var refusal) is not { } account) return refusal;
        return _accounts.SetPassword(account, wanted) ? null : "The password could not be changed.";
    }

    /// <summary>Deletes the account of somebody who knows its password, unless it is playing. Returns why it is refused, or null.</summary>
    public string? DeleteAccount(string name, string password, string address, out Account? account)
    {
        account = null;
        if (_accounts.IsOpen) return "This server has no accounts.";
        if (Prove(name, password, address, out var refusal) is not { } mine) return refusal;
        lock (_gate)
        {
            if (SessionFor(mine) is not null || GameOf(mine) is not null) return "This account is logged in to the game. Close the game, then try again.";
            if (!_accounts.Erase(mine)) return "The account could not be deleted. Try again in a minute.";
        }
        account = mine;
        return null;
    }

    /// <summary>Checks a password outside of a login, under the same limits.</summary>
    private Account? Prove(string name, string password, string address, out string? refusal)
    {
        var key = AccountStore.Key(name);
        refusal = _failuresByAddress.IsOver(address) || _failuresByName.IsOver(key) ? "Too many attempts. Try again in a few minutes." : null;
        if (refusal is not null) return null;
        if (_accounts.LogIn(name, password) is { } account) return account;
        _failuresByAddress.Add(address);
        _failuresByName.Add(key);
        refusal = WrongPassword;
        return null;
    }

    public const string WrongPassword = "This username and password do not match.";

    /// <summary>Ends the login of an account, if there is one.</summary>
    public void LogOut(string login, string why)
    {
        RtmpClient? client;
        if (_accounts.FindLogin(login) is { } account) Book.CloseAll(account.Id);
        lock (_gate) client = _sessions.FirstOrDefault(s => s.Value.Account.Login == AccountStore.Key(login)).Key;
        if (client is null) return;
        End(client, why);
        _ = Task.Run(client.Close);
    }

    /// <summary>Every few seconds: whoever runs the server may have banned or deleted an account from another program.</summary>
    private void SendAwayTheBanned()
    {
        Account[] here;
        lock (_gate) here = [.. _sessions.Values.Select(s => s.Account)];
        foreach (var account in here) if (!_accounts.MayStay(account)) LogOut(account.Login, "is banned or deleted: disconnected");
    }

    private Session SessionOf(RtmpClient client) => _sessions.TryGetValue(client, out var session) ? session : throw new InvalidOperationException("not logged in");

    // The player's own data

    private object? Answer(RtmpClient client, string name, object?[] args, out Action? after)
    {
        after = null;
        if (name == "loginService.getStoreUrl") return "about:blank";
        if (name == "loginService.performLCDSHeartBeat") return "5";
        var me = SessionOf(client).Account;

        switch (name)
        {
            case "loginService.getLoggedInAccountView": return Summary(me);
            case "loginService.logout": after = () => _ = Task.Run(() => End(client, "logged out")); return null;
            case "clientFacadeService.getLoginDataPacketForUser":
                return Wire.Obj("clientfacade.domain.LoginDataPacket", ("allSummonerData", AllData(me)), ("clientHeartBeatEnabled", true),
                    ("matchMakingEnabled", NormalTeamSizes.Count > 0), ("maxPracticeGameSize", Game.TeamSize), ("summonerCatalog", Catalog.SummonerCatalog()));
            case "gameMapService.getGameMapList" or "gameMapService.getGameMapSet": return Wire.List(Maps.Select(map => (object?)Catalog.Map(map)));
            case "inventoryService.getSumonerActiveBoosts":
                return Wire.Obj("summoner.boost.SummonerActiveBoostsDTO", ("summonerId", me.SummonerId), ("xpBoostEndDate", null), ("ipBoostEndDate", null));
            case "summonerService.getSummonerCatalog": return Catalog.SummonerCatalog();
            case "summonerService.getAllSummonerData": return AllData(me);
            case "summonerService.getAllSummonerDataByAccount": return _accounts.Find(Number(At(args, 0))) is { } whose ? AllData(whose) : null;
            case "summonerService.getSummoner": return SummonerOf(me);
            case "summonerService.getSummonerByAccountId": return _accounts.Find(Number(At(args, 0))) is { } byId ? SummonerOf(byId) : null;
            case "summonerService.getSummonerByName": return _accounts.Find(At(args, 0) as string) is { } byName ? Public(byName) : null; // the search at the bottom of the menu
            case "summonerService.getSummonerInternalNameByName": return _accounts.Find(At(args, 0) as string)?.InternalName;
            case "statisticsService.getSummonerSummaryByInternalName" or "playerStatsService.getSummonerSummaryByInternalName":
                return _accounts.FindInternal(At(args, 0) as string) is { } seen
                    ? Wire.Obj("summoner.SummonerSummary", ("accountId", (double)seen.Id), ("name", seen.Name), ("internalName", seen.InternalName), ("level", Level()), ("wins", (double)_accounts.CareerOf(seen).Wins), ("losses", (double)_accounts.CareerOf(seen).Losses), ("leaves", (double)_accounts.CareerOf(seen).Leaves))
                    : null;
            case "summonerService.getPublicSummonersByAccountIds": return Wire.List(Asked(args).Select(a => (object?)Public(a)));
            case "summonerService.changeTalentRankings":
                var ranks = new Dictionary<int, int>(_accounts.MasteriesOf(me));
                // The client only sends what changed, by mastery number.
                if (At(args, 1) is not IDictionary<string, object> changed || changed.Count > 100) throw new ArgumentException("no masteries");
                foreach (var (number, rank) in changed) ranks[int.Parse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture)] = Number(rank);
                if (!_accounts.SetMasteries(me, ranks)) throw new ArgumentException($"masteries against the rules, {me.Name}: {string.Join(' ', ranks.OrderBy(r => r.Key).Select(r => $"{r.Key}={r.Value}"))}");
                return Talents(me);
            case "summonerService.resetTalents":
                if (!_accounts.SetMasteries(me, Masteries.None)) throw new InvalidOperationException("masteries not kept");
                return Talents(me);
            case "summonerRuneService.getSummonerRuneInventory":
                return Runes.Inventory(Whose(args, me).SummonerId, OwnedBy(Whose(args, me)));
            case "spellBookService.getSpellBook":
                return Runes.Book(Whose(args, me).SummonerId, PagesOf(Whose(args, me)));
            case "spellBookService.saveSpellBookPage": return Keep(me, Runes.Save(PagesOf(me), At(args, 0), OwnedBy(me)));
            case "spellBookService.selectDefaultSpellBookPage": return Keep(me, RuneShelf.Select(PagesOf(me), At(args, 0)));
            case "spellBookService.deleteSpellBookPage":
                if (!_accounts.SetRunePages(me, RuneShelf.Delete(_accounts.RunePagesOf(me), At(args, 0)))) throw new InvalidOperationException("rune pages not kept");
                return null;
            case "lootService.getAllRuneCombiners" or "lootService.useGrabBag" or "lootService.useRuneCombiner": return Loot(me, name, args);
            case "playerStatsService.retrievePlayerStatsByAccountId": return Stats(_accounts.Find(Number(At(args, 0))) ?? me, HasOldChampions(client.RemoteEndPoint));
            case "playerStatsService.retrieveUserAggregatedStats" or "playerStatsService.retrieveAggregatedStatsForUsers": return Wire.List();
            case "playerStatsService.retrieveAggregatedStatsAndPublicSummonersForUsers":
                return Wire.List(Asked(args).Select(a => (object?)Wire.List(Public(a), Stats(a, HasOldChampions(client.RemoteEndPoint)))));
        }
        return name.StartsWith("matchmakerService.", StringComparison.Ordinal) ? Matchmaking(me, name, args, out after) : Practice(client, me, name, args, out after);
    }

    /// <summary>The runes that players have; none unless the server reads them from the game files.</summary>
    public RuneShelf Runes { get; init; } = new([]);

    /// <summary>The player whose runes are asked for: anyone's can be looked at.</summary>
    private Account Whose(object?[] args, Account me) => At(args, 0) is { } number && _accounts.FindSummoner(Number(number)) is { } other ? other : me;

    private AsObject Keep(Account me, (IReadOnlyList<RunePage> Book, RunePage Page) change) => _accounts.SetRunePages(me, change.Book)
        ? Runes.Page(me.SummonerId, change.Page) : throw new ArgumentException("rune pages against the rules");

    /// <summary>The accounts of a list of numbers.</summary>
    private IEnumerable<Account> Asked(object?[] args) => args.Take(Game.TeamSize * 2).Select(id => _accounts.Find(Number(id))).OfType<Account>();

    private static void Send(Session session, object body) =>
        session.Client.InvokeDestReceive(session.Channel, session.Channel, "messagingDestination", body);

    private static AsObject Summary(Account a) => Wire.Obj("account.AccountSummary", ("accountId", a.Id), ("username", a.Login),
        ("summonerName", a.Name), ("summonerInternalName", a.InternalName), ("hasBetaAccess", true), ("needsPasswordReset", false),
        ("admin", false), ("groupCount", 0d), ("items", Wire.List()), ("summonerTalents", Wire.List()));

    private static AsObject SummonerOf(Account a) => Wire.Obj("summoner.Summoner", ("sumId", a.SummonerId), ("acctId", (double)a.Id),
        ("name", a.Name), ("internalName", a.InternalName), ("winLossRatio", 0d), ("revisionId", 0d), ("revisionDate", DateTime.UtcNow));

    private AsObject Public(Account a) => Wire.Obj("summoner.PublicSummoner", ("acctId", (double)a.Id), ("name", a.Name),
        ("internalName", a.InternalName), ("summonerLevel", (double)SummonerLevel), ("summonerAssociatedTalents", Masteries.Chosen(a.SummonerId, _accounts.MasteriesOf(a))));

    private static AsObject Level() => Wire.Obj("summoner.SummonerLevel", ("summonerLevel", (double)SummonerLevel), ("summonerTier", 1d), ("expToNextLevel", 1000d), ("infTierMod", 1d), ("expTierMod", 1d));

    private AsObject AllData(Account a) => Wire.Obj("summoner.AllSummonerData", ("summoner", SummonerOf(a)),
        ("summonerLevelAndPoints", Wire.Obj("summoner.SummonerLevelAndPoints", ("sumId", a.SummonerId), ("summonerLevel", (double)SummonerLevel), ("expPoints", 0d), ("infPoints", 0d))),
        ("summonerLevel", Level()),
        ("summonerDefaultSpells", Wire.Obj("summoner.SummonerDefaultSpells", ("summonerId", a.SummonerId), ("spellDefault1", Catalog.Spell(_accounts.CareerOf(a).Spell1)), ("spellDefault2", Catalog.Spell(_accounts.CareerOf(a).Spell2)))),
        ("summonerTalentsAndPoints", Talents(a)));

    private AsObject Talents(Account a)
    {
        var ranks = _accounts.MasteriesOf(a);
        return Wire.Obj("summoner.SummonerTalentsAndPoints", ("summonerId", a.SummonerId), ("talentPoints", (double)Masteries.Points),
            ("unusedTalentPoints", (double)(Masteries.Points - ranks.Values.Sum())), ("summonerAssociatedTalents", Masteries.Chosen(a.SummonerId, ranks)));
    }
}
