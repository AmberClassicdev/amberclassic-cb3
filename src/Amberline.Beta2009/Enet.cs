using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Amberline.Beta2009;

/// <summary>
/// The ENet 1.2 dialect of the 2009 game client, server side. The datagram header is 8 bytes: the session id the client chose (repeated
/// on every datagram), the peer id with bit 15 set when a sent time follows, and that sent time. Everything runs on one thread.
/// </summary>
internal sealed class EnetServer(int port, IPAddress? address = null)
{
    private const int Mtu = 996, HeaderSize = 8, FragmentHeader = 24, Window = 32 * 1024;
    private const byte Acknowledge = 1, Connect = 2, VerifyConnect = 3, Disconnect = 4, Ping = 5, SendReliable = 6, SendUnreliable = 7,
        SendFragment = 8, SendUnsequenced = 9, BandwidthLimit = 10, ThrottleConfigure = 11, NeedsAck = 0x80;
    private static readonly int[] CommandSizes = [0, 8, 40, 36, 8, 4, 6, 8, 24, 8, 12, 16];

    // What one stranger may cost: the game itself never comes near these.
    // A client may have 32 KB on its way (the window of its own code), so never more than MaxWaiting commands of a packet's 8 bytes.
    private const int MaxPeers = 64, MaxPeersPerAddress = 16, MaxWaiting = 4096, MaxWaitingBytes = 2 * Window, MaxMessage = 64 * 1024, UnverifiedTime = 8000;
    /// <summary>
    /// When a client counts as lost, in milliseconds. Its own code gives up after 30 s without an answer (enet_protocol_check_timeouts): the server waits
    /// a little longer, so that it never lets go of a client that is still there.
    /// </summary>
    private const int LostAfter = 35_000;
    /// <summary>The client says something every half second at least. After this silence its address may have changed, or a new client may have its port.</summary>
    private const int Quiet = 1500;
    private const int MaxDatagramsAtOnce = 256;
    /// <summary>Without any answer for this long, the line of a client is down: only its first few packets are repeated, to find out when it works again.</summary>
    private const int DownAfter = 2000, Probes = 4, ProbeEvery = 250;
    private const byte MaxChannel = 7, NoChannel = 0xFF;

    private readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private readonly Dictionary<IPEndPoint, Peer> _peers = [];
    /// <summary>The same by the number each client was given.</summary>
    private readonly Peer?[] _numbered = new Peer?[MaxPeers];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _posted = new();

    public Action<Peer>? Connected;
    public Action<Peer, byte, byte[]>? Received;
    public Action<Peer>? Disconnected;
    public Action? Tick { get; set; }
    /// <summary>The time of the game, noted on everything that is sent: it tells later what a lost client has not received.</summary>
    public Func<float>? GameTime { get; set; }

    private Thread? _thread;
    private volatile bool _stopping;

    public void Start()
    {
        _socket.ReceiveBufferSize = 1 << 20; // the clients go on sending while the server computes
        _socket.Bind(new IPEndPoint(address ?? IPAddress.Loopback, port));
        if (OperatingSystem.IsWindows()) _socket.IOControl(unchecked((int)0x9800000C), [0, 0, 0, 0], null); // a closed client must not fail our receive
        _thread = new Thread(Run) { IsBackground = true, Name = "game network" };
        _thread.Start();
    }

    /// <summary>Ends the server and frees its port. Returns once the network thread has stopped.</summary>
    public void Stop()
    {
        _stopping = true;
        if (_thread is { } thread && thread != Thread.CurrentThread) thread.Join();
        _socket.Dispose();
    }

    /// <summary>Runs an action on the network thread.</summary>
    public void Post(Action action) => _posted.Enqueue(action);

    private void Run()
    {
        using var _ = new PreciseWaits();
        var buffer = new byte[4096];
        while (!_stopping)
        {
            // Whatever fails, the other parts and the other clients go on.
            Try(() => { while (_posted.TryDequeue(out var action)) action(); });
            Try(() => { if (_socket.Poll(5000, SelectMode.SelectRead)) Receive(buffer); });
            Try(() => Tick?.Invoke());
            foreach (var peer in _peers.Values.ToArray())
                Try(() => { if (peer.Broken || !peer.Flush()) Drop(peer); });
        }
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (SocketException) { }
        catch (Exception error) { Log.Write("game", $"error: {error.Message} {error.StackTrace?.Split('\n').FirstOrDefault()}"); }
    }

    /// <summary>Reads all that has arrived. The limit keeps the game going when somebody floods the port.</summary>
    private void Receive(byte[] buffer)
    {
        // Not "Available > 0": an empty datagram, which anybody can send, has no bytes and would never be taken from the queue.
        for (var i = 0; i < MaxDatagramsAtOnce && _socket.Poll(0, SelectMode.SelectRead); i++)
        {
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            int length;
            try { length = _socket.ReceiveFrom(buffer, ref from); }
            catch (SocketException) { continue; } // larger than any datagram of the game
            Try(() => Handle((IPEndPoint)from, buffer.AsSpan(0, length)));
        }
    }

    /// <summary>Windows wakes a waiting program every 15.6 ms only, unless it asks for better. The steps of the game are 33 ms apart.</summary>
    private sealed class PreciseWaits : IDisposable
    {
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint milliseconds);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint milliseconds);
        public PreciseWaits() { if (OperatingSystem.IsWindows()) _ = timeBeginPeriod(1); }
        public void Dispose() { if (OperatingSystem.IsWindows()) _ = timeEndPeriod(1); }
    }

    private void Handle(IPEndPoint from, ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize) return;
        var session = data[..4].ToArray();
        var hasTime = (data[4] & 0x80) != 0;
        var time = hasTime ? BinaryPrimitives.ReadUInt16BigEndian(data[6..]) : (ushort)0;
        var at = hasTime ? 8 : 6;
        if (at + 4 > data.Length) return;
        var connects = (data[at] & 0x0F) == Connect;
        if (_peers.TryGetValue(from, out var peer))
        {
            var isSame = peer.Session.AsSpan().SequenceEqual(session);
            if (!isSame && !connects) return;
            // Every client chooses the same session number (41: it never seeds its random numbers), so a new one on a known address is told by the silence before.
            if (connects && (!isSame || peer.Verified && peer.Silence > Quiet)) { Drop(peer); peer = null; }
        }
        else if (!connects) peer = Moved(from, session, (data[4] & 0x7F) << 8 | data[5]);
        peer?.Heard();
        while (at + 4 <= data.Length)
        {
            var kind = data[at] & 0x0F;
            if (peer is { Broken: true } || kind is 0 or > 11 || at + CommandSizes[kind] > data.Length) return;
            var command = data.Slice(at, CommandSizes[kind]);
            var channel = command[1];
            var sequence = BinaryPrimitives.ReadUInt16BigEndian(command[2..]);
            if (channel is > MaxChannel and not NoChannel) return;
            at += command.Length;
            if (peer is null)
            {
                if (kind != Connect || _peers.Keys.Count(a => a.Address.Equals(from.Address)) >= MaxPeersPerAddress) return;
                if (_peers.Count >= MaxPeers)
                {
                    // Players keep their place: somebody who never showed a key makes room, from the address that takes the most.
                    if (_peers.Values.Where(p => p.State is null).GroupBy(p => p.Address.Address).MaxBy(g => g.Count()) is not { } strangers) return;
                    Drop(strangers.MinBy(p => p.Since)!);
                }
                var number = Array.IndexOf(_numbered, null);
                _peers[from] = _numbered[number] = peer = new Peer(this, from, session, (ushort)number, command);
            }
            var payload = ReadOnlySpan<byte>.Empty;
            if (kind is SendReliable or SendUnreliable or SendFragment or SendUnsequenced)
            {
                int size = BinaryPrimitives.ReadUInt16BigEndian(command[(kind == SendReliable ? 4 : 6)..]);
                if (at + size > data.Length) return;
                payload = data.Slice(at, size);
                at += size;
            }
            if ((command[0] & NeedsAck) != 0) peer.Ack(channel, sequence, time);
            switch (kind)
            {
                case Acknowledge:
                    if (peer.Acked(channel, BinaryPrimitives.ReadUInt16BigEndian(command[4..]), BinaryPrimitives.ReadUInt16BigEndian(command[6..]))) Connected?.Invoke(peer);
                    break;
                case Disconnect: peer.SaidGoodbye = true; peer.Flush(); Drop(peer); return;
                case SendReliable: peer.Arrived(channel, sequence, sequence, payload.ToArray(), 1, 0); break;
                case SendFragment:
                    peer.Arrived(channel, sequence, BinaryPrimitives.ReadUInt16BigEndian(command[4..]), payload.ToArray(),
                        BinaryPrimitives.ReadInt32BigEndian(command[8..]), BinaryPrimitives.ReadInt32BigEndian(command[12..]));
                    break;
                case SendUnreliable or SendUnsequenced: Received?.Invoke(peer, channel, payload.ToArray()); break;
            }
        }
    }

    /// <summary>
    /// A router may give a player another port during the game. The client goes on without knowing, with the number the server gave it. As the library
    /// of the client does it, only the port may change: the session number is no secret, so another address has to connect again and show its key.
    /// </summary>
    private Peer? Moved(IPEndPoint to, byte[] session, int id)
    {
        if (id >= MaxPeers || _numbered[id] is not { Verified: true, Silence: > Quiet } peer || !peer.Address.Address.Equals(to.Address) || !peer.Session.AsSpan().SequenceEqual(session)) return null;
        Log.Write("game", $"client {peer.Address} goes on from port {to.Port}");
        _peers.Remove(peer.Address);
        peer.Address = to;
        return _peers[to] = peer;
    }

    private void Drop(Peer peer)
    {
        if (!_peers.Remove(peer.Address)) return;
        _numbered[peer.Id] = null;
        if (peer.Verified) Disconnected?.Invoke(peer);
    }

    internal sealed class Peer
    {
        private sealed class Sent(byte channel, ushort sequence, byte[] bytes) { public byte Channel = channel; public ushort Sequence = sequence; public byte[] Bytes = bytes; public long FirstAt, LastAt, Wait; public float Time; public int Tries; }
        private sealed class ChannelState
        {
            public ushort OutReliable, OutUnreliable, In;
            public int WaitingBytes;
            public readonly Dictionary<ushort, byte[]> Waiting = [];
            public readonly List<byte> Partial = [];
            public readonly Dictionary<ushort, bool> LastPart = [];
        }

        private readonly EnetServer _server;
        private readonly Dictionary<byte, ChannelState> _channels = [];
        private readonly LinkedList<Sent> _inFlight = [];
        private readonly Queue<Sent> _queued = new();
        private readonly List<byte[]> _outgoing = [];
        private readonly ushort _remoteId;
        private bool _verified;
        private long _heardAt, _answeredAt;
        /// <summary>Round trip and its usual variation, in milliseconds, reckoned as the client does. Half a second until the first answer.</summary>
        private double _roundTrip = 500, _variation;
        private bool _measured;
        /// <summary>From our word to the answer of the client, in seconds; 0 as long as nothing is known.</summary>
        public float RoundTrip => _measured ? (float)_roundTrip / 1000 : 0;

        /// <summary>This client sent something no client of the game sends. It is let go.</summary>
        public bool Broken { get; set; }
        /// <summary>The client closed the connection itself; otherwise it was lost.</summary>
        public bool SaidGoodbye { get; set; }
        public bool Verified => _verified;

        /// <summary>The number the client puts on its datagrams.</summary>
        public ushort Id { get; }
        public IPEndPoint Address { get; internal set; }
        /// <summary>When the client connected, in milliseconds of the server.</summary>
        internal long Since { get; }
        /// <summary>For how many milliseconds nothing came from this client.</summary>
        internal long Silence => _server._clock.ElapsedMilliseconds - _heardAt;
        internal void Heard() => _heardAt = _server._clock.ElapsedMilliseconds;
        public byte[] Session { get; }
        /// <summary>Whatever the game attaches to the connection.</summary>
        public object? State { get; set; }

        public Peer(EnetServer server, IPEndPoint address, byte[] session, ushort id, ReadOnlySpan<byte> connect)
        {
            (_server, Address, Session, Id, Since) = (server, address, session, id, server._clock.ElapsedMilliseconds);
            _heardAt = _answeredAt = Since;
            _remoteId = BinaryPrimitives.ReadUInt16BigEndian(connect[4..]);
            var reply = new byte[36];
            reply[0] = VerifyConnect | NeedsAck;
            reply[1] = 0xFF;
            BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(2), 1);
            BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(4), id);
            BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(6), Mtu);
            BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(8), 0x8000);
            connect.Slice(12, 4).CopyTo(reply.AsSpan(12)); // channel count
            connect.Slice(24, 12).CopyTo(reply.AsSpan(24)); // throttle settings: the client refuses other values than its own
            _queued.Enqueue(new Sent(0xFF, 1, reply));
        }

        private long? _closesAt;
        private const long ClosingTime = 3000;
        /// <summary>Closes the connection after all that was sent. The client gets the reason and tells its player.</summary>
        public void Close(uint reason)
        {
            if (_closesAt is not null) return;
            _closesAt = _server._clock.ElapsedMilliseconds + ClosingTime;
            var command = new byte[8];
            (command[0], command[1]) = (Disconnect | NeedsAck, NoChannel);
            BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(2), ClosingNumber);
            BinaryPrimitives.WriteUInt32BigEndian(command.AsSpan(4), reason);
            _queued.Enqueue(new Sent(NoChannel, ClosingNumber, command));
        }

        private const ushort ClosingNumber = 2; // the answer to the connection was number 1

        private ChannelState Channel(byte channel) => _channels.TryGetValue(channel, out var state) ? state : _channels[channel] = new();

        public void Send(byte channel, byte[] data, bool reliable = true)
        {
            var state = Channel(channel);
            const int part = Mtu - HeaderSize - FragmentHeader;
            if (!reliable && data.Length <= part)
            {
                var command = new byte[8 + data.Length];
                (command[0], command[1]) = (SendUnreliable, channel);
                BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(2), state.OutReliable);
                BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(4), ++state.OutUnreliable);
                BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(6), (ushort)data.Length);
                data.CopyTo(command, 8);
                _outgoing.Add(command);
                return;
            }
            state.OutUnreliable = 0;
            if (data.Length <= part)
            {
                var command = new byte[6 + data.Length];
                (command[0], command[1]) = (SendReliable | NeedsAck, channel);
                BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(2), ++state.OutReliable);
                BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(4), (ushort)data.Length);
                data.CopyTo(command, 6);
                Queue(new Sent(channel, state.OutReliable, command));
                return;
            }
            var count = (data.Length + part - 1) / part;
            var start = (ushort)(state.OutReliable + 1);
            for (var i = 0; i < count; i++)
            {
                var piece = data.AsSpan(i * part, Math.Min(part, data.Length - i * part));
                var command = new byte[FragmentHeader + piece.Length];
                (command[0], command[1]) = (SendFragment | NeedsAck, channel);
                BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(2), ++state.OutReliable);
                BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(4), start);
                BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(6), (ushort)piece.Length);
                BinaryPrimitives.WriteInt32BigEndian(command.AsSpan(8), count);
                BinaryPrimitives.WriteInt32BigEndian(command.AsSpan(12), i);
                BinaryPrimitives.WriteInt32BigEndian(command.AsSpan(16), data.Length);
                BinaryPrimitives.WriteInt32BigEndian(command.AsSpan(20), i * part);
                piece.CopyTo(command.AsSpan(FragmentHeader));
                Queue(new Sent(channel, state.OutReliable, command));
            }
        }

        private void Queue(Sent sent)
        {
            sent.Time = _server.GameTime?.Invoke() ?? 0;
            _queued.Enqueue(sent);
        }

        /// <summary>
        /// The game time of the first packet on a channel that the client has not acknowledged, or null when it has them all. It handles the packets
        /// of a channel in order, so it knows all that was sent before, and none of what came after a packet that is missing.
        /// </summary>
        public float? MissesFrom(byte channel) => _inFlight.Concat(_queued).Where(s => s.Channel == channel).Select(s => (float?)s.Time).Min();

        internal void Ack(byte channel, ushort sequence, ushort time)
        {
            var command = new byte[8];
            (command[0], command[1]) = (Acknowledge, channel);
            BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(2), sequence);
            BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(4), sequence);
            BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(6), time);
            _outgoing.Add(command);
        }

        /// <summary>True when this acknowledges the connection itself.</summary>
        internal bool Acked(byte channel, ushort sequence, ushort time)
        {
            var now = _server._clock.ElapsedMilliseconds;
            for (var node = _inFlight.First; node is not null; node = node.Next)
            {
                if (node.Value.Channel != channel || node.Value.Sequence != sequence) continue;
                // The answer carries the time of the very datagram it answers, also when that was a repeat.
                Measure(Math.Min((ushort)(now - time), now - node.Value.FirstAt));
                // The line works again: all that waited goes at once.
                if (now - Math.Max(_inFlight.First!.Value.FirstAt, _answeredAt) > DownAfter) foreach (var sent in _inFlight) (sent.Wait, sent.Tries) = (0, 0);
                _answeredAt = now;
                _inFlight.Remove(node);
                break;
            }
            if (_closesAt is not null && channel == NoChannel && sequence == ClosingNumber) Broken = true;
            if (_verified || channel != 0xFF) return false;
            return _verified = true;
        }

        private void Measure(double roundTrip)
        {
            if (!_measured) (_measured, _roundTrip, _variation) = (true, roundTrip, roundTrip / 2);
            var off = roundTrip - _roundTrip;
            _roundTrip += off / 8;
            _variation += (Math.Abs(off) - _variation) / 4;
        }

        /// <summary>
        /// How long to wait for an answer before sending again. Everything on a channel waits for a lost packet, and the champions with it, so the first
        /// two repeats come quickly; after that the line is down or full, and each wait is twice the one before.
        /// </summary>
        private long Patience(int tries)
        {
            var usual = Math.Max(50, _roundTrip + Math.Max(20, 4 * _variation));
            return (long)Math.Min(Math.Max(1000, usual), usual * (1 << Math.Clamp(tries - 1, 0, 5)));
        }

        /// <summary>Reliable data: delivered in order, and joined back when it came in fragments.</summary>
        internal void Arrived(byte channel, ushort sequence, ushort start, byte[] data, int count, int number)
        {
            var state = Channel(channel);
            var ahead = (short)(sequence - state.In);
            if (ahead <= 0) return;
            if (!state.Waiting.TryAdd(sequence, data)) return;
            if (ahead > MaxWaiting || (state.WaitingBytes += data.Length) > MaxWaitingBytes) { Broken = true; return; }
            state.LastPart[sequence] = number == count - 1;
            while (state.Waiting.Remove((ushort)(state.In + 1), out var next))
            {
                state.In++;
                state.WaitingBytes -= next.Length;
                state.Partial.AddRange(next);
                if (state.Partial.Count > MaxMessage) { Broken = true; return; }
                state.LastPart.Remove(state.In, out var last);
                if (!last) continue;
                var whole = state.Partial.ToArray();
                state.Partial.Clear();
                _server.Received?.Invoke(this, channel, whole);
            }
        }

        /// <summary>Sends what waits and repeats what was not acknowledged. False when the client stopped answering.</summary>
        internal bool Flush()
        {
            var now = _server._clock.ElapsedMilliseconds;
            if (!_verified && now - Since > UnverifiedTime) return false;
            var unanswered = _inFlight.First is { } oldest ? now - Math.Max(oldest.Value.FirstAt, _answeredAt) : 0;
            if (now > _closesAt) return false;
            if (Silence > LostAfter || unanswered > LostAfter) return false;
            var isDown = unanswered > DownAfter;
            foreach (var sent in isDown ? _inFlight.Take(Probes) : _inFlight)
            {
                if (now - sent.LastAt < (isDown ? ProbeEvery : sent.Wait)) continue;
                (sent.LastAt, sent.Tries) = (now, sent.Tries + 1);
                sent.Wait = Patience(sent.Tries);
                _outgoing.Add(sent.Bytes);
            }
            var flying = _inFlight.Sum(s => s.Bytes.Length);
            while (_queued.Count > 0 && flying < Window && !isDown)
            {
                var sent = _queued.Dequeue();
                sent.FirstAt = sent.LastAt = now;
                sent.Wait = Patience(0);
                flying += sent.Bytes.Length;
                _inFlight.AddLast(sent);
                _outgoing.Add(sent.Bytes);
            }
            if (_outgoing.Count == 0) return true;
            var datagram = new List<byte>(Mtu);
            var commands = 0;
            foreach (var command in _outgoing)
            {
                if (datagram.Count + command.Length > Mtu || commands == 32) Emit();
                if (datagram.Count == 0)
                {
                    datagram.AddRange(Session);
                    datagram.AddRange([(byte)(_remoteId >> 8 | 0x80), (byte)_remoteId, (byte)(now >> 8), (byte)now]);
                }
                datagram.AddRange(command);
                commands++;
            }
            Emit();
            _outgoing.Clear();
            return true;

            void Emit()
            {
                // A datagram that the system refuses is like one lost on the way.
                try { if (datagram.Count > 0) _server._socket.SendTo(datagram.ToArray(), Address); }
                catch (SocketException) { }
                datagram.Clear();
                commands = 0;
            }
        }
    }
}
