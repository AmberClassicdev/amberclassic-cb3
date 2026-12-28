using RtmpSharp.IO;
using RtmpSharp.IO.AMF3;

namespace Amberline.Beta2009;

/// <summary>
/// The mastery tree of the beta, as in DATA/Talents/TalentTree.xml of HeroPak_client.zip (the rule check compares the two), and what a
/// player may choose in it. The lobby client applies the same rules, but anybody can write a client.
/// </summary>
internal static class Masteries
{
    /// <summary>What a level 30 player has. All players are level 30 here.</summary>
    public const int Points = 30;

    /// <param name="Column">From 0 to 3.</param>
    /// <param name="Needs">The mastery that must be full first, or 0.</param>
    internal sealed record Mastery(int Id, int Column, int Ranks, int Needs = 0);
    /// <param name="Before">The points needed in the rows above, in the same tree.</param>
    internal sealed record Row(int Id, int Before, Mastery[] Masteries);
    internal sealed record Tree(int Id, string Name, Row[] Rows);

    public static readonly Tree[] Trees =
    [
        new(1, "Offense",
        [
            new(1, 0, [new(103, 0, 3), new(136, 1, 1), new(126, 2, 1), new(106, 3, 3)]),
            new(2, 4, [new(102, 1, 4), new(105, 2, 4)]),
            new(3, 8, [new(107, 1, 1, 102), new(101, 2, 3), new(137, 3, 2)]),
            new(4, 12, [new(100, 1, 3), new(139, 2, 1)]),
            new(5, 16, [new(104, 1, 3), new(143, 2, 1)]),
            new(6, 20, [new(123, 1, 1)]),
        ]),
        new(2, "Defense",
        [
            new(7, 0, [new(133, 0, 1), new(110, 1, 3), new(129, 2, 1), new(109, 3, 3)]),
            new(8, 4, [new(112, 1, 3, 110), new(114, 2, 4)]),
            new(9, 8, [new(144, 1, 2), new(127, 2, 1, 114), new(113, 3, 3, 109)]),
            new(10, 12, [new(108, 1, 4), new(131, 2, 1)]),
            new(11, 16, [new(111, 1, 3), new(145, 2, 1)]),
            new(12, 20, [new(125, 1, 1)]),
        ]),
        new(3, "Utility",
        [
            new(13, 0, [new(124, 0, 1), new(134, 1, 3), new(132, 2, 3), new(130, 3, 1)]),
            new(14, 4, [new(116, 1, 4), new(115, 2, 4)]),
            new(15, 8, [new(117, 0, 1), new(121, 1, 3), new(135, 2, 2)]),
            new(16, 12, [new(119, 2, 3), new(140, 3, 1)]),
            new(17, 16, [new(118, 1, 3), new(122, 2, 1)]),
            new(18, 20, [new(120, 1, 1)]),
        ]),
    ];

    public static readonly IReadOnlyDictionary<int, int> None = new Dictionary<int, int>();

    private static readonly Dictionary<int, Mastery> ById = Trees.SelectMany(t => t.Rows).SelectMany(r => r.Masteries).ToDictionary(m => m.Id);

    /// <summary>
    /// Whether the lobby client lets a player come to these masteries (number to rank). A point is only given where the rows above hold enough and
    /// the mastery needed is full, but when one is taken back the client (TalentGroupController.decreaseTalentRank) looks at the lowest row in use
    /// alone, and never at the mastery needed. It also has no text for a refusal, so what it allows is taken.
    /// </summary>
    public static bool Allowed(IReadOnlyDictionary<int, int> ranks)
    {
        if (ranks.Any(r => !ById.TryGetValue(r.Key, out var mastery) || r.Value < 1 || r.Value > mastery.Ranks) || ranks.Values.Sum() > Points) return false;
        foreach (var tree in Trees)
        {
            var points = tree.Rows.Select(row => row.Masteries.Sum(m => ranks.GetValueOrDefault(m.Id))).ToArray();
            var lowest = Array.FindLastIndex(points, p => p > 0);
            if (lowest < 0 || points[..lowest].Sum() >= tree.Rows[lowest].Before) continue;
            // The other way here: with a point in the next row, the rows above could be emptied down to what that row asks for. Then that point was taken back, and those of this row.
            if (lowest + 1 == tree.Rows.Length || points[..lowest].Sum() + tree.Rows[lowest].Masteries.Sum(m => m.Ranks) < tree.Rows[lowest + 1].Before) return false;
        }
        return true;
    }

    // What the lobby client reads

    public static ArrayCollection TreeList() => Wire.List(Trees.Select((tree, t) => (object?)Wire.Obj("summoner.TalentGroup",
        ("tltGroupId", tree.Id), ("name", tree.Name), ("index", t), ("talentRows", Wire.List(tree.Rows.Select((row, r) => (object?)Wire.Obj("summoner.TalentRow",
            ("tltRowId", row.Id), ("tltGroupId", tree.Id), ("index", r), ("pointsToActivate", row.Before),
            ("talents", Wire.List(row.Masteries.Select(m => (object?)Talent(tree, row, m)))))))))));

    public static ArrayCollection Chosen(double summonerId, IReadOnlyDictionary<int, int> ranks) => Wire.List(
        from tree in Trees from row in tree.Rows from mastery in row.Masteries where ranks.ContainsKey(mastery.Id)
        select (object?)Wire.Obj("summoner.SummonerAssociatedTalent",
            ("comp_id", Wire.Obj("summoner.SummonerAssociatedTalentPK", ("sumId", summonerId), ("tltId", mastery.Id))),
            ("talent", Talent(tree, row, mastery)), ("rank", ranks[mastery.Id])));

    // The client places a mastery by its row number and its "index", which is the column.
    private static AsObject Talent(Tree tree, Row row, Mastery m) => Wire.Obj("summoner.Talent",
        ("tltId", m.Id), ("gameCode", m.Id), ("name", ""), ("index", m.Column), ("maxRank", m.Ranks), ("minLevel", 1), ("minTier", 1),
        ("prereqTalentGameCode", m.Needs), ("talentGroupId", tree.Id), ("talentRowId", row.Id));
}
