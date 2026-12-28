using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Amberline.Beta2009;

/// <summary>The UDP line between a game and its players, over a bad connection: loss, repeats, wrong order, cuts, another port, strangers.</summary>
internal static class LineChecks
{
    private const byte Broadcast = 3;

    public static async Task Run()
    {
        await Task.WhenAll(BadLine(), Cut(), OtherPort(), SamePort(), Strangers());
    }

    /// <summary>A server that keeps what it gets and knows its peers.</summary>
    private sealed class Server : IDisposable
    {
        private readonly EnetServer _enet;
        public readonly ConcurrentQueue<byte[]> Got = new();
        public readonly ConcurrentDictionary<EnetServer.Peer, bool> Peers = new();
        public int Port { get; }
        public float Time { get; set; }

        public Server()
        {
            using (var free = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                free.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                Port = ((IPEndPoint)free.LocalEndPoint!).Port;
            }
            _enet = new EnetServer(Port, IPAddress.Any)
            {
                Connected = peer => Peers[peer] = true,
                Disconnected = peer => Peers.TryRemove(peer, out _),
                Received = (_, _, data) => Got.Enqueue(data),
                GameTime = () => Time,
            };
            _enet.Start();
        }

        public void Send(byte[] data) => _enet.Post(() => { foreach (var peer in Peers.Keys) peer.Send(Broadcast, data); });
        public async Task<T> Ask<T>(Func<T> what)
        {
            var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _enet.Post(() => answer.SetResult(what()));
            return await answer.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        public void Dispose() => _enet.Stop();
    }

    private static byte[] Numbered(int number, int length = 12)
    {
        var data = new byte[length];
        for (var i = 0; i + 4 <= length; i += 4) BitConverter.TryWriteBytes(data.AsSpan(i), number);
        return data;
    }

    private static bool InOrder(IEnumerable<byte[]> data, int count) =>
        data.Select(d => BitConverter.ToInt32(d)).SequenceEqual(Enumerable.Range(0, count)) && data.All(d => d.AsSpan().SequenceEqual(Numbered(BitConverter.ToInt32(d), d.Length)));

    private static async Task BadLine()
    {
        const int count = 300;
        using var server = new Server();
        using var line = new Line(server.Port) { Loss = .2, Repeats = .1, Delay = 20, Jitter = 40 };
        Checks.That("a client connects over a bad line", await Checks.Soon(() => line.IsConnected && server.Peers.Count == 1, 8));
        for (var i = 0; i < count; i++)
        {
            server.Send(Numbered(i, i % 50 == 7 ? 4000 : 12));
            line.Send(Broadcast, Numbered(i));
            await Task.Delay(10);
        }
        await Checks.Soon(() => line.Got.Count >= count && server.Got.Count >= count, 20);
        Checks.That("with a fifth of all datagrams lost, everything reaches the client once and in order, large packets too", InOrder(line.Got, count));
        Checks.That("and the server", InOrder(server.Got, count));
    }

    private static async Task Cut()
    {
        using var server = new Server();
        using var line = new Line(server.Port) { Delay = 20 };
        await Checks.Soon(() => server.Peers.Count == 1);
        server.Send(Numbered(0));
        await Checks.Soon(() => line.Got.Count == 1);
        await Task.Delay(300);
        line.IsCut = true;
        server.Time = 7;
        for (var i = 1; i <= 2000; i++) server.Send(Numbered(i, 40));
        await Task.Delay(2500);
        var missing = await server.Ask(() => server.Peers.Keys.Single().MissesFrom(Broadcast));
        Checks.That("the server knows from when on a client that was cut off has missed the game", missing == 7);
        var before = line.Arrived;
        await Task.Delay(1500);
        Checks.That("a line that is down is only probed", line.Arrived - before < 4000);
        line.IsCut = false;
        var clock = Stopwatch.StartNew();
        await Checks.Soon(() => line.Got.Count == 2001, 10);
        Checks.That("after a cut of four seconds everything follows, in order", InOrder(line.Got, 2001));
        Checks.That($"within two seconds ({clock.ElapsedMilliseconds} ms)", clock.ElapsedMilliseconds < 2000);
        Checks.That("and nothing is missing any more", await Checks.Soon(() => server.Ask(() => server.Peers.Keys.Single().MissesFrom(Broadcast)).Result is null));
    }

    private static async Task OtherPort()
    {
        using var server = new Server();
        using Line one = new(server.Port), two = new(server.Port);
        await Checks.Soon(() => server.Peers.Count == 2);
        Checks.That("clients that chose the same session number get numbers of their own", one.Number != two.Number);
        one.ChangePort();
        await Task.Delay(1800);
        server.Send(Numbered(0));
        one.Send(Broadcast, Numbered(0));
        Checks.That("a client whose router changed its port goes on", await Checks.Soon(() => one.Got.Count == 1 && server.Got.Count == 1));
        Checks.That("and the other one is not disturbed", await Checks.Soon(() => two.Got.Count == 1) && server.Peers.Count == 2);
    }

    private static async Task SamePort()
    {
        using var server = new Server();
        var first = new Line(server.Port);
        await Checks.Soon(() => server.Peers.Count == 1);
        var old = server.Peers.Keys.Single();
        var port = first.LocalPort;
        first.Dispose();
        await Task.Delay(1800);
        using var second = new Line(server.Port, port);
        Checks.That("a client that starts again on the same port gets in at once", await Checks.Soon(() => second.IsConnected && server.Peers.Count == 1 && !server.Peers.ContainsKey(old), 2));
        server.Send(Numbered(0));
        Checks.That("and starts from the beginning", await Checks.Soon(() => second.Got.Count == 1, 2));
    }

    private static async Task Strangers()
    {
        using var server = new Server();
        using var player = new Line(server.Port);
        await Checks.Soon(() => server.Peers.Count == 1);
        await server.Ask(() => server.Peers.Keys.Single().State = "a player with a key");
        using (var empty = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)) empty.SendTo([], new IPEndPoint(IPAddress.Loopback, server.Port));
        server.Send(Numbered(0));
        using (var after = new Line(server.Port)) Checks.That("an empty datagram does not stop the server", await Checks.Soon(() => after.IsConnected, 3));
        var random = new Random(9);
        using var noise = new CancellationTokenSource();
        var flood = Task.Run(() =>
        {
            Socket[] sockets = [.. Enumerable.Range(0, 80).Select(i =>
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.Bind(new IPEndPoint(new IPAddress([127, 0, 1, (byte)(i / 10 + 1)]), 0));
                return socket;
            })];
            var to = new IPEndPoint(IPAddress.Loopback, server.Port);
            for (var n = 0; !noise.IsCancellationRequested; n++)
            {
                var data = new byte[random.Next(0, 1200)];
                random.NextBytes(data);
                if (n % 3 != 0 && data.Length > 60)
                {
                    // The start of a real conversation, then nonsense.
                    byte[] head = [0x29, 0, 0, 0, 0x80, (byte)random.Next(8), 0, 0, .. n % 3 == 1 ? new byte[] { 0x82, 0xFF, 0, 1 } : [(byte)(0x80 | random.Next(16)), (byte)random.Next(8), 0, 1]];
                    head.CopyTo(data, 0);
                }
                try { sockets[n % sockets.Length].SendTo(data, to); } catch (SocketException) { }
                if (n % 5 == 0) Thread.Sleep(1);
            }
            foreach (var socket in sockets) socket.Dispose();
        });
        for (var i = 1; i < 100; i++) { server.Send(Numbered(i)); await Task.Delay(20); }
        Checks.That("strangers who fill the port with nonsense do not disturb a player", await Checks.Soon(() => player.Got.Count == 100) && InOrder(player.Got, 100));
        using var late = new Line(server.Port);
        Checks.That("and do not keep the next player out", await Checks.Soon(() => late.IsConnected, 5));
        noise.Cancel();
        await flood;
    }

    /// <summary>
    /// The network half of the game client, as its code has it: it answers what must be answered, keeps the order, repeats what was not answered. The way
    /// to the server and back can be made bad.
    /// </summary>
    private sealed class Line : IDisposable
    {
        private static readonly int[] Sizes = [0, 8, 40, 36, 8, 4, 6, 8, 24, 8, 12, 16];
        private readonly EndPoint _server;
        private readonly Dictionary<(byte Channel, ushort Sequence), (byte[] Command, long At)> _unanswered = [];
        private readonly Dictionary<(byte, ushort), (byte[] Data, bool Last)> _waiting = [];
        private readonly Dictionary<byte, ushort> _sent = [], _handled = [];
        private readonly PriorityQueue<(bool Out, byte[] Data), long> _underWay = new();
        private readonly List<byte> _partial = [];
        private readonly Random _random = new(3);
        private readonly Lock _gate = new();
        private readonly Thread _thread;
        private Socket _socket;
        private long _nextPing;
        private volatile bool _over;

        public double Loss { get; init; }
        public double Repeats { get; init; }
        public int Delay { get; init; }
        public int Jitter { get; init; }
        public volatile bool IsCut;
        public bool IsConnected { get; private set; }
        /// <summary>The number the server gave this client.</summary>
        public ushort Number { get; private set; }
        /// <summary>Bytes the server sent, also those lost on the way.</summary>
        public long Arrived { get; private set; }
        public ConcurrentQueue<byte[]> Got { get; } = new();
        public int LocalPort => ((IPEndPoint)_socket.LocalEndPoint!).Port;

        public Line(int server, int port = 0)
        {
            _server = new IPEndPoint(IPAddress.Loopback, server);
            _socket = Open(port);
            var connect = new byte[40];
            (connect[0], connect[1], connect[3], connect[15]) = (0x82, 0xFF, 1, 7);
            BinaryPrimitives.WriteUInt16BigEndian(connect.AsSpan(6), 996);
            BinaryPrimitives.WriteUInt32BigEndian(connect.AsSpan(8), 0x8000);
            _unanswered[(0xFF, 1)] = (connect, long.MinValue);
            _sent[0xFF] = 1;
            _thread = new Thread(Work) { IsBackground = true };
            _thread.Start();
        }

        private static Socket Open(int port)
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveBufferSize = 1 << 20 };
            socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
            return socket;
        }

        public void ChangePort()
        {
            lock (_gate)
            {
                _socket.Dispose();
                _socket = Open(0);
            }
        }

        public void Send(byte channel, byte[] data)
        {
            lock (_gate)
            {
                var command = new byte[6 + data.Length];
                (command[0], command[1]) = (0x86, channel);
                BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(4), (ushort)data.Length);
                data.CopyTo(command, 6);
                Queue(channel, command);
            }
        }

        private void Queue(byte channel, byte[] command)
        {
            var sequence = _sent[channel] = (ushort)(_sent.GetValueOrDefault(channel) + 1);
            BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(2), sequence);
            _unanswered[(channel, sequence)] = (command, long.MinValue);
        }

        private void Work()
        {
            var buffer = new byte[4096];
            for (; !_over; Thread.Sleep(2))
                lock (_gate)
                {
                    var now = Environment.TickCount64;
                    try { while (_socket.Available > 0) { var data = buffer[.._socket.Receive(buffer)]; Arrived += data.Length; Carry(false, data); } }
                    catch (SocketException) { }
                    if (IsConnected && now >= _nextPing) { _nextPing = now + 500; Queue(0xFF, [0x85, 0xFF, 0, 0]); }
                    foreach (var (key, (command, at)) in _unanswered.ToArray())
                    {
                        if (now - at < 200 && at != long.MinValue) continue;
                        _unanswered[key] = (command, now);
                        Carry(true, Datagram(command));
                    }
                    while (_underWay.TryPeek(out var next, out var due) && due <= now)
                    {
                        _underWay.Dequeue();
                        if (next.Out) try { _socket.SendTo(next.Data, _server); } catch (SocketException) { }
                        else Read(next.Data);
                    }
                }
        }

        private byte[] Datagram(byte[] command)
        {
            var (id, time) = (IsConnected ? Number | 0x8000 : 0xFFFF, (ushort)Environment.TickCount64);
            return [0x29, 0, 0, 0, (byte)(id >> 8), (byte)id, (byte)(time >> 8), (byte)time, .. command];
        }

        private void Carry(bool isOut, byte[] data)
        {
            if (IsCut || _random.NextDouble() < Loss) return;
            for (var copies = _random.NextDouble() < Repeats ? 2 : 1; copies > 0; copies--)
                _underWay.Enqueue((isOut, data), Environment.TickCount64 + Delay + _random.Next(Jitter + 1));
        }

        private void Read(byte[] data)
        {
            for (var at = 8; at + 4 <= data.Length;)
            {
                var kind = data[at] & 0x0F;
                var command = data[at..(at + Sizes[kind])];
                var (channel, sequence) = (command[1], BinaryPrimitives.ReadUInt16BigEndian(command.AsSpan(2)));
                at += command.Length;
                byte[] payload = [];
                if (kind is 6 or 8)
                {
                    payload = data[at..(at + BinaryPrimitives.ReadUInt16BigEndian(command.AsSpan(kind == 6 ? 4 : 6)))];
                    at += payload.Length;
                }
                if ((command[0] & 0x80) != 0) Carry(true, Datagram([1, channel, command[2], command[3], command[2], command[3], data[6], data[7]]));
                if (kind == 1) _unanswered.Remove((channel, BinaryPrimitives.ReadUInt16BigEndian(command.AsSpan(4))));
                else if (kind == 3)
                {
                    _unanswered.Remove((0xFF, 1));
                    (IsConnected, Number) = (true, BinaryPrimitives.ReadUInt16BigEndian(command.AsSpan(4)));
                }
                else if (kind is 6 or 8 && (short)(sequence - _handled.GetValueOrDefault(channel)) > 0)
                {
                    _waiting[(channel, sequence)] = (payload, kind == 6 || BinaryPrimitives.ReadInt32BigEndian(command.AsSpan(8)) == BinaryPrimitives.ReadInt32BigEndian(command.AsSpan(12)) + 1);
                    while (_waiting.Remove((channel, (ushort)(_handled.GetValueOrDefault(channel) + 1)), out var next))
                    {
                        _handled[channel] = (ushort)(_handled.GetValueOrDefault(channel) + 1);
                        _partial.AddRange(next.Data);
                        if (!next.Last) continue;
                        Got.Enqueue([.. _partial]);
                        _partial.Clear();
                    }
                }
            }
        }

        public void Dispose()
        {
            _over = true;
            _thread.Join();
            _socket.Dispose();
        }
    }
}
