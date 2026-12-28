using System.Net;

namespace Amberline.Beta2009;

/// <summary>A game that runs, as the lobby sees it.</summary>
internal interface IRunningGame
{
    int Port { get; }
    /// <summary>How many of its players are connected right now.</summary>
    int Connected { get; }
    /// <summary>The team whose enemies lost their nexus, once the game is over.</summary>
    Team? Winner { get; }
    /// <summary>How long it lasted, until its end or until now, on the clock the players see.</summary>
    float Seconds { get; }
    /// <summary>The level of this player's champion, and whether the player was away when the game ended.</summary>
    (int Level, bool Left) StateOf(long accountId);
    /// <summary>Whether this player closed the game; false for one who plays, or whose connection or computer failed.</summary>
    bool HasQuit(long accountId);
    /// <summary>The server put this player out for doing nothing. The client then closes as if the player had chosen it.</summary>
    bool WasPutOut(long accountId) => false;
    void Stop();
}

/// <summary>Runs the games of the lobby, one UDP port each.</summary>
internal sealed class GameHost(ClientData data, IPAddress address, int firstPort, int lastPort, float firstWave)
{
    /// <summary>Development: the buildings of one team fall by themselves from this time on. 0 for never.</summary>
    public int Siege { get; init; }

    /// <summary>Minutes without an order before a player is disconnected. 0 for never.</summary>
    public float MinutesAway { get; init; }

    /// <summary>See <see cref="World.ClosesInOnRunners"/>.</summary>
    public bool ClosesInOnRunners { get; init; } = true;

    private sealed class Running(GameServer server, int port, Action<Running> stopped) : IRunningGame
    {
        private int _stopped;
        public int Port => port;
        public int Connected => server.Connected;
        public Team? Winner => server.Winner;
        public float Seconds => server.Seconds;
        public (int Level, bool Left) StateOf(long accountId) => server.StateOf(accountId);
        public bool HasQuit(long accountId) => server.HasQuit(accountId);
        public bool WasPutOut(long accountId) => server.WasPutOut(accountId);
        public void Stop()
        {
            if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
            server.Stop();
            stopped(this);
        }
    }

    private readonly Dictionary<int, Running> _games = [];
    private readonly Lock _gate = new();

    /// <summary>Starts a game, or returns null when every port is taken.</summary>
    public IRunningGame? Start(int mapId, IReadOnlyList<GamePlayer> players)
    {
        lock (_gate)
        {
            for (var port = firstPort; port <= lastPort; port++)
            {
                if (_games.ContainsKey(port)) continue;
                var server = new GameServer(mapId, players, port, data, firstWave, address) { MinutesAway = MinutesAway, ClosesInOnRunners = ClosesInOnRunners };
                if (Siege > 0) server.Siege(Siege);
                try { server.Start(); }
                catch (System.Net.Sockets.SocketException error) { Log.Write("server", $"game port {port} cannot be used: {error.Message}"); continue; }
                return _games[port] = new Running(server, port, game => { lock (_gate) _games.Remove(game.Port); });
            }
            return null;
        }
    }

    public void StopAll()
    {
        Running[] all;
        lock (_gate) all = [.. _games.Values];
        foreach (var game in all) game.Stop();
    }
}
