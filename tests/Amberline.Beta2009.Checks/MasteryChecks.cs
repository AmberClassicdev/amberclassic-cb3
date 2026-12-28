using System.Globalization;
using System.Xml.Linq;
using Amberline.Beta2009;

/// <summary>Compares the mastery tree and the runes that the lobby gives with the files of the beta.</summary>
internal static class MasteryChecks
{
    public static void Run(ClientData data, Action<string, bool, string> check)
    {
        static int Number(XElement? e, string attribute = "") =>
            int.Parse((attribute.Length > 0 ? e?.Attribute(attribute)?.Value : e?.Value) ?? "0", CultureInfo.InvariantCulture);

        XElement File(string name) => XDocument.Load(new MemoryStream(data.Read("HeroPak_client.zip", name))).Root!;

        var file = from tree in File("DATA/Talents/TalentTree.xml").Elements("TalentGroup") from row in tree.Elements("TalentRow") from m in row.Elements("Talent")
            select (Number(tree, "id"), tree.Attribute("name")!.Value, Number(row, "id"), Number(row, "pointsToActivate"),
                Number(m, "gameCode"), Number(m, "column"), Number(m.Element("MaxRank")), Number(m.Element("PrereqTalentGameCode")), Number(m.Element("MinLevel")));
        var ours = from tree in Masteries.Trees from row in tree.Rows from m in row.Masteries
            select (tree.Id, tree.Name, row.Id, row.Before, m.Id, m.Column, m.Ranks, m.Needs, 1);
        var (expected, given) = (file.ToList(), ours.ToList());
        check("the masteries are those of the beta", expected.SequenceEqual(given), $"{given.Count} of {expected.Count}");

        var slots = File("DATA/Platform/RuneSlots.xml").Elements("RuneSlot").Select(s => (Number(s, "id"), s.Attribute("type")!.Value, Number(s, "minLevel"))).ToList();
        var lobby = ((System.Collections.IEnumerable)Wire.Get(Catalog.SummonerCatalog(), "spellBookConfig")!).Cast<object>()
            .Select(s => (Wire.Int(Wire.Get(s, "id")), (string)Wire.Get(Wire.Get(s, "runeType"), "name")!, Wire.Int(Wire.Get(s, "minLevel")))).ToList();
        check("the rune slots are those of the beta", slots.SequenceEqual(lobby), $"{lobby.Count} of {slots.Count}");

        // The names of the beta tell the colour, the tier and whether the colour is the one the effect is best in: "Greater Mark of Focus (Secondary)".
        var shelf = new RuneShelf(data);
        var runes = shelf.Everything.Keys.Select(shelf.Find).OfType<OwnedRune>().ToList();
        static bool Named(OwnedRune r) =>
            r.Name.Contains(r.Color switch { "Red" => "Mark of", "Yellow" => "Seal of", "Blue" => "Glyph of", _ => "Quintessence of" }, StringComparison.Ordinal)
            && (r.Name.StartsWith("Lesser ", StringComparison.Ordinal) ? 1 : r.Name.StartsWith("Greater ", StringComparison.Ordinal) ? 3 : 2) == r.Tier
            && (r.Color == "Black" || r.Name.EndsWith(r.Color == r.EffectColor ? "(Primary)" : "(Secondary)", StringComparison.Ordinal))
            && r.Description.Contains("per level", StringComparison.Ordinal) == r.Effect.EndsWith("PerLevel", StringComparison.Ordinal);
        var odd = runes.Where(r => !Named(r)).Select(r => $"{r.Id} {r.Name} ({r.Color}, tier {r.Tier}, {r.Effect})").ToList();
        check("the lobby offers the 85 greater runes of the loot tables, as the beta names them", runes.Count == 85 && odd.Count == 0, $"{runes.Count}; {string.Join("; ", odd.Take(8))}");
    }
}
