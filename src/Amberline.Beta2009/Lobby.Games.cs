using System.Security.Cryptography;
using System.Text;
using RtmpSharp.IO;
using RtmpSharp.Net;

namespace Amberline.Beta2009;

/// <summary>The custom games: teams, champion selection, start and end. Everything here runs under the lobby's lock.</summary>
internal sealed partial class Lobby
{
    private const int MaxGames = 100, MaxGameName = 50, MaxPassword = 50;
    /// <summary>
    /// The client counts 90 seconds by itself when champion selection opens. The game starts just before its count ends, and not earlier:
    /// "Confirm Spells" leads to the runes, then to the masteries, and "Done" tells the server nothing, so nobody can know that a player is ready.
    /// </summary>
    private const int SelectionSeconds = 88;
    /// <summary>How long a game may run with nobody connected: first while the players load, then once they have played.</summary>
    private const int LoadingMinutes = 5, EmptyMinutes = 5;
    /// <summary>Numbers of the bots in a game, far from those of the accounts.</summary>
    private const int FirstBotId = 1_000_000_001;
    private const string TeamSelect = "TEAM_SELECT", ChampSelect = "CHAMP_SELECT", StartRequested = "START_REQUESTED", Terminated = "TERMINATED", TerminatedInError = "TERMINATED_IN_ERROR";

    private sealed class Member(Account account, bool blue)
    {
        public Account Account { get; } = account;
        public bool Blue { get; set; } = blue;
        public string? Champion { get; set; }
        /// <summary>The champion is chosen and its spells confirmed.</summary>
        public bool Confirmed { get; set; }
        public int Spell1 { get; set; } = Career.New.Spell1;
        public int Spell2 { get; set; } = Career.New.Spell2;
        public string KeyText { get; set; } = "";
        /// <summary>The game client was closed: the player is out of the running game.</summary>
        public bool Gone { get; set; }
    }

    /// <summary>A champion that the server will play, added by the owner of the game. The client knows it by team and champion.</summary>
    private sealed record BotMember(bool Blue, string Champion, BotLevel Level);

    private sealed class Game(int id, string name, int mapId, int perTeam, string password, Account owner)
    {
        public const int TeamSize = 5;
        public int Id { get; } = id;
        public string Name { get; } = name;
        public int MapId { get; } = mapId;
        public int PerTeam { get; } = perTeam;
        public string Password { get; } = password;
        public Account Owner { get; set; } = owner;
        public string State { get; set; } = TeamSelect;
        /// <summary>Made by the server out of those who wait, and not by a player.</summary>
        public bool IsNormal { get; init; }
        public List<Member> Members { get; } = [new Member(owner, true)];
        public List<BotMember> Bots { get; } = [];
        public HashSet<int> Banned { get; } = [];
        /// <summary>When champion selection must be over, or when the start that is under way happens.</summary>
        public long? StartAt { get; set; }
        public IRunningGame? Running { get; set; }
        public long LastSeen { get; set; }
        public bool WasPlayed { get; set; }

        /// <summary>The names of its chat rooms: the client makes them from the game's name.</summary>
        public string TeamRoom { get; } = RoomName(name);
        public string BlueRoom { get; } = RoomName(name + "_ta");
        public string PurpleRoom { get; } = RoomName(name + "_tb");

        public Member? Find(Account account) => Members.FirstOrDefault(m => m.Account == account);
        public int Count(bool blue) => Members.Count(m => m.Blue == blue) + Bots.Count(b => b.Blue == blue);
        /// <summary>A champion is in a team once: the client could not tell two of them apart.</summary>
        public bool IsTaken(string champion, bool blue, Member? except = null) =>
            Members.Any(m => m != except && m.Blue == blue && m.Champion == champion) || Bots.Any(b => b.Blue == blue && b.Champion == champion);
        public bool IsBeforeStart => State is TeamSelect or ChampSelect;
    }

    private readonly List<Game> _games = [];
    private int _lastGame;

    public static string RoomName(string name) => Convert.ToHexStringLower(SHA1.HashData(Encoding.Latin1.GetBytes(name)));

    /// <summary>
    /// The rooms of a game are for its players, and those of a team for that team. The other rooms are for everybody: also those with a name of this
    /// kind, which an arranged team makes out of the secret number of its invitation.
    /// </summary>
    public bool MayEnterRoom(Account account, string room)
    {
        if (room.Length != 40 || !room.All(char.IsAsciiHexDigit)) return true;
        lock (_gate)
            return _games.FirstOrDefault(g => Same(g.TeamRoom) || Same(g.BlueRoom) || Same(g.PurpleRoom)) is not { } game
                || (game.Find(account) is { Gone: false } me && (Same(game.TeamRoom) || Same(me.Blue ? game.BlueRoom : game.PurpleRoom)));
        bool Same(string name) => string.Equals(name, room, StringComparison.OrdinalIgnoreCase);
    }

    private Game? GameOf(Account account) => _games.FirstOrDefault(g => g.Find(account) is { Gone: false });

    private object? Practice(RtmpClient client, Account me, string name, object?[] args, out Action? after)
    {
        after = null;
        switch (name)
        {
            case "practiceGameService.getAvailableChampionsForUser": return Catalog.ChampionList(HasOldChampions(client.RemoteEndPoint));
            case "practiceGameService.listAllPracticeGames":
                return Wire.List(_games.Where(g => g.State == TeamSelect && !g.Banned.Contains(me.Id)).Select(g => (object?)Listed(g)));
            case "practiceGameService.getGameForUser": return GameOf(me) is { } mine ? GameDto(mine, me) : null;
            case "practiceGameService.createPracticeGame": return Create(me, args);
            case "practiceGameService.joinGame":
                var joined = Join(me, Number(At(args, 0)), At(args, 1) as string ?? "");
                after = () => Tell(joined, except: me);
                return GameDto(joined, me);
            case "practiceGameService.quitGame": Quit(me); return null;
        }
        if (!name.StartsWith("practiceGameService.", StringComparison.Ordinal)) throw new NotSupportedException("not implemented");

        var game = GameOf(me) ?? throw Refusal.Game("PG-0014");
        var member = game.Find(me)!;
        switch (name)
        {
            case "practiceGameService.switchTeams":
                if (game.State != TeamSelect) throw Refusal.Game("PG-0018", game.Name);
                if (game.Count(!member.Blue) >= game.PerTeam) throw Refusal.Game("PG-0004");
                member.Blue = !member.Blue;
                after = () => Tell(game);
                return true;
            case "practiceGameService.selectBotChampion" or "practiceGameService.removeBotChampion":
                if (game.Owner != me) throw Refusal.Game("PG-0020");
                if (game.State != TeamSelect) throw Refusal.Game("PG-0018", game.Name);
                ChangeBots(game, At(args, 0), At(args, 1), adds: name.EndsWith("selectBotChampion", StringComparison.Ordinal));
                after = () => Tell(game);
                return null;
            case "practiceGameService.banUserFromGame": Ban(game, me, Number(At(args, 1))); return null;
            case "practiceGameService.startChampionSelection":
                if (game.Owner != me) throw Refusal.Game("PG-0020");
                if (game.State != TeamSelect) return null;
                game.State = ChampSelect;
                game.StartAt = Environment.TickCount64 + SelectionSeconds * 1000;
                after = () => Tell(game);
                return null;
            case "practiceGameService.selectChampion":
                var skin = Wire.Get(At(args, 0), "skinName") as string ?? "";
                if (game.State != ChampSelect) throw Refusal.Game("PG-0015", game.Name);
                if (!Catalog.IsChampion(skin)) throw new ArgumentException("unknown champion");
                // A champion taken by somebody of the team: the message that follows shows it, nothing changes for this player.
                if (!MayPlay(game, skin)) after = () => _ = Task.Run(() => Alert?.Invoke(me, "Not everybody in this game has the files of this champion yet. Those who do not must close the game's menu and start it again."));
                else if (!game.IsTaken(skin, member.Blue, member)) (member.Champion, member.Confirmed) = (skin, false);
                // The client reads its champion back from the game message, and does so while handling this answer.
                Tell(game);
                return null;
            case "practiceGameService.cancelSelectChampion":
                if (game.State != ChampSelect) throw Refusal.Game("PG-0017", game.Name);
                (member.Champion, member.Confirmed) = (null, false);
                Tell(game);
                return null;
            case "practiceGameService.selectSpells":
                if (game.State != ChampSelect) throw Refusal.Game("PG-0016", game.Name);
                var (first, second) = (Number(Wire.Get(At(args, 0), "spellId")), Number(Wire.Get(At(args, 1), "spellId")));
                if (!Catalog.IsSpell(first) || !Catalog.IsSpell(second) || first == second) throw new ArgumentException("unknown spells");
                (member.Spell1, member.Spell2) = (first, second);
                // The client calls this "setting default spells": it shows them again the next time.
                _accounts.SetSpells(me, first, second);
                // The client also sends its usual spells by itself when the selection opens.
                member.Confirmed = member.Champion is not null;
                if (_startDelay is { } delay && game.Members.All(m => m.Confirmed)) game.StartAt = Math.Min(game.StartAt ?? long.MaxValue, Environment.TickCount64 + delay * 1000);
                after = () => Tell(game);
                return true;
        }
        throw new NotSupportedException("not implemented");
    }

    /// <summary>A seat, with the spells that this player took the last time.</summary>
    private Member NewMember(Account account, bool blue) => new(account, blue) { Spell1 = _accounts.CareerOf(account).Spell1, Spell2 = _accounts.CareerOf(account).Spell2 };

    private AsObject Create(Account me, object?[] args)
    {
        // Some pages of the client show names as HTML.
        var name = (At(args, 0) as string ?? "").Replace("<", "", StringComparison.Ordinal).Replace(">", "", StringComparison.Ordinal).Trim();
        if (name.Length is 0 or > MaxGameName || name.Any(char.IsControl)) throw new ArgumentException("bad game name");
        var map = Number(Wire.Get(At(args, 1), "mapId"));
        if (!Maps.Contains(map)) throw new ArgumentException("the game server does not know this map");
        var perTeam = At(args, 2) is { } size ? Math.Clamp(Number(size), 1, Game.TeamSize) : Game.TeamSize;
        var password = At(args, 3) as string ?? "";
        if (password.Length > MaxPassword) throw new ArgumentException("bad password");
        // The chat rooms of a game come from its name, so two open games cannot share one, nor take the name of another's team room.
        var rooms = _games.SelectMany(g => new[] { g.TeamRoom, g.BlueRoom, g.PurpleRoom }).ToHashSet();
        if (GameOf(me)?.Name == name) Quit(me);
        else if (rooms.Overlaps([RoomName(name), RoomName(name + "_ta"), RoomName(name + "_tb")])) throw new Refusal("game.GameNameNotUniqueException", "PG-0013", name);
        if (_games.Count >= MaxGames) throw new InvalidOperationException("too many games");
        Quit(me);
        LeaveQueue(me);
        var game = new Game(++_lastGame, name, map, perTeam, password, me);
        game.Members[0] = NewMember(me, true);
        _games.Add(game);
        return GameDto(game, me);
    }

    private Game Join(Account me, int id, string password)
    {
        var game = _games.FirstOrDefault(g => g.Id == id) ?? throw new Refusal("game.GameNotFoundException", "PG-0014");
        if (game.Banned.Contains(me.Id)) throw new Refusal("game.UserBannedException", "PG-0021");
        if (game.Find(me) is not null) return game;
        if (game.State != TeamSelect) throw new Refusal("game.InvalidGameStateException", "PG-0009", game.Name);
        if (game.Password.Length > 0 && !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(game.Password), Encoding.UTF8.GetBytes(password)))
            throw new Refusal("game.IncorrectPasswordException", "PG-0010");
        if (game.Count(true) + game.Count(false) >= game.PerTeam * 2) throw new Refusal("game.GameFullException", "PG-0011");
        Quit(me);
        LeaveQueue(me);
        game.Members.Add(NewMember(me, game.Count(true) <= game.Count(false)));
        return game;
    }

    /// <summary>One of the unreleased champions makes every game without their files crash, on both sides, so all players must have them.</summary>
    private bool MayPlay(Game game, string skin) => !Catalog.IsUnreleased(skin) || game.Members.All(m => SessionFor(m.Account) is { } session && HasOldChampions(session.Client.RemoteEndPoint));

    private void ChangeBots(Game game, object? champion, object? bot, bool adds)
    {
        // The client numbers the sides 100 and 200 here, and writes 1 and 2 for the players.
        var blue = Convert.ToString(Wire.Get(bot, "teamId"), System.Globalization.CultureInfo.InvariantCulture) == "100";
        var skin = Wire.Get(champion, "skinName") as string ?? "";
        if (!Catalog.IsChampion(skin)) throw Refusal.Game("PG-0025", game.Name);
        if (!adds) { game.Bots.RemoveAll(b => b.Blue == blue && b.Champion == skin); return; }
        if (game.Count(blue) >= game.PerTeam) throw Refusal.Game("PG-0004");
        if (game.IsTaken(skin, blue)) throw Refusal.Game("PG-0022");
        if (!MayPlay(game, skin)) throw Refusal.Game("PG-0025", game.Name);
        // The client has a third level, "hard", but does not offer it, and there is none here.
        game.Bots.Add(new(blue, skin, Number(Wire.Get(bot, "botSkillLevel")) > 0 ? BotLevel.Medium : BotLevel.Easy));
    }

    private void Ban(Game game, Account me, int accountId)
    {
        if (game.Owner != me || accountId == me.Id) throw Refusal.Game("PG-0020");
        if (game.State != TeamSelect) throw Refusal.Game("PG-0018", game.Name);
        if (game.Members.FirstOrDefault(m => m.Account.Id == accountId) is not { } banned) return;
        game.Banned.Add(accountId);
        game.Members.Remove(banned);
        if (SessionFor(banned.Account) is { } session)
            Send(session, Wire.Obj("game.message.GameNotification", ("type", "PLAYER_BANNED_FROM_GAME"), ("messageCode", "PG-0021"), ("messageArgument", null)));
        Tell(game);
    }

    /// <summary>The player asks to leave: any game, a running one included.</summary>
    private void Quit(Account account)
    {
        if (GameOf(account) is not { } game) return;
        if (game.IsBeforeStart) LeaveLobby(account);
        else Leave(game, game.Find(account)!, tell: false);
    }

    /// <summary>The player is gone from the lobby. A running game goes on: its client has a connection of its own.</summary>
    private void LeaveLobby(Account account)
    {
        if (GameOf(account) is not { IsBeforeStart: true } game) return;
        game.Members.RemoveAll(m => m.Account == account);
        if (game.Members.Count == 0) { _games.Remove(game); return; }
        if (game.Owner == account) game.Owner = game.Members[0].Account;
        if (game.IsNormal) { Abandon(game, Terminated); return; }
        // Champion selection needs everybody: the others go back to the teams.
        if (game.State == ChampSelect)
        {
            (game.State, game.StartAt) = (TeamSelect, null);
            foreach (var member in game.Members) (member.Champion, member.Confirmed) = (null, false);
        }
        Tell(game);
    }

    /// <summary>
    /// The game client of a player closed. The lobby client then shows an end of game page, and fails without these statistics.
    /// The key proves that it comes from the player's own computer. True, and nothing ends, when the launcher can bring the player back
    /// and the game goes on: the client crashed or lost the server, and was not closed by the player. Nor when the server put out a player who did nothing.
    /// </summary>
    public bool GameClientClosed(int accountId, string keyText, bool mayComeBack, Link.GameEnd? end = null)
    {
        lock (_gate)
        {
            if (Playing(accountId, keyText) is not var (game, member)) return false;
            // 0 is a player who closes it; C0000005 and the like, a crash.
            if (end is not null) Log.Write("lobby", $"the game client of {member.Account.Name} closed in game {game.Id} after {end.Seconds} s, exit code {end.ExitCode:X}");
            if (game.Running is { Winner: null } running && !running.HasQuit(accountId) && (mayComeBack || running.WasPutOut(accountId))) return true;
            Leave(game, member, tell: true);
            return false;
        }
    }

    /// <summary>Whether a player can come back to a game after the launcher or the computer stopped.</summary>
    public bool CanComeBack(int accountId, string keyText)
    {
        lock (_gate) return Playing(accountId, keyText) is var (game, _) && game.Running is { Winner: null } running && !running.HasQuit(accountId);
    }

    private (Game, Member)? Playing(int accountId, string keyText)
    {
        foreach (var game in _games)
            if (game.Running is not null && game.Members.FirstOrDefault(m => m.Account.Id == accountId && !m.Gone) is { } member
                && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(member.KeyText), Encoding.ASCII.GetBytes(keyText))) return (game, member);
        return null;
    }

    private void Leave(Game game, Member member, bool tell)
    {
        member.Gone = true;
        Remember(game, member);
        if (tell) TellOver(game, member);
        if (game.Members.All(m => m.Gone)) Close(game, "everybody left");
    }

    /// <summary>
    /// The end of game page only takes statistics that come once the client knows the game is over. The page is built when the window comes
    /// back, at the moment the launcher says that the game stopped: both messages come before that.
    /// </summary>
    private void TellOver(Game game, Member member)
    {
        if (SessionFor(member.Account) is not { } session) return;
        Send(session, GameDto(game, member.Account, Terminated));
        Send(session, EndOfGame(game, member));
    }

    private void Close(Game game, string why)
    {
        _games.Remove(game);
        Log.Write("lobby", $"game {game.Id} closed: {why}");
        foreach (var member in game.Members.Where(m => !m.Gone))
        {
            member.Gone = true;
            Remember(game, member);
            TellOver(game, member);
        }
        if (game.Running is { } running) _ = Task.Run(running.Stop); // it waits for the thread of the game
    }

    /// <summary>Every second: starts the games whose time has come, and closes those nobody plays any more.</summary>
    private void Watch()
    {
        try
        {
            lock (_gate)
            {
                var now = Environment.TickCount64;
                MakeGames();
                foreach (var game in _games.ToArray())
                {
                    if (game.State == ChampSelect && now >= game.StartAt) Launch(game);
                    if (game.Running is not { } running) continue;
                    if (running.Connected > 0) (game.LastSeen, game.WasPlayed) = (now, true);
                    if (now - game.LastSeen > (game.WasPlayed ? EmptyMinutes : LoadingMinutes) * 60_000) Close(game, "nobody is connected");
                }
            }
        }
        catch (Exception error) { Log.Write("lobby", $"watch FAILED: {error}"); }
    }

    private void Launch(Game game)
    {
        // Somebody without their files may have joined, or come back with another launcher, after the choice.
        foreach (var member in game.Members.Where(m => m.Champion is { } skin && !MayPlay(game, skin))) { Log.Write("lobby", $"game {game.Id}: not everybody has {member.Champion}"); member.Champion = null; }
        foreach (var bot in game.Bots.Where(b => !MayPlay(game, b.Champion)).ToArray())
        {
            Log.Write("lobby", $"game {game.Id}: not everybody has {bot.Champion}");
            var others = Catalog.Champions.Select(c => c.Skin).Where(skin => !game.IsTaken(skin, bot.Blue) && MayPlay(game, skin)).ToArray();
            game.Bots[game.Bots.IndexOf(bot)] = bot with { Champion = others[RandomNumberGenerator.GetInt32(others.Length)] };
        }
        // Time is up: whoever has no champion gets a free one at random.
        foreach (var member in game.Members.Where(m => m.Champion is null))
        {
            var free = Catalog.Champions.Select(c => c.Skin).Where(skin => !game.IsTaken(skin, member.Blue) && MayPlay(game, skin)).ToArray();
            member.Champion = free[RandomNumberGenerator.GetInt32(free.Length)];
        }
        foreach (var member in game.Members) member.KeyText = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        try
        {
            game.Running = StartGame(game.MapId, [.. game.Members.Select(m => new GamePlayer(m.Account.Id, m.Account.Name, m.Champion!, m.Spell1, m.Spell2, m.Blue ? Team.Order : Team.Chaos, m.KeyText) { Talents = _accounts.MasteriesOf(m.Account), Runes = Runes.InUse(PagesOf(m.Account)) }),
                .. game.Bots.Select((b, i) => new GamePlayer(FirstBotId + i, BotName(b), b.Champion, Catalog.BotSpell1, Catalog.BotSpell2, b.Blue ? Team.Order : Team.Chaos, Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)), b.Level))]);
        }
        catch (Exception error) { Log.Write("lobby", $"game {game.Id} start FAILED: {error.Message}"); }
        if (game.Running is not { } running)
        {
            Log.Write("lobby", $"game {game.Id} not started: no room or an error");
            if (game.IsNormal) { Abandon(game, StartRequested, FailedToStart); return; }
            (game.State, game.StartAt) = (TeamSelect, null);
            foreach (var member in game.Members) (member.Champion, member.Confirmed) = (null, false);
            Tell(game);
            return;
        }
        (game.State, game.StartAt, game.LastSeen) = (StartRequested, null, Environment.TickCount64);
        Tell(game);
        foreach (var member in game.Members)
            if (SessionFor(member.Account) is { } session)
                Send(session, Wire.Obj("game.PlayerCredentialsDto", ("gameId", (double)game.Id), ("playerId", (double)member.Account.Id),
                    ("serverIp", GameAddress), ("serverPort", running.Port), ("encryptionKey", member.KeyText), ("handshakeToken", "")));
        Log.Write("lobby", $"game {game.Id} started on port {running.Port}: {string.Join(", ", game.Members.Select(m => $"{m.Account.Name} {m.Champion}").Concat(game.Bots.Select(b => $"{BotName(b)} ({b.Level})")))}");
    }

    private Session? SessionFor(Account account) => _sessions.Values.FirstOrDefault(s => s.Account == account);

    private void Tell(Game game, Account? except = null)
    {
        foreach (var member in game.Members)
            if (member.Account != except && !member.Gone && SessionFor(member.Account) is { } session) Send(session, GameDto(game, member.Account));
    }

    private static AsObject Participant(Account a, bool blue) => Wire.Obj("game.PlayerParticipant", ("accountId", (double)a.Id),
        ("userName", a.Name), ("summonerName", a.Name), ("summonerInternalName", a.InternalName), ("summonerLevel", (double)SummonerLevel), ("team", blue ? "1" : "2"));

    private static string BotName(BotMember b) => b.Champion + " bot";

    /// <summary>The client reads the champion of a bot out of its internal name.</summary>
    private static AsObject Participant(BotMember b) => Wire.Obj("game.BotParticipant", ("summonerName", BotName(b)),
        ("summonerInternalName", $"bot_{b.Champion}_{(b.Blue ? 100 : 200)}"), ("champion", Catalog.Champion(Catalog.Champions.First(c => c.Skin == b.Champion).Id, b.Champion)),
        ("teamId", b.Blue ? "100" : "200"), ("botSkillLevel", (double)(int)b.Level), ("team", b.Blue ? "1" : "2"));

    private static AsObject Participant(Game g, Account a) => Participant(a, g.Find(a)?.Blue ?? true);

    private static AsObject Listed(Game g) => Wire.Obj("game.practice.PracticeGameSearchResult", ("id", (double)g.Id), ("name", g.Name), ("owner", Participant(g, g.Owner)),
        ("maxNumPlayers", g.PerTeam * 2), ("privateGame", g.Password.Length > 0), ("team1Count", g.Count(true)), ("team2Count", g.Count(false)), ("gameMap", Catalog.Map(g.MapId)));

    /// <summary>A game as one player may see it: champions and spells are those of the player's own team.</summary>
    private static AsObject GameDto(Game g, Account viewer, string? state = null)
    {
        var blue = g.Find(viewer)?.Blue ?? true;
        var champions = new AsObject();
        foreach (var m in g.Members.Where(m => m.Blue == blue && m.Champion is not null)) champions[m.Champion!] = Participant(m.Account, m.Blue);
        foreach (var b in g.Bots.Where(b => b.Blue == blue)) champions[b.Champion] = Participant(b);
        return Wire.Obj("game.GameDTO", ("id", (double)g.Id), ("name", g.Name), ("mapId", g.MapId), ("gameState", state ?? g.State), ("gameStateString", state ?? g.State),
            ("gameType", TypeOf(g)), ("maxNumPlayers", g.PerTeam * 2), ("passwordSet", g.Password.Length > 0), ("queuePosition", 0), ("optimisticLock", 0d),
            ("creationTime", DateTime.UtcNow), ("ownerSummary", g.IsNormal ? null : Participant(g, g.Owner)),
            ("teamOne", Wire.List(g.Members.Where(m => m.Blue).Select(m => (object?)Participant(m.Account, true)).Concat(g.Bots.Where(b => b.Blue).Select(b => (object?)Participant(b))))),
            ("teamTwo", Wire.List(g.Members.Where(m => !m.Blue).Select(m => (object?)Participant(m.Account, false)).Concat(g.Bots.Where(b => !b.Blue).Select(b => (object?)Participant(b))))),
            ("teamChampMap", champions), ("accountSpellsMap", Wire.List(g.Members.Where(m => m.Blue == blue)
                .SelectMany(m => new object?[] { (double)m.Account.Id, (double)m.Spell1, (double)m.Spell2 }))));
    }

    private static AsObject EndOfGame(Game g, Member me)
    {
        List<object?> statistics = [], team = [];
        if (g.Running is { } game)
        {
            if (game.Winner is { } winner) statistics.Add(winner == Team.Order == me.Blue ? Won : Lost);
            statistics.Add(Lasted(MathF.Floor(game.Seconds)));
            foreach (var mate in g.Members.Where(m => m.Blue == me.Blue && m != me)) team.Add(Mate(mate.Account.Id, mate.Account.Name, mate.Champion!, SummonerLevel));
            foreach (var (i, bot) in g.Bots.Index()) if (bot.Blue == me.Blue) team.Add(Mate(FirstBotId + i, BotName(bot), bot.Champion, 1));

            // The level and the tier stand beside the experience of the player: they are those of the summoner, as in SummonerLevel.
            AsObject Mate(int number, string name, string champion, int level)
            {
                var left = game.StateOf(number).Left;
                return Wire.Obj("statistics.PlayerParticipantStatsSummary", ("userId", (double)number), ("summonerName", name),
                    ("gameId", (double)g.Id), ("teamId", me.Blue ? 100d : 200d), ("skinName", champion), ("level", (double)level), ("leaver", left),
                    ("tier", 1d), ("xpEarned", 0d), ("ipEarned", 0d));
            }
        }
        return Wire.Obj("statistics.EndOfGameStats", ("gameId", (double)g.Id), ("userId", (double)me.Account.Id), ("teamId", me.Blue ? 100d : 200d),
            ("championId", (double)Catalog.Champions.First(c => c.Skin == me.Champion).Id), ("skinName", me.Champion), ("statistics", Wire.List([.. statistics])),
            ("teamPlayerParticipantStats", Wire.List([.. team])), ("otherteamPlayerParticipantStats", Wire.List()), ("newSpells", Wire.List()),
            ("leveledUp", false), ("talentPointsGained", 0d), ("experienceEarned", 0d), ("experienceTotal", 0d), ("expPointsToNextLevel", 1000d),
            ("ipEarned", 0d), ("ipTotal", 0d), ("boostIpEarned", 0d), ("boostXpEarned", 0d));
    }
}
