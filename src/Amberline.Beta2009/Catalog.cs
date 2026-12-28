using RtmpSharp.IO;
using RtmpSharp.IO.AMF3;

namespace Amberline.Beta2009;

/// <summary>
/// What the lobby server of the time sent and no surviving file holds. Names come from the client's own resources
/// (assets/locale/resources-en_US.swf). Champion and spell ids are those of the beta's own files
/// (Data*ChampionId, SpellData*SpellID).
/// </summary>
internal static class Catalog
{
    private static readonly (int Id, string Skin)[] Released =
    [
        (1, "Annie"), (4, "CardMaster"), (9, "FiddleSticks"), (10, "Judicator"), (11, "MasterYi"), (12, "Minotaur"), (13, "Ryze"),
        (14, "Sion"), (15, "Sivir"), (16, "Soraka"), (17, "Teemo"), (18, "Tristana"), (19, "Wolfman"), (20, "Yeti"), (22, "Bowmaster"),
        (23, "DarkChampion"), (24, "Armsmaster"), (25, "FallenAngel"), (26, "Chronokeeper"), (27, "ChemicalMan"), (28, "Evelynn"),
        (29, "Twitch"), (30, "Lich"), (31, "GreenTerror"), (32, "SadMummy"), (33, "Armordillo"), (34, "Cryophoenix"),
        (38, "Voidwalker"), (41, "Pirate"), (44, "GemKnight"), (45, "Permission"),
    ];

    /// <summary>Those of the closed beta 1 that never came out. Their files have no number: these are ours, far from those of the time.</summary>
    private static readonly (int Id, string Skin)[] Unreleased = [(101, "48thSlave"), (102, "Averdrian"), (103, "Plantking"), (104, "RobBlackblade"), (106, "SpiderQueen"), (107, "WaterWizard")];

    /// <summary>The champions that the menu offers: those of the beta, and the unreleased ones when their files are there.</summary>
    public static (int Id, string Skin)[] Champions { get; private set; } = Released;

    /// <summary>The level is the value 0x84CF1332 of each spell's file, a key without a known name: it goes from 1 to 10 over the twelve spells.</summary>
    private static readonly (int Id, string Name, int Level)[] Spells =
    [
        (1, "SummonerBoost", 3), (2, "SummonerClairvoyance", 10), (3, "SummonerExhaust", 1), (4, "SummonerFlash", 4), (5, "SummonerFortify", 6),
        (6, "SummonerHaste", 2), (7, "SummonerHeal", 1), (8, "SummonerPromote", 8), (9, "SummonerRally", 9), (10, "SummonerRevive", 7),
        (11, "SummonerSmite", 1), (12, "SummonerTeleport", 5),
    ];

    /// <summary>What the page of a champion shows, out of the champion's own file.</summary>
    private sealed record Card(int Attack, int Defense, int Magic, int Difficulty, string[] Tags, string?[] Icons);

    private static volatile Dictionary<string, Card> _cards = [];

    /// <summary>Reads the marks, the search words and the ability icons of the champions. Without the files, the pages show the same middle marks for all.</summary>
    public static void ReadFrom(ClientData data)
    {
        Offer(data.HasCharacter);
        _cards = Champions.ToDictionary(c => c.Skin, c => CardOf(data, c.Skin));
    }

    /// <summary>Puts the unreleased champions whose files are there into the menu.</summary>
    public static void Offer(Func<string, bool> has) => Champions = [.. Released, .. Unreleased.Where(c => has(c.Skin))];

    private static Card CardOf(ClientData data, string skin)
    {
        var file = data.Character(skin);
        return new Card(Mark("Attack"), Mark("Defense"), Mark("Magic"), Mark("Difficulty"), (file.Text("Data*SearchTags") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            [.. Enumerable.Range(1, 4).Select(i => file.Text($"Data*Spell{i}") is { Length: > 0 } spell ? data.SpellIcon(spell) : null)]);
        int Mark(string name) => (int)file.Number($"Data*{name}Rank", 5);
    }

    /// <summary>What the champions of the server take, Heal and Ghost: the client has a place for it with each champion, and no value. Our choice.</summary>
    public const int BotSpell1 = 7, BotSpell2 = 6;

    public static string? SpellName(int id) => Spells.FirstOrDefault(s => s.Id == id).Name;

    public static bool IsUnreleased(string skin) => Unreleased.Any(c => c.Skin == skin);
    /// <summary>Whether the menu of a player knows this champion.</summary>
    public static bool IsKnown(int id, bool hasUnreleased = true) => (hasUnreleased ? Champions : Released).Any(c => c.Id == id);
    public static bool IsChampion(string skin) => Champions.Any(c => c.Skin == skin);

    /// <summary>The champions whose name in the game is not that of their skin, from game_character_displayname_* of the beta's texts.</summary>
    private static readonly Dictionary<string, string> Names = new()
    {
        ["CardMaster"] = "Twisted Fate", ["FiddleSticks"] = "Fiddlesticks", ["Judicator"] = "Kayle", ["MasterYi"] = "Master Yi", ["Minotaur"] = "Alistar",
        ["Wolfman"] = "Warwick", ["Yeti"] = "Nunu", ["Bowmaster"] = "Ashe", ["DarkChampion"] = "Tryndamere", ["Armsmaster"] = "Jax",
        ["FallenAngel"] = "Morgana", ["Chronokeeper"] = "Zilean", ["ChemicalMan"] = "Singed", ["Lich"] = "Karthus", ["GreenTerror"] = "Cho'Gath",
        ["SadMummy"] = "Amumu", ["Armordillo"] = "Rammus", ["Cryophoenix"] = "Anivia", ["Voidwalker"] = "Kassadin", ["Pirate"] = "Gangplank",
        ["GemKnight"] = "Taric", ["Permission"] = "Veigar",
        ["48thSlave"] = "Tabu", ["Plantking"] = "Gavd", ["RobBlackblade"] = "Rob Blackblade", ["SpiderQueen"] = "Priscilla", ["WaterWizard"] = "Well",
    };

    public static string NameOf(string skin) => Names.GetValueOrDefault(skin, skin);

    public static bool IsSpell(int id) => Spells.Any(s => s.Id == id);

    public static AsObject Spell(int id)
    {
        var (spellId, name, level) = Spells.First(s => s.Id == id);
        return Wire.Obj("summoner.Spell", ("spellId", spellId), ("name", name), ("displayName", name), ("description", name), ("minLevel", level));
    }

    /// <summary>What the menu of a player offers: without their files, not the unreleased champions.</summary>
    public static ArrayCollection ChampionList(bool hasUnreleased = true) => Wire.List((hasUnreleased ? Champions : Released).Select(c => (object?)Champion(c.Id, c.Skin)));

    public static AsObject Champion(int id, string skin)
    {
        var card = _cards.GetValueOrDefault(skin) ?? new(5, 5, 5, 5, [], new string?[4]);
        return Wire.Obj("catalog.champion.Champion",
            ("championId", id), ("skinName", skin), ("displayName", skin), ("active", true), ("owned", true), ("freeToPlay", true),
            ("botEnabled", true), ("attackRank", card.Attack), ("defenseRank", card.Defense), ("magicRank", card.Magic), ("difficultyRank", card.Difficulty),
            ("abilityIcon1", card.Icons[0]), ("abilityIcon2", card.Icons[1]), ("abilityIcon3", card.Icons[2]), ("abilityIcon4", card.Icons[3]),
            ("defaultBotSpell1", SpellName(BotSpell1)), ("defaultBotSpell2", SpellName(BotSpell2)), ("searchTags", Wire.List(card.Tags)));
    }

    public static AsObject SummonerCatalog() => Wire.Obj("summoner.SummonerCatalog",
        ("spells", Wire.List(Spells.Select(s => (object?)Spell(s.Id)))),
        ("talentTree", Masteries.TreeList()),
        ("spellBookConfig", Wire.List(Enumerable.Range(1, 30).Select(slot => (object?)RuneSlot(slot)))),
        ("items", Wire.List()), ("faceTypes", Wire.List()), ("hairTypes", Wire.List()), ("bodyTypes", Wire.List()),
        ("skinColors", Wire.List()), ("hairColors", Wire.List()), ("headTypes", Wire.List()));

    /// <summary>As in DATA/Platform/RuneSlots.xml of the beta.</summary>
    public static AsObject RuneSlot(int slot)
    {
        var name = RuneShelf.ColorOf(slot);
        return Wire.Obj("summoner.RuneSlot", ("id", slot), ("minLevel", slot > 27 ? (slot - 27) * 10 : (slot - 1) % 9 * 3 + (slot - 1) % 9 / 3 + (slot - 1) / 9 + 1),
            ("runeType", Wire.Obj("summoner.RuneType", ("runeTypeId", RuneShelf.TypeOf(name)), ("name", name))));
    }

    public static AsObject Map(int id) => Wire.Obj("game.map.GameMap", ("mapId", id), ("name", "Map" + id),
        ("displayName", id == 2 ? "Summoner's Rift (Winter)" : "Summoner's Rift"), ("description", ""), ("totalPlayers", 10));
}
