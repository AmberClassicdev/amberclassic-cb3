using RtmpSharp.IO;

namespace Amberline.Beta2009;

/// <summary>The results of the players: kept at the end of each game, shown on their profile.</summary>
internal sealed partial class Lobby
{
    // The numbers are the client's own. A result only has to be there, whatever its value.
    private static AsObject Won => Statistic("WIN", 23, 1);
    private static AsObject Lost => Statistic("LOSE", 25, 1);
    private static AsObject Lasted(double seconds) => Statistic("TIME_PLAYED", 40, seconds);

    private static AsObject Statistic(string name, double code, double value) => Wire.Obj("statistics.RawStat", ("value", value), ("displayName", ""),
        ("statType", Wire.Obj("statistics.RawStatType", ("id", code), ("code", code), ("name", name))));

    private static string TypeOf(Game game) => game.IsNormal ? "NORMAL_GAME" : "PRACTICE_GAME";

    private void Remember(Game game, Member member)
    {
        if (game.Running is not { } running || member.Champion is null) return;
        var number = Catalog.Champions.First(c => c.Skin == member.Champion).Id;
        bool? won = running.Winner is { } winner && !running.StateOf(member.Account.Id).Left ? winner == Team.Order == member.Blue : null;
        var past = new PastGame(game.Id, DateTime.UtcNow, game.IsNormal, number, member.Blue, won, (int)running.Seconds);
        if (!_accounts.SetCareer(member.Account, _accounts.CareerOf(member.Account).With(past))) Log.Write("lobby", $"the result of {member.Account.Name} could not be kept");
    }

    /// <summary>A game with a champion that the menu of the asking player does not know is left out of the answer, not of what is kept.</summary>
    private AsObject Stats(Account a, bool hasUnreleased)
    {
        var career = _accounts.CareerOf(a);
        // The client wants all three as soon as there is one.
        return Wire.Obj("statistics.PlayerLifetimeStats", ("userId", (double)a.Id),
            ("lifetimeStatistics", Wire.List(Total(3, 23, "TOTAL_SESSIONS_WON", career.Wins), Total(2, 25, "TOTAL_SESSIONS_LOST", career.Losses), Total(52, 53, "TOTAL_LEAVES", career.Leaves))),
            ("gameStatistics", Wire.List((career.Recent ?? []).Where(g => Catalog.IsKnown(g.ChampionId, hasUnreleased)).Select(g => (object?)Past(a, g)))));

        AsObject Total(double id, double raw, string name, int value) => Wire.Obj("statistics.AggregatedStat", ("userId", (double)a.Id), ("championId", 0d), ("value", (double)value), ("count", (double)value),
            ("statType", Wire.Obj("statistics.AggregatedStatType", ("id", id), ("code", id), ("name", name), ("assocRawStatTypeCode", raw), ("description", name))));
    }

    /// <summary>The page calls a normal game a "matched" one.</summary>
    private static AsObject Past(Account a, PastGame game) => Wire.Obj("statistics.PlayerGameStats", ("userId", (double)a.Id), ("gameId", (double)game.Id), ("createDate", game.Ended),
        ("championId", (double)game.ChampionId), ("teamId", game.Blue ? 100d : 200d), ("gameType", game.Normal ? "MATCHED_GAME" : "PRACTICE_GAME"),
        ("statistics", game.Won is { } won ? Wire.List(won ? Won : Lost, Lasted(game.Seconds)) : Wire.List(Lasted(game.Seconds))), ("teamPlayersStats", Wire.List()), ("newSpells", Wire.List()),
        ("experienceEarned", 0d), ("experienceTotal", 0d), ("expPointsToNextLevel", 1000d), ("ipEarned", 0d), ("ipTotal", 0d), ("leveledUp", false), ("talentPointsGained", 0));
}
