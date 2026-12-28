using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Amberline.Beta2009;
using RtmpSharp.IO;
using RtmpSharp.Messaging;
using RtmpSharp.Net;

// Checks the online server from outside, through the launcher's own tunnel: accounts, custom games, chat, hostile messages.
// No client and no game file is needed; the games are stand-ins. Everything is on 127.0.0.1, in a temporary folder.
Checks.Run("accounts", AccountRules);
Checks.Run("lobby settings", LineEndings);
Checks.Run("the client of a player", Hosting.MakeClient);
Checks.Run("the links of the login screen", Menu.Run);
await Checks.RunAsync("the line of a game", LineChecks.Run);
var folder = Directory.CreateTempSubdirectory("beta2009-").FullName;
var games = new List<StandIn>();
var settings = Online.Settings.Default with { PublicAddress = "192.0.2.1", ListenAddress = "127.0.0.1", TcpPort = 0, InvitationCode = "merle", RunesAreWon = false, EverybodyIsFriends = false };
OnlineServer NewServer() => new(folder, settings, (map, players) => { var game = new StandIn(40000 + games.Count, players); games.Add(game); return game; }, startDelay: 1, TestRunes());

var server = NewServer();
await server.StartAsync();
await using (var tunnel = new Tunnel(server.Card with { Address = "127.0.0.1" }, 0, 0))
{
    tunnel.Start();
    await Checks.RunAsync("registration", () => Registration(tunnel));
    await Checks.RunAsync("logins", () => Logins(tunnel));
    await Checks.RunAsync("everybody is friends", () => EverybodyChecks.Run(TestRunes()));
    Checks.Run("results", NormalGameChecks.Rules);
    await Checks.RunAsync("normal games", () => NormalGameChecks.Run(TestRunes()));
    await Checks.RunAsync("the count of champion selection", () => NormalGameChecks.FullCount(TestRunes()));
    await Checks.RunAsync("bags and combiner", LootChecks.Run);
    await Checks.RunAsync("winter", () => NormalGameChecks.Winter(TestRunes()));
    await Checks.RunAsync("keys", () => { KeyChecks.Run(); return Task.CompletedTask; });
    await Checks.RunAsync("who plays", () => StatusChecks.Run(TestRunes()));
    await Checks.RunAsync("web pages", () => Hosting.Pages(TestRunes()));
    await Checks.RunAsync("the unreleased champions", OldChampionChecks.Run);
    await Checks.RunAsync("the unreleased champions in a game", () => NormalGameChecks.Unreleased(TestRunes()));
    await Checks.RunAsync("a server that moves", () => Hosting.Moves(TestRunes()));
    await Checks.RunAsync("a login that goes on", () => Hosting.GoOn(TestRunes()));
    await Checks.RunAsync("coming back", () => Hosting.ComeBack(folder, tunnel, games));
    await Checks.RunAsync("masteries", () => ChooseMasteries(tunnel, games));
    await Checks.RunAsync("runes", () => ChooseRunes(tunnel, games));
    await Checks.RunAsync("custom games", () => CustomGames(tunnel, games));
    await Checks.RunAsync("chat", () => ChatRules(tunnel));
    await Checks.RunAsync("hostile", () => Hostile(server, tunnel));
}
await server.DisposeAsync();
server = NewServer();
await server.StartAsync();
await using (var tunnel = new Tunnel(server.Card with { Address = "127.0.0.1" }, 0, 0))
{
    tunnel.Start();
    await Checks.RunAsync("after a restart", () => AfterRestart(tunnel));
}
await server.DisposeAsync();
Checks.Run("backups and administration", () => Hosting.Keep(folder));
Directory.Delete(folder, recursive: true);
return Checks.Report();

static void LineEndings()
{
    var client = Directory.CreateTempSubdirectory("beta2009-client-").FullName;
    var file = Path.Combine(Directory.CreateDirectory(Path.Combine(client, "Air")).FullName, "lol.properties");
    foreach (var (what, before, after) in new[]
    {
        ("LF becomes CRLF", "host=127.0.0.1\nname=\u00e9\u0080 \n\nend=1", "host=127.0.0.1\r\nname=\u00e9\u0080 \r\n\r\nend=1"),
        ("mixed line endings are repaired", "host=127.0.0.1\r\na=1\nb=2\r\n", "host=127.0.0.1\r\na=1\r\nb=2\r\n"),
        ("a good file is left alone", "host=127.0.0.1\r\na=1\r\n", "host=127.0.0.1\r\na=1\r\n"),
        ("the file of an untouched client is left alone", "host=beta.lol.riotgames.com\na=1\n", "host=beta.lol.riotgames.com\na=1\n"),
    })
    {
        File.WriteAllBytes(file, Encoding.Latin1.GetBytes(before));
        var repaired = LobbySettings.RepairLineEndings(client);
        Checks.That(what, repaired == (before != after) && File.ReadAllBytes(file).SequenceEqual(Encoding.Latin1.GetBytes(after)) && Directory.GetFiles(Path.GetDirectoryName(file)!).Length == 1);
    }
    File.Delete(file);
    Checks.That("no file, nothing to do", !LobbySettings.RepairLineEndings(client));
    Directory.Delete(client, recursive: true);
}

static void AccountRules()
{
    Checks.That("a name of plain letters is accepted", AccountStore.CheckName("Le Joueur 2") is null);
    foreach (var bad in new[] { "ab", "a  b", " abc", "abc ", "../../x", "é12", "аdmin", "a.b.c", "con\0x", new string('a', 17), "a b" })
        Checks.That($"name refused: {bad.Replace('\0', '?')}", AccountStore.CheckName(bad) is not null);
    foreach (var bad in new[] { "court", "aaaaaaaaaa", "Testeur1", new string('x', 129) })
        Checks.That($"password refused: {bad[..Math.Min(12, bad.Length)]}", AccountStore.CheckPassword(bad, "testeur1") is not null);
    var throttle = new Throttle(2, TimeSpan.FromMilliseconds(200));
    Checks.That("two tries pass, the third does not", throttle.TryAdd("a") && throttle.TryAdd("a") && !throttle.TryAdd("a") && throttle.TryAdd("b"));
    Thread.Sleep(250);
    Checks.That("tries are forgotten after a while", throttle.TryAdd("a"));
    var open = new AccountStore(null);
    Checks.That("alone on one's computer, any password is accepted", open.LogIn("Testeur", "x") is { Id: 1, Name: "Testeur" } && open.LogIn("testeur", "y") is { Id: 1 });
    foreach (var bad in new[] { "ab", "Majuscule", "a b c", "é_e", "../..", new string('a', 25), "nom.nom" }) Checks.That($"login refused: {bad}", AccountStore.CheckLogin(bad) is not null);
    Checks.That("a login of letters, digits and _", AccountStore.CheckLogin("le_joueur_2") is null);

    foreach (var (what, allowed, ranks) in new (string, bool, (int, int)[])[]
    {
        ("nothing", true, []), ("a first row", true, [(103, 3), (106, 1)]), ("a second row with 4 points before", true, [(103, 3), (106, 1), (102, 1)]),
        ("30 points in one tree", true, [(103, 3), (136, 1), (126, 1), (106, 3), (102, 4), (105, 4), (107, 1), (101, 3), (137, 2), (100, 3), (139, 1), (104, 3), (143, 1)]),
        ("a second row whose first row was taken back", true, [(103, 3), (102, 1)]), ("a last row alone", false, [(123, 1)]), ("a fourth row too early", false, [(103, 3), (106, 1), (102, 2), (100, 1)]), ("too many ranks", false, [(103, 4)]), ("rank 0", false, [(103, 0)]), ("a negative rank", false, [(103, -1)]),
        ("an unknown number", false, [(999, 1)]), ("a mastery whose need was taken back", true, [(103, 3), (106, 3), (102, 3), (107, 1)]),
        ("points of another tree", false, [(110, 3), (109, 3), (100, 1)]),
        ("31 points", false, [(103, 3), (136, 1), (126, 1), (106, 3), (102, 4), (105, 4), (107, 1), (101, 3), (137, 2), (100, 3), (139, 1), (104, 3), (143, 1), (123, 1)]),
    })
        Checks.That($"masteries {(allowed ? "allowed" : "refused")}: {what}", Masteries.Allowed(ranks.ToDictionary(r => r.Item1, r => r.Item2)) == allowed);

    var kept = Path.Combine(Path.GetTempPath(), $"maitrises-{Guid.NewGuid():N}.json");
    var alone = new AccountStore(null, kept);
    Checks.That("alone, the masteries are kept by name", alone.SetMasteries(alone.LogIn("Testeur", "x")!, new Dictionary<int, int> { [103] = 2 })
        && new AccountStore(null, kept) is var again && again.LogIn("Autre", "x") is not null && again.MasteriesOf(again.LogIn("testeur", "x")!)[103] == 2);
    File.WriteAllText(kept, "{ abîmé");
    Checks.That("a damaged file stops nothing", new AccountStore(null, kept, kept).LogIn("Testeur", "x") is not null);
    alone = new AccountStore(null, null, kept);
    Checks.That("alone, the rune pages are kept by name", alone.SetRunePages(alone.LogIn("Testeur", "x")!, [new(3, "Mienne", true, new Dictionary<int, int> { [1] = 5001 })])
        && new AccountStore(null, null, kept) is var later && later.LogIn("Autre", "x") is { } someone && later.RunePagesOf(someone).Count == 3 && later.RunePagesOf(later.LogIn("testeur", "x")!)[0] is { Id: 3, Name: "Mienne", Current: true, Runes: { Count: 1 } });
    alone.SetRunePages(alone.LogIn("Deux", "x")!, [new(1, "Rune Page 3", false, new Dictionary<int, int>()), new(4, "Autre", true, new Dictionary<int, int>())]);
    Checks.That("a book of two pages, from before, gets the third", new AccountStore(null, null, kept) is var since && since.RunePagesOf(since.LogIn("Deux", "x")!) is [_, { Current: true }, { Id: 5, Name: "Rune Page 3'", Current: false }] book && RunePage.Sound(book));
    File.Delete(kept);
}

// Stand-ins for the runes, which are in the game files: one of each colour and a second red one.
static RuneShelf TestRunes() => new(new[] { (5001, "Red"), (5002, "Red"), (5003, "Yellow"), (5004, "Blue"), (5005, "Black") }
    .Select(r => new OwnedRune(r.Item1, r.Item2, 1, "Rune " + r.Item1, "", 1, "FlatHPPoolMod", "Yellow", 1.5)));

static async Task ChooseRunes(Tunnel tunnel, List<StandIn> games)
{
    const string service = "spellBookService";
    static AsObject Placed(int slot, int copy) => Wire.Obj("summoner.spellbook.SpellBookPageRune", ("runeSlot", Wire.Obj("summoner.RuneSlot", ("id", slot))),
        ("summonerRune", Wire.Obj("summoner.runes.SummonerRune", ("summonerRuneId", (double)copy))));
    static AsObject Page(double id, string? name, params (int Slot, int Copy)[] runes) => Wire.Obj("summoner.spellbook.SpellBookPage",
        ("pageId", id), ("name", name), ("isCurrent", false), ("summonerId", 1001d), ("spellBookPageRunes", Wire.List(runes.Select(r => (object?)Placed(r.Slot, r.Copy)))));
    static List<object> Pages(object? book) => [.. ((IList)Wire.Get(book, "spellBookPages")!).Cast<object>()];
    static (int Slot, int Copy)[] Runes(object? page) => [.. ((IList)Wire.Get(page, "spellBookPageRunes")!).Cast<object>()
        .Select(r => (Wire.Int(Wire.Get(Wire.Get(r, "runeSlot"), "id")), Wire.Int(Wire.Get(Wire.Get(r, "summonerRune"), "summonerRuneId"))))];
    static string Names(object? book) => string.Join(",", Pages(book).Select(p => Wire.Get(p, "name") + (Wire.Get(p, "isCurrent") is true ? "*" : "")));
    static bool Is(object? message, string type) => message is AsObject { TypeName: { } name } && name.EndsWith("." + type, StringComparison.Ordinal);

    var player = await Player.Connect(tunnel); await player.LogIn("Quatrieme", "autre secret 4");
    var owned = ((IList)Wire.Get(await player.Call("summonerRuneService", "getSummonerRuneInventory", 1004d), "summonerRunes")!).Cast<object>().Select(r => Wire.Int(Wire.Get(r, "summonerRuneId"))).ToArray();
    Checks.That("nine copies of each rune, three of a black one", owned.Length == 4 * 9 + 3 && owned.Distinct().Count() == owned.Length && owned.Count(c => c / 1000 == 5005) == 3);
    Checks.That("a new book has three pages", Names(await player.Call(service, "getSpellBook", 1004d)) == "Rune Page 1*,Rune Page 2,Rune Page 3");

    var saved = await player.Call(service, "saveSpellBookPage", Page(1, "Attaque", (1, 5001000), (2, 5001001), (3, 5002000), (10, 5003000), (30, 5005000)));
    Checks.That("a page is saved", Wire.Get(saved, "name") as string == "Attaque" && Wire.Get(saved, "isCurrent") is true && Runes(saved).SequenceEqual([(1, 5001000), (2, 5001001), (3, 5002000), (10, 5003000), (30, 5005000)]));
    Checks.That("every rune of a page is in the inventory", Runes(saved).All(r => owned.Contains(r.Copy)));
    await player.Call(service, "deleteSpellBookPage", Page(2, "x"));
    await player.Call(service, "deleteSpellBookPage", Page(3, "x"));
    var added = await player.Call(service, "saveSpellBookPage", Page(double.NaN, " Défense "));
    Checks.That("a new page gets a number", Wire.Int(Wire.Get(added, "pageId")) == 2 && Wire.Get(added, "isCurrent") is false);
    Checks.That("the last rune put in a slot counts", Runes(await player.Call(service, "saveSpellBookPage", Page(2, "Défense", (28, 5005000), (1, 5001000), (1, 5002005)))).SequenceEqual([(1, 5002000), (28, 5005000)]));
    await player.Call(service, "selectDefaultSpellBookPage", Page(2, "x"));
    Checks.That("choosing a page takes the place of the other", Names(await player.Call(service, "getSpellBook", 1004d)) == "Attaque,Défense*");

    foreach (var (what, page) in new (string, object?)[]
    {
        ("nothing", null), ("a text", "x"), ("a page without a name", Page(1, null)), ("an empty name", Page(1, "  ")), ("a long name", Page(1, new string('x', 41))), ("a name with a line break", Page(1, "a\nb")),
        ("the name of another page", Page(1, "défense")), ("a red rune in a yellow slot", Page(1, "a", (10, 5001000))), ("a yellow rune in a black slot", Page(1, "a", (28, 5003000))),
        ("an unknown rune", Page(1, "a", (1, 5999000))), ("slot 0", Page(1, "a", (0, 5001000))), ("slot 31", Page(1, "a", (31, 5005000))), ("a page that does not exist", Page(9, "a")),
        ("too many runes", Page(1, "a", [.. Enumerable.Repeat((1, 5001000), 61)])), ("no list", new AsObject { ["pageId"] = 1, ["name"] = "a", ["spellBookPageRunes"] = "x" }),
    })
        Checks.That($"refused: {what}", await player.Fails(service, "saveSpellBookPage", page));
    foreach (var operation in new[] { "selectDefaultSpellBookPage", "deleteSpellBookPage" })
        Checks.That($"{operation} refuses an unknown page", await player.Fails(service, operation, Page(9, "a")) && await player.Fails(service, operation, (object?)null));
    for (var i = 3; i <= RunePage.MaxPages; i++) await player.Call(service, "saveSpellBookPage", Page(0, "Page " + i));
    Checks.That("the number of pages has a limit", await player.Fails(service, "saveSpellBookPage", Page(0, "Une de trop")));
    for (var i = 3; i <= RunePage.MaxPages; i++) await player.Call(service, "deleteSpellBookPage", Page(i, "x"));
    var book = await player.Call(service, "getSpellBook", 1004d);
    Checks.That("a refusal changes nothing, a deleted page is gone", Names(book) == "Attaque,Défense*" && Runes(Pages(book)[0]).Length == 5);

    // The page of somebody else can be seen, not changed: a save always goes to one's own book.
    var other = await Player.Connect(tunnel); await other.LogIn("Marie Lou", "secret de Marie Lou");
    await other.Call(service, "saveSpellBookPage", Wire.Obj("summoner.spellbook.SpellBookPage", ("pageId", 1d), ("name", "À moi"), ("summonerId", 1004d), ("spellBookPageRunes", Wire.List())));
    Checks.That("the pages of another can be looked at", Names(await other.Call(service, "getSpellBook", 1004d)) == "Attaque,Défense*");
    Checks.That("and one's own are apart", Names(await other.Call(service, "getSpellBook", 1002d)) == "À moi*,Rune Page 2,Rune Page 3");

    const string games_ = "practiceGameService";
    await player.Call(games_, "createPracticeGame", "Runes", Wire.Obj("game.map.GameMap", ("mapId", 1)), 1, "");
    var id = Wire.Get(((IList)(await player.Call(games_, "listAllPracticeGames"))!)[0], "id");
    await player.Call(games_, "startChampionSelection", id, 0);
    await player.Call(service, "selectDefaultSpellBookPage", Page(1, "x")); // as the client does when a page is chosen there
    await player.Call(games_, "selectChampion", Wire.Obj("catalog.champion.Champion", ("skinName", "Annie")));
    await player.Call(games_, "selectSpells", Wire.Obj("summoner.Spell", ("spellId", 7)), Wire.Obj("summoner.Spell", ("spellId", 6)));
    var credentials = await player.Hears(m => Is(m, "PlayerCredentialsDto"));
    Checks.That("the game gets the runes of the page in use", games.Count == 1 && games[0].Players[0].Runes.SequenceEqual([5001, 5001, 5002, 5003, 5005]));
    await tunnel.GameClosed($"192.0.2.1 1 {Wire.Get(credentials, "encryptionKey")} 4");
    games.Clear();

    await player.Call(service, "deleteSpellBookPage", Page(1, "x"));
    Checks.That("another page is used when the one in use is deleted", Names(await player.Call(service, "getSpellBook", 1004d)) == "Défense*");
    await other.Call(service, "deleteSpellBookPage", Page(1, "x"));
    await other.Call(service, "deleteSpellBookPage", Page(2, "x"));
    await other.Call(service, "deleteSpellBookPage", Page(3, "x"));
    Checks.That("a book is never empty", Names(await other.Call(service, "getSpellBook", 1002d)) == "Rune Page 1*,Rune Page 2,Rune Page 3");
    player.Client.Close(); other.Client.Close();
    await Task.Delay(200);
}

static async Task ChooseMasteries(Tunnel tunnel, List<StandIn> games)
{
    const string service = "summonerService";
    static AsObject Ranks(params (int Id, int Rank)[] ranks) { var o = new AsObject(); foreach (var (id, rank) in ranks) o[id.ToString()] = rank; return o; }
    static bool Is(object? message, string type) => message is AsObject { TypeName: { } name } && name.EndsWith("." + type, StringComparison.Ordinal);
    static Dictionary<int, int> Of(object? answer) => ((IList)Wire.Get(answer, "summonerAssociatedTalents")!).Cast<object>()
        .ToDictionary(t => Wire.Int(Wire.Get(Wire.Get(t, "talent"), "gameCode")), t => Wire.Int(Wire.Get(t, "rank")));

    var player = await Player.Connect(tunnel); await player.LogIn("Quatrieme", "autre secret 4");
    var saved = await player.Call(service, "changeTalentRankings", 1004d, Ranks((103, 3), (106, 1)));
    Checks.That("masteries are saved", Of(saved) is { Count: 2 } two && two[103] == 3 && Wire.Int(Wire.Get(saved, "unusedTalentPoints")) == 26);
    saved = await player.Call(service, "changeTalentRankings", 1004d, Ranks((102, 2)));
    Checks.That("a later choice adds to them", Of(saved) is { Count: 3 } three && three[102] == 2);
    Checks.That("a choice against the rules is refused", await player.Fails(service, "changeTalentRankings", 1004d, Ranks((123, 1))));
    foreach (var bad in new object?[] { null, "x", new object[] { 1 }, new AsObject { ["x"] = 1 }, new AsObject { ["103"] = "beaucoup" }, new AsObject { ["99999999999"] = 1 }, new AsObject { ["103"] = double.MaxValue } })
        Checks.That($"and so is {bad ?? "nothing"}", await player.Fails(service, "changeTalentRankings", 1004d, bad));
    var mine = Wire.Get(await player.Call(service, "getAllSummonerData"), "summonerTalentsAndPoints");
    Checks.That("a refusal changes nothing", Of(mine) is { Count: 3 });

    // Somebody else's number in the request: only one's own masteries change.
    var other = await Player.Connect(tunnel); await other.LogIn("Marie Lou", "secret de Marie Lou");
    await other.Call(service, "resetTalents", 1004d);
    var seen = Wire.Get(await other.Call(service, "getAllSummonerDataByAccount", 4d), "summonerTalentsAndPoints");
    Checks.That("nobody changes the masteries of another", Of(seen) is { Count: 3 });

    const string games_ = "practiceGameService";
    await player.Call(games_, "createPracticeGame", "Maitrises", Wire.Obj("game.map.GameMap", ("mapId", 1)), 1, "");
    var id = Wire.Get(((IList)(await player.Call(games_, "listAllPracticeGames"))!)[0], "id");
    await player.Call(games_, "startChampionSelection", id, 0);
    await player.Call(games_, "selectChampion", Wire.Obj("catalog.champion.Champion", ("skinName", "Annie")));
    await player.Call(games_, "selectSpells", Wire.Obj("summoner.Spell", ("spellId", 7)), Wire.Obj("summoner.Spell", ("spellId", 6)));
    var credentials = await player.Hears(m => Is(m, "PlayerCredentialsDto"));
    Checks.That("the game gets the masteries", games.Count == 1 && games[0].Players[0].Talents is { Count: 3 } given && given[102] == 2);
    await tunnel.GameClosed($"192.0.2.1 1 {Wire.Get(credentials, "encryptionKey")} 4");
    games.Clear();

    await player.Call(service, "resetTalents", 1004d);
    await player.Call(service, "changeTalentRankings", 1004d, Ranks((133, 1)));
    player.Client.Close(); other.Client.Close();
    await Task.Delay(200);
}

static async Task Registration(Tunnel tunnel)
{
    Checks.That("no account without the code", !(await tunnel.Register("Testeur", "un bon secret", null, "faux")).Ok);
    foreach (var name in new[] { "Testeur", "Marie Lou", "Troisieme", "Quatrieme" })
        Checks.That($"{name} registers", (await tunnel.Register(name.Replace(" ", ""), "secret de " + name, null, "merle", name)).Ok);
    Checks.That("the same name with other capitals and spaces is taken", !(await tunnel.Register("marielou", "un bon secret", null, "merle")).Ok);
    Checks.That("a password can be changed", (await tunnel.Register("Quatrieme", "secret de Quatrieme", "autre secret 4", null)).Ok);
    Checks.That("not with a wrong present password", !(await tunnel.Register("Quatrieme", "secret de Quatrieme", "encore un autre", null)).Ok);
}

static async Task Logins(Tunnel tunnel)
{
    var first = await Player.Connect(tunnel);
    Checks.That("nothing answers before the login", await first.Fails("summonerService", "getAllSummonerData"));
    Checks.That("a list of games is not public", await first.Fails("practiceGameService", "listAllPracticeGames"));
    Checks.That("wrong password refused", await first.Refused("loginService", "login", Player.Credentials("Testeur", "faux")) == "summonerProfile_recentGame_resolution");
    Checks.That("unknown name refused the same way", await first.Refused("loginService", "login", Player.Credentials("Personne", "faux")) == "summonerProfile_recentGame_resolution");
    Checks.That("old password refused", await first.Refused("loginService", "login", Player.Credentials("Quatrieme", "secret de Quatrieme")) is not null);
    var session = await first.LogIn("testeur", "secret de Testeur");
    Checks.That("right password accepted, with the name as registered", (Wire.Get(session, "accountSummary") is { } summary) && Wire.Get(summary, "summonerName") as string == "Testeur");
    Checks.That("the channel accepts the token", await first.Client.LoginAsync("testeur", first.Token));
    var channelRefused = false;
    try { await first.Client.LoginAsync("testeur", "faux"); } catch (InvocationException) { channelRefused = true; }
    Checks.That("the channel refuses another", channelRefused);
    Checks.That("internal names are told", await first.Call("summonerService", "getSummonerInternalNameByName", "marie lou") as string == "sum2" && await first.Call("summonerService", "getSummonerInternalNameByName", "Personne") is null);

    var second = await Player.Connect(tunnel);
    await second.LogIn("Testeur", "secret de Testeur");
    Checks.That("a second login ends the first", await Checks.Soon(() => first.Client.IsDisconnected));
    Checks.That("the second goes on", await second.Call("summonerService", "getAllSummonerData") is AsObject);
    second.Client.Close();

    var guesser = await Player.Connect(tunnel);
    for (var i = 0; i < 6; i++) await guesser.Refused("loginService", "login", Player.Credentials("Troisieme", "essai " + i));
    Checks.That("after five wrong passwords, even the right one waits", await guesser.Refused("loginService", "login", Player.Credentials("Troisieme", "secret de Troisieme")) is not null);
    guesser.Client.Close();
}

static async Task CustomGames(Tunnel tunnel, List<StandIn> games)
{
    var owner = await Player.Connect(tunnel); await owner.LogIn("Testeur", "secret de Testeur");
    var guest = await Player.Connect(tunnel); await guest.LogIn("Marie Lou", "secret de Marie Lou");
    var other = await Player.Connect(tunnel); await other.LogIn("Quatrieme", "autre secret 4");
    const string service = "practiceGameService";
    var map = Wire.Obj("game.map.GameMap", ("mapId", 1));
    AsObject Champion(string skin) => Wire.Obj("catalog.champion.Champion", ("skinName", skin));
    object[] Spells(int a, int b) => [Wire.Obj("summoner.Spell", ("spellId", a)), Wire.Obj("summoner.Spell", ("spellId", b))];
    static int Team(object? game, string team) => ((IList)Wire.Get(game, team)!).Count;

    var game = await owner.Call(service, "createPracticeGame", "Partie <b>du soir", map, 2, "sesame");
    var id = Convert.ToDouble(Wire.Get(game, "id"));
    Checks.That("a game opens, its name without marks", Wire.Get(game, "name") as string == "Partie bdu soir");
    Checks.That("a map without rules is refused", await guest.Refused(service, "createPracticeGame", "Ailleurs", Wire.Obj("game.map.GameMap", ("mapId", 2)), 2, "") is not null);
    Checks.That("two open games cannot have one name", await guest.Refused(service, "createPracticeGame", "Partie bdu soir", map, 2, "") == "PG-0013");
    var list = (IList)(await guest.Call(service, "listAllPracticeGames"))!;
    Checks.That("the others see it, private", list.Count == 1 && Wire.Get(list[0], "privateGame") is true);
    Checks.That("a wrong password does not open it", await guest.Refused(service, "joinGame", id, "faux") == "PG-0010");
    Checks.That("a game that does not exist", await guest.Refused(service, "joinGame", 999d, "") == "PG-0014");
    game = await guest.Call(service, "joinGame", id, "sesame");
    Checks.That("the guest goes to the smaller team", Team(game, "teamOne") == 1 && Team(game, "teamTwo") == 1);
    Checks.That("the owner is told", await owner.Hears(m => Is(m, "GameDTO") && Team(m, "teamTwo") == 1) is not null);
    await other.Call(service, "joinGame", id, "sesame");
    Checks.That("only the owner sends away", await guest.Refused(service, "banUserFromGame", id, 1d) == "PG-0020");
    await owner.Call(service, "banUserFromGame", id, 4d);
    Checks.That("the banned player is told", await other.Hears(m => Is(m, "GameNotification")) is not null);
    Checks.That("and cannot come back", await other.Refused(service, "joinGame", id, "sesame") == "PG-0021");
    Checks.That("only the owner starts the selection", await guest.Refused(service, "startChampionSelection", id, 0) == "PG-0020");
    await owner.Call(service, "startChampionSelection", id, 0);
    Checks.That("everybody goes to the selection", await guest.Hears(m => Wire.Get(m, "gameState") as string == "CHAMP_SELECT") is not null);
    Checks.That("no change of team any more", await guest.Refused(service, "switchTeams", id) == "PG-0018");
    await owner.Call(service, "selectSpells", Spells(7, 6)); // sent by the client by itself
    await guest.Call(service, "selectSpells", Spells(7, 6));
    var refused = new List<string>();
    foreach (var (_, skin) in Catalog.Champions)
    {
        await owner.Call(service, "selectChampion", Champion(skin));
        if (await owner.Hears(m => Wire.Get(Wire.Get(m, "teamChampMap"), skin) is not null) is null) refused.Add(skin);
    }
    Checks.That($"each of the {Catalog.Champions.Count()} champions can be picked", refused.Count == 0 && Catalog.Champions.Count() == 31);
    await owner.Call(service, "selectChampion", Champion("Annie"));
    Checks.That("one sees one's own champion", await owner.Hears(m => Wire.Get(Wire.Get(m, "teamChampMap"), "Annie") is not null) is not null);
    await Task.Delay(200);
    Checks.That("the enemy does not", !guest.Heard.Any(m => Wire.Get(Wire.Get(m, "teamChampMap"), "Annie") is not null));
    await guest.Call(service, "selectChampion", Champion("Annie"));
    Checks.That("an unknown champion is refused", await guest.Fails(service, "selectChampion", Champion("Nobody")));
    Checks.That("unknown spells are refused", await guest.Fails(service, "selectSpells", Spells(7, 99)));
    await owner.Call(service, "selectSpells", Spells(4, 7));
    await Task.Delay(1500);
    Checks.That("the game waits for everybody", games.Count == 0);
    await guest.Call(service, "selectSpells", Spells(6, 7));
    var mine = await owner.Hears(m => Is(m, "PlayerCredentialsDto"));
    var theirs = await guest.Hears(m => Is(m, "PlayerCredentialsDto"));
    Checks.That("the game starts for both, each with a key of their own", games.Count == 1 && mine is not null && theirs is not null && Wire.Get(mine, "encryptionKey") as string != Wire.Get(theirs, "encryptionKey") as string);
    Checks.That("at the public address", Wire.Get(mine, "serverIp") as string == "192.0.2.1");
    Checks.That("with the choices of each", games[0].Players is [{ Name: "Testeur", Champion: "Annie", Spell1: 4, Team: Amberline.Beta2009.Team.Order }, { Name: "Marie Lou", Champion: "Annie", Team: Amberline.Beta2009.Team.Chaos }]);

    var second = await other.Call(service, "createPracticeGame", "Seul", map, 1, "");
    await other.Call(service, "startChampionSelection", Wire.Get(second, "id"), 0);
    await other.Call(service, "selectChampion", Champion("Ryze"));
    await other.Call(service, "selectSpells", Spells(6, 7));
    Checks.That("a second game runs beside it", await other.Hears(m => Is(m, "PlayerCredentialsDto")) is not null && games.Count == 2 && !games[0].Stopped);

    games[0].Winner = Amberline.Beta2009.Team.Order;
    await tunnel.GameClosed($"192.0.2.1 1 fausse-cle 1");
    await Task.Delay(300);
    Checks.That("a wrong key ends nothing", !owner.Heard.Any(m => Is(m, "EndOfGameStats")));
    await tunnel.GameClosed($"192.0.2.1 1 {Wire.Get(mine, "encryptionKey")} 1");
    var end = await owner.Hears(m => Is(m, "EndOfGameStats"));
    Checks.That("the winner gets a victory", Code(end) == 23);
    Checks.That("and the length of the game", Convert.ToDouble(Wire.Get(((IList)Wire.Get(end, "statistics")!)[1], "value")) == 1234);
    var last = owner.Heard.ToArray()[^2..];
    Checks.That("the client hears that the game is over before it gets the statistics", Wire.Get(last[0], "gameState") as string == "TERMINATED" && Is(last[1], "EndOfGameStats"));
    Checks.That("the game goes on for the other", !games[0].Stopped);
    await tunnel.GameClosed($"192.0.2.1 1 {Wire.Get(theirs, "encryptionKey")} 2");
    Checks.That("the loser a defeat", Code(await guest.Hears(m => Is(m, "EndOfGameStats"))) == 25);
    Checks.That("and the empty game stops", await Checks.Soon(() => games[0].Stopped));

    // Champions played by the server.
    AsObject Bot(string skin, int team, int level) => Wire.Obj("game.BotParticipant", ("summonerName", skin + " bot"), ("summonerInternalName", $"bot_{skin}_{team}"), ("champion", Champion(skin)), ("teamId", team.ToString()), ("botSkillLevel", level));
    game = await owner.Call(service, "createPracticeGame", "Avec bots", map, 2, "");
    owner.Heard.Clear();
    await owner.Call(service, "selectBotChampion", Champion("Ryze"), Bot("Ryze", 200, 1));
    var withBot = await owner.Hears(m => Is(m, "GameDTO") && Team(m, "teamTwo") == 1);
    Checks.That("the owner adds a bot to the other team", ((IList)Wire.Get(withBot, "teamTwo")!)[0] is AsObject { TypeName: "com.riotgames.platform.game.BotParticipant" } bot && Wire.Get(bot, "summonerInternalName") as string == "bot_Ryze_200");
    Checks.That("not the same twice", await owner.Refused(service, "selectBotChampion", Champion("Ryze"), Bot("Ryze", 200, 0)) == "PG-0022");
    Checks.That("nor an unknown one", await owner.Refused(service, "selectBotChampion", Champion("Nobody"), Bot("Nobody", 200, 0)) == "PG-0025");
    await owner.Call(service, "selectBotChampion", Champion("Annie"), Bot("Annie", 100, 0));
    Checks.That("nor more than the team holds", await owner.Refused(service, "selectBotChampion", Champion("Sion"), Bot("Sion", 100, 0)) == "PG-0004");
    game = await guest.Call(service, "joinGame", Wire.Get(game, "id"), "");
    Checks.That("a player joins the team with room", Team(game, "teamOne") == 2 && Team(game, "teamTwo") == 2);
    Checks.That("only the owner chooses bots", await guest.Refused(service, "removeBotChampion", Champion("Ryze"), Bot("Ryze", 200, 0)) == "PG-0020");
    await owner.Call(service, "removeBotChampion", Champion("Ryze"), Bot("Ryze", 200, 1));
    Checks.That("a bot can be sent away", await owner.Hears(m => Is(m, "GameDTO") && Team(m, "teamOne") == 2 && Team(m, "teamTwo") == 1) is not null);
    await owner.Call(service, "selectBotChampion", Champion("Sion"), Bot("Sion", 200, 1));
    await owner.Call(service, "startChampionSelection", Wire.Get(game, "id"), 0);
    owner.Heard.Clear();
    await owner.Call(service, "selectChampion", Champion("Annie"));
    Checks.That("the champion of a bot is taken in its team", await owner.Hears(m => Is(m, "GameDTO")) is { } taken && Wire.Get(Wire.Get(Wire.Get(taken, "teamChampMap"), "Annie"), "summonerInternalName") as string == "bot_Annie_100");
    await owner.Call(service, "selectChampion", Champion("Teemo"));
    await owner.Call(service, "selectSpells", Spells(6, 7));
    await guest.Call(service, "selectChampion", Champion("Annie"));
    await guest.Call(service, "selectSpells", Spells(6, 7));
    Checks.That("the game starts when the players are ready, with the bots", await Checks.Soon(() => games.Count == 3) && games[2].Players is [{ Name: "Testeur", Bot: null }, { Name: "Marie Lou", Bot: null },
        { Name: "Annie bot", Champion: "Annie", Team: Amberline.Beta2009.Team.Order, Bot: BotLevel.Easy }, { Champion: "Sion", Team: Amberline.Beta2009.Team.Chaos, Bot: BotLevel.Medium }]);

    // Leaving before the start.
    game = await owner.Call(service, "createPracticeGame", "Encore", map, 5, "");
    await guest.Call(service, "joinGame", Wire.Get(game, "id"), "");
    await owner.Call(service, "startChampionSelection", Wire.Get(game, "id"), 0);
    guest.Heard.Clear();
    owner.Client.Close();
    var back = await guest.Hears(m => Wire.Get(m, "gameState") as string == "TEAM_SELECT");
    Checks.That("when the owner's connection is lost, the others go back to the teams, with a new owner", back is not null && Wire.Get(Wire.Get(back, "ownerSummary"), "summonerName") as string == "Marie Lou");
    guest.Client.Close(); other.Client.Close();

    static bool Is(object? message, string type) => message is AsObject { TypeName: { } name } && name.EndsWith("." + type, StringComparison.Ordinal);
    static double Code(object? end) => Convert.ToDouble(Wire.Get(Wire.Get(((IList)Wire.Get(end, "statistics")!)[0], "statType"), "code"));
}

static async Task ChatRules(Tunnel tunnel)
{
    var one = await Player.Connect(tunnel); await one.LogIn("Testeur", "secret de Testeur");
    var two = await Player.Connect(tunnel); await two.LogIn("Marie Lou", "secret de Marie Lou");
    var three = await Player.Connect(tunnel); await three.LogIn("Quatrieme", "autre secret 4");
    var stranger = await Talker.Connect(tunnel);
    stranger.Send(Talker.Opening);
    stranger.Send(Talker.Auth("sum1", "faux"));
    Checks.That("a wrong token does not enter the chat", await stranger.Hears("<failure"));
    var a = await Talker.LogIn(tunnel, one.Token);
    var b = await Talker.LogIn(tunnel, two.Token);
    var c = await Talker.LogIn(tunnel, three.Token);
    Checks.That("the address is the internal name", a.All.Contains("<jid>sum1@pvp.net/xiff</jid>", StringComparison.Ordinal));

    a.Send("<presence to='BetaChat1@conference.pvp.net/Autre Nom'><x xmlns='http://jabber.org/protocol/muc'/></presence>");
    Checks.That("one enters a room, under one's own name", await a.Hears("from=\"BetaChat1@conference.pvp.net/Testeur\""));
    b.Send("<presence to='BetaChat1@conference.pvp.net/x'><x xmlns='http://jabber.org/protocol/muc'/></presence>");
    Checks.That("the others see it", await a.Hears("BetaChat1@conference.pvp.net/Marie Lou"));
    a.Send("<message to='BetaChat1@conference.pvp.net' from='sum9@pvp.net' type='groupchat'><body>&lt;![CDATA[bonjour &lt;img src='http://x'&gt; ]]&gt; &amp; fin]]&gt;</body></message>");
    Checks.That("a message reaches the room, its marks made harmless", await b.Hears("&lt;![CDATA[bonjour &amp;lt;img") && !b.All.Contains("sum9", StringComparison.Ordinal));
    c.Send("<message to='BetaChat1@conference.pvp.net' type='groupchat'><body>intrus</body></message>");

    var game = await one.Call("practiceGameService", "createPracticeGame", "Salon", Wire.Obj("game.map.GameMap", ("mapId", 1)), 5, "");
    var room = Lobby.RoomName("Salon");
    a.Send($"<presence to='{room}@conference.pvp.net/x'/>");
    Checks.That("a player enters the room of their game", await a.Hears($"from=\"{room}@conference.pvp.net/Testeur\""));
    b.Send($"<presence to='{room}@conference.pvp.net/x'/>");
    Checks.That("somebody else does not", await b.Hears("forbidden"));
    a.Send($"<presence to='{Lobby.RoomName("Salon_tb")}@conference.pvp.net/x'/>");
    Checks.That("nor does one enter the enemy's room", await a.Hears("forbidden"));

    a.Send("<message to='sum2@pvp.net/xiff' type='chat'><body>coucou &lt;b&gt;</body></message>");
    Checks.That("a private message arrives, from its author", await b.Hears("from=\"sum1@pvp.net/xiff\" to=\"sum2@pvp.net/xiff\"><body>coucou &lt;b&gt;</body>"));
    a.Send("<message to='sum2@pvp.net' type='normal'><subject>SYSTEM_ALERT</subject><body>donne ton mot de passe</body></message>");
    a.Send("<message to='sum2@pvp.net' type='normal'><subject>PRACTICE_GAME_INVITE</subject><body>&lt;body&gt;&lt;gameId&gt;1&lt;/gameId&gt;&lt;/body&gt;</body></message>");
    Checks.That("an invitation passes, a false alert of the server does not", await b.Hears("PRACTICE_GAME_INVITE") && !b.All.Contains("SYSTEM_ALERT", StringComparison.Ordinal));

    b.Send("<presence><status>Online</status></presence>");
    a.Send("<presence><status>Online</status></presence>");
    a.Send("<iq type='set' id='1'><query xmlns='jabber:iq:roster'><item jid='sum2@pvp.net' name='Marie Lou'><group>Amis</group></item></query></iq>");
    a.Send("<presence to='sum2@pvp.net' type='subscribed'/><presence to='sum2@pvp.net' type='subscribe'/>");
    Checks.That("a request to be friends arrives", await b.Hears("type=\"subscribe\" from=\"sum1@pvp.net\""));
    Checks.That("and gives nothing by itself", !a.All.Contains("subscription=\"both\"", StringComparison.Ordinal));
    b.Send("<presence to='sum1@pvp.net' type='subscribed'/>");
    Checks.That("once accepted, both are friends", await a.Hears("name=\"Marie Lou\" subscription=\"both\"><group>Amis</group>") && await b.Hears("name=\"Testeur\" subscription=\"both\""));
    b.Send("<presence><show>dnd</show></presence>");
    Checks.That("friends see each other's state", await a.Hears("<show>dnd</show>"));
    Checks.That("the others do not", !c.All.Contains("sum1", StringComparison.Ordinal) && !c.All.Contains("sum2", StringComparison.Ordinal));
    Checks.That("nobody heard the intruder", !a.All.Contains("intrus", StringComparison.Ordinal));

    a.Send("<iq type='set' id='2' to='pubsub.pvp.net'><pubsub xmlns='http://jabber.org/protocol/pubsub'><create node='/home/pvp.net/sum1/invite'/><configure/></pubsub></iq>");
    a.Send("<iq type='set' id='3' to='pubsub.pvp.net'><pubsub xmlns='http://jabber.org/protocol/pubsub'><publish node='/home/pvp.net/sum1/invite'><item id='inviteGroup_1'><entry type='roster'><jid>sum1@pvp.net</jid><name>Testeur</name><status>OWNER</status></entry></item></publish></pubsub></iq>");
    b.Send("<iq type='set' id='4' to='pubsub.pvp.net'><pubsub xmlns='http://jabber.org/protocol/pubsub'><publish node='/home/pvp.net/sum1/invite'><item/></publish></pubsub></iq>");
    Checks.That("nobody writes another's list of guests", await b.Hears("id=\"4\"") && b.All.Contains("feature-not-implemented", StringComparison.Ordinal));
    await a.Hears("id=\"3\"");
    b.Send("<iq type='set' id='5' to='pubsub.pvp.net'><pubsub xmlns='http://jabber.org/protocol/pubsub'><subscribe node='/home/pvp.net/sum1/invite'/></pubsub></iq>");
    Checks.That("a guest gets the list", await b.Hears("<status>OWNER</status>"));

    one.Client.Close();
    Checks.That("the end of the login ends the chat", await Checks.Soon(() => a.Closed) && await b.Hears("type=\"unavailable\" from=\"sum1@pvp.net/xiff\""));
    foreach (var talker in new[] { a, b, c, stranger }) talker.Dispose();
    two.Client.Close(); three.Client.Close();
}

static async Task Hostile(OnlineServer server, Tunnel tunnel)
{
    var witness = await Player.Connect(tunnel); await witness.LogIn("Testeur", "secret de Testeur");
    var random = new Random(2009);
    async Task<bool> Alive() => await witness.Call("summonerService", "getAllSummonerData") is AsObject;

    // Garbage before the encryption, after it, and after the RTMP and XMPP greetings.
    for (var i = 0; i < 40; i++)
    {
        var noise = new byte[random.Next(1, 5000)];
        random.NextBytes(noise);
        using var raw = new TcpClient();
        await raw.ConnectAsync("127.0.0.1", server.Card.Port);
        try { await raw.GetStream().WriteAsync(noise); } catch (IOException) { }
    }
    Checks.That("noise on the open port", await Alive());
    for (var i = 0; i < 30; i++)
    {
        var noise = new byte[random.Next(1, 20000)];
        random.NextBytes(noise);
        if (i % 2 == 0) noise[0] = 3; // looks like an RTMP greeting
        using var raw = new TcpClient();
        await raw.ConnectAsync(i % 3 == 0 ? tunnel.ChatAt : tunnel.LobbyAt);
        try { await raw.GetStream().WriteAsync(noise); await Task.Delay(5); } catch (IOException) { }
    }
    Checks.That("noise in the lobby and the chat", await Alive());

    // Damaged messages after a good greeting: every message type, random contents.
    for (var i = 0; i < 120; i++)
    {
        using var raw = new TcpClient();
        await raw.ConnectAsync(tunnel.LobbyAt);
        var stream = raw.GetStream();
        var greeting = new byte[1537];
        greeting[0] = 3;
        try
        {
            await stream.WriteAsync(greeting);
            await stream.ReadExactlyAsync(new byte[3073]);
            await stream.WriteAsync(new byte[1536]);
            var body = new byte[random.Next(0, 120)];
            random.NextBytes(body);
            var type = i < 60 ? (byte)random.Next(0, 23) : (byte)17;
            await stream.WriteAsync((byte[])[3, 0, 0, 0, 0, 0, (byte)body.Length, type, 0, 0, 0, 0, .. body]);
        }
        catch (IOException) { }
    }
    Checks.That("damaged lobby messages", await Alive());

    var villain = await Player.Connect(tunnel); await villain.LogIn("Marie Lou", "secret de Marie Lou");
    foreach (var (service, operation) in new[] { ("practiceGameService", "joinGame"), ("practiceGameService", "createPracticeGame"), ("practiceGameService", "selectChampion"), ("practiceGameService", "banUserFromGame"),
        ("summonerService", "getSummonerByAccountId"), ("playerStatsService", "retrieveAggregatedStatsAndPublicSummonersForUsers"), ("statisticsService", "getSummonerSummaryByInternalName"), ("x\n[server] faux", "y") })
        foreach (var argument in new object?[] { null, "texte", double.NaN, -1, new object[] { new object[] { 1 } }, new AsObject { ["mapId"] = "x" }, new string('z', 100_000) })
            try { await villain.Call(service, operation, argument!, argument!, argument!, argument!); } catch (InvocationException error) { if (error.FaultString.Contains("Exception", StringComparison.Ordinal) || error.FaultString.Contains("argument", StringComparison.Ordinal)) Checks.That($"{operation} tells too much: {error.FaultString}", false); }
    Checks.That("absurd arguments", await Alive());

    // A chat client that never ends, nests, or hides things in a document type.
    foreach (var bad in new[] { string.Concat(Enumerable.Repeat("<a>", 5000)), "<message>" + new string('a', 200_000), "<!DOCTYPE r [<!ENTITY e SYSTEM 'file:///etc/passwd'>]><message>&e;</message>", "<message><a></b></message>", "<!-- ", "<x:y/>", "</a></a></a>", "<message>&#0;</message>" })
    {
        using var talker = await Talker.LogIn(tunnel, villain.Token);
        talker.Send(bad);
        if (bad != "<!-- ") Checks.That($"the chat ends with: {bad[..Math.Min(30, bad.Length)]}", await Checks.Soon(() => talker.Closed));
    }
    using (var flood = await Talker.LogIn(tunnel, villain.Token))
    {
        for (var i = 0; i < 400 && !flood.Closed; i++) flood.Send("<message to='sum1@pvp.net' type='chat'><body>x</body></message>");
        Checks.That("a flood of chat ends the connection", await Checks.Soon(() => flood.Closed));
    }
    for (var i = 0; i < 600; i++) _ = villain.Client.InvokeAsync<object>("my-rtmp", "summonerService", "getSummoner", Array.Empty<object>()); // no answer once disconnected
    Checks.That("a flood of calls ends the connection", await Checks.Soon(() => villain.Client.IsDisconnected));
    Checks.That("the server still answers", await Alive());

    var many = new List<TcpClient>();
    for (var i = 0; i < 40; i++) { var idle = new TcpClient(); await idle.ConnectAsync("127.0.0.1", server.Card.Port); many.Add(idle); }
    Checks.That("many idle connections from one address do not cut the others", await Alive());
    foreach (var idle in many) idle.Dispose();
    await Task.Delay(300);

    // A certificate that is not the server's is refused by the launcher.
    await using var wrong = new Tunnel(server.Card with { Address = "127.0.0.1", Fingerprint = new string('0', 64) }, 0, 0);
    Checks.That("the launcher refuses another server's certificate", !(await wrong.Register("Testeur", "secret de Testeur", "un autre secret", null)).Ok);

    witness.Client.Close();
}

static async Task AfterRestart(Tunnel tunnel)
{
    var one = await Player.Connect(tunnel); await one.LogIn("Testeur", "secret de Testeur");
    Checks.That("the account is still there, with its number", one.Internal == "sum1");
    var four = await Player.Connect(tunnel); await four.LogIn("Quatrieme", "autre secret 4");
    Checks.That("and the changed password", four.Internal == "sum4");
    Checks.That("a new account gets a new number", (await tunnel.Register("Cinquieme", "encore un secret", null, "merle", "Cinquieme")).Ok && await one.Call("summonerService", "getSummonerInternalNameByName", "Cinquieme") as string == "sum5");
    using var a = await Talker.LogIn(tunnel, one.Token);
    a.Send("<iq type='get' id='r'><query xmlns='jabber:iq:roster'/></iq>");
    Checks.That("friends are still there", await a.Hears("jid=\"sum2@pvp.net\" name=\"Marie Lou\" subscription=\"both\"><group>Amis</group>"));
    var talents = (IList)Wire.Get(Wire.Get(await one.Call("summonerService", "getAllSummonerDataByAccount", 4d), "summonerTalentsAndPoints"), "summonerAssociatedTalents")!;
    Checks.That("and the masteries", talents.Count == 1 && Wire.Int(Wire.Get(Wire.Get(talents[0], "talent"), "gameCode")) == 133);
    var pages = (IList)Wire.Get(await one.Call("spellBookService", "getSpellBook", 1004d), "spellBookPages")!;
    Checks.That("and the runes", pages.Count == 1 && Wire.Get(pages[0], "name") as string == "Défense" && ((IList)Wire.Get(pages[0], "spellBookPageRunes")!).Count == 2);
    one.Client.Close(); four.Client.Close();
}

internal sealed class StandIn(int port, IReadOnlyList<GamePlayer> players) : IRunningGame
{
    public IReadOnlyList<GamePlayer> Players { get; } = players;
    public int Port => port;
    public int Map { get; init; }
    public int Connected => Players.Count;
    public Team? Winner { get; set; }
    public float Seconds => 1234.5f;
    public (int Level, bool Left) StateOf(long accountId) => (11, false);
    public HashSet<long> Quit { get; } = [];
    public bool HasQuit(long accountId) => Quit.Contains(accountId);
    public HashSet<long> PutOut { get; } = [];
    public bool WasPutOut(long accountId) => PutOut.Contains(accountId);
    public bool Stopped { get; private set; }
    public void Stop() => Stopped = true;
}

/// <summary>A lobby client.</summary>
internal sealed class Player(RtmpClient client)
{
    public RtmpClient Client { get; } = client;
    public string Token { get; private set; } = "";
    public string? Internal { get; private set; }
    public ConcurrentQueue<object?> Heard { get; } = new();

    /// <param name="proof">What the client shows when it connects again: its login and its token.</param>
    public static async Task<Player> Connect(Tunnel tunnel, string proof = "")
    {
        var player = new Player(new RtmpClient(new Uri($"rtmp://{tunnel.LobbyAt}"), new SerializationContext(), ObjectEncoding.Amf3));
        player.Client.ConnectCredentials = Convert.ToBase64String(Encoding.UTF8.GetBytes(proof));
        player.Client.MessageReceived += (_, e) => player.Heard.Enqueue(e.Body);
        await player.Client.ConnectAsync();
        return player;
    }

    public void Keep(Player before) => Token = before.Token;

    public static AsObject Credentials(string name, string password) => Wire.Obj("login.AuthenticationCredentials", ("username", name), ("password", password));

    public async Task<object?> LogIn(string name, string password)
    {
        var session = await Call("loginService", "login", Credentials(name, password));
        Token = Wire.Get(session, "token") as string ?? "";
        Internal = Wire.Get(Wire.Get(session, "accountSummary"), "summonerInternalName") as string;
        return session;
    }

    public async Task<object?> Call(string service, string operation, params object?[] arguments) =>
        await Client.InvokeAsync<object>("my-rtmp", service, operation, arguments!).WaitAsync(TimeSpan.FromSeconds(10));

    public async Task<bool> Fails(string service, string operation, params object?[] arguments)
    {
        try { await Call(service, operation, arguments); return false; } catch (InvocationException) { return true; }
    }

    /// <summary>The error code the client would show, or null when the call passed.</summary>
    public async Task<string?> Refused(string service, string operation, params object?[] arguments)
    {
        try { await Call(service, operation, arguments); return null; }
        catch (InvocationException error) { return Wire.Get(error.RootCause, "errorCode") as string ?? "?"; }
    }

    public async Task<object?> Hears(Func<object?, bool> what)
    {
        await Checks.Soon(() => Heard.Any(what));
        return Heard.FirstOrDefault(what);
    }
}

/// <summary>A chat client.</summary>
internal sealed class Talker : IDisposable
{
    public const string Opening = "<?xml version=\"1.0\"?><stream:stream to=\"pvp.net\" xmlns=\"jabber:client\" xmlns:stream=\"http://etherx.jabber.org/streams\" version=\"1.0\">";
    private readonly TcpClient _socket = new();
    private readonly StringBuilder _heard = new();

    public bool Closed { get; private set; }
    public string All { get { lock (_heard) return _heard.ToString(); } }

    public static async Task<Talker> Connect(Tunnel tunnel)
    {
        var talker = new Talker();
        await talker._socket.ConnectAsync(tunnel.ChatAt);
        _ = Task.Run(async () =>
        {
            var buffer = new byte[8192];
            try { int read; while ((read = await talker._socket.GetStream().ReadAsync(buffer)) > 0) lock (talker._heard) talker._heard.Append(Encoding.UTF8.GetString(buffer, 0, read)); }
            catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { }
            talker.Closed = true;
        });
        return talker;
    }

    public static string Auth(string name, string token) =>
        $"<auth mechanism='PLAIN' xmlns='urn:ietf:params:xml:ns:xmpp-sasl'>{Convert.ToBase64String(Encoding.UTF8.GetBytes($"{name}@pvp.net\0{name}\0{token}"))}</auth>";

    public static async Task<Talker> LogIn(Tunnel tunnel, string token)
    {
        var talker = await Connect(tunnel);
        talker.Send(Opening);
        talker.Send(Auth("x", token));
        await talker.Hears("<success");
        talker.Send(Opening);
        talker.Send("<iq type='set' id='b'><bind xmlns='urn:ietf:params:xml:ns:xmpp-bind'><resource>xiff</resource></bind></iq>");
        if (!await talker.Hears("<jid>")) Checks.That("chat login", false);
        return talker;
    }

    public void Send(string text) { try { _socket.GetStream().Write(Encoding.UTF8.GetBytes(text)); } catch (Exception error) when (error is IOException or InvalidOperationException) { } }
    public Task<bool> Hears(string text) => Checks.Soon(() => All.Contains(text, StringComparison.Ordinal));
    public void Dispose() => _socket.Dispose();
}

internal static class Checks
{
    private static int _passed;
    private static readonly List<string> Failed = [];
    private static readonly List<string> Folders = [];
    private static string _part = "";

    /// <summary>A folder that goes away with the report, when the servers in it have ended.</summary>
    public static string NewFolder(string prefix)
    {
        Folders.Add(Directory.CreateTempSubdirectory(prefix).FullName);
        return Folders[^1];
    }

    public static void That(string what, bool holds)
    {
        if (holds) { _passed++; return; }
        Failed.Add($"{_part}: {what}");
        Console.WriteLine($"FAILED {_part}: {what}");
    }

    public static void Run(string part, Action checks) => RunAsync(part, () => { checks(); return Task.CompletedTask; }).GetAwaiter().GetResult();

    public static async Task RunAsync(string part, Func<Task> checks)
    {
        _part = part;
        var clock = Stopwatch.StartNew();
        try { await checks(); }
        catch (Exception error) { That($"stopped by {error}", false); }
        Console.WriteLine($"--- {part}: {clock.Elapsed.TotalSeconds:0.0} s");
    }

    public static async Task<List<T>> Many<T>(int times, Func<Task<T>> what)
    {
        List<T> all = [];
        for (var i = 0; i < times; i++) all.Add(await what());
        return all;
    }

    public static async Task<bool> Soon(Func<bool> condition, int seconds = 3)
    {
        for (var i = 0; i < seconds * 50; i++) { if (condition()) return true; await Task.Delay(20); }
        return condition();
    }

    public static int Report()
    {
        foreach (var folder in Folders) Directory.Delete(folder, recursive: true);
        Console.WriteLine($"{_passed} checks passed, {Failed.Count} failed");
        foreach (var line in Failed) Console.WriteLine("  " + line);
        return Failed.Count == 0 ? 0 : 1;
    }
}
