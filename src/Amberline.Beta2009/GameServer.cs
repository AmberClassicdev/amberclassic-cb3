using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>One game: the connections of its players, and the world told in the packet formats of 2009.</summary>
internal sealed partial class GameServer : IWorldEvents
{
    /// <summary>Owner of the objects. It must differ from the clients' own numbers, or a client believes it runs the object itself.</summary>
    private const byte ServerNode = 0x40;
    private const byte EventOnDoubleKill = 4, EventOnUnrealKill = 8, EventOnDeathAssist = 0x35, EventOnQuit = 0x36, EventOnLeave = 0x37, EventOnReconnect = 0x38, EventOnDie = 0, EventOnInhibitorKill = 0x18, EventOnTurretKill = 0x1c, EventOnMinionKill = 0x1e, EventOnNeutralMinionKill = 0x20, EventOnSuperMonsterKill = 0x21;
    private const int MaxPlayers = 12;
    /// <summary>Flags of InstantStopAttack (its handler in the client, 0x724ad0): stop whatever goes on, let the blow leave first if it has not, let the gesture end by itself.</summary>
    private const int ForcedStop = 4, BlowLeaves = 2, KeepGesture = 1;
    /// <summary>How long before the next attack of a minion the client is told not to start one by itself. A guess, longer than packets usually wander.</summary>
    private const float RepetitionMargin = .15f;
    private const float ClockPeriod = 5, FirstClock = 1, StatsPeriod = .1f, WaitForPlayers = 60;

    /// <summary>What a player asked of the champion (names from the client's symbol file).</summary>
    private enum Order : byte { None = 0, Hold = 1, MoveTo = 2, AttackTo = 3, PetAttack = 5, PetMove = 6, AttackMove = 7, PetReturn = 9 }

    private readonly EnetServer _enet;
    private readonly World _world;
    private readonly Player[] _players = [];
    private readonly Shop _shop;
    private readonly Bots _bots;
    private readonly int _mapId;
    private readonly Stopwatch _clock = new();
    private long _firstReady;
    private float _nextStats;
    private int _pathId;
    private float? _endedAt;
    private uint _statsId;
    /// <summary>Everything the clients count for the scores, for whoever comes back: a client that starts again counts from zero.</summary>
    private readonly List<Packet> _counted = [];
    /// <summary>The champions, minions and monsters whose attack still goes on in the client, and until when. The last two begin the next one there by themselves.</summary>
    private readonly Dictionary<Unit, float> _attacking = [];

    public GameServer(int mapId, IReadOnlyList<GamePlayer> players, int port, ClientData data, float firstWave = SummonersRift.FirstWave, System.Net.IPAddress? address = null)
    {
        if (players.Count is 0 or > MaxPlayers) throw new ArgumentException($"a game has 1 to {MaxPlayers} players");
        _mapId = mapId;
        _world = new World(data, this, firstWave, map: mapId);
        _players = [.. players.Select((player, i) => new Player(player, i, _world.AddHero(player.Team, player.Champion)))];
        _spells = _world.Spells;
        _cheats = new Cheats(_world);
        foreach (var player in _players) _spells.SetSummonerSpells(player.Hero, Catalog.SpellName(player.Setup.Spell1), Catalog.SpellName(player.Setup.Spell2));
        foreach (var player in _players) { _spells.SetTalents(player.Hero, player.Setup.Talents); _spells.SetRunes(player.Hero, player.Setup.Runes); }
        var items = data.Items;
        foreach (var player in _players) if (player.Setup.Bot is null) _spells.NameInJournal(player.Hero, $"game {port} {player.Setup.Name}");
        _shop = new Shop(items, data, _spells, Tell);
        foreach (var player in _players) _shop.Open(player.Hero);
        _bots = new Bots(_world, data, _shop, items, _players.Where(p => p.Setup.Bot is not null).Select(p => (p.Hero, p.Setup.Bot!.Value)));
        _enet = new EnetServer(port, address)
        {
            Connected = peer => Log.Write("game", $"client {peer.Address} connected"),
            Disconnected = Left,
            Received = Receive,
            Tick = Tick,
            GameTime = () => _world.Time,
        };
    }

    /// <summary>
    /// Plays one minute between bots that nobody sees. The program is translated for the processor the first time each part of it runs, and that made
    /// the first real game stop for a moment when the first minions came out.
    /// </summary>
    public static void Rehearse(ClientData data)
    {
        var began = Stopwatch.GetTimestamp();
        var bots = Catalog.Champions.Take(10).Select((c, i) => new GamePlayer(i + 1, c.Skin, c.Skin, Catalog.BotSpell1, Catalog.BotSpell2, i % 2 == 0 ? Team.Order : Team.Chaos, Convert.ToBase64String(new byte[16]), BotLevel.Medium)).ToArray();
        var game = new GameServer(1, bots, 0, data, 5);
        while (game._world.Time < 60) { game._world.Update(); game._bots.Update(); }
        Log.Write("server", $"ready for the first game, {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s");
    }

    /// <summary>For the lobby, from any thread: how many players are connected, and who won once the game is over.</summary>
    public int Connected => _players.Count(p => p.Peer is not null);
    public Team? Winner { get; private set; }
    public float Seconds => _endedAt ?? _world.Time;
    public (int Level, bool Left) StateOf(long accountId) =>
        _players.FirstOrDefault(p => p.Setup.PlayerId == accountId) is { } player ? (_spells.Of(player.Hero).Level, player.LeftBeforeTheEnd) : (1, false);

    public bool HasQuit(long accountId) => _players.FirstOrDefault(p => p.Setup.PlayerId == accountId) is not { HasQuit: false };

    private bool Started => _clock.IsRunning;

    public void Start() => _enet.Start();

    /// <summary>Ends the game and frees its port, so that another one can start.</summary>
    public void Stop() => _enet.Stop();

    /// <summary>Minutes without an order before a player is disconnected, when other people play. 0 for never.</summary>
    public float MinutesAway { get; init; }

    public bool ClosesInOnRunners { init => _world.ClosesInOnRunners = value; }

    // Connections

    /// <summary>The client has two messages, "has left!" and "has disconnected!". That the first is for who quits and the second for a lost connection is a guess.</summary>
    private void Left(EnetServer.Peer peer)
    {
        if (peer.State is not Player player || player.Peer != peer) { Log.Write("game", $"client {peer.Address} left"); return; }
        NoteWhatItMissed(player, peer);
        (player.Peer, player.InGame, player.Ready, player.HasQuit) = (null, false, false, player.HasQuit || peer.SaidGoodbye);
        player.Hero.IsAway = true;
        if (player.HasPlayed && Winner is null) { _world.StopHero(player.Hero); _spells.Abandon(player.Hero); }
        if (player.HasPlayed && Winner is null) Tell(new Packet(PacketId.OnEvent, player.Hero.Id).U8(peer.SaidGoodbye ? EventOnLeave : EventOnQuit));
        Log.Write("game", $"{player.Setup.Name} left; the champion stays");
    }

    /// <summary>The first packet of a client: its player number, plain and enciphered. Only the right key gives twice the same.</summary>
    private void CheckKey(EnetServer.Peer peer, byte[] raw)
    {
        if (raw.Length < 24) return;
        var number = BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan(8));
        var player = _players.FirstOrDefault(p => p.Setup.PlayerId == number && p.Setup.Bot is null);
        if (player is null || BinaryPrimitives.ReadInt64LittleEndian(player.Decrypt(raw[16..24])) != number)
        {
            Log.Write("game", $"player {number}: key refused");
            peer.Broken = true;
            return;
        }
        // Another one: the player is back before the old connection counted as lost.
        if (player.Peer is { } old && old != peer)
        {
            NoteWhatItMissed(player, old);
            (old.State, old.Broken) = (null, true);
        }
        (player.Peer, player.InGame, player.Ready, player.HasQuit) = (peer, false, false, false);
        peer.State = player;
        Log.Write("game", $"{player.Setup.Name} joined as client {player.ClientId}");
        TellConnected(player, player.ClientId, player.Setup.PlayerId);
        TellConnected(player, Herald, HeraldNumber);
        // The loading screen shows as connected whoever the client has such an answer about.
        foreach (var other in _players.Where(p => p != player && (p.Setup.Bot is not null || p.Peer is not null)))
        {
            TellConnected(player, other.ClientId, other.Setup.PlayerId);
            if (!other.InGame) TellConnected(other, player.ClientId, player.Setup.PlayerId);
        }

        void TellConnected(Player to, int client, long account)
        {
            if (to.Peer is not { } line) return;
            var answer = raw[..24];
            BinaryPrimitives.WriteInt32LittleEndian(answer.AsSpan(4), client);
            BinaryPrimitives.WriteInt64LittleEndian(answer.AsSpan(8), account);
            // The client deciphers the whole answer, the check included.
            BinaryPrimitives.WriteInt64LittleEndian(answer.AsSpan(16), account);
            if (client == to.ClientId) raw.AsSpan(16, 8).CopyTo(answer.AsSpan(16));
            line.Send(0, to.Encrypt(answer));
        }
    }

    private void Receive(EnetServer.Peer peer, byte channel, byte[] raw)
    {
        if (channel == (byte)Channel.Default) { CheckKey(peer, raw); return; }
        if (peer.State is not Player player || raw.Length < 8) return;
        var data = player.Decrypt(raw);
        if ((Channel)channel == Channel.Roster) { SendRoster(player); return; }
        if ((Channel)channel == Channel.Chat) { Hear(player, data); return; }
        // Every field below is read only when the packet is long enough for it.
        switch ((PacketId)data[0])
        {
            case PacketId.QueryStatusReq:
                Send(player, new Packet(PacketId.QueryStatusAns).U8(1));
                break;
            case PacketId.SynchVersionC2S when data.Length >= 272:
                Log.Write("game", $"{player.Setup.Name}: {Encoding.ASCII.GetString(data, 16, 64).Split('\0')[0]}");
                var info = new Packet(PacketId.SynchVersionS2C).U8(1).I32(_mapId);
                foreach (var p in _players) info.I64(p.Setup.PlayerId).I16(30).I32(p.Setup.Spell1).I32(p.Setup.Spell2);
                for (var i = _players.Length; i < MaxPlayers; i++) info.I64(-1).I16(0).I32(0).I32(0);
                Send(player, info.Bytes(data.AsSpan(16, 256)));
                break;
            case PacketId.PingLoadInfoC2S when data.Length >= 33:
                // It tells its progress at every picture. To all ten players that made 80 KB a second for each of them.
                if (Environment.TickCount64 < player.NextProgress) break;
                player.NextProgress = Environment.TickCount64 + 200;
                // The client leaves its numbers empty: client, player, share loaded, seconds left, count, latency, then what it loads.
                var told = data.AsSpan(20, Math.Min(77, data.Length - 20));
                var progress = new Packet(PacketId.PingLoadInfoS2C).U32((uint)player.ClientId).I64(player.Setup.PlayerId).Bytes(told);
                foreach (var p in _players) Send(p, progress, reliable: false);
                // Bots are always ready, so once in a while is enough.
                if (Environment.TickCount64 < player.NextBotProgress) break;
                player.NextBotProgress = Environment.TickCount64 + 1000;
                foreach (var bot in _players.Where(p => p.Setup.Bot is not null))
                    Send(player, new Packet(PacketId.PingLoadInfoS2C).U32((uint)bot.ClientId).I64(bot.Setup.PlayerId).F32(100).F32(0).I16(0).I16(0).Text("", 69), reliable: false);
                break;
            case PacketId.CharSelected:
                Log.Write("game", $"{player.Setup.Name} loaded the map");
                SendObjects(player);
                break;
            case PacketId.ClientReady:
                player.Ready = true;
                if (_firstReady == 0) _firstReady = Environment.TickCount64;
                if (Started) Enter(player);
                break;
            case PacketId.IssueOrderReq when data.Length >= 25 && player.InGame:
                IsActive(player);
                Obey(player.Hero, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)), (Order)data[8], new(BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(9)), BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(17))),
                    _world.Find(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(21))));
                break;
            case PacketId.CastSpellReq when data.Length >= 37 && player.InGame:
                IsActive(player);
                AskForSpell(player.Hero, data);
                break;
            case PacketId.UpgradeSpellReq when data.Length >= 9 && player.InGame:
                _spells.Upgrade(player.Hero, data[8]);
                break;
            case PacketId.MapPingC2S when data.Length >= 24 && player.InGame:
                Ping(player, data);
                break;
            case PacketId.PlayEmoteC2S when data.Length >= 12 && player.InGame:
                Gesture(player, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)));
                break;
            case PacketId.SynchSimTimeC2S when data.Length >= 20:
                var clientTime = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(16));
                // The client takes a tenth of the round trip and eight tenths of what it had, which comes to half a round trip: it adds that to every clock we send.
                var serverTime = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(12));
                var roundTrip = player.InGame && serverTime > 0 && serverTime == player.ClockTold ? Math.Clamp((float)_clock.Elapsed.TotalSeconds - serverTime, 0, 1) : 0;
                Send(player, new Packet(PacketId.SyncSimTimeFinalS2C).F32(clientTime).F32(roundTrip).F32(0), channel: Channel.Clock);
                break;
            case PacketId.SendCamera when data.Length > 36:
                Send(player, new Packet(PacketId.SendCameraAck).U8(data[36]), reliable: false);
                break;
            case PacketId.WaypointAcc or PacketId.OnReplicationAcc or PacketId.LockCamera or PacketId.SendSelectedObjId or PacketId.ClientFinished: // the last one: its answer to EndGame
                break;
            case PacketId.ReconnectC2S when data.Length >= 9:
                // The byte tells a client that starts from nothing. The others still show the game they lost.
                if (data[8] == 0 && player.HasPlayed && !player.InGame) { player.Ready = true; Enter(player, resumes: true); }
                break;
            case PacketId.Exit:
                // "End Game" in the menu of the client: it closes a few seconds later.
                player.HasQuit = true;
                Left(peer);
                peer.State = null;
                break;
            case PacketId.BuyItemReq or PacketId.RemoveItemReq or PacketId.SwapItemReq when player.InGame:
                IsActive(player);
                _shop.Receive(player.Hero, data);
                break;
            default:
                Log.Write("game", $"{player.Setup.Name}: channel {channel} packet {(PacketId)data[0]}: {Convert.ToHexString(data.AsSpan(0, Math.Min(64, data.Length)))}");
                break;
        }
    }

    private void Send(Player player, Packet packet, bool reliable = true, Channel channel = Channel.Broadcast) =>
        player.Peer?.Send((byte)channel, player.Encrypt(packet.ToArray()), reliable);

    private void Tell(Packet packet)
    {
        Remember(packet.ToArray());
        foreach (var player in _players) if (player.InGame) Send(player, packet);
    }
    private void Tell(Team team, Packet packet) { foreach (var player in _players) if (player.InGame && player.Team == team) Send(player, packet); }
    /// <summary>A helper that starts to move or to cast must be shown, or the client leaves out what it does: the shells of Cannon Barrage would fall without a sound.</summary>
    private void Reveal(Unit unit)
    {
        if (!unit.LetsThrough) return;
        unit.HasActed = true;
        foreach (var player in _players) if (player.InGame && unit.IsSeenBy(player.Team)) ShowUnit(player, unit);
    }

    private void TellViewers(Unit unit, Packet packet) { foreach (var player in _players) if (player.InGame && unit.IsSeenBy(player.Team)) Send(player, packet); }

    /// <summary>The loading screen: who plays in which team, then the name and champion of each player.</summary>
    private void SendRoster(Player to)
    {
        var teams = new Packet().U8(103).Zero(3).U32(5).U32(5).Zero(4);
        foreach (var team in SummonersRift.PlayerTeams)
        {
            var members = _players.Where(p => p.Team == team).ToArray();
            for (var i = 0; i < 24; i++) teams.I64(i < members.Length ? members[i].Setup.PlayerId : 0);
        }
        teams.I32(_players.Count(p => p.Team == Team.Order)).I32(_players.Count(p => p.Team == Team.Chaos));
        Send(to, teams, channel: Channel.Roster);
        SendName(to, HeraldNumber, HeraldName);
        foreach (var (id, name, champion) in _players.Select(p => (p.Setup.PlayerId, p.Setup.Name, p.Setup.Champion)))
        {
            SendName(to, id, name);
            Send(to, new Packet().U8(101).Zero(7).I64(id).I32(0).I32(champion.Length + 1).Text(champion, 128), channel: Channel.Roster);
        }
    }

    private void SendName(Player to, long id, string name) =>
        Send(to, new Packet().U8(102).Zero(7).I64(id).I32(0).I32(name.Length + 1).Text(name, 128), channel: Channel.Roster);

    /// <summary>The champions and turrets, created before the client enters the game.</summary>
    private void SendObjects(Player to)
    {
        Send(to, new Packet(PacketId.StartSpawn));
        foreach (var p in _players)
            Send(to, new Packet(PacketId.CreateHero).U32(p.Hero.Id).U32((uint)p.ClientId).U8(ServerNode).U8((int)(p.Setup.Bot ?? 0)).U8(p.Team == Team.Order ? 1 : 0).U8(p.Setup.Bot is null ? 0 : 1).I32(0)
                .Text(p.Setup.Name, 40).Text(p.Setup.Champion, 40));
        foreach (var (turret, unit) in _world.Turrets)
            if (!unit.IsDead) Send(to, new Packet(PacketId.CreateTurret).U32(unit.Id).U8(ServerNode).Text(turret.Name + "_A", 64));
        // The client draws the two icons once, when it builds its panel: it must know the spells before the game starts.
        foreach (var p in _players) Send(to, _spells.SummonerPacket(p.Hero));
        Send(to, new Packet(PacketId.EndSpawn));
    }

    public void Siege(float start) => _world.Siege(start);
    public void Brawl() => _world.Brawl();
    public void VisitCamp(int number) => _world.VisitCamp(number);

    /// <summary>Lets a player into the running game, and tells everything that is already there.</summary>
    private void Enter(Player player, bool resumes = false)
    {
        if (!resumes)
        {
            Log.Write("game", $"{player.Setup.Name} is in the game");
            // The client counts the game time from the clock value it has when the game starts. It must see 0 first, also in a game that already runs.
            SendClock(player, 0);
            if (player.HasPlayed) foreach (var packet in _counted) if (!_deaths.Any(d => d.Key.IsDead && d.Value.Counted == packet)) Send(player, packet);
            Send(player, new Packet(PacketId.StartGame));
        }
        player.InGame = true;
        if (player.HasPlayed && player.Hero.IsAway) Tell(new Packet(PacketId.OnEvent, player.Hero.Id).U8(EventOnReconnect));
        player.HasPlayed = true;
        player.Hero.IsAway = false;
        (player.ActiveAt, player.Warnings) = (_world.Time, 0);
        player.NextClock = _world.Time + FirstClock;
        if (resumes) Resume(player); else TellWorld(player, resumes: false);
    }

    private void TellWorld(Player player, bool resumes)
    {
        foreach (var unit in _world.Units)
        {
            if (unit.IsDead)
            {
                if (unit.Kind == UnitKind.Hero)
                {
                    // Afterwards only what changes is told: without this the champion comes back with the maximum health of level 1.
                    if (StatsOf(unit, owner: false, everything: true) is { } values) Send(player, values);
                    if (unit == player.Hero && StatsOf(unit, owner: true, everything: true) is { } own) Send(player, own);
                    // The client counts this one: not when it has seen it already.
                    if (_deaths.TryGetValue(unit, out var death) && (!resumes || death.Time >= player.HeardAt)) Send(player, Death(unit, death.Killer, unit.BackAt - _world.Time));
                }
                if (unit.Kind == UnitKind.Inhibitor) Send(player, InhibitorState(unit, false, unit.BackAt - _world.Time));
                continue;
            }
            if (unit.Kind is UnitKind.Minion or UnitKind.Monster) Send(player, Birth(unit));
            if (unit.IsSeenBy(player.Team)) ShowUnit(player, unit, afresh: true);
        }
        _spells.Introduce(player.Hero, packet => Send(player, packet));
        foreach (var packet in _shop.Everything()) Send(player, packet);
    }

    /// <summary>A step that takes this long is felt by the players: units stop, then jump.</summary>
    private const double SlowStep = 100;
    private float _nextSlowNote;

    private void Tick()
    {
        var (began, cleared, worked, from) = (Stopwatch.GetTimestamp(), GC.GetTotalPauseDuration(), Environment.CpuUsage.TotalTime, _world.Time);
        TickOnce();
        if (Stopwatch.GetElapsedTime(began).TotalMilliseconds is > SlowStep and var took && _world.Time >= _nextSlowNote)
        {
            _nextSlowNote = _world.Time + 5;
            // Where the time went: little work of this program in a long step means that the machine was busy with something else.
            var (memory, work) = ((GC.GetTotalPauseDuration() - cleared).TotalMilliseconds, (Environment.CpuUsage.TotalTime - worked).TotalMilliseconds);
            Log.Write("game", $"slow: {took:0} ms for one step at {_world.Time:0} s, {_world.Units.Count} units, {(_world.Time - from) * 1000:0} ms of the game played, {memory:0} ms to clear memory, {work:0} ms of work by the whole server");
        }
    }

    private void TickOnce()
    {
        if (!Started)
        {
            if (_firstReady == 0 || !_players.All(p => p.Ready) && Environment.TickCount64 - _firstReady < WaitForPlayers * 1000) return;
            Log.Write("game", "the game starts");
            _clock.Start();
            foreach (var player in _players) if (player.Ready && player.Setup.Bot is null) Enter(player);
        }
        var now = (float)_clock.Elapsed.TotalSeconds;
        while (_world.Time < now && !_world.Ended) { _world.Update(); _bots.Update(); }
        EndRepetitions();
        TellAims();
        CorrectPlaces();
        WatchForAway();
        _shop.Update(_world.Time);
        if (now >= _nextStats) { _nextStats = now + StatsPeriod; SendStats(); }
        foreach (var player in _players)
        {
            if (!player.InGame || now < player.NextClock) continue;
            player.NextClock = now + ClockPeriod;
            SendClock(player, now);
        }
    }

    /// <summary>
    /// The client sets its clock to this when it arrives. A repeat would come late and set the clock back, so a lost one is left out: the next follows soon.
    /// Only the first, from which the client counts the time of the game, must arrive.
    /// </summary>
    private void SendClock(Player player, float time)
    {
        player.ClockTold = time;
        Send(player, new Packet(PacketId.SynchSimTimeS2C).F32(time), reliable: time == 0, channel: Channel.Clock);
    }

    // Orders

    private void Obey(Unit hero, uint asked, Order order, Vector2 position, Unit? target)
    {
        if (asked != hero.Id)
        {
            // The client repeats every order of the champion to its pet, and has orders of its own for it.
            if (_world.Find(asked) is not { Summoning: { IsPet: true } how } pet || how.Master != hero) return;
            if (order is Order.PetAttack or Order.AttackTo && target is not null) _world.OrderPet(pet, target, null);
            else if (order == Order.PetMove) _world.OrderPet(pet, null, position);
            else if (order == Order.PetReturn) _world.OrderPet(pet, null, null);
            return;
        }
        if (order == Order.AttackTo && target is not null) _world.AttackWithHero(hero, target);
        else if (order is Order.MoveTo or Order.AttackTo or Order.AttackMove) _world.MoveHero(hero, position, attacks: order == Order.AttackMove);
        else _world.StopHero(hero, holds: order == Order.Hold);
    }

    // Values of the units

    private void SendStats()
    {
        foreach (var unit in _world.Units)
        {
            if (unit.Stats.HasChanges(owner: false) && StatsOf(unit, owner: false, everything: false) is { } values) TellViewers(unit, values);
            if (unit.Stats.HasChanges(owner: true) && _players.FirstOrDefault(p => p.Hero == unit) is { InGame: true } player && StatsOf(unit, owner: true, everything: false) is { } own) Send(player, own);
            unit.Stats.MarkSent();
        }
    }

    private Packet? StatsOf(Unit unit, bool owner, bool everything)
    {
        if (unit.IsServerOnly) return null;
        var packet = new Packet(PacketId.OnReplication).U32(++_statsId).U8(1);
        return unit.Stats.Write(packet, unit.Id, owner, everything) ? packet : null;
    }

    private void ShowUnit(Player player, Unit unit, bool afresh = false)
    {
        // Inhibitors and nexuses are part of the map: the client already has them.
        if (unit.Kind is not UnitKind.Inhibitor and not UnitKind.Nexus && !unit.LetsThrough)
        {
            Send(player, unit.WritePath(new Packet(PacketId.OnEnterVisiblity, unit.Id).U8(unit.ThrowSpeed > 0 ? 1 : 2).I32(++_pathId)));
            Send(player, new Packet(PacketId.OnEnterLocalVisiblity, unit.Id));
        }
        if (unit.LetsThrough) Send(player, new Packet(PacketId.OnLeaveVisiblity, unit.Id));
        if (StatsOf(unit, owner: false, everything: true) is { } values) Send(player, values);
        if (unit == player.Hero && StatsOf(unit, owner: true, everything: true) is { } own) Send(player, own);
        if (_aims.TryGetValue(unit, out var aim)) foreach (var packet in Aim(unit, aim)) Send(player, packet);
        _spells.ShowLasting(unit, player.Hero, afresh, packet => Send(player, packet));
    }

    // What happens in the world

    private Packet Birth(Unit minion)
    {
        if (minion.Monster is { } monster)
            return new Packet(PacketId.CreateNeutral).U32(minion.Id).U8(ServerNode).F32(minion.Position.X).F32(monster.Height).F32(minion.Position.Y)
                .F32(monster.Camp.Center.X).F32(monster.Camp.Center.Y).F32(monster.Camp.Center.Z).Text(minion.Character, 64).Text(minion.Character, 64).Text(monster.Name, 64)
                .I32((int)Team.Neutral).I32(0).I32(monster.HealthBonus).I32(0).I32(monster.Camp.Number);
        if (minion.Birth is not { } birth) return SummonPacket(minion);
        return new Packet(PacketId.BarrackSpawnUnit, birth.Barracks).U32(minion.Id).U8(ServerNode).U8(birth.Wave).U8((int)birth.Kind).I16(birth.DamageBonus).I16(birth.HealthBonus);
    }

    void IWorldEvents.MinionSpawned(Unit minion) => Tell(Birth(minion));

    void IWorldEvents.Seen(Unit unit, Team viewer) { foreach (var player in _players) if (player.InGame && player.Team == viewer) ShowUnit(player, unit); }

    void IWorldEvents.Lost(Unit unit, Team viewer)
    {
        _spells.HideLasting(unit, packet => Tell(viewer, packet));
        if (unit.LetsThrough) return;
        Tell(viewer, new Packet(PacketId.OnLeaveLocalVisiblity, unit.Id));
        Tell(viewer, new Packet(PacketId.OnLeaveVisiblity, unit.Id));
    }

    /// <summary>Where a client has a unit that nothing got in the way of since it was last told the path, and when it was told.</summary>
    private sealed class Walk(Unit unit, float now)
    {
        public Vector2 Position { get; private set; } = unit.Position;
        public float ToldAt { get; } = now;
        private readonly Queue<Vector2> _path = new(unit.Path);

        public void Advance(float step)
        {
            while (step > 0 && _path.TryPeek(out var next))
            {
                var distance = Vector2.Distance(Position, next);
                if (distance > step) { Position += (next - Position) * (step / distance); return; }
                step -= distance;
                Position = _path.Dequeue();
            }
        }
    }

    /// <summary>
    /// Client and server push units past each other by the same rules, each on its own, and do not always agree: one that is held up here walks on there, or stays
    /// behind a building there and walks on here. Each path puts it back in its place (Actor_Common::ClientFollowServerPath), so the path is told again when the
    /// unit is far from where it should be by now, and now and then on a long way. When the server of 2009 did this is not known: both numbers are ours.
    /// </summary>
    private const float FarOff = 100, ToldAgainFar = .5f, ToldAgain = 2.5f;
    private readonly Dictionary<Unit, Walk> _walks = [];
    private float _walkedAt;

    private void CorrectPlaces()
    {
        var seconds = _world.Time - _walkedAt;
        _walkedAt = _world.Time;
        foreach (var (unit, walk) in _walks.ToArray())
        {
            if (unit.IsDead || unit.Path.Count == 0 || unit.ThrowSpeed > 0) { _walks.Remove(unit); continue; }
            walk.Advance(unit.Speed * seconds);
            var age = _world.Time - walk.ToldAt;
            if (age >= ToldAgain || age >= ToldAgainFar && Vector2.Distance(walk.Position, unit.Position) > FarOff) ((IWorldEvents)this).Moved(unit);
        }
    }

    void IWorldEvents.Moved(Unit unit)
    {
        Reveal(unit);
        if (unit.Path.Count > 0 && unit.ThrowSpeed <= 0) _walks[unit] = new(unit, _world.Time); else _walks.Remove(unit);
        if (unit.ThrowSpeed > 0) _thrown.Add(unit); else _thrown.Remove(unit);
        if (unit.Path.Count > 0) EndAttack(unit);
        TellViewers(unit, unit.WritePath(new Packet(unit.ThrowSpeed > 0 ? PacketId.WaypointGroupWithSpeed : PacketId.WaypointGroup).I32(++_pathId).I16(1)));
    }

    /// <summary>
    /// The client repeats the attack of a minion or a monster by itself (obj_AI_Minion::UpdatePimpl), and every attack stops the way it walks: without this
    /// it stays and strikes the air for seconds after we sent it on. Here and before its own next attack is due, it is told that the attack is over.
    /// A champion repeats nothing, but there too the gesture goes on while it walks when its blow has not left yet in the client.
    /// </summary>
    private void EndAttack(Unit unit)
    {
        // A blow that has left for us leaves in the client too, even if it is a moment late there.
        if (_attacking.Remove(unit)) Tell(new Packet(PacketId.InstantStopAttack, unit.Id).U8(ForcedStop | BlowLeaves));
    }

    /// <summary>
    /// Nothing else tells the client that an attack was broken off: it would play the gesture to its end, on a champion that walks already, and let a blow leave
    /// that we do not count.
    /// </summary>
    void IWorldEvents.BlowDropped(Unit unit)
    {
        if (_attacking.Remove(unit) && !unit.IsDead) Tell(new Packet(PacketId.InstantStopAttack, unit.Id).U8(ForcedStop));
    }

    /// <summary>
    /// The unit each turret, minion and monster goes for, as last told. The client draws the beam from a turret to its target (BeamParticle of its file), and
    /// in the highest quality of effects an orange outline (AggroColor in Game.cfg) around a unit that goes for its own champion.
    /// </summary>
    private readonly Dictionary<Unit, uint> _aims = [];

    private Packet[] Aim(Unit unit, uint target)
    {
        var atHero = new Packet(PacketId.HeroAim, unit.Id).U32(_world.Find(target)?.Kind == UnitKind.Hero ? target : 0);
        return unit.Kind == UnitKind.Turret ? [new Packet(PacketId.TurretAim, unit.Id).U32(target), atHero] : [atHero];
    }

    private void TellAims()
    {
        foreach (var unit in _world.Units)
        {
            if (unit.Kind is not (UnitKind.Minion or UnitKind.Monster or UnitKind.Turret)) continue;
            if (unit.IsDead) continue;
            var target = unit.Target is { IsDead: false } aim ? aim.Id : 0;
            if (_aims.GetValueOrDefault(unit) == target) continue;
            _aims[unit] = target;
            foreach (var packet in Aim(unit, target)) TellViewers(unit, packet);
        }
    }

    private void EndRepetitions()
    {
        foreach (var (unit, end) in _attacking.ToArray())
        {
            if (_world.Time < end && !unit.IsDead) continue;
            _attacking.Remove(unit);
            if (unit.IsDead || unit.Kind == UnitKind.Hero) continue; // a champion does not repeat its attack by itself
            Tell(new Packet(PacketId.InstantStopAttack, unit.Id).U8(KeepGesture)); // to all: somebody may have lost sight of it since
        }
    }

    /// <summary>
    /// Who was thrown and got no way since. The client keeps the arc of the throw until it gets one, and divides by the speed, now zero, once the unit is elsewhere
    /// (obj_AI_Base::HandleParabolicMovement): who recalled where Baron had thrown it had no place at all on the screen, until it walked again.
    /// </summary>
    private readonly HashSet<Unit> _thrown = [];

    // After a way of a single point the client lets the unit slide there. Only its Pause packet puts it down at once.
    void IWorldEvents.Placed(Unit unit)
    {
        if (_thrown.Contains(unit)) ((IWorldEvents)this).Moved(unit);
        var way = _spells.Of(unit).Facing;
        TellViewers(unit, new Packet(PacketId.Pause, unit.Id).F32(unit.Position.X).F32(_world.HeightAt(unit.Position)).F32(unit.Position.Y).F32(way.X).F32(0).F32(way.Y).I32(++_pathId));
    }

    // The client makes the missile itself and gives it the number we reserve here.
    void IWorldEvents.Attacked(Unit unit, Unit target)
    {
        TellViewers(unit, _spells.AttackPacket(unit) ?? new Packet(PacketId.BasicAttack, unit.Id).U32(target.Id).F32(0).U32(_world.NewId()).U8(0));
        if (unit.Kind is UnitKind.Minion or UnitKind.Monster) _attacking[unit] = Math.Max(unit.HitAt, unit.NextAttack - RepetitionMargin);
        else if (unit.Kind == UnitKind.Hero) _attacking[unit] = unit.NextAttack;
    }

    // 0x80 asks the client for the sound of a weapon on armor, "CombatSounds/<attacker><material>", which only units that strike at arm's length have
    // (AttackableUnit::OnNetworkPacket). It is for the blow of an attack: with it, each second of a burn or a poison sounded like one more blow.
    void IWorldEvents.Damaged(Unit source, Unit target, float damage, HitResult result, bool isAttack) =>
        TellViewers(target, new Packet(PacketId.UnitApplyDamage, target.Id).U8((isAttack ? 0x80 : 0) | (int)result).U32(target.Id).U32(source.Id).F32(damage));

    private static Packet Death(Unit unit, Unit killer, float seconds) =>
        new Packet(PacketId.NpcDie, unit.Id).U32(killer.Id).U8(0).U8(0).F32(seconds);

    void IWorldEvents.Died(Unit unit, Unit killer, float seconds)
    {
        _aims.Remove(unit);
        // The client counts and announces a death packet by itself. Inhibitors and nexuses have one of their own, for the explosion and the sound; that of a nexus announces nothing.
        if (unit.Kind is UnitKind.Inhibitor or UnitKind.Nexus)
        {
            Tell(new Packet(PacketId.BuildingDie, unit.Id).U32(killer.Id));
            if (unit.Kind == UnitKind.Nexus) Tell(new Packet(PacketId.OnEvent, unit.Id).U8(EventOnDie).U32(killer.Id).F32(0));
            if (unit.Kind == UnitKind.Inhibitor && killer.Kind == UnitKind.Hero) _counted.Add(new Packet(PacketId.OnEvent, killer.Id).U8(EventOnInhibitorKill).U32(unit.Id));
        }
        else
        {
            Tell(Death(unit, killer, seconds));
            if (unit.Kind == UnitKind.Hero)
            {
                // The same without the body: counts the death and the kill.
                _counted.Add(new Packet(PacketId.OnEvent, unit.Id).U8(EventOnDie).U32(killer.Id).F32(0));
                _deaths[unit] = (_world.Time, killer, _counted[^1]);
            }
            else if (unit.Kind == UnitKind.Turret && _spells.Of(killer).Master is { Kind: UnitKind.Hero } breaker) _counted.Add(new Packet(PacketId.OnEvent, breaker.Id).U8(EventOnTurretKill).U32(unit.Id));
        }
        // Except for minions: it counts only those that carry a mark, which nothing in the client ever sets. Their kills are told to the killer.
        if (unit.Kind is UnitKind.Minion or UnitKind.Monster && _spells.Of(killer).Master is { Kind: UnitKind.Hero } hero && hero.Team != unit.Team)
            Count(new Packet(PacketId.OnEvent, hero.Id).U8(unit.Kind == UnitKind.Minion ? EventOnMinionKill : EventOnNeutralMinionKill).U32(unit.Id));
        // "Epic Monster Kills" in the texts of the menu. The tooltip of Baron Nashor says "Epic Monster", that of the dragon only "Monster".
        if (unit.Character == "Worm" && _spells.Of(killer).Master is { Kind: UnitKind.Hero } slayer) Count(new Packet(PacketId.OnEvent, slayer.Id).U8(EventOnSuperMonsterKill).U32(unit.Id));
        // The client counts the assists with this event alone (ParamsAssist: victim, time, damage of both kinds, share, gold of the kill).
        if (unit.Kind != UnitKind.Hero || killer.Kind != UnitKind.Hero || killer.Team == unit.Team) return;
        // From double to penta kill, then "unreal": the client leaves these to the server, unlike first blood, sprees and aces.
        if (_spells.KillsInARow(killer) is > 1 and var kills) Tell(new Packet(PacketId.OnEvent, killer.Id).U8(Math.Min(EventOnDoubleKill + kills - 2, EventOnUnrealKill)).U32(unit.Id));
        var assists = _spells.AssistsOn(unit);
        foreach (var (champion, physical, magical) in assists)
            Count(new Packet(PacketId.OnEvent, champion.Id).U8(EventOnDeathAssist).U32(unit.Id).F32(_world.Time).F32(physical).F32(magical)
                .F32(_spells.AssistShare(unit, champion)).F32(_spells.GoldFor(unit)));
    }

    private void Count(Packet packet) { _counted.Add(packet); Tell(packet); }

    void IWorldEvents.Revived(Unit unit)
    {
        Tell(new Packet(PacketId.HeroReincarnate, unit.Id));
        // The client puts values such as armor back to those of the character's file. They did not change for us, so they are told again.
        if (StatsOf(unit, owner: false, everything: true) is { } values) TellViewers(unit, values);
        if (_players.FirstOrDefault(p => p.Hero == unit) is { InGame: true } player && StatsOf(unit, owner: true, everything: true) is { } own) Send(player, own);
        TellViewers(unit, unit.WritePath(new Packet(PacketId.WaypointGroup).I32(++_pathId).I16(1)));
    }

    void IWorldEvents.InhibitorChanged(Unit inhibitor, bool standing, float seconds) =>
        Tell(InhibitorState(inhibitor, standing, seconds));

    private static Packet InhibitorState(Unit inhibitor, bool standing, float seconds) =>
        new Packet(PacketId.DampenerSwitchStates, inhibitor.Id).I32(standing ? 1 : 0).I32((int)seconds);

    void IWorldEvents.GameEnded(Team winner)
    {
        Log.Write("game", $"the game is over, {winner} wins");
        _endedAt = _world.Time;
        foreach (var player in _players) player.LeftBeforeTheEnd = player.Setup.Bot is null && player.Peer is null;
        Winner = winner;
        Tell(new Packet(PacketId.EndGame).U8(winner == Team.Order ? 1 : 0));
    }
}
