using System.Globalization;

namespace Amberline.Beta2009;

/// <summary>Who is there and which games run, as a program of the owner may tell others: names only, no login, address or key.</summary>
internal sealed record ServerStatus(string State, IReadOnlyList<ServerStatus.Person> Online, int GamesRunning, IReadOnlyList<ServerStatus.Card> Cards)
{
    internal sealed record Person(string Summoner, string Doing);
    internal sealed record Card(string Id, string Map, string Mode, int ElapsedSeconds, IReadOnlyList<Seat> Blue, IReadOnlyList<Seat> Red);
    internal sealed record Seat(string Player, string Champion);
}

internal sealed partial class Lobby
{
    private const string RiftName = "Summoner's Rift";
    /// <summary>The numbers of the games start again with the server: this keeps two games of two days apart.</summary>
    private readonly string _started = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

    public ServerStatus Status()
    {
        lock (_gate)
        {
            var running = _games.Where(g => g.Running is { Winner: null }).ToArray();
            return new("running",
                [.. _sessions.Values.OrderBy(s => s.Account.Name, StringComparer.OrdinalIgnoreCase).Select(s => new ServerStatus.Person(Escaped(s.Account.Name), Doing(GameOf(s.Account))))],
                running.Length,
                [.. running.Select(g => new ServerStatus.Card($"{_started}-{g.Id}", RiftName, "", Math.Max(0, (int)g.Running!.Seconds), Side(g, true), Side(g, false)))]);
        }

        static ServerStatus.Seat[] Side(Game g, bool blue) =>
        [
            .. g.Members.Where(m => m.Blue == blue).Select(m => new ServerStatus.Seat(m.Account.Name, Catalog.NameOf(m.Champion ?? ""))),
            .. g.Bots.Where(b => b.Blue == blue).Select(b => new ServerStatus.Seat("Bot", Catalog.NameOf(b.Champion))),
        ];
    }

    /// <summary>Never how many players an open lobby has: the owner's bot calls people to a lobby when it reads that, and the owner does not want it.</summary>
    private static string Doing(Game? game) => game switch
    {
        null => "Home",
        { Running.Winner: not null } => "End of game",
        { Running: not null } => $"In game, {RiftName}",
        { State: ChampSelect } => "Champion select",
        _ => Plain(game.Name) is { Length: > 0 } name ? $"custom game \"{name}\" (#{game.Id})" : "Custom game",
    };

    /// <summary>Players name their lobbies: a name must not pass for the number of players, nor call people in a chat.</summary>
    private static string Plain(string name) => string.Concat(name.Where(c => !"\"“”„‟«»'‘’‚‛()[]/@#&<>`*_~|\\".Contains(c)
        && char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))).Trim();

    /// <summary>Discord takes these marks for bold, italics and the like. The names on the cards are shown as they are.</summary>
    private static string Escaped(string name) => string.Concat(name.Select(c => "\\`*_~|<>#[]".Contains(c) ? $"\\{c}" : $"{c}"));
}
