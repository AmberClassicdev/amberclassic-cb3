using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Amberline.Beta2009;

/// <summary>
/// What a player's launcher says to the server. Everything goes through one encrypted port: the 2009 client itself only knows
/// connections in clear, so it talks to the launcher on its own computer, and the launcher to the server.
/// A connection starts with the version and the service it wants; the server answers with one byte.
/// </summary>
internal static class Link
{
    public const byte Version = 1, Accepted = 0, TooOld = 1, Busy = 2;
    public const byte LobbyService = (byte)'L', ChatService = (byte)'C', AccountService = (byte)'A', GameOverService = (byte)'G',
        AddressService = (byte)'N', // the host name of the server, or nothing when it has none
        LobbyWithChampionsService = (byte)'K'; // the lobby, for a launcher whose game has the unreleased champions
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    /// <summary>
    /// The longest silence on a connection that works. The chat of a player in a game may say nothing for an hour. A connection whose other end is gone
    /// is found much sooner, by the system itself: see <see cref="Watch"/>.
    /// </summary>
    public static readonly TimeSpan Idle = TimeSpan.FromHours(12);
    private const int MaxMessage = 2048;

    /// <summary>What a game over is answered when the launcher should start the game again, for the same player.</summary>
    public const string ComeBack = "revenir";

    /// <summary>Name is the login; Summoner what the others see, the login when it is empty.</summary>
    public sealed record AccountRequest(string Name, string Password, string? NewPassword, string? Code, string? Summoner = null);
    /// <summary>The game client closed. MayComeBack: the launcher can start it again. Ask: nothing closed, the launcher only asks whether the game goes on.</summary>
    public sealed record GameOver(int Player, string Key, bool MayComeBack = false, bool Ask = false, GameEnd? End = null);
    /// <summary>How the game client closed, for the log: its exit code and how long it had run. Launchers before this do not say it.</summary>
    public sealed record GameEnd(int ExitCode, int Seconds);
    public sealed record Answer(bool Ok, string Text);

    public static async Task Write<T>(Stream stream, T message, CancellationToken stop)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message);
        var whole = new byte[2 + body.Length];
        BinaryPrimitives.WriteUInt16BigEndian(whole, checked((ushort)body.Length));
        body.CopyTo(whole, 2);
        await stream.WriteAsync(whole, stop);
        await stream.FlushAsync(stop);
    }

    public static async Task<T> Read<T>(Stream stream, CancellationToken stop)
    {
        var size = new byte[2];
        await stream.ReadExactlyAsync(size, stop);
        var length = BinaryPrimitives.ReadUInt16BigEndian(size);
        if (length > MaxMessage) throw new InvalidDataException("message too long");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, stop);
        return JsonSerializer.Deserialize<T>(body) ?? throw new InvalidDataException("empty message");
    }

    /// <summary>Lets the system ask a silent other end whether it is still there: a computer that lost its network says no goodbye. It is given up after about a minute and a half.</summary>
    public static void Watch(Socket socket)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 6);
        }
        catch (SocketException) { } // a system without these settings asks after two hours, as it always does
    }

    /// <summary>Carries both directions until one side ends, or nothing passes for the given time.</summary>
    public static async Task Carry(Stream one, Stream other, TimeSpan idle)
    {
        using var stop = new CancellationTokenSource(idle);
        Task[] both = [Copy(one, other), Copy(other, one)];
        // The direction that ends last fails on a source that is already gone. That is expected.
        foreach (var copy in both) _ = copy.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        try { await await Task.WhenAny(both); }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
        finally { await stop.CancelAsync(); }

        async Task Copy(Stream from, Stream to)
        {
            var buffer = new byte[16 * 1024];
            int read;
            while ((read = await from.ReadAsync(buffer, stop.Token)) > 0)
            {
                stop.CancelAfter(idle);
                await to.WriteAsync(buffer.AsMemory(0, read), stop.Token);
                await to.FlushAsync(stop.Token);
            }
        }
    }

    /// <summary>A connection to the server for one service, once the server is known to be the right one.</summary>
    public static async Task<SslStream> Open(ServerCard server, byte service, CancellationToken given = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(given);
        stop.CancelAfter(Patience);
        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(server.Address, server.Port, stop.Token);
            Watch(client.Client);
            var stream = new SslStream(client.GetStream());
            // The certificate is the server's own: what counts is that it is the one of the server file.
            await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "Beta 2009", RemoteCertificateValidationCallback = (_, certificate, _, _) => certificate is not null && Fingerprint(certificate).Equals(server.Fingerprint, StringComparison.OrdinalIgnoreCase) }, stop.Token);
            await stream.WriteAsync(new[] { Version, service }, stop.Token);
            var answer = new byte[1];
            await stream.ReadExactlyAsync(answer, stop.Token);
            if (answer[0] == TooOld) throw new InvalidDataException("this launcher is too old for the server");
            if (answer[0] != Accepted) throw new InvalidDataException("the server refused");
            return stream;
        }
        catch { client.Dispose(); throw; }
    }

    public static bool IsNetwork(Exception error) =>
        error is IOException or SocketException or ObjectDisposedException or OperationCanceledException or InvalidDataException or JsonException or System.Security.Authentication.AuthenticationException;

    public static string Fingerprint(X509Certificate certificate) => Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
}

/// <summary>The only TCP port of the online server.</summary>
internal sealed class Gateway(IPEndPoint address, X509Certificate2 certificate, AccountDesk desk, WebSite site) : IAsyncDisposable
{
    private const int MaxConnections = 600, MaxPerAddress = 16;
    private static readonly TimeSpan Greeting = TimeSpan.FromSeconds(10);

    private readonly TcpListener _listener = new(address);
    private readonly ConcurrentDictionary<int, (string From, bool HasOldChampions)> _origins = new();
    private readonly Dictionary<string, int> _open = [];
    private int _openCount;

    public required Func<IPEndPoint> LobbyAt { get; init; }
    public required Func<IPEndPoint> ChatAt { get; init; }
    /// <summary>Player, key, and whether the launcher can bring the player back: true to do so.</summary>
    public required Func<int, string, bool, Link.GameEnd?, bool> GameClientClosed { get; init; }
    public required Func<int, string, bool> CanComeBack { get; init; }
    /// <summary>The address the players know, for a browser that forgot "https".</summary>
    public required string PublicAddress { get; init; }

    /// <summary>The name that launchers should keep instead of the address, or empty.</summary>
    public string PublicName { get; init; } = "";

    public IPEndPoint EndPoint => (IPEndPoint)_listener.LocalEndpoint;

    /// <summary>The address behind a connection of the lobby or the chat, or null when it did not come through here.</summary>
    public string? OriginOf(IPEndPoint? local) => local is not null && IPAddress.IsLoopback(local.Address) ? _origins.GetValueOrDefault(local.Port).From : null;
    /// <summary>Whether the game behind a connection of the lobby has the unreleased champions: without them it crashes as soon as one is in the game.</summary>
    public bool HasOldChampions(IPEndPoint? local) => local is not null && IPAddress.IsLoopback(local.Address) && _origins.GetValueOrDefault(local.Port).HasOldChampions;

    public void Start()
    {
        _listener.Start(200);
        _ = AcceptAll();
    }

    public ValueTask DisposeAsync() { _listener.Stop(); return ValueTask.CompletedTask; }

    private async Task AcceptAll()
    {
        while (true)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(); }
            catch (Exception error) when (error is ObjectDisposedException or InvalidOperationException) { return; }
            catch (SocketException) { if (!_listener.Server.IsBound) return; continue; }
            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(TcpClient client)
    {
        string? from = null;
        try
        {
            using var _ = client;
            var origin = AddressText((IPEndPoint)client.Client.RemoteEndPoint!);
            lock (_open)
            {
                if (_openCount >= MaxConnections || _open.GetValueOrDefault(origin) >= MaxPerAddress) return;
                _openCount++;
                _open[from = origin] = _open.GetValueOrDefault(origin) + 1;
            }
            client.NoDelay = true;
            Link.Watch(client.Client);
            using var greeting = new CancellationTokenSource(Greeting);
            // An encrypted connection starts with byte 22. A letter is a browser that was given the address without "https".
            var letter = new byte[1];
            if (await client.Client.ReceiveAsync(letter, SocketFlags.Peek, greeting.Token) == 0) return;
            if (letter[0] is (byte)'G' or (byte)'H')
            {
                await client.GetStream().WriteAsync(WebSite.ToEncrypted(PublicAddress, EndPoint.Port), greeting.Token);
                // Closing with the request unread would drop the answer on its way.
                client.Client.Shutdown(SocketShutdown.Send);
                var rest = new byte[1024];
                for (var i = 0; i < 8 && await client.GetStream().ReadAsync(rest, greeting.Token) > 0; i++) { }
                return;
            }
            await using var stream = new SslStream(client.GetStream());
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, greeting.Token);
            var hello = new byte[2];
            await stream.ReadExactlyAsync(hello, greeting.Token);
            if (hello[0] is >= (byte)'A' and <= (byte)'Z')
            {
                await site.Serve(stream, hello, from, greeting.Token);
                await stream.ShutdownAsync();
                return;
            }
            if (hello[0] != Link.Version) { await stream.WriteAsync(new[] { Link.TooOld }, greeting.Token); return; }
            switch (hello[1])
            {
                case Link.LobbyService or Link.LobbyWithChampionsService: await Relay(stream, LobbyAt(), from, hello[1] == Link.LobbyWithChampionsService); break;
                case Link.ChatService: await Relay(stream, ChatAt(), from); break;
                case Link.AccountService:
                    await stream.WriteAsync(new[] { Link.Accepted }, greeting.Token);
                    var request = await Link.Read<Link.AccountRequest>(stream, greeting.Token);
                    await Link.Write(stream, Account(request, from), CancellationToken.None);
                    break;
                case Link.AddressService:
                    await stream.WriteAsync(new[] { Link.Accepted }, greeting.Token);
                    await Link.Write(stream, new Link.Answer(PublicName.Length > 0, PublicName), greeting.Token);
                    break;
                case Link.GameOverService:
                    await stream.WriteAsync(new[] { Link.Accepted }, greeting.Token);
                    var over = await Link.Read<Link.GameOver>(stream, greeting.Token);
                    var comesBack = over.Ask ? CanComeBack(over.Player, over.Key ?? "") : GameClientClosed(over.Player, over.Key ?? "", over.MayComeBack, over.End);
                    await Link.Write(stream, new Link.Answer(true, comesBack ? Link.ComeBack : ""), greeting.Token);
                    break;
            }
        }
        // Scanners and lost connections: nothing to tell.
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException or OperationCanceledException or System.Security.Authentication.AuthenticationException or InvalidDataException or JsonException) { }
        catch (Exception error) { Log.Write("gateway", $"connection FAILED: {error.GetType().Name} {error.Message}"); }
        finally
        {
            if (from is not null)
                lock (_open)
                {
                    _openCount--;
                    if (--_open[from] == 0) _open.Remove(from);
                }
        }
    }

    private async Task Relay(SslStream stream, IPEndPoint to, string from, bool hasOldChampions = false)
    {
        // The port is known before the connection: the lobby can ask at once where it comes from.
        using var inside = new TcpClient(new IPEndPoint(IPAddress.Loopback, 0)) { NoDelay = true };
        var port = ((IPEndPoint)inside.Client.LocalEndPoint!).Port;
        _origins[port] = (from, hasOldChampions);
        try
        {
            await inside.ConnectAsync(to);
            await stream.WriteAsync(new[] { Link.Accepted });
            await Link.Carry(stream, inside.GetStream(), Link.Idle);
        }
        finally { _origins.TryRemove(port, out _); }
    }

    private Link.Answer Account(Link.AccountRequest request, string from)
    {
        var (name, password) = (request.Name ?? "", request.Password ?? "");
        if (request.NewPassword is { } wanted)
        {
            var refused = desk.MayChange(from) ? desk.ChangePassword(name, password, wanted, from) : AccountDesk.TooMany;
            Log.Write("accounts", $"new password for {name}, from {from}: {refused ?? "done"}");
            return refused is null ? new(true, "Password changed.") : new(false, refused);
        }
        var login = name.Trim().ToLowerInvariant();
        var problems = desk.Register(login, request.Summoner?.Trim() ?? "", password, request.Code ?? "", from);
        return problems.Count > 0 ? new(false, string.Join(Environment.NewLine, problems.Select(p => p.Text))) : new(true, $"Account created. In the game's menu, type the username {login} and your password.");
    }

    /// <summary>Limits are counted per address. One home has a whole range of IPv6 addresses, so they count as one.</summary>
    public static string AddressText(IPEndPoint from)
    {
        var address = from.Address.IsIPv4MappedToIPv6 ? from.Address.MapToIPv4() : from.Address;
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();
        return new IPAddress([.. address.GetAddressBytes().AsSpan(0, 8), 0, 0, 0, 0, 0, 0, 0, 0]) + "/64";
    }

    /// <summary>The server's certificate, made on the first run. The players' launchers know its fingerprint, so it must be kept.</summary>
    public static X509Certificate2 LoadCertificate(string path)
    {
        if (!File.Exists(path))
        {
            using var key = RSA.Create(3072);
            var request = new CertificateRequest("CN=Beta 2009", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddYears(20));
            AccountStore.WriteWhole(path, made.Export(X509ContentType.Pfx));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        return X509CertificateLoader.LoadPkcs12FromFile(path, null);
    }
}
