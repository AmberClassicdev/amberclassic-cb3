using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>
/// Stands in for the 2009 launcher: the lobby client connects to it on port 8393, sends a heartbeat every 5 seconds and asks it to start
/// the game. Messages are four little-endian ints (header size 16, version 1, type, payload size) and the payload.
/// </summary>
internal sealed class Maestro(Options options)
{
    private enum Kind { CreateGame = 0, GameStopped = 1, GameCrashed = 2, Close = 3, Heartbeat = 4, Reply = 5 }

    /// <summary>A client that crashes this soon after its start would only do it again.</summary>
    private static readonly TimeSpan ShortestGame = TimeSpan.FromSeconds(20);
    private const int MostReturns = 5;
    /// <summary>The same game asked for again this soon is one start said twice, not a player who wants a stuck client replaced.</summary>
    private static readonly TimeSpan SaidTwice = TimeSpan.FromSeconds(10);

    private readonly Lock _starting = new();
    private (string Arguments, long At) _asked;

    private volatile Process? running;
    private volatile NetworkStream? lobbyClient;
    private volatile TaskCompletionSource playing = Done();

    private static TaskCompletionSource Done() { var done = new TaskCompletionSource(); done.SetResult(); return done; }

    /// <summary>
    /// Called when the game client closes, with the arguments the lobby client had given for it, whether it can be started again, and how it ended.
    /// True to do so: the game goes on and the player did not leave it.
    /// </summary>
    public Func<string, bool, Link.GameEnd, Task<bool>>? GameClosed { get; set; }

    /// <summary>The arguments of the game that is played, or null once it is over: what a launcher needs to come back after this computer stopped.</summary>
    public Action<string?>? NowPlaying { get; set; }

    /// <summary>Called when a game is about to start, for what its files must have by then. Must not throw.</summary>
    public Action? BeforeGame { get; set; }

    /// <summary>Waits until no game client is left.</summary>
    public Task WaitForGameAsync() => playing.Task;

    /// <summary>Goes back to a game that an earlier launcher had started.</summary>
    public void ComeBack(string arguments) => StartGame(arguments, 0);

    public void Start()
    {
        // Both ports are taken here, so that a port in use stops the server with a message.
        TcpListener lobby = new(IPAddress.Loopback, options.MaestroPort), game = new(IPAddress.Loopback, options.GameMaestroPort);
        lobby.Start();
        game.Start();
        _ = Accept(lobby, isGame: false);
        _ = Accept(game, isGame: true);
    }

    private async Task Accept(TcpListener listener, bool isGame)
    {
        while (true) _ = Serve(await listener.AcceptTcpClientAsync(), isGame);
    }

    private async Task Serve(TcpClient client, bool isGame)
    {
        var who = isGame ? "game" : "lobby client";
        Log.Write("maestro", $"{who} connected");
        try
        {
            using var _ = client;
            var stream = client.GetStream();
            if (!isGame) lobbyClient = stream;
            var header = new byte[16];
            while (true)
            {
                await stream.ReadExactlyAsync(header);
                var kind = (Kind)BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8));
                var size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(12));
                if (size is < 0 or > 65536) throw new InvalidDataException("bad message size");
                var payload = new byte[size];
                await stream.ReadExactlyAsync(payload);
                if (kind != Kind.Heartbeat) Log.Write("maestro", $"{who}: {kind} {Encoding.UTF8.GetString(payload)}");
                if (kind == Kind.Heartbeat) await Send(stream, Kind.Heartbeat);
                else if (kind == Kind.CreateGame && !isGame) StartOnce(Encoding.UTF8.GetString(payload));
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException) { Log.Write("maestro", $"{who} disconnected"); }
    }

    /// <summary>
    /// The lobby client can ask twice for one start. A second game client closes the first one it finds (AcquireMutex, TerminatePreviousInstance),
    /// so of two that start together either may be the one that goes on, and the end of the other was taken for the player leaving: the game closed.
    /// </summary>
    private void StartOnce(string arguments)
    {
        lock (_starting)
        {
            var now = Environment.TickCount64;
            if (_asked.Arguments == arguments && now - _asked.At < SaidTwice.TotalMilliseconds && running is { HasExited: false })
            {
                Log.Write("maestro", "asked twice for the same game: started once");
                return;
            }
            _asked = (arguments, now);
            StartGame(arguments, 0);
        }
    }

    private void StartGame(string arguments, int returns)
    {
        if (options.GameExe is not { } exe || !File.Exists(exe))
        {
            Log.Write("maestro", $"game not started: {options.GameExe ?? "no --game"} not found. Arguments: {arguments}");
            return;
        }
        // The 2009 launcher's own command line: port, launcher name, air client, then the connection string. The client only reads
        // arguments that are in quotes, all of them, so ArgumentList (which quotes when needed) does not do.
        if (arguments.Contains('"')) { Log.Write("maestro", $"game not started, bad arguments: {arguments}"); return; }
        var start = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false };
        start.Arguments = $"\"{options.GameMaestroPort}\" \"LoLLauncher.exe\" \"\" \"{arguments}\"";
        BeforeGame?.Invoke();
        Process process;
        try { process = Process.Start(start)!; }
        catch (System.ComponentModel.Win32Exception error) { Log.Write("maestro", $"game not started: {error.Message}"); return; }
        running = process;
        if (returns == 0) playing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var (mine, began) = (playing, Environment.TickCount64);
        NowPlaying?.Invoke(arguments);
        process.Exited += async (_, _) =>
        {
            Log.Write("maestro", $"game closed, exit code {process.ExitCode}");
            if (running != process) { mine.TrySetResult(); return; } // another game has started since
            try
            {
                // The client closes with 0 when the player chose it: "End Game", or "No" when it offers to connect again.
                var lasted = TimeSpan.FromMilliseconds(Environment.TickCount64 - began);
                var again = process.ExitCode != 0 && returns < MostReturns && lasted > ShortestGame;
                if (GameClosed is { } tell && await tell(arguments, again, new(process.ExitCode, (int)lasted.TotalSeconds)))
                {
                    Log.Write("maestro", "the game goes on without the player: back into it");
                    StartGame(arguments, returns + 1);
                    return;
                }
                NowPlaying?.Invoke(null);
                await Task.Delay(500); // the lobby client must have the statistics before it hears that the game stopped
                if (lobbyClient is { } lobby) await Send(lobby, process.ExitCode == 0 ? Kind.GameStopped : Kind.GameCrashed);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
            finally { if (running == process) mine.TrySetResult(); }
        };
        Log.Write("maestro", $"game started: {arguments}");
        process.EnableRaisingEvents = true; // last: Exited is raised even if the game has already closed
    }

    private static async Task Send(NetworkStream stream, Kind kind)
    {
        var header = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(header, 16);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), (int)kind);
        await stream.WriteAsync(header);
    }
}
