using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;
using RtmpSharp.IO;
using RtmpSharp.Net;

namespace Amberline.Beta2009;

/// <summary>
/// Goes through an online server as two players would, without the 2009 client: "--essai=&lt;serveur.json&gt;", and "--code=&lt;invitation&gt;" away from the server. It signs up on
/// the web page, logs in, chats, starts a game with a bot, enters it, loses the connection, comes back, leaves, and deletes its two accounts.
/// It says nothing about what the real client shows.
/// </summary>
internal static class Trial
{
    private static int failed;

    public static async Task<int> Run(string cardPath, string? code)
    {
        var card = ServerCard.Read(cardPath);
        // On the server itself, the settings beside the card have the code.
        var folder = Path.GetDirectoryName(Path.GetFullPath(cardPath))!;
        code ??= File.Exists(Path.Combine(folder, "reglages.json")) ? Online.Read(folder).InvitationCode : "";
        await using var tunnel = new Tunnel(card, 0, 0);
        tunnel.Start();
        var mark = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3));
        string[] logins = [$"essai_{mark}_a", $"essai_{mark}_b"];
        var (first, second) = ("premier-" + mark, "second-" + mark);
        var made = new List<string>();
        try
        {
            var page = await Web(card, "GET", "/register", []);
            Say("la page d'inscription répond", page.Status == 200, $"réponse {page.Status}");
            foreach (var login in logins)
            {
                var answer = await Web(card, "POST", "/register", [("username", login), ("password", first), ("code", code)]);
                if (answer.Status == 200) made.Add(login);
                Say($"compte {login} créé par la page", answer.Status == 200, answer.Status == 429 ? "trop d'inscriptions depuis cette adresse, réessayer dans une heure" : $"réponse {answer.Status} ; code d'invitation juste ?");
            }
            if (made.Count == 2) await Play(tunnel, logins, first);
            if (made.Count > 0) Say("mot de passe changé par la page", (await Web(card, "POST", "/account", [("action", "password"), ("username", logins[0]), ("password", first), ("new", second), ("again", second)])).Status == 200);
        }
        catch (Exception error) { Say("l'essai va jusqu'au bout", false, $"{error.GetType().Name} : {error.Message}"); }
        await Task.Delay(500);
        foreach (var login in made)
        {
            var gone = false;
            foreach (var password in new[] { first, second })
                gone = gone || (await Web(card, "POST", "/account", [("action", "delete"), ("username", login), ("password", password), ("confirm", "yes")])).Status == 200;
            Say($"compte {login} supprimé", gone, $"à enlever à la main : --supprimer={login}");
        }
        Console.WriteLine(failed == 0 ? "Tout a marché." : $"{failed} point(s) en échec.");
        return failed == 0 ? 0 : 1;
    }

    private static void Say(string what, bool good, string why = "")
    {
        if (!good) failed++;
        Console.WriteLine($"{(good ? "OK    " : "ÉCHEC ")} {what}{(good || why.Length == 0 ? "" : $" ({why})")}");
    }

    private static async Task Play(Tunnel tunnel, string[] logins, string password)
    {
        const string games = "practiceGameService";
        var (one, two) = (await Menu.LogIn(tunnel, logins[0], password), await Menu.LogIn(tunnel, logins[1], password));
        Say("les deux joueurs se connectent au lobby", one.Token.Length > 0 && two.Token.Length > 0);
        using var chatOne = await Talk.LogIn(tunnel, one.Token);
        using var chatTwo = await Talk.LogIn(tunnel, two.Token);
        chatOne.Send($"<message to='{two.Internal}@pvp.net/xiff' type='chat'><body>bonjour {logins[1]}</body></message>");
        Say("un message passe par le chat", await chatTwo.Hears("bonjour " + logins[1]));

        var game = await one.Call(games, "createPracticeGame", "Essai " + logins[0], Wire.Obj("game.map.GameMap", ("mapId", 1)), 2, "");
        var id = Wire.Get(game, "id");
        await two.Call(games, "joinGame", id, "");
        AsObject Champion(string skin) => Wire.Obj("catalog.champion.Champion", ("skinName", skin));
        await one.Call(games, "selectBotChampion", Champion("Ryze"), Wire.Obj("game.BotParticipant", ("teamId", "200"), ("botSkillLevel", 0)));
        await one.Call(games, "startChampionSelection", id, 0);
        foreach (var player in new[] { one, two })
        {
            await player.Call(games, "selectChampion", Champion(player == one ? "Annie" : "Sivir"));
            await player.Call(games, "selectSpells", Wire.Obj("summoner.Spell", ("spellId", 7)), Wire.Obj("summoner.Spell", ("spellId", 6)));
        }
        Console.WriteLine("  (le choix des champions dure 90 secondes)");
        var (mine, theirs) = (await one.Hears("PlayerCredentialsDto", 100), await two.Hears("PlayerCredentialsDto", 100));
        Say("la partie démarre pour les deux", mine is not null && theirs is not null, "pas de port UDP libre, ou fichiers du jeu illisibles : voir serveur.log");
        if (mine is null || theirs is null) return;

        using (var first = new GameLine(mine)) using (var second = new GameLine(theirs))
        {
            var entered = await Task.WhenAll(Task.Run(first.Enter), Task.Run(second.Enter));
            Say($"les deux entrent dans la partie, UDP {first.Port}", entered.All(e => e is null), string.Join(" ; ", entered.OfType<string>().Distinct()));
            Say("les trois champions sont là", first.Heroes == 3 && second.Heroes == 3, $"{first.Heroes} et {second.Heroes}");
            second.Leave();
        }
        await Task.Delay(300);
        Say("un joueur qui quitte n'est pas ramené", !await tunnel.GameClosed(GameLine.Arguments(theirs), mayComeBack: true));
        Say("un joueur qui plante peut revenir", await tunnel.GameClosed(GameLine.Arguments(mine), mayComeBack: true));
        using (var again = new GameLine(mine))
        {
            var refused = again.Enter();
            Say("il revient dans la partie", refused is null, refused ?? "");
            again.Leave();
        }
        await Task.Delay(300);
        await tunnel.GameClosed(GameLine.Arguments(mine), mayComeBack: true);
        Say("la page de fin arrive au lobby", await one.Hears("EndOfGameStats", 5) is not null);
        one.Close(); two.Close();
    }

    /// <summary>A page over the server's own certificate, the one of the server file.</summary>
    private static async Task<(int Status, string Text)> Web(ServerCard card, string verb, string path, (string Name, string Value)[] fields)
    {
        using var handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = (_, seen, _, _) => seen is not null && Link.Fingerprint(seen).Equals(card.Fingerprint, StringComparison.OrdinalIgnoreCase) } };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        using var request = new HttpRequestMessage(new HttpMethod(verb), $"https://{card.Address}:{card.Port}{path}");
        if (verb == "POST") request.Content = new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Name, f.Value)));
        using var answer = await client.SendAsync(request);
        return ((int)answer.StatusCode, await answer.Content.ReadAsStringAsync());
    }

    private static async Task<bool> Soon(Func<bool> condition, int seconds = 5)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; await Task.Delay(30)) if (condition()) return true;
        return condition();
    }

    /// <summary>What the menu of the client says to the lobby.</summary>
    private sealed class Menu(RtmpClient client)
    {
        private readonly ConcurrentQueue<object?> _heard = new();
        public string Token { get; private set; } = "";
        public string Internal { get; private set; } = "";

        public static async Task<Menu> LogIn(Tunnel tunnel, string login, string password)
        {
            var menu = new Menu(new RtmpClient(new Uri($"rtmp://{tunnel.LobbyAt}"), new SerializationContext(), ObjectEncoding.Amf3));
            await menu.Start(login, password);
            return menu;
        }

        private async Task Start(string login, string password)
        {
            client.MessageReceived += (_, e) => _heard.Enqueue(e.Body);
            await client.ConnectAsync();
            var session = await Call("loginService", "login", Wire.Obj("login.AuthenticationCredentials", ("username", login), ("password", password)));
            (Token, Internal) = (Wire.Get(session, "token") as string ?? "", Wire.Get(Wire.Get(session, "accountSummary"), "summonerInternalName") as string ?? "");
        }

        public async Task<object?> Call(string service, string operation, params object?[] arguments) =>
            await client.InvokeAsync<object>("my-rtmp", service, operation, arguments!).WaitAsync(TimeSpan.FromSeconds(15));

        public async Task<object?> Hears(string type, int seconds)
        {
            bool Is(object? m) => m is AsObject { TypeName: { } name } && name.EndsWith("." + type, StringComparison.Ordinal);
            await Soon(() => _heard.Any(Is), seconds);
            return _heard.FirstOrDefault(Is);
        }

        public void Close() => client.Close();
    }

    private sealed class Talk : IDisposable
    {
        private const string Opening = "<?xml version=\"1.0\"?><stream:stream to=\"pvp.net\" xmlns=\"jabber:client\" xmlns:stream=\"http://etherx.jabber.org/streams\" version=\"1.0\">";
        private readonly TcpClient _socket = new();
        private readonly StringBuilder _heard = new();

        public static async Task<Talk> LogIn(Tunnel tunnel, string token)
        {
            var talk = new Talk();
            await talk._socket.ConnectAsync(tunnel.ChatAt);
            _ = Task.Run(async () =>
            {
                var buffer = new byte[8192];
                try { int read; while ((read = await talk._socket.GetStream().ReadAsync(buffer)) > 0) lock (talk._heard) talk._heard.Append(Encoding.UTF8.GetString(buffer, 0, read)); }
                catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { }
            });
            talk.Send(Opening);
            talk.Send($"<auth mechanism='PLAIN' xmlns='urn:ietf:params:xml:ns:xmpp-sasl'>{Convert.ToBase64String(Encoding.UTF8.GetBytes($"x@pvp.net\0x\0{token}"))}</auth>");
            await talk.Hears("<success");
            talk.Send(Opening);
            talk.Send("<iq type='set' id='b'><bind xmlns='urn:ietf:params:xml:ns:xmpp-bind'><resource>xiff</resource></bind></iq>");
            await talk.Hears("<jid>");
            return talk;
        }

        public void Send(string text) => _socket.GetStream().Write(Encoding.UTF8.GetBytes(text));
        public Task<bool> Hears(string text) => Soon(() => { lock (_heard) return _heard.ToString().Contains(text, StringComparison.Ordinal); });
        public void Dispose() => _socket.Dispose();
    }

    /// <summary>The network side of a game client, up to the moment the game runs: it draws nothing and plays nothing.</summary>
    private sealed class GameLine : IDisposable
    {
        private readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = 200 };
        private readonly BlowfishEngine _encrypt = new(), _decrypt = new();
        private readonly byte[] _session = RandomNumberGenerator.GetBytes(4);
        private readonly long _player;
        private readonly Dictionary<byte, ushort> _sent = [];
        private readonly HashSet<(byte Channel, ushort Sequence)> _seen = [];
        private readonly Dictionary<(byte, ushort), byte[]> _unanswered = [];
        private readonly HashSet<byte> _packets = [];
        private bool _connected, _known;
        private long _repeated;

        public int Port { get; }
        public int Heroes { get; private set; }

        public static string Arguments(object credentials) => $"{Wire.Get(credentials, "serverIp")} {Wire.Get(credentials, "serverPort")} {Wire.Get(credentials, "encryptionKey")} {Wire.Get(credentials, "playerId")}";

        public GameLine(object credentials)
        {
            var parts = Arguments(credentials).Split(' ');
            (Port, _player) = (int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), long.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture));
            var key = new KeyParameter(Encoding.ASCII.GetBytes(parts[2])[..16]);
            _encrypt.Init(true, key);
            _decrypt.Init(false, key);
            _socket.Connect(IPAddress.Parse(parts[0]), Port);
        }

        /// <summary>Connects, shows the key, loads nothing and waits for the start. Why it did not work, or null.</summary>
        public string? Enter()
        {
            var connect = new byte[40];
            (connect[0], connect[1]) = (2 | 0x80, 0xFF);
            BinaryPrimitives.WriteUInt16BigEndian(connect.AsSpan(2), 1);
            BinaryPrimitives.WriteUInt16BigEndian(connect.AsSpan(6), 996);
            BinaryPrimitives.WriteUInt32BigEndian(connect.AsSpan(8), 0x8000);
            BinaryPrimitives.WriteUInt32BigEndian(connect.AsSpan(12), 7);
            _unanswered[(0xFF, 1)] = connect;
            Emit(connect);
            if (!Until(() => _connected, 10)) return $"le port UDP {Port} ne répond pas";
            var key = new byte[24];
            BinaryPrimitives.WriteInt64LittleEndian(key.AsSpan(8), _player);
            Crypt(_encrypt, key[8..16]).CopyTo(key, 16);
            Send(Channel.Default, key);
            if (!Until(() => _known, 10)) return "la clé du joueur est refusée";
            Send(Channel.ToServer, Crypt(_encrypt, new Packet(PacketId.CharSelected).ToArray()));
            if (!Until(() => _packets.Contains((byte)PacketId.EndSpawn), 10)) return "les personnages n'arrivent pas";
            Send(Channel.ToServer, Crypt(_encrypt, new Packet(PacketId.ClientReady).ToArray()));
            return Until(() => _packets.Contains((byte)PacketId.StartGame), 40) ? null : "la partie ne commence pas";
        }

        /// <summary>Closes the game as a player does. Without it, the connection is simply lost.</summary>
        public void Leave()
        {
            Emit([4, 0xFF, 0, 2, 0, 0, 0, 0]);
            Until(() => false, 1);
        }

        private bool Until(Func<bool> done, int seconds)
        {
            var buffer = new byte[4096];
            for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds && !done();)
            {
                try { Read(buffer.AsSpan(0, _socket.Receive(buffer))); }
                catch (SocketException error) when (error.SocketErrorCode is SocketError.TimedOut or SocketError.WouldBlock or SocketError.ConnectionRefused or SocketError.ConnectionReset) { }
                if (Environment.TickCount64 - _repeated < 500) continue;
                _repeated = Environment.TickCount64;
                foreach (var waiting in _unanswered.Values.ToArray()) Emit(waiting);
            }
            return done();
        }

        private void Send(Channel channel, byte[] data)
        {
            var sequence = _sent[(byte)channel] = (ushort)(_sent.GetValueOrDefault((byte)channel) + 1);
            var command = new byte[6 + data.Length];
            (command[0], command[1]) = (6 | 0x80, (byte)channel);
            BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(2), sequence);
            BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(4), (ushort)data.Length);
            data.CopyTo(command, 6);
            _unanswered[((byte)channel, sequence)] = command;
            Emit(command);
        }

        private void Emit(byte[] command) => _socket.Send([.. _session, 0x80, 0, 0, 0, .. command]);

        private void Read(ReadOnlySpan<byte> data)
        {
            int[] sizes = [0, 8, 40, 36, 8, 4, 6, 8, 24, 8, 12, 16];
            for (var at = (data[4] & 0x80) != 0 ? 8 : 6; at + 4 <= data.Length;)
            {
                var kind = data[at] & 0x0F;
                var command = data.Slice(at, sizes[kind]);
                var (channel, sequence) = (command[1], BinaryPrimitives.ReadUInt16BigEndian(command[2..]));
                at += command.Length;
                var payload = ReadOnlySpan<byte>.Empty;
                if (kind is >= 6 and <= 9)
                {
                    int size = BinaryPrimitives.ReadUInt16BigEndian(command[(kind == 6 ? 4 : 6)..]);
                    payload = data.Slice(at, size);
                    at += size;
                }
                if ((command[0] & 0x80) != 0)
                {
                    var ack = new byte[8];
                    (ack[0], ack[1]) = (1, channel);
                    BinaryPrimitives.WriteUInt16BigEndian(ack.AsSpan(2), sequence);
                    BinaryPrimitives.WriteUInt16BigEndian(ack.AsSpan(4), sequence);
                    Emit(ack);
                    if (!_seen.Add((channel, sequence))) continue;
                }
                if (kind == 1) _unanswered.Remove((channel, BinaryPrimitives.ReadUInt16BigEndian(command[4..])));
                else if (kind == 3) { _connected = true; _unanswered.Remove((0xFF, 1)); }
                else if (kind is 6 or 7 && payload.Length >= 8)
                {
                    var clear = Crypt(_decrypt, payload.ToArray());
                    if (channel == (byte)Channel.Default) _known |= BinaryPrimitives.ReadInt64LittleEndian(clear.AsSpan(8)) == _player;
                    else if (channel == (byte)Channel.Broadcast)
                    {
                        _packets.Add(clear[0]);
                        if (clear[0] == (byte)PacketId.CreateHero) Heroes++;
                    }
                }
            }
        }

        private static byte[] Crypt(BlowfishEngine engine, byte[] data)
        {
            for (var i = 0; i + 8 <= data.Length; i += 8) engine.ProcessBlock(data, i, data, i);
            return data;
        }

        public void Dispose() => _socket.Dispose();
    }
}
