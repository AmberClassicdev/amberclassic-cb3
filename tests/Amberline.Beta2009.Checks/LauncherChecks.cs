using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using Amberline.Beta2009;

/// <summary>The part that starts the game client, with a script in its place that notes each start and waits.</summary>
internal static class LauncherChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        if (OperatingSystem.IsWindows()) { Console.WriteLine("  the launcher is checked with a shell script: not on Windows"); return; }
        var folder = Directory.CreateTempSubdirectory("launcher").FullName;
        try { Run(folder, check).GetAwaiter().GetResult(); }
        finally { Directory.Delete(folder, true); }
    }

    [UnsupportedOSPlatform("windows")]
    private static async Task Run(string folder, Action<string, bool, string> check)
    {
        string exe = Path.Combine(folder, "game"), starts = Path.Combine(folder, "starts"), stop = Path.Combine(folder, "stop");
        File.WriteAllText(exe, $"#!/bin/sh\necho start >> '{starts}'\nwhile [ ! -e '{stop}' ]; do sleep 0.05; done\nexit 7\n");
        File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        int Starts() => File.Exists(starts) ? File.ReadAllLines(starts).Length : 0;

        var ports = LocalPort();
        var maestro = new Maestro(Options.Parse([$"--maestro-port={ports.Lobby}", $"--game-maestro-port={ports.Game}", $"--game={exe}"]));
        var (closed, code) = (0, 0);
        maestro.GameClosed = (_, _, end) => { Interlocked.Increment(ref closed); code = end.ExitCode; return Task.FromResult(false); };
        maestro.Start();
        using TcpClient first = new("127.0.0.1", ports.Lobby), second = new("127.0.0.1", ports.Lobby);

        // The same start said twice on one connection and once more on another.
        var game = Message("127.0.0.1 5119 key 1");
        first.GetStream().Write([.. game, .. game]);
        second.GetStream().Write(game);
        await Until(() => Starts() > 0);
        await Task.Delay(500);
        check("launcher: a game asked for several times at once is started once", Starts() == 1, $"{Starts()} started");

        File.WriteAllText(stop, "");
        await maestro.WaitForGameAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(300);
        check("launcher: its end is told once, with its exit code", closed == 1 && code == 7, $"told {closed} times, exit code {code}");

        File.Delete(stop);
        var before = Starts();
        first.GetStream().Write(game);
        await Until(() => Starts() > before);
        check("launcher: a game whose client has closed can be started again at once", Starts() == before + 1, $"{Starts() - before} started");
        first.GetStream().Write(Message("127.0.0.1 5119 key 2"));
        await Until(() => Starts() > before + 1);
        check("launcher: another game is started", Starts() == before + 2, $"{Starts() - before} started");
        File.WriteAllText(stop, "");
        await maestro.WaitForGameAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(300);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++) await Task.Delay(50);
    }

    private static byte[] Message(string arguments)
    {
        var payload = Encoding.UTF8.GetBytes(arguments);
        var message = new byte[16 + payload.Length];
        foreach (var (at, value) in new[] { (0, 16), (4, 1), (8, 0), (12, payload.Length) }) BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(at), value);
        payload.CopyTo(message, 16);
        return message;
    }

    private static (int Lobby, int Game) LocalPort()
    {
        using TcpListener one = new(IPAddress.Loopback, 0), two = new(IPAddress.Loopback, 0);
        one.Start();
        two.Start();
        return (((IPEndPoint)one.LocalEndpoint).Port, ((IPEndPoint)two.LocalEndpoint).Port);
    }
}
