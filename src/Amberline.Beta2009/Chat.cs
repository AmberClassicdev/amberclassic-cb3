using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using System.Xml;
using System.Xml.Linq;

namespace Amberline.Beta2009;

/// <summary>
/// The chat of the 2009 lobby client: the part of XMPP its library (XIFF) uses. Chat rooms, private messages, friends, and the
/// invitations to games. Who sends a message is always written by the server, and what is passed on is written anew, so a client
/// can neither speak for another nor reach the others' screens with anything but text.
/// </summary>
internal sealed partial class Chat(IPEndPoint address, AccountStore accounts, FriendStore friends) : IAsyncDisposable
{
    private const string Domain = "pvp.net", Rooms = "conference." + Domain, PubSub = "pubsub." + Domain, Resource = "xiff";
    private const string UserRooms = "http://jabber.org/protocol/muc#user", PubSubSpace = "http://jabber.org/protocol/pubsub";
    private const int MaxConnections = 512, MaxText = 1000, MaxRoomsPerUser = 30, MaxPerRoom = 200, MaxWaiting = 1000, MaxNodesPerUser = 4, LoginSeconds = 30;
    private const double MessagesPerSecond = 5, MessageBurst = 60;
    private const int MaxInvited = 12;

    /// <summary>Subjects the clients send each other. SYSTEM_ALERT, which opens a window in the name of the server, is not one of them.</summary>
    private static readonly HashSet<string> Subjects =
    [
        "PRACTICE_GAME_INVITE", "PRACTICE_GAME_INVITE_ACCEPT", "PRACTICE_GAME_INVITE_ACCEPT_ACK", "PRACTICE_GAME_JOIN", "PRACTICE_GAME_JOIN_ACK", "PRACTICE_GAME_OWNER_CHANGE",
        "NORMAL_GAME_INVITE", "NORMAL_GAME_INVITE_ACCEPT", "NORMAL_GAME_INVITE_ACCEPT_ACK", "RANKED_GAME_INVITE", "RANKED_GAME_INVITE_ACCEPT", "RANKED_GAME_INVITE_ACCEPT_ACK",
        "GAME_INVITE_REJECT", "GAME_INVITE_REJECT_GAME_FULL", "GAME_INVITE_OWNER_CANCEL", "GAME_INVITE_CANCEL", "GAME_MSG_OUT_OF_SYNC", "NORMAL_GAME_USER_QUIT", "RANKED_GAME_USER_QUIT",
        "VERIFY_INVITEE", "VERIFY_INVITEE_ACK", "VERIFY_INVITEE_NAK", "VERIFY_INVITEE_RESET",
    ];

    private sealed class User(TcpClient socket)
    {
        public TcpClient Socket { get; } = socket;
        public Channel<string> Waiting { get; } = System.Threading.Channels.Channel.CreateBounded<string>(MaxWaiting);
        public Session? Session { get; set; }
        /// <summary>Known by its address: messages can reach it.</summary>
        public bool Bound { get; set; }
        /// <summary>What the friends see, once the client said it is there.</summary>
        public string? Presence { get; set; }
        /// <summary>The client asked for its list of friends: from now on it takes changes to it.</summary>
        public bool HasList { get; set; }
        public Dictionary<string, string> RoomPresence { get; } = [];
        public Account Account => Session!.Account;
        public string Address => $"{Account.InternalName}@{Domain}/{Resource}";
        /// <summary>The groups chosen for names that are not in the list yet: the request to be friends comes after.</summary>
        public Dictionary<int, string> Groups { get; } = [];
        public double Budget { get; set; } = MessageBurst;
        public long BudgetAt { get; set; } = Environment.TickCount64;

        public void Send(string xml) { if (!Waiting.Writer.TryWrite(xml)) Close(); }
        public void Close() { Waiting.Writer.TryComplete(); Socket.Dispose(); }
    }

    private sealed class Room { public string Subject { get; set; } = ""; public List<User> Users { get; } = []; }
    private sealed class Node(Account owner) { public Account Owner { get; } = owner; public HashSet<Account> Readers { get; } = []; public string? Item { get; set; } }

    private readonly TcpListener _listener = new(address);
    private readonly List<User> _connections = [];
    private readonly Dictionary<int, User> _users = [];
    private readonly Dictionary<string, Room> _rooms = [];
    private readonly Dictionary<string, Node> _nodes = [];
    private readonly Lock _gate = new();

    /// <summary>The login a chat password belongs to.</summary>
    public required Func<string, Session?> FindSession { get; init; }

    /// <summary>Whether a token belongs to a login whose lobby connection is lost for now. The chat of a client can be back before its lobby.</summary>
    public Func<string, bool> IsExpected { get; init; } = _ => false;
    public required Func<Account, string, bool> MayEnterRoom { get; init; }
    /// <summary>Whether a connection is let in at all.</summary>
    public Func<IPEndPoint?, bool> Accepts { get; init; } = _ => true;

    public IPEndPoint EndPoint => (IPEndPoint)_listener.LocalEndpoint;

    public void Start()
    {
        _listener.Start();
        _ = AcceptAll();
    }

    public ValueTask DisposeAsync()
    {
        _listener.Stop();
        lock (_gate) foreach (var user in _connections.ToArray()) user.Close();
        return ValueTask.CompletedTask;
    }

    /// <summary>The login behind a chat connection is over.</summary>
    public void Disconnect(Session session)
    {
        lock (_gate) if (_users.TryGetValue(session.Account.Id, out var user) && user.Session == session) user.Close();
    }

    /// <summary>Opens a message box in the menu of a player, or of everybody. False when nobody is there.</summary>
    public bool Alert(Account? account, string text)
    {
        lock (_gate)
        {
            var to = _users.Values.Where(u => u.Bound && (account is null || u.Account == account)).ToArray();
            foreach (var user in to) user.Send($"<message type=\"normal\" from=\"{Domain}\" to=\"{user.Address}\"><subject>SYSTEM_ALERT</subject><body>{ChatFramer.Escape(Limit(text, MaxText))}</body></message>");
            return to.Length > 0;
        }
    }

    /// <summary>The account is deleted: its list of friends goes, and it leaves the lists of the others.</summary>
    public void Forget(Account account)
    {
        lock (_gate)
        {
            _everyoneUntil = long.MinValue;
            if (EverybodyIsFriends) foreach (var user in _users.Values.Where(u => u.HasList && u.Account != account)) Push(user.Account.Id, $"<item jid=\"{account.InternalName}@{Domain}\" subscription=\"remove\"/>");
            friends.Forget(account.Id);
        }
    }

    // Connections

    private async Task AcceptAll()
    {
        while (true)
        {
            TcpClient socket;
            try { socket = await _listener.AcceptTcpClientAsync(); }
            catch (Exception error) when (error is ObjectDisposedException or InvalidOperationException) { return; }
            catch (SocketException) { if (!_listener.Server.IsBound) return; continue; }
            var user = new User(socket);
            lock (_gate)
            {
                if (_connections.Count >= MaxConnections || !Accepts(socket.Client.RemoteEndPoint as IPEndPoint)) { socket.Dispose(); continue; }
                _connections.Add(user);
            }
            _ = Task.Run(() => Serve(user));
        }
    }

    private async Task Serve(User user)
    {
        try
        {
            user.Socket.NoDelay = true;
            var stream = user.Socket.GetStream();
            var writing = Write(user, stream);
            _ = Task.Delay(LoginSeconds * 1000).ContinueWith(_ => { if (!user.Bound) user.Close(); }, TaskScheduler.Default);
            var (bytes, chars, decoder, framer) = (new byte[4096], new char[4097], new UTF8Encoding(false).GetDecoder(), new ChatFramer());
            while (true)
            {
                var read = await stream.ReadAsync(bytes);
                if (read == 0) break;
                var count = decoder.GetChars(bytes, 0, read, chars, 0);
                var over = false;
                foreach (var piece in framer.Read(new string(chars, 0, count)))
                    if (!Handle(user, piece)) { over = true; break; }
                if (over) break;
            }
            // Let the last words out.
            user.Waiting.Writer.TryComplete();
            await writing.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or SocketException or TimeoutException) { }
        catch (Exception error) { Log.Write("chat", $"{Name(user)} disconnected: {error.GetType().Name} {error.Message}"); }
        finally
        {
            user.Close();
            lock (_gate) { _connections.Remove(user); Leave(user); }
        }
    }

    private static string Name(User user) => user.Session?.Account.Name ?? "a stranger";

    private static async Task Write(User user, NetworkStream stream)
    {
        try
        {
            await foreach (var xml in user.Waiting.Reader.ReadAllAsync())
                await stream.WriteAsync(Encoding.UTF8.GetBytes(xml)).AsTask().WaitAsync(TimeSpan.FromSeconds(20));
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or SocketException or TimeoutException) { user.Close(); }
    }

    private void Leave(User user)
    {
        if (user.Session is null || !_users.TryGetValue(user.Account.Id, out var known) || known != user) return;
        _users.Remove(user.Account.Id);
        foreach (var room in user.RoomPresence.Keys.ToArray()) LeaveRoom(user, room);
        ToFriends(user, "unavailable");
        foreach (var (path, node) in _nodes.ToArray()) if (node.Owner == user.Account) _nodes.Remove(path); else node.Readers.Remove(user.Account);
        Log.Write("chat", $"{user.Account.Name} left");
    }

    // Messages of a client

    /// <summary>False when the conversation is over.</summary>
    private bool Handle(User user, string piece)
    {
        if (piece == "</stream>") { user.Send("</stream:stream>"); return false; }
        if (piece.StartsWith("<stream:stream", StringComparison.Ordinal)) { Open(user); return true; }
        var message = ChatFramer.Parse(piece);
        if (user.Session is null) return LogIn(user, message);
        var now = Environment.TickCount64;
        user.Budget = Math.Min(MessageBurst, user.Budget + (now - user.BudgetAt) / 1000d * MessagesPerSecond);
        user.BudgetAt = now;
        if (--user.Budget < -MessageBurst) { Log.Write("chat", $"{user.Account.Name} sends too much: disconnected"); return false; }
        if (user.Budget < 0) return true; // too fast: not passed on
        lock (_gate)
        {
            switch (message.Name.LocalName)
            {
                case "iq": Query(user, message); break;
                case "presence" when user.Bound: Presence(user, message); break;
                case "message" when user.Bound: Message(user, message); break;
            }
        }
        return true;
    }

    private static void Open(User user) => user.Send($"<?xml version=\"1.0\"?><stream:stream xmlns=\"jabber:client\" xmlns:stream=\"http://etherx.jabber.org/streams\" id=\"{Guid.NewGuid():N}\" from=\"{Domain}\" version=\"1.0\">"
        + (user.Session is null
            ? "<stream:features><mechanisms xmlns=\"urn:ietf:params:xml:ns:xmpp-sasl\"><mechanism>PLAIN</mechanism></mechanisms></stream:features>"
            : "<stream:features><bind xmlns=\"urn:ietf:params:xml:ns:xmpp-bind\"/><session xmlns=\"urn:ietf:params:xml:ns:xmpp-session\"/></stream:features>"));

    private bool LogIn(User user, XElement message)
    {
        if (message.Name.LocalName != "auth") return false;
        // address, name and password, separated by zeros. The password is the token of the lobby login: it says by itself who this is.
        string[] parts;
        try { parts = Encoding.UTF8.GetString(Convert.FromBase64String(message.Value.Trim())).Split('\0'); }
        catch (FormatException) { parts = []; }
        for (var left = 200; left > 0 && parts.Length == 3 && FindSession(parts[2]) is null && IsExpected(parts[2]); left--) Thread.Sleep(100);
        if (parts.Length != 3 || FindSession(parts[2]) is not { } session)
        {
            Log.Write("chat", "login refused");
            user.Send("<failure xmlns=\"urn:ietf:params:xml:ns:xmpp-sasl\"><not-authorized/></failure>");
            return false;
        }
        user.Session = session;
        user.Send("<success xmlns=\"urn:ietf:params:xml:ns:xmpp-sasl\"/>");
        return true;
    }

    private void Query(User user, XElement query)
    {
        var id = ChatFramer.Escape(Limit((string?)query.Attribute("id"), 100));
        var isSet = (string?)query.Attribute("type") == "set";
        if ((string?)query.Attribute("type") is not ("get" or "set")) return; // an answer to one of ours
        var body = query.Elements().FirstOrDefault();
        var space = body?.Name.NamespaceName ?? "";
        var to = (string?)query.Attribute("to");
        string? result = null;
        switch (body?.Name.LocalName)
        {
            case "bind":
                if (!user.Bound)
                {
                    if (FindSession(user.Session!.Token) != user.Session) { user.Close(); return; } // the login ended meanwhile
                    if (_users.Remove(user.Account.Id, out var previous)) { _users[user.Account.Id] = previous; Leave(previous); previous.Close(); }
                    _users[user.Account.Id] = user;
                    user.Bound = true;
                    Log.Write("chat", $"{user.Account.Name} joined");
                }
                result = $"<bind xmlns=\"urn:ietf:params:xml:ns:xmpp-bind\"><jid>{user.Address}</jid></bind>";
                break;
            case "session": result = ""; break;
            case "query" when user.Bound && space == "jabber:iq:roster":
                if (isSet) { user.Send($"<iq type=\"result\" id=\"{id}\"/>"); foreach (var item in body.Elements().Take(5)) EditFriend(user, item); return; }
                var mine = friends.Of(user.Account.Id);
                user.HasList = true;
                result = "<query xmlns=\"jabber:iq:roster\">" + string.Concat((EverybodyIsFriends ? EverybodyBut(user.Account.Id) : mine.Friends.Keys.Concat(mine.Asked.Keys)).Select(f => Item(user.Account.Id, f))) + "</query>";
                break;
            case "pubsub" when user.Bound: if (Publish(user, body)) result = $"<pubsub xmlns=\"{PubSubSpace}\"/>"; break;
            case "query" when user.Bound && space.StartsWith("http://jabber.org/protocol/muc", StringComparison.Ordinal): result = ""; break;
        }
        var from = to is null ? "" : $" from=\"{ChatFramer.Escape(Limit(to, 200))}\"";
        user.Send(result is not null ? $"<iq type=\"result\" id=\"{id}\"{from}>{result}</iq>"
            : $"<iq type=\"error\" id=\"{id}\"{from}><error code=\"501\" type=\"cancel\"><feature-not-implemented xmlns=\"urn:ietf:params:xml:ns:xmpp-stanzas\"/></error></iq>");
    }

    private void Presence(User user, XElement presence)
    {
        var type = (string?)presence.Attribute("type");
        var to = (string?)presence.Attribute("to");
        if (to is not null && RoomOf(to) is { } room)
        {
            if (type == "unavailable") LeaveRoom(user, room);
            else if (type is null) EnterRoom(user, room, State(presence));
            return;
        }
        if (to is not null)
        {
            if (accounts.FindInternal(NodeOf(to)) is not { } other || other == user.Account) return;
            if (EverybodyIsFriends) return; // nothing to ask, and nobody to send away
            if (type == "subscribe") Ask(user.Account, other, user.Groups.GetValueOrDefault(other.Id, ""));
            else if (type == "subscribed") Agree(user.Account, other);
            else if (type is "unsubscribe" or "unsubscribed") Part(user.Account, other, refuse: type == "unsubscribed");
            return;
        }
        var first = user.Presence is null;
        user.Presence = type == "unavailable" ? null : State(presence);
        ToFriends(user, user.Presence is null ? "unavailable" : null);
        if (!first || user.Presence is null) return;
        var mine = friends.Of(user.Account.Id);
        foreach (var there in _users.Values.Where(u => u.Presence is not null && AreFriends(user, u))) user.Send($"<presence from=\"{there.Address}\" to=\"{user.Address}\">{there.Presence}</presence>");
        if (!EverybodyIsFriends) foreach (var asking in mine.Requests) user.Send(Request(asking, user));
    }

    /// <summary>The part of a presence that is passed on.</summary>
    private static string State(XElement presence)
    {
        var show = Child(presence, "show")?.Value;
        var status = Limit(Child(presence, "status")?.Value, 100);
        return (show is "chat" or "dnd" or "away" or "xa" ? $"<show>{show}</show>" : "") + (status.Length > 0 ? $"<status>{ChatFramer.Escape(status)}</status>" : "") + "<priority>5</priority>";
    }

    private void Message(User user, XElement message)
    {
        var (to, type) = ((string?)message.Attribute("to"), (string?)message.Attribute("type"));
        if (to is null) return;
        var id = (string?)message.Attribute("id") is { } given ? $" id=\"{ChatFramer.Escape(Limit(given, 100))}\"" : "";
        if (RoomOf(to) is { } name)
        {
            // A player who left a game, or was sent away, has no more say in its rooms.
            if (!_rooms.TryGetValue(name, out var room) || !room.Users.Contains(user) || !MayEnterRoom(user.Account, name)) return;
            if (type == "groupchat" && Child(message, "subject") is { } subject)
            {
                room.Subject = Limit(subject.Value.Replace("<", "", StringComparison.Ordinal).Replace(">", "", StringComparison.Ordinal), 100);
                ToRoom(room, there => SubjectOf(name, room, user.Account, there));
            }
            else if (type == "groupchat" && Child(message, "body")?.Value is { Length: > 0 } body)
            {
                var text = RoomText(body);
                Say(room, name, there => $"<message type=\"groupchat\"{id} from=\"{Seat(name, user.Account)}\" to=\"{there.Address}\"><body>{text}</body></message>");
            }
            else if (message.Descendants().FirstOrDefault(e => e.Name.LocalName == "invite") is { } invite && (string?)invite.Attribute("to") is { } invited && Reach(invited) is { } guest)
            {
                var reason = ChatFramer.Escape(Limit(Child(invite, "reason")?.Value, 200));
                guest.Send($"<message from=\"{name}@{Rooms}\" to=\"{guest.Address}\"><x xmlns=\"{UserRooms}\"><invite from=\"{user.Address}\"><reason>{reason}</reason></invite></x></message>");
            }
            return;
        }
        if (Reach(to) is not { } other || Child(message, "body")?.Value is not { } words) return;
        if (type == "chat") other.Send($"<message type=\"chat\"{id} from=\"{user.Address}\" to=\"{other.Address}\"><body>{ChatFramer.Escape(Limit(words, MaxText))}</body></message>");
        else if (type is null or "normal" && Child(message, "subject")?.Value is { } topic && Subjects.Contains(topic))
            other.Send($"<message type=\"normal\"{id} from=\"{user.Address}\" to=\"{other.Address}\"><subject>{topic}</subject><body>{ChatFramer.Escape(Limit(words, MaxText))}</body></message>");
    }

    /// <summary>What is said in a room. The client takes the CDATA marks off, then shows the rest as HTML: marks inside the text are written so that they show as they are.</summary>
    private static string RoomText(string body)
    {
        const string start = "<![CDATA[", end = "]]>";
        if (body.StartsWith(start, StringComparison.Ordinal) && body.EndsWith(end, StringComparison.Ordinal) && body.Length >= start.Length + end.Length) body = body[start.Length..^end.Length];
        var shown = Limit(body, MaxText).Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);
        return ChatFramer.Escape(start + shown.Replace("]]", "]&#93;", StringComparison.Ordinal) + end); // the client stops at the first "]]"
    }

    // Rooms

    private static string Seat(string room, Account account) => $"{room}@{Rooms}/{ChatFramer.Escape(account.Name)}";

    private void EnterRoom(User user, string name, string state)
    {
        if (user.RoomPresence.ContainsKey(name))
        {
            user.RoomPresence[name] = state;
            if (_rooms.TryGetValue(name, out var known)) ToRoom(known, there => InRoom(name, user, there));
            return;
        }
        var room = _rooms.GetValueOrDefault(name) ?? new();
        var refusal = !MayEnterRoom(user.Account, name) ? ("403", "forbidden") : user.RoomPresence.Count >= MaxRoomsPerUser || room.Users.Count >= MaxPerRoom ? ("503", "service-unavailable") : default;
        if (refusal.Item1 is not null)
        {
            user.Send($"<presence type=\"error\" from=\"{Seat(name, user.Account)}\" to=\"{user.Address}\"><error code=\"{refusal.Item1}\" type=\"auth\"><{refusal.Item2} xmlns=\"urn:ietf:params:xml:ns:xmpp-stanzas\"/></error></presence>");
            return;
        }
        _rooms[name] = room;
        user.RoomPresence[name] = state;
        foreach (var there in room.Users) user.Send(InRoom(name, there, user));
        room.Users.Add(user);
        ToRoom(room, there => InRoom(name, user, there)); // the newcomer's own comes last: the client then knows it is in
        if (room.Subject.Length > 0) user.Send(SubjectOf(name, room, user.Account, user));
    }

    private void LeaveRoom(User user, string name)
    {
        if (!user.RoomPresence.Remove(name) || !_rooms.TryGetValue(name, out var room)) return;
        ToRoom(room, there => $"<presence type=\"unavailable\" from=\"{Seat(name, user.Account)}\" to=\"{there.Address}\"><x xmlns=\"{UserRooms}\"><item affiliation=\"none\" role=\"none\" jid=\"{user.Address}\"/></x></presence>");
        room.Users.Remove(user);
        if (room.Users.Count == 0) _rooms.Remove(name);
    }

    private static string InRoom(string room, User who, User to) =>
        $"<presence from=\"{Seat(room, who.Account)}\" to=\"{to.Address}\">{who.RoomPresence[room]}<x xmlns=\"{UserRooms}\"><item affiliation=\"none\" role=\"participant\" jid=\"{who.Address}\"/></x></presence>";

    private static string SubjectOf(string name, Room room, Account author, User to) =>
        $"<message type=\"groupchat\" from=\"{Seat(name, author)}\" to=\"{to.Address}\"><subject>{ChatFramer.Escape(room.Subject)}</subject></message>";

    private static void ToRoom(Room room, Func<User, string> message) { foreach (var there in room.Users) there.Send(message(there)); }

    /// <summary>What is said in a room only goes to those who may be there now: somebody can have been in it before a game took it.</summary>
    private void Say(Room room, string name, Func<User, string> message) { foreach (var there in room.Users) if (MayEnterRoom(there.Account, name)) there.Send(message(there)); }

    // Friends. Unless the owner made everybody friends, nobody becomes one, or sees who is there, without the other's agreement.

    private bool AreFriends(User one, User other) => one.Account != other.Account && (EverybodyIsFriends || friends.Of(one.Account.Id).Friends.ContainsKey(other.Account.Id));

    private User? Online(int account) => _users.TryGetValue(account, out var user) && user.Presence is not null ? user : null;
    private User? Reach(string address) => accounts.FindInternal(NodeOf(address)) is { } account ? _users.GetValueOrDefault(account.Id) : null;

    /// <summary>Tells the friends about a player. The client fails on a presence that does not say to whom it goes.</summary>
    private void ToFriends(User user, string? type)
    {
        foreach (var there in _users.Values)
            if (there.Presence is not null && AreFriends(user, there))
                there.Send(type is null ? $"<presence from=\"{user.Address}\" to=\"{there.Address}\">{user.Presence}</presence>" : $"<presence type=\"{type}\" from=\"{user.Address}\" to=\"{there.Address}\"/>");
    }

    private string Item(int owner, int other)
    {
        if (accounts.Find(other) is not { } account) return "";
        var mine = friends.Of(owner);
        var (state, group) = EverybodyIsFriends ? ("subscription=\"both\"", mine.Groups.GetValueOrDefault(other) ?? mine.Friends.GetValueOrDefault(other, "")) : mine.Friends.TryGetValue(other, out var g) ? ("subscription=\"both\"", g) : ("subscription=\"none\" ask=\"subscribe\"", mine.Asked.GetValueOrDefault(other, ""));
        return $"<item jid=\"{account.InternalName}@{Domain}\" name=\"{ChatFramer.Escape(account.Name)}\" {state}>{(group.Length > 0 ? $"<group>{ChatFramer.Escape(group)}</group>" : "")}</item>";
    }

    private static string Request(int from, User to) => $"<presence type=\"subscribe\" from=\"{Account.InternalPrefix}{from}@{Domain}\" to=\"{to.Address}\"/>";

    private void Push(int owner, string item) =>
        _users.GetValueOrDefault(owner)?.Send($"<iq type=\"set\" id=\"push_{Guid.NewGuid():N}\"><query xmlns=\"jabber:iq:roster\">{item}</query></iq>");

    /// <summary>A change to the list: a new name in it, another group, or somebody taken out.</summary>
    private void EditFriend(User user, XElement item)
    {
        if (accounts.FindInternal(NodeOf((string?)item.Attribute("jid") ?? "")) is not { } other || other == user.Account) return;
        if ((string?)item.Attribute("subscription") == "remove") { if (!EverybodyIsFriends) Part(user.Account, other, refuse: false); return; }
        var mine = friends.Of(user.Account.Id);
        var group = Limit(Child(item, "group")?.Value, FriendStore.MaxGroup);
        if (EverybodyIsFriends) mine.Groups[other.Id] = group;
        else if (mine.Friends.ContainsKey(other.Id)) mine.Friends[other.Id] = group;
        else if (mine.Asked.ContainsKey(other.Id)) mine.Asked[other.Id] = group;
        else { if (user.Groups.Count < FriendStore.MaxFriends) user.Groups[other.Id] = group; return; } // the request that follows is what puts a name in the list
        friends.Save(user.Account.Id);
    }

    private void Ask(Account me, Account other, string group)
    {
        var (mine, theirs) = (friends.Of(me.Id), friends.Of(other.Id));
        if (mine.Friends.ContainsKey(other.Id)) { ShowFriend(me, other); return; }
        if (mine.Requests.Contains(other.Id)) { Agree(me, other); return; } // each asked the other
        if (mine.Friends.Count + mine.Asked.Count >= FriendStore.MaxFriends || theirs.Requests.Count >= FriendStore.MaxRequests) return;
        mine.Asked.TryAdd(other.Id, group);
        if (theirs.Requests.Add(me.Id) && Online(other.Id) is { } there) there.Send(Request(me.Id, there));
        friends.Save(me.Id, other.Id);
    }

    private void Agree(Account me, Account other)
    {
        var (mine, theirs) = (friends.Of(me.Id), friends.Of(other.Id));
        if (!mine.Requests.Remove(other.Id)) return; // the other did not ask: the client says yes in advance, and that is not a request
        if (theirs.Friends.Count >= FriendStore.MaxFriends || mine.Friends.Count >= FriendStore.MaxFriends) { friends.Save(me.Id); return; }
        theirs.Friends[me.Id] = theirs.Asked.Remove(me.Id, out var group) ? group : "";
        mine.Friends[other.Id] = mine.Asked.Remove(other.Id, out var own) ? own : "";
        theirs.Requests.Remove(me.Id);
        friends.Save(me.Id, other.Id);
        ShowFriend(me, other);
        ShowFriend(other, me);
    }

    private void Part(Account me, Account other, bool refuse)
    {
        var (mine, theirs) = (friends.Of(me.Id), friends.Of(other.Id));
        var asked = mine.Requests.Remove(other.Id);
        theirs.Requests.Remove(me.Id);
        var (gone, goneThere) = (mine.Friends.Remove(other.Id) | mine.Asked.Remove(other.Id), theirs.Friends.Remove(me.Id) | theirs.Asked.Remove(me.Id));
        if (!asked && !gone && !goneThere) return;
        friends.Save(me.Id, other.Id);
        if (refuse && asked && Online(other.Id) is { } there) there.Send($"<presence type=\"unsubscribed\" from=\"{me.InternalName}@{Domain}\" to=\"{there.Address}\"/>");
        Push(me.Id, $"<item jid=\"{other.InternalName}@{Domain}\" subscription=\"remove\"/>");
        Push(other.Id, $"<item jid=\"{me.InternalName}@{Domain}\" subscription=\"remove\"/>");
    }

    /// <summary>Tells a player about a friend: that they are one, and whether they are there.</summary>
    private void ShowFriend(Account me, Account other)
    {
        Push(me.Id, Item(me.Id, other.Id));
        if (_users.GetValueOrDefault(me.Id) is { } here && Online(other.Id) is { } there) here.Send($"<presence from=\"{there.Address}\" to=\"{here.Address}\">{there.Presence}</presence>");
    }

    // The list of those invited to a game: its owner publishes it, the invited read it.

    private bool Publish(User user, XElement body)
    {
        if (body.Elements().FirstOrDefault() is not { } action || (string?)action.Attribute("node") is not { Length: < 200 } path) return false;
        var home = $"/home/{Domain}/{user.Account.InternalName}";
        var isMine = path == home || path.StartsWith(home + "/", StringComparison.Ordinal);
        switch (action.Name.LocalName)
        {
            case "create" when isMine:
                if (_nodes.TryGetValue(path, out var old)) old.Item = null;
                else if (_nodes.Values.Count(n => n.Owner == user.Account) >= MaxNodesPerUser) return false;
                else _nodes[path] = new Node(user.Account);
                return true;
            case "delete" when isMine: return _nodes.Remove(path);
            case "publish" when isMine && _nodes.TryGetValue(path, out var node):
                node.Item = $"<item id=\"inviteGroup_1\">{string.Concat(action.Elements().Take(1).Elements().Take(MaxInvited + 1).Select(Entry))}</item>";
                foreach (var reader in node.Readers) SendItem(path, node, reader);
                return true;
            case "subscribe" when _nodes.TryGetValue(path, out var read):
                if (read.Readers.Count >= MaxInvited) return false;
                read.Readers.Add(user.Account);
                if (read.Item is not null) SendItem(path, read, user.Account);
                return true;
            case "unsubscribe": if (_nodes.TryGetValue(path, out var left)) left.Readers.Remove(user.Account); return true;
        }
        return false;
    }

    private void SendItem(string path, Node node, Account reader)
    {
        if (_users.GetValueOrDefault(reader.Id) is { } there)
            there.Send($"<message from=\"{PubSub}\" to=\"{there.Address}\"><event xmlns=\"{PubSubSpace}#event\"><items node=\"{ChatFramer.Escape(path)}\">{node.Item}</items></event></message>");
    }

    private static string Entry(XElement entry)
    {
        var kind = (string?)entry.Attribute("type") == "properties" ? "properties" : "roster";
        var fields = entry.Elements().Where(e => e.Name.LocalName is "jid" or "name" or "status" or "inviteId" or "teamSize").Take(5);
        return $"<entry type=\"{kind}\">{string.Concat(fields.Select(f => $"<{f.Name.LocalName}>{ChatFramer.Escape(Limit(f.Value, 100))}</{f.Name.LocalName}>"))}</entry>";
    }

    // Addresses and text

    private static string NodeOf(string address) => address.Split('@')[0];

    /// <summary>The room an address belongs to, or null. Room names are made of letters and digits.</summary>
    private static string? RoomOf(string address)
    {
        var at = address.IndexOf('@');
        if (at is < 1 or > 64 || !address.AsSpan(at + 1).StartsWith(Rooms, StringComparison.OrdinalIgnoreCase)) return null;
        var name = address[..at];
        return name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '\\') ? name : null;
    }

    private static XElement? Child(XElement parent, string name) => parent.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static string Limit(string? text, int length) => text is null ? "" : text.Length <= length ? text : text[..length];
}
