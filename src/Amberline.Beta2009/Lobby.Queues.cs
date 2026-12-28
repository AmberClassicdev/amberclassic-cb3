using System.Globalization;
using System.Security.Cryptography;
using RtmpSharp.IO;

namespace Amberline.Beta2009;

/// <summary>
/// The normal games: a player alone or an arranged team waits in a queue, and the server makes the teams. What the client asks and shows is its own;
/// how the server of 2009 put players together is not known. Here the first to come are the first to play. Everything runs under the lobby's lock.
/// </summary>
internal sealed partial class Lobby
{
    private const string NormalQueue = "NORMAL", FailedToStart = "FAILED_TO_START", MatchmakingException = "matchmaking.MatchmakingException";
    /// <summary>How many waiting groups are looked at for one game.</summary>
    private const int MaxLookedAt = 60;
    /// <summary>A team does not wait longer than this for a member whose connection is lost.</summary>
    private static readonly TimeSpan TeamWaits = TimeSpan.FromSeconds(60);

    /// <summary>Players who want to be in the same team: one, or the members of an arranged team.</summary>
    private sealed class Party(int size, List<Account> members)
    {
        /// <summary>The number of players in a team of the wanted game. It is also the number of the queue.</summary>
        public int Size { get; } = size;
        public List<Account> Members { get; } = members;
        public long Since { get; } = Environment.TickCount64;
        public long? IncompleteSince { get; set; }
    }

    private readonly List<Party> _waiting = [];
    /// <summary>The invitation to an arranged team that each player accepted last. Nobody is put in a team without it.</summary>
    private readonly Dictionary<Account, string> _acceptedTeam = [];
    /// <summary>Players whose team stopped waiting while they were away: their client still shows the queue.</summary>
    private readonly HashSet<Account> _lostTeams = [];
    private readonly Queue<long> _lastWaits = [];

    /// <summary>The team sizes of the normal games. Without any, the client keeps its two buttons for them closed.</summary>
    public IReadOnlyList<int> NormalTeamSizes { get; init; } = [];

    /// <summary>The maps that can be played: 1 is Summoner's Rift, 2 the same in winter.</summary>
    public IReadOnlyList<int> Maps { get; init; } = [1];

    private object? Matchmaking(Account me, string name, object?[] args, out Action? after)
    {
        after = null;
        switch (name)
        {
            case "matchmakerService.isMatchmakingEnabled": return NormalTeamSizes.Count > 0;
            // The client only shows the team sizes, and starts with the last one.
            case "matchmakerService.getAvailableQueues":
                return Wire.List(NormalTeamSizes.Select(size => (object?)Wire.Obj("matchmaking.GameQueueConfig", ("id", (double)size), ("name", $"{size}v{size}"), ("type", NormalQueue), ("numPlayersPerTeam", (double)size))));
            case "matchmakerService.getQueueInfo": return Queue(Number(At(args, 0)));
            case "matchmakerService.purgeFromQueues": LeaveQueue(me); return null;
            case "matchmakerService.acceptInviteForMatchmakingGame":
                if (NormalTeamSizes.Count == 0 || At(args, 0) is not string { Length: > 0 and <= 40 } invitation) throw new Refusal(MatchmakingException, "matchmaking_joinqueue_already_in");
                _acceptedTeam[me] = invitation;
                return null;
            case "matchmakerService.attachToGame": return Attach(Number(At(args, 0)), [me], out after);
            case "matchmakerService.attachTeamToGame":
                var (others, team) = (Argument<System.Collections.IEnumerable>(args, 1), At(args, 2) as string);
                List<Account> members = [me];
                foreach (var number in others.Cast<object?>().Take(Game.TeamSize * 2))
                    if (_accounts.Find(Number(number)) is { } member && !members.Contains(member)) members.Add(member);
                if (members.Skip(1).Any(m => SessionFor(m) is null || string.IsNullOrEmpty(team) || _acceptedTeam.GetValueOrDefault(m) != team)) return Searching(null);
                foreach (var member in members) _acceptedTeam.Remove(member); // good for one queue
                return Attach(Number(At(args, 0)), members, out after);
        }
        throw new NotSupportedException("not implemented");
    }

    private AsObject Attach(int size, List<Account> members, out Action? after)
    {
        after = null;
        // The client shows "Failed to join queue" for an answer without a queue.
        if (!NormalTeamSizes.Contains(size) || members.Count > size) return Searching(null);
        foreach (var member in members) { Quit(member); LeaveQueue(member); }
        var party = new Party(size, members);
        _waiting.Add(party);
        Log.Write("lobby", $"{string.Join(", ", members.Select(m => m.Name))} waiting for a normal game, {size} against {size}");
        after = () =>
        {
            // The other members of the team are taken along: their client waits for this message.
            foreach (var member in members.Skip(1)) if (SessionFor(member) is { } session) Send(session, Searching(size));
            MakeGames();
        };
        return Searching(size);
    }

    private AsObject Searching(int? size) => Wire.Obj("matchmaking.SearchingForMatchNotification", ("joinedQueues", size is { } queue ? Wire.List(Queue(queue)) : Wire.List()), ("playerJoinFailures", Wire.List()));

    /// <summary>The time shown is the mean of the last waits; nothing says how the server of 2009 counted it.</summary>
    private AsObject Queue(int size) => Wire.Obj("matchmaking.QueueInfo", ("queueId", (double)size), ("queueLength", _waiting.Where(p => p.Size == size).Sum(p => p.Members.Count)),
        ("waitTime", _lastWaits.Count > 0 ? Math.Floor(_lastWaits.Average()) : 0d));

    private Party? PartyOf(Account account) => _waiting.FirstOrDefault(p => p.Members.Contains(account));

    /// <summary>The player no longer waits for a game, and neither does the team.</summary>
    private void LeaveQueue(Account account)
    {
        _lostTeams.Remove(account);
        if (PartyOf(account) is not { } party) return;
        _waiting.Remove(party);
        foreach (var member in party.Members.Where(m => m != account))
            if (SessionFor(member) is { } session) Send(session, TeamGone(account)); else _lostTeams.Add(member);
    }

    /// <summary>"[text not copied]": the client finds the name by the number.</summary>
    private static AsObject TeamGone(Account who) => Wire.Obj("game.message.GameNotification", ("type", "PLAYER_QUIT"), ("messageCode", null), ("messageArgument", who.Id.ToString(CultureInfo.InvariantCulture)));

    /// <summary>A client that comes back shows the queue as before. Its place is kept, unless its team went away.</summary>
    private void TellQueue(Session session) { if (_lostTeams.Remove(session.Account)) Send(session, TeamGone(session.Account)); }

    private void MakeGames()
    {
        foreach (var size in NormalTeamSizes)
            while (_games.Count < MaxGames && Teams(size) is var (one, two)) Open(size, one, two);

        var now = Environment.TickCount64;
        foreach (var party in _waiting.ToArray())
        {
            var missing = party.Members.FirstOrDefault(m => SessionFor(m) is null);
            if (missing is null || party.Members.Count == 1) { party.IncompleteSince = null; continue; }
            party.IncompleteSince ??= now;
            if (now - party.IncompleteSince < TeamWaits.TotalMilliseconds) continue;
            LeaveQueue(missing);
            _lostTeams.Add(missing);
        }
    }

    /// <summary>Two full teams out of those who wait, with the oldest first. Null when it cannot be done yet.</summary>
    private (List<Party> One, List<Party> Two)? Teams(int size)
    {
        var ready = _waiting.Where(p => p.Size == size && p.Members.All(m => SessionFor(m) is not null)).Take(MaxLookedAt).ToArray();
        if (ready.Sum(p => p.Members.Count) < size * 2) return null;
        List<Party> one = [], two = [];
        var dead = new HashSet<(int, int, int)>();
        return Fill(0, 0, 0) ? (one, two) : null;

        bool Fill(int next, int inOne, int inTwo)
        {
            if (inOne == size && inTwo == size) return true;
            if (next == ready.Length || dead.Contains((next, inOne, inTwo))) return false;
            var count = ready[next].Members.Count;
            if (inOne + count <= size)
            {
                one.Add(ready[next]);
                if (Fill(next + 1, inOne + count, inTwo)) return true;
                one.RemoveAt(one.Count - 1);
            }
            if (inTwo + count <= size)
            {
                two.Add(ready[next]);
                if (Fill(next + 1, inOne, inTwo + count)) return true;
                two.RemoveAt(two.Count - 1);
            }
            if (Fill(next + 1, inOne, inTwo)) return true;
            dead.Add((next, inOne, inTwo));
            return false;
        }
    }

    private void Open(int size, List<Party> one, List<Party> two)
    {
        if (RandomNumberGenerator.GetInt32(2) == 0) (one, two) = (two, one);
        var now = Environment.TickCount64;
        foreach (var party in one.Concat(two))
        {
            _waiting.Remove(party);
            _lastWaits.Enqueue(now - party.Since);
            if (_lastWaits.Count > 20) _lastWaits.Dequeue();
        }
        // The rooms of a game come from its name: not one that a custom game has.
        var id = ++_lastGame;
        var name = $"Normal game {id}";
        while (_games.Any(g => new[] { g.TeamRoom, g.BlueRoom, g.PurpleRoom }.Contains(RoomName(name)))) name += "'";
        // "[text not copied]", says the client.
        var game = new Game(id, name, Maps[RandomNumberGenerator.GetInt32(Maps.Count)], size, "", one[0].Members[0]) { IsNormal = true, State = ChampSelect, StartAt = now + SelectionSeconds * 1000 };
        game.Members.Clear();
        foreach (var member in one.SelectMany(p => p.Members)) game.Members.Add(NewMember(member, true));
        foreach (var member in two.SelectMany(p => p.Members)) game.Members.Add(NewMember(member, false));
        _games.Add(game);
        Log.Write("lobby", $"normal game {id} found: {string.Join(", ", game.Members.Select(m => m.Account.Name))}");
        Tell(game);
    }

    /// <summary>A normal game that cannot go on before its start: everybody goes home. The client shows who left.</summary>
    private void Abandon(Game game, params string[] states)
    {
        _games.Remove(game);
        foreach (var state in states)
        {
            game.State = state;
            Tell(game);
        }
    }
}
