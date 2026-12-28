using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Amberline.Beta2009;

/// <summary>What a player needs to reach a server: the file "serveur.json" the server writes for its players. Page is where the sign-up pages are.</summary>
internal sealed record ServerCard(string Address, int Port, string Fingerprint, bool NeedsInvitation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Page = null)
{
    /// <summary>Where the pages for accounts are: the page of the card, or the server itself, which always has them.</summary>
    [JsonIgnore]
    public string Pages => string.IsNullOrWhiteSpace(Page) ? $"https://{Address}:{Port}" : Page.Trim().TrimEnd('/');

    public static ServerCard Read(string path)
    {
        var card = JsonSerializer.Deserialize<ServerCard>(File.ReadAllBytes(path));
        return card is { Address.Length: > 0, Port: > 0 and < 65536, Fingerprint.Length: 64 } ? card : throw new InvalidDataException("incomplete server file");
    }

    public static bool IsName(string text) => Uri.CheckHostName(text) == UriHostNameType.Dns;

    /// <summary>
    /// Asks the server for its name, and keeps it in the player's file in place of the address: the launcher then finds the server again after a move.
    /// Only the server with the key of the file is believed, and only once that same key answers at the name too. Whatever fails, the file stays as it is.
    /// </summary>
    public async Task<ServerCard> Follow(string path)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            string name;
            await using (var stream = await Link.Open(this, Link.AddressService, stop.Token)) name = (await Link.Read<Link.Answer>(stream, stop.Token)).Text;
            if (!IsName(name) || name.Equals(Address, StringComparison.OrdinalIgnoreCase)) return this;
            var named = this with { Address = name };
            await using (await Link.Open(named, Link.AddressService, stop.Token)) { }
            // Only this value: the file may hold others that this version does not know.
            var file = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
            file[nameof(Address)] = name;
            AccountStore.WriteWhole(path, JsonSerializer.SerializeToUtf8Bytes(file, new JsonSerializerOptions { WriteIndented = true }));
            Log.Write("server", $"the address of the server is now {name}, it was {Address}");
            return named;
        }
        catch (Exception error) when (Link.IsNetwork(error) || error is UnauthorizedAccessException)
        {
            Log.Write("server", $"the address of the server stays {Address}: {error.Message}"); // a server from before this question closes the connection
            return this;
        }
    }
}

/// <summary>The player's side of the gateway: takes the place of the lobby and of the chat on this computer, and carries them to the server.</summary>
internal sealed class Tunnel(ServerCard server, int lobbyPort, int chatPort, IPAddress? chatAt = null, bool hasOldChampions = false) : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10), LongPatience = TimeSpan.FromMinutes(10);
    private const byte RtmpVersion = 3;
    private volatile bool _wasReached;
    private readonly TcpListener _lobby = new(IPAddress.Loopback, lobbyPort), _chat = new(chatAt ?? IPAddress.Loopback, chatPort);

    public void Start()
    {
        _lobby.Start();
        _ = Accept(_lobby, hasOldChampions ? Link.LobbyWithChampionsService : Link.LobbyService);
        try { _chat.Start(); }
        catch (SocketException error) { Log.Write("tunnel", $"no chat, {_chat.LocalEndpoint} cannot be used: {error.Message}"); return; }
        _ = Accept(_chat, Link.ChatService);
    }

    public IPEndPoint LobbyAt => (IPEndPoint)_lobby.LocalEndpoint;
    public IPEndPoint ChatAt => (IPEndPoint)_chat.LocalEndpoint;

    public ValueTask DisposeAsync() { _lobby.Stop(); _chat.Stop(); return ValueTask.CompletedTask; }

    private async Task Accept(TcpListener listener, byte service)
    {
        while (true)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(); }
            catch (Exception error) when (error is ObjectDisposedException or InvalidOperationException or SocketException) { return; }
            _ = Task.Run(async () =>
            {
                using var _ = client;
                try
                {
                    client.NoDelay = true;
                    // When the first try takes long, the client also tries its protocol inside HTTP, which this server does not have.
                    var first = new byte[1];
                    if (service != Link.ChatService && (await client.Client.ReceiveAsync(first, SocketFlags.Peek) == 0 || first[0] != RtmpVersion)) return;
                    await using var link = await OpenPatiently(service, client.Client);
                    _wasReached = true;
                    await Link.Carry(client.GetStream(), link, Link.Idle);
                }
                catch (Exception error) when (IsNetwork(error)) { Log.Write("tunnel", $"the server does not answer: {error.Message}"); }
            });
        }
    }

    /// <summary>
    /// Once a player is in, a server that does not answer is waited for: it may only be restarting. The lobby client connects again by itself,
    /// but after one refused connection it stops listening to the messages of the server for good, so it must not see a refusal.
    /// </summary>
    private async Task<SslStream> OpenPatiently(byte service, Socket client)
    {
        for (var (started, told) = (Environment.TickCount64, false); ; await Task.Delay(2000))
        {
            try { return await Open(service); }
            catch (Exception error) when (IsNetwork(error) && _wasReached && Environment.TickCount64 - started < LongPatience.TotalMilliseconds)
            {
                // Readable with nothing to read: the program of the player has closed.
                if (client.Poll(0, SelectMode.SelectRead) && client.Available == 0) throw;
                if (!told) Log.Write("tunnel", $"the server does not answer, waiting for it: {error.Message}");
                told = true;
            }
        }
    }

    private async Task<SslStream> Open(byte service)
    {
        using var stop = new CancellationTokenSource(Patience);
        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(server.Address, server.Port, stop.Token);
            var stream = new SslStream(client.GetStream());
            // The certificate is the server's own: what counts is that it is the one of the server file.
            await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "Beta 2009", RemoteCertificateValidationCallback = (_, certificate, _, _) => certificate is not null && Link.Fingerprint(certificate).Equals(server.Fingerprint, StringComparison.OrdinalIgnoreCase) }, stop.Token);
            await stream.WriteAsync(new[] { Link.Version, service }, stop.Token);
            var answer = new byte[1];
            await stream.ReadExactlyAsync(answer, stop.Token);
            if (answer[0] == Link.TooOld) throw new InvalidDataException("this launcher is too old for the server");
            if (answer[0] != Link.Accepted) throw new InvalidDataException("the server refused");
            return stream;
        }
        catch { client.Dispose(); throw; }
    }

    public async Task<Link.Answer> Register(string name, string password, string? newPassword, string? code, string? summoner = null)
    {
        try
        {
            await using var stream = await Open(Link.AccountService);
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await Link.Write(stream, new Link.AccountRequest(name, password, newPassword, code, summoner), stop.Token);
            return await Link.Read<Link.Answer>(stream, stop.Token);
        }
        catch (Exception error) when (IsNetwork(error)) { return new(false, $"The server is not answering ({error.Message})."); }
    }

    /// <summary>
    /// The game client closed. Its arguments, as the lobby client gave them, are: address, port, key, player number. True when the game goes
    /// on without this player, who did not mean to leave it.
    /// </summary>
    public Task<bool> GameClosed(string arguments, bool mayComeBack = false, Link.GameEnd? end = null) => TellGame(arguments, mayComeBack, ask: false, end);

    /// <summary>Whether this player can still come back to that game.</summary>
    public Task<bool> CanComeBack(string arguments) => TellGame(arguments, false, ask: true);

    private async Task<bool> TellGame(string arguments, bool mayComeBack, bool ask, Link.GameEnd? end = null)
    {
        if (arguments.Split(' ') is not [_, _, var key, var number] || !int.TryParse(number, out var player)) return false;
        // The game may have closed because the connection was lost: it gets a minute to come back.
        for (var started = Environment.TickCount64; ; await Task.Delay(3000))
        {
            try
            {
                await using var stream = await Open(Link.GameOverService);
                using var stop = new CancellationTokenSource(Patience);
                await Link.Write(stream, new Link.GameOver(player, key, mayComeBack, ask, end), stop.Token);
                return (await Link.Read<Link.Answer>(stream, stop.Token)).Text == Link.ComeBack;
            }
            catch (Exception error) when (IsNetwork(error))
            {
                Log.Write("tunnel", $"the server does not answer about the game: {error.Message}");
                if (!mayComeBack || Environment.TickCount64 - started > 60_000) return false;
            }
        }
    }

    private static bool IsNetwork(Exception error) =>
        error is IOException or SocketException or ObjectDisposedException or OperationCanceledException or InvalidDataException or JsonException or System.Security.Authentication.AuthenticationException;
}
