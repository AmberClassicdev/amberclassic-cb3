namespace Amberline.Beta2009;

/// <summary>A game that a player has behind them. Won is null for one that the player left before its end.</summary>
internal sealed record PastGame(int Id, DateTime Ended, bool Normal, int ChampionId, bool Blue, bool? Won, int Seconds);

/// <summary>What is kept of a player from one game to the next, apart from runes and masteries: the last summoner spells and the results.</summary>
internal sealed record Career(int Spell1, int Spell2, int Wins = 0, int Losses = 0, int Leaves = 0, List<PastGame>? Recent = null)
{
    /// <summary>The profile of the client shows four games.</summary>
    public const int RecentGames = 10;

    /// <summary>For a new player, Heal and Ghost: our choice, the client has none.</summary>
    public static Career New { get; } = new(7, 6);

    /// <summary>
    /// False for a file that somebody damaged. The number of a champion only has to be one: the list of the champions depends on the files that are
    /// there, and it is read after the accounts. A champion that is not in it is no reason to lose the results.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Sound => Catalog.IsSpell(Spell1) && Catalog.IsSpell(Spell2) && Spell1 != Spell2 && Wins >= 0 && Losses >= 0 && Leaves >= 0
        && (Recent is null || (Recent.Count <= RecentGames && Recent.All(g => g is { ChampionId: > 0 })));

    /// <summary>
    /// Every game is listed: the client has a text for the practice games there. Only the normal ones count as wins, losses and leaves. That is how the
    /// game did it later; nothing found says it of the beta.
    /// </summary>
    public Career With(PastGame game)
    {
        List<PastGame> recent = [.. (Recent ?? []).TakeLast(RecentGames - 1), game];
        return !game.Normal ? this with { Recent = recent } : this with
        {
            Recent = recent, Wins = Wins + (game.Won == true ? 1 : 0), Losses = Losses + (game.Won == false ? 1 : 0), Leaves = Leaves + (game.Won is null ? 1 : 0),
        };
    }

    /// <summary>
    /// These results with those of an older copy, the games of both in the order they were played. The spells stay as they are. The totals: those of the
    /// copy with the normal games played since, and never less than now. The same copy a second time changes nothing.
    /// </summary>
    public Career Rejoin(Career copy)
    {
        static (int, DateTime) Mark(PastGame g) => (g.Id, g.Ended.ToUniversalTime()); // the numbers start again with the server
        List<PastGame> now = Recent ?? [], before = copy.Recent ?? [];
        var since = now.ExceptBy(before.Select(Mark), Mark).Where(g => g.Normal).ToArray();
        return this with
        {
            Recent = [.. before.Concat(now).DistinctBy(Mark).OrderBy(g => g.Ended.ToUniversalTime()).TakeLast(RecentGames)],
            Wins = Math.Max(Wins, copy.Wins + since.Count(g => g.Won == true)),
            Losses = Math.Max(Losses, copy.Losses + since.Count(g => g.Won == false)),
            Leaves = Math.Max(Leaves, copy.Leaves + since.Count(g => g.Won is null)),
        };
    }
}
