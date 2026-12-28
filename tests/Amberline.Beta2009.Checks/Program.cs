using System.Diagnostics;
using System.Numerics;
using Amberline.Beta2009;

// Runs the rules of the game without clients, faster than real time, on the files of a 2009 client:
//   dotnet run --project tests/Amberline.Beta2009.Checks -c Release -- <folder of RiotLOL_Client_AB.exe> [sorts-2009.zip [names of champions, to check only their spells]]
if (args.Length < 1 || !Directory.Exists(args[0])) { Console.Error.WriteLine("usage: Checks <game folder> [archive of spell scripts [champion...]]"); return 2; }
var data = new ClientData(args[0]);
var library = new SpellLibrary(data, args.ElementAtOrDefault(1));
var failures = 0;
var unknown = new HashSet<string>();

void Check(string name, bool pass, string seen = "")
{
    if (!pass) failures++;
    Console.WriteLine($"{(pass ? "ok  " : "FAIL")} {name}{(seen.Length > 0 ? $"  [{seen}]" : "")}");
}

(World World, Recorder Seen) NewGame(float firstWave = 1e9f)
{
    var recorder = new Recorder();
    var world = new World(data, recorder, firstWave, library) { HeroesActAlone = false };
    recorder.Clock = () => world.Time;
    return (world, recorder);
}

void RunUntil(World world, float time, Func<bool>? stop = null) { while (world.Time < time && !world.Ended && stop?.Invoke() != true) world.Update(); }

if (args.Length <= 2 || args.Contains("world")) WorldRules();
if (args.Length <= 2 || args.Contains("targets")) TargetRules();
if (args.Length <= 2 || args.Contains("collisions")) CollisionRules();
if (args.Length == 2 || args.Contains("journal")) JournalRules();
if (args.Length == 2 || args.Contains("hiding")) { HidingRules(); WallSeenWhole(); }
if (args.Length <= 2 || args.Contains("orders")) ForgetsItsOrders();
if (args.Length <= 2 || args.Contains("orders")) ArrivesWhereSomebodyStands();
if (args.Length <= 2 || args.Contains("orders")) WalksAroundARow();
if (args.Length <= 2 || args.Contains("orders")) WalksAroundWhoStepsIn();
if (args.Length <= 2 || args.Contains("orders")) TurnsBackAtOnce();
if (args.Length <= 2 || args.Contains("orders")) { StrikesUnseen(); ComesOut(); ComesAlongAWall(); PassesBetween(); }
if (args.Length <= 2 || args.Contains("crowds")) Crowds();
if (args.Length <= 2 || args.Contains("jungle")) { JungleRules(); JungleRewards(); JungleTaunt(); KeepsItsTarget(); ClearsTheCamp(); JungleCorners(); BaronsBlows(); }
if (args.Length <= 2 || args.Contains("crowds") || args.Contains("group")) MinionLeavesAGroup();
if (args.Length <= 2 || args.Contains("shop")) ShopChecks.Run(data, NewGame().World, Check);
if (args.Length <= 2 || args.Contains("masteries")) MasteryChecks.Run(data, Check);
if (args.Length == 2 || args.Contains("menu")) MenuChecks.Run(data, library, Check);
if (args.Length == 2 || args.Contains("launcher")) LauncherChecks.Run(Check);
if (args.Length == 2 || args.Contains("cheats")) CheatChecks.Run(() => NewGame(), Check);
if (args.Length >= 2)
{
    SpellRules();
    if (args.Length == 2 || args.Contains("talents")) new BetaChecks(NewGame, (name, pass, seen) => Check(name, pass, seen)).Talents();
    if ((args.Length == 2 || args.Contains("abandoned")) && data.HasCharacter("Averdrian")) new BetaChecks(NewGame, (name, pass, seen) => Check(name, pass, seen)).OldChampions();
    if (args.Length == 2 || args.Contains("runes")) new BetaChecks(NewGame, (name, pass, seen) => Check(name, pass, seen)).Runes(data, args[0]);
    if (args.Length == 2 || args.Contains("beta")) new BetaChecks(NewGame, (name, pass, seen) => Check(name, pass, seen)).Run();
    if (args.Length == 2 || args.Contains("newer")) new BetaChecks(NewGame, (name, pass, seen) => Check(name, pass, seen)).Newer();
    if (args.Length == 2 || args.Contains("habits")) new BetaChecks(NewGame, (name, pass, seen) => Check(name, pass, seen)).Habits();
    if (args.Length == 2 || args.Contains("habits")) new BetaChecks(NewGame, (name, pass, seen) => Check(name, pass, seen)).Effects();
    // Two minutes and more: only when asked for, with the names of champions or for all.
    if (args.Contains("endurance")) return Endurance.Run(data, () => NewGame(SummonersRift.FirstWave), args.Skip(3).Select(int.Parse).FirstOrDefault(4), args.Skip(4).Select(int.Parse).FirstOrDefault(1)) ? 0 : 1;
    if (args.Contains("interruptions")) { new BetaChecks(NewGame, (name, pass, seen) => Check(name, pass, seen)).Interruptions([.. args[2..].Where(a => a != "interruptions")]); return failures == 0 ? 0 : 1; }
    if (args.Contains("vanishings")) { new BetaChecks(NewGame, (name, pass, seen) => Check(name, pass, seen)).Vanishings([.. args[2..].Where(a => a != "vanishings")]); return failures == 0 ? 0 : 1; }
    if (args.Contains("clashes")) { new BetaChecks(NewGame, (name, pass, seen) => Check(name, pass, seen)).Clashes([.. args[2..].Where(a => a != "clashes")]); return failures == 0 ? 0 : 1; }
    if (args.Length == 2 || args.Contains("rules")) new RuleChecks(NewGame, (name, pass, seen) => Check(name, pass, seen)).Run();
    if (args.Length == 2 || args.Contains("items")) ItemChecks.Run(data, args[0], () => NewGame(), Check);
    if (args.Length == 2 || args.Contains("bots")) BotChecks.Run(data, () => NewGame(SummonersRift.FirstWave), Check);
    var files = data.Names("HeroPak_client.zip").ToHashSet(StringComparer.OrdinalIgnoreCase);
    // Every champion of the beta casts every spell on a champion, on itself and on the ground. Prints what each one did.
    foreach (var name in files.Select(n => n.Split('/')).Where(p => p is ["DATA", "Characters", _, _] && p[3] == p[2] + ".inibin").Select(p => p[2]).Distinct().Order())
    {
        if (library.ScriptOfCharacter(name) is null && name != "RobBlackblade" || data.Character(name).Text("Data*Spell4") is null or "" or "BaseSpell") continue;
        if (name == "Worm") continue; // Baron Nashor: nobody plays it, and it casts by itself. JungleRules looks at it
        if (args.Length > 2 && !args[2..].Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
        if (!files.Contains($"DATA/Spells/{name}BasicAttack.inibin") && name != "RobBlackblade") continue; // another shape of a champion
        Console.WriteLine($"  {name}");
        if (args.Contains("measure") || args.Contains("ranks")) { Measures.Run(data, NewGame, name, args.Contains("ranks")); continue; }
        for (var slot = 0; slot < 4; slot++) CheckSpell(name, slot);
    }
    if (args.Length == 2 || args.Contains("summoner"))
        for (var id = 1; Catalog.SpellName(id) is { } name; id++) CheckSpell("Annie", Fighter.SummonerSlots, name);
    Console.WriteLine($"  script blocks that are not carried out: {string.Join(", ", unknown.Order())}");
    Console.WriteLine($"  numbers of the scripts replaced by those of the beta: {library.Changes.Count}");
    foreach (var change in library.Changes.Distinct().Order()) Console.WriteLine("    " + change);
    Check("every change made for the beta fits its script", !library.Changes.Any(c => c.StartsWith("NOT FOUND", StringComparison.Ordinal)), string.Join("; ", library.Changes.Where(c => c.StartsWith("NOT FOUND", StringComparison.Ordinal)).Distinct()));
}
Console.WriteLine(failures == 0 ? "all checks passed" : $"{failures} checks failed");
return failures == 0 ? 0 : 1;

void JungleRules()
{
    var (world, seen) = NewGame();
    var annie = world.AddHero(Team.Order, "Annie");
    IEnumerable<Unit> Camp(int number) => world.Units.Where(u => u.Monster?.Camp.Number == number && !u.IsDead);
    Unit Of(string character) => world.Units.First(u => u.Character == character && !u.IsDead);
    RunUntil(world, 99);
    var before100 = world.Units.Any(u => u.Kind == UnitKind.Monster);
    RunUntil(world, 101);
    Check("eleven camps appear after 100 s, Baron Nashor does not", !before100 && Enumerable.Range(1, 12).All(n => Camp(n).Any() == n < 12), $"{world.Units.Count(u => u.Kind == UnitKind.Monster)} monsters");
    world.Spells.Of(annie).AddForever("FlatHPPoolMod", 1e6f);
    // The place of a lizard of camp 1 is in a wall: it stood on the other side of it, 2400 on foot from its golem.
    float Apart(int camp) => Camp(camp).Max(u => world.WayBetween(Camp(camp).First().Position, u.Position));
    Check("the monsters of a camp stand on the same side of the walls", Enumerable.Range(1, 11).All(n => Apart(n) < 600), string.Join(" ", Enumerable.Range(1, 11).Select(n => $"{Apart(n):0}")));
    Check("the second lizard of camp 1 stands where a video of 2009 shows it", Camp(1).Any(u => u.Position == new Vector2(3700, 7560)), string.Join(" ", Camp(1).Select(u => u.Position)));
    var golem = Of("AncientGolem");
    var home = golem.Position;
    var camp = golem.Monster!.Camp.Number;
    var full = golem.MaxHealth;
    annie.Position = world.Nearest(home + new Vector2(300, 0));
    RunUntil(world, 105);
    Check("monsters leave a champion alone who does nothing", seen.Attacks.Count == 0 && golem.Position == home);
    world.AttackWithHero(annie, golem);
    RunUntil(world, 112);
    Check("the whole camp fights back", Camp(camp).Where(u => u.Monster!.Mood == MonsterMood.Fighting).Count() == 3 && seen.Attacks.Any(a => a.By == golem && a.Target == annie));
    world.StopHero(annie);
    annie.Position = world.Nearest(home + new Vector2(-3000, 0));
    RunUntil(world, 160, () => golem.Monster.Mood == MonsterMood.GoingHome);
    Check("it turns back at the leash", golem.Monster.Mood == MonsterMood.GoingHome && Vector2.Distance(golem.Position, home) is > 690 and < 820, $"{Vector2.Distance(golem.Position, home):0} from home, health {golem.Health:0}");
    RunUntil(world, 190, () => golem.Monster.Mood == MonsterMood.Idle);
    Check("home again it is healthy and calm", golem.Monster.Mood == MonsterMood.Idle && golem.Health == full && Vector2.Distance(golem.Position, home) < 100);
    // Leashed.lua: fear and taunt wake a monster at rest; it runs around the place where the fear began, and beyond the leash it turns back.
    annie.Position = world.Nearest(home + new Vector2(300, 0));
    RunUntil(world, world.Time + .5f);
    var fears = world.Time;
    world.Spells.Of(golem).SetState("Feared", true);
    var furthest = 0f;
    RunUntil(world, fears + 6, () => { furthest = Math.Max(furthest, Vector2.Distance(golem.Position, home)); return furthest > 20; });
    Check("a monster at rest runs in fear", golem.Monster.Mood == MonsterMood.Afraid && furthest is > 20 and < 560, $"{furthest:0} from home");
    world.Spells.Of(golem).SetState("Feared", false);
    RunUntil(world, world.Time + .5f);
    Check("after the fear it attacks who is near", golem.Monster.Mood == MonsterMood.Fighting && golem.Target == annie);
    annie.Position = world.Nearest(home + new Vector2(-3000, 0));
    RunUntil(world, world.Time + 60, () => golem.Monster.Mood == MonsterMood.Idle);
    Check("and goes home again", golem.Monster.Mood == MonsterMood.Idle && Vector2.Distance(golem.Position, home) < 100);
    foreach (var unit in Camp(camp).ToArray()) world.Spells.Damage(annie, unit, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
    var cleared = world.Time;
    RunUntil(world, cleared + 299);
    var early = Camp(camp).Any();
    RunUntil(world, cleared + 302);
    Check("the camp returns after 300 s, 50 health stronger", !early && Camp(camp).Count() == 3 && Camp(camp).All(u => u.Monster!.HealthBonus == 50), $"{full:0} then {Camp(camp).First().MaxHealth:0}, levels of champions included");
    RunUntil(world, 482);
    var baron = Of("Worm");
    Check("Baron Nashor appears after 8 minutes", world.Time < 483, $"health {baron.MaxHealth:0}");
    annie.Position = world.Nearest(baron.Position + new Vector2(0, -500));
    RunUntil(world, world.Time + .5f);
    world.AttackWithHero(annie, baron);
    var before = annie.Health;
    var place = baron.Position;
    RunUntil(world, 490);
    Check("Baron Nashor strikes from its place", annie.Health < before && baron.Position == place, $"{before - annie.Health:0} damage in 8 s");
    annie.Position = world.Nearest(baron.Position + new Vector2(0, -900));
    var whole = baron.Health;
    world.Spells.Damage(annie, baron, 500, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
    Check("Baron Nashor can be hurt from beyond 700, as before 0.9.25.24", baron.Health < whole - 400 && Vector2.Distance(annie.Position, baron.Position) > 700, $"{whole - baron.Health:0}");
    var blocked = world.Units.Where(u => u.Kind == UnitKind.Monster && world.Nearest(u.Position) != u.Position).Select(u => u.Monster!.Name);
    Check("monsters stand on open ground", !blocked.Any(), string.Join(", ", blocked));
    var moved = world.Units.Where(u => u.Monster is not null).Select(u => (u.Monster!.Name, Distance: Vector2.Distance(u.Position, new(u.Monster.Camp.Places[int.Parse(u.Monster.Name[^1..]) - 1].X, u.Monster.Camp.Places[int.Parse(u.Monster.Name[^1..]) - 1].Z)))).Where(m => m.Distance > 1);
    Console.WriteLine($"     moved off a wall: {string.Join(", ", moved.Select(m => $"{m.Name} {m.Distance:0}"))}");
}

/// <summary>What the monsters give, and what their character scripts do when the archive is there.</summary>
void JungleRewards()
{
    var (world, seen) = NewGame();
    var annie = world.AddHero(Team.Order, "Annie");
    var friend = world.AddHero(Team.Order, "Ryze");
    var far = world.AddHero(Team.Order, "Sivir");
    var enemy = world.AddHero(Team.Chaos, "Bowmaster");
    Unit[] all = [annie, friend, far, enemy];
    foreach (var hero in all) world.Spells.Of(hero).AddForever("FlatHPPoolMod", 1e6f);
    var scripts = library.ScriptOfCharacter("AncientGolem") is not null;
    RunUntil(world, 101);
    // Four camps are drawn; one time in sixteen none of them has golems.
    if (!world.Units.Any(u => u.Character == "Golem")) { JungleRewards(); return; }
    Unit Of(string character) => world.Units.First(u => u.Character == character && !u.IsDead);
    IEnumerable<string> Buffs(Unit unit) => world.Spells.Of(unit).Buffs.Where(b => !b.Removed).Select(b => b.Name);
    (float Gold, float Experience)[] Kill(Unit monster)
    {
        foreach (var hero in all) hero.Position = hero == far ? world.SpawnOf(Team.Order) : world.Nearest(monster.Position + new Vector2(0, 300));
        var before = all.Select(h => world.Spells.Of(h)).Select(f => (f.Gold, f.Experience)).ToArray();
        world.Spells.Damage(annie, monster, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
        // Without what ChampionChampionDelta takes from or gives to each champion.
        return [.. all.Select((h, i) => (world.Spells.Of(h).Gold - before[i].Gold, MathF.Round((world.Spells.Of(h).Experience - before[i].Experience) / (1 + world.Spells.Of(h)["PercentEXPBonus"]))))];
    }
    string Text((float Gold, float Experience)[] given) => string.Join(", ", given.Select((g, i) => $"{all[i].Character} {g.Gold:0} gold {g.Experience:0} exp"));

    var given = Kill(Of("Wraith"));
    Check("a wraith pays its killer and shares its experience in the team", given[0] == (35, 60) && given[1] == (0, 60) && given[2] == (0, 0) && given[3] == (0, 0), Text(given));
    // HERO_EXP_RADIUS and LuaScriptHelper::GiveExpToNearHeroesFromNeutral: within 1250, and the killer from anywhere.
    float[] From(Unit monster, float killer, float other)
    {
        foreach (var hero in all) hero.Position = world.SpawnOf(hero.Team);
        (annie.Position, friend.Position) = (monster.Position + new Vector2(0, killer), monster.Position + new Vector2(0, other));
        var before = new[] { annie, friend }.Select(h => world.Spells.Of(h).Experience).ToArray();
        world.Spells.Damage(annie, monster, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
        return [.. new[] { annie, friend }.Select((h, i) => MathF.Round((world.Spells.Of(h).Experience - before[i]) / (1 + world.Spells.Of(h)["PercentEXPBonus"])))];
    }
    Check("experience of a monster reaches 1250", From(Of("LesserWraith"), 300, 1240) is [10, 10] && From(Of("LesserWraith"), 300, 1260) is [20, 0], "");
    Check("its killer has a share from any distance", From(Of("LesserWraith"), 2000, 300) is [10, 10], "");
    var hurt = Of("Golem");
    hurt.Health = 100;
    var hurtAt = world.Time;
    RunUntil(world, hurtAt + 10);
    Check("a golem gains 0.5 and 0.15 % of its health a second", hurt.Health - 100 is > 15 and < 19, $"{hurt.Health - 100:0.0} in 10 s");
    given = Kill(Of("Dragon"));
    Check("the dragon pays the whole team", given[0].Gold >= 165 + 25 && given[2] == (165, 145) && given[1] == (165, 345) && given[3] == (0, 0), Text(given));
    if (!scripts) return;

    var elder = Of("LizardElder");
    var golem = Of("AncientGolem");
    Check("the elders wear their buffs", Buffs(elder).Contains("BlessingoftheLizardElder") && Buffs(golem).Contains("CrestoftheAncientGolem"), $"{string.Join(" ", Buffs(elder))} | {string.Join(" ", Buffs(golem))}");
    world.Spells.RaiseTo(annie, 6);
    world.Spells.Upgrade(annie, 3);
    annie.Position = world.SpawnOf(Team.Order);
    world.Spells.Request(annie, 3, annie.Position + new Vector2(300, 300), annie.Position + new Vector2(300, 300), 0);
    RunUntil(world, world.Time + 2);
    var tibbers = world.Units.First(u => u.Summoning is { IsPet: true });
    var otherElder = world.Units.First(u => u.Character == "LizardElder" && u != elder && !u.IsDead);
    var had = world.Spells.Of(annie).Gold;
    world.Spells.Damage(tibbers, otherElder, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
    Check("an elder killed by Tibbers pays Annie, without its buff", world.Spells.Of(annie).Gold >= had + 60 && !Buffs(annie).Contains("BlessingoftheLizardElder") && !Buffs(tibbers).Contains("BlessingoftheLizardElder"), $"{world.Spells.Of(annie).Gold - had:0} gold, dead {otherElder.IsDead}, {string.Join(" ", Buffs(annie))}");
    Kill(elder);
    Kill(golem);
    var crowned = world.Time;
    RunUntil(world, crowned + 1);
    Check("the killer gets both buffs, the others do not", Buffs(annie).Contains("BlessingoftheLizardElder") && Buffs(annie).Contains("CrestoftheAncientGolem") && !Buffs(friend).Concat(Buffs(enemy)).Any(b => b.Contains("Elder") || b.Contains("Crest")), string.Join(" ", Buffs(annie)));
    RunUntil(world, crowned + 29);
    foreach (var hero in all) hero.Position = world.SpawnOf(hero.Team);
    var left = world.Spells.Of(annie).Buffs.Where(b => b.Name.Contains("Elder") || b.Name.Contains("Crest")).Select(b => b.EndsAt - world.Time).ToArray();
    Check("they last 150 s", left.Length == 2 && left.All(s => s is > 120 and < 123), string.Join(" ", left.Select(s => $"{s:0}")));
    enemy.Position = annie.Position + new Vector2(300, 0);
    world.Spells.Damage(enemy, annie, 1e7f, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
    RunUntil(world, world.Time + .5f);
    Check("who kills the owner takes them", Buffs(enemy).Contains("BlessingoftheLizardElder") && Buffs(enemy).Contains("CrestoftheAncientGolem") && !Buffs(annie).Any(b => b.Contains("Elder") || b.Contains("Crest")), string.Join(" ", Buffs(enemy)));
    friend.Position = enemy.Position + new Vector2(0, 300);
    friend.Health = friend.MaxHealth;
    seen.Blows.Clear();
    world.Spells.Damage(enemy, friend, 10, "PHYSICAL_DAMAGE", "DAMAGESOURCE_ATTACK", critical: false);
    RunUntil(world, world.Time + 3.5f);
    var burns = seen.Blows.Where(b => b.Source == enemy && b.Target == friend).ToArray();
    Check("only the blow sounds like one, not the burn after it", burns.Count(b => b.IsAttack) == 1 && burns.Count(b => !b.IsAttack) >= 3, string.Join(" ", burns.Select(b => b.IsAttack ? "blow" : "burn")));
    RunUntil(world, 485);
    var baron = Of("Worm");
    given = Kill(baron);
    RunUntil(world, 486);
    Check("Baron Nashor pays the team and strengthens it", given[0].Gold >= 400 + 25 && given[2] == (400, 1000) && new[] { annie, friend, far }.All(h => Buffs(h).Contains("ExaltedWithBaronNashor")) && !Buffs(enemy).Contains("ExaltedWithBaronNashor"), $"{Text(given)}; {string.Join(" ", Buffs(far))}; {string.Join(" ", Buffs(enemy))}");
    // Patch 0.9.22.15: 50 attack damage and 50 ability power, 5 % of the health and 25 mana every 5 seconds.
    Buff Exalted() => world.Spells.Of(far).Buffs.First(b => !b.Removed && b.Name == "ExaltedWithBaronNashor");
    var (exalted, damage, power) = (world.Spells.Of(far), far.AttackDamage, world.Spells.Of(far)["FlatMagicDamageMod"]);
    RunUntil(world, Exalted().EndsAt - 1);
    var ends = world.Time;
    RunUntil(world, ends + 2);
    Check("the buff of Baron Nashor gives 50 and 50 for 240 s", Math.Abs(damage - far.AttackDamage - 50) < .1f && Math.Abs(power - exalted["FlatMagicDamageMod"] - 50) < .1f && ends is > 720 and < 727, $"{damage - far.AttackDamage:0.#}, {power - exalted["FlatMagicDamageMod"]:0.#}, until {ends:0}");
    Console.WriteLine($"     blocks that are not carried out: {string.Join(", ", world.Spells.UnknownBlocks)}");
}

/// <summary>What happens around the edges of a fight with a camp: a killer who died first, a target that hides or dies, a blow while it walks home, a camp whose last monster falls late.</summary>
void JungleCorners()
{
    var (world, seen) = NewGame();
    var annie = world.AddHero(Team.Order, "Annie");
    var friend = world.AddHero(Team.Order, "Ryze");
    var enemy = world.AddHero(Team.Chaos, "Bowmaster");
    Unit[] all = [annie, friend, enemy];
    foreach (var hero in all) world.Spells.Of(hero).AddForever("FlatHPPoolMod", 1e6f);
    RunUntil(world, 101);
    Unit Of(int camp, string character) => world.Units.First(u => u.Monster?.Camp.Number == camp && u.Character == character && !u.IsDead);
    void Hit(Unit by, Unit on, float amount) => world.Spells.Damage(by, on, amount, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK", critical: false);
    Vector2 Beside(Unit unit, float x, float y) => world.NearestFrom(unit.Position, unit.Position + new Vector2(x, y), 600);

    // Hidden from everybody: the monster turns to who is still there, and home when nobody is.
    var golem = Of(1, "AncientGolem");
    annie.Position = Beside(golem, -180, 0);
    friend.Position = Beside(golem, -280, 60);
    RunUntil(world, world.Time + .5f);
    Hit(annie, golem, 10);
    RunUntil(world, world.Time + 1);
    var first = golem.Target;
    world.Spells.Of(annie).SetState("Stealthed", true);
    RunUntil(world, world.Time + 1);
    Check("a monster whose target hides turns to the next one near", first == annie && golem.Target == friend, $"{first?.Character}, then {golem.Target?.Character}");
    world.Spells.Of(friend).SetState("Stealthed", true);
    RunUntil(world, world.Time + 1);
    Check("and goes home when nobody is left to be seen", golem.Target is null && golem.Monster!.Mood != MonsterMood.Fighting, $"{golem.Monster!.Mood}");
    foreach (var hero in all) world.Spells.Of(hero).SetState("Stealthed", false);
    friend.Position = world.SpawnOf(Team.Order);
    RunUntil(world, world.Time + 10, () => golem.Monster!.Mood == MonsterMood.Idle);

    // Struck on its way home it does not turn round, and what it lost comes back at home.
    Hit(annie, golem, 10);
    annie.Position = world.SpawnOf(Team.Order);
    golem.Position = world.NearestFrom(golem.Monster!.Home, golem.Monster.Home + new Vector2(-900, 300), 2000);
    RunUntil(world, world.Time + .7f);
    Hit(enemy, golem, 200);
    RunUntil(world, world.Time + .3f);
    var walks = golem.Monster.Mood;
    RunUntil(world, world.Time + 30, () => golem.Monster.Mood == MonsterMood.Idle);
    Check("a monster struck on its way home keeps walking, and is whole again there", walks == MonsterMood.GoingHome && golem.Monster.Mood == MonsterMood.Idle && golem.Health == golem.MaxHealth, $"{walks}, {golem.Health:0} of {golem.MaxHealth:0}");

    // The times of a camp count from the last death, not from the first.
    var wraiths = world.Units.Where(u => u.Monster?.Camp.Number == 3).ToArray();
    foreach (var wraith in wraiths.Skip(1)) Hit(annie, wraith, 1e6f);
    RunUntil(world, world.Time + 60);
    Hit(annie, wraiths[0], 1e6f);
    var last = world.Time;
    RunUntil(world, last + 99);
    var early = world.Units.Any(u => u.Monster?.Camp.Number == 3 && !u.IsDead);
    RunUntil(world, last + 101);
    Check("a camp comes back 100 s after its last monster fell", !early && world.Units.Count(u => u.Monster?.Camp.Number == 3 && !u.IsDead) == 4);
    if (library.ScriptOfCharacter("AncientGolem") is null) return;

    // "[text not copied]" came with the patch of October 10, 2009.
    var elder = Of(4, "LizardElder");
    foreach (var hero in all) world.Spells.Of(hero).AddForever("FlatHPPoolMod", -1e6f);
    RunUntil(world, world.Time + 1);
    Hit(enemy, friend, 1e6f);
    Hit(friend, elder, 1e6f);
    RunUntil(world, world.Time + 1);
    Check("a champion that died first still gets the buff of the elder its poison kills", friend.IsDead && elder.IsDead && world.Spells.Of(friend).CountBuffs("BlessingoftheLizardElder") == 1, $"dead {friend.IsDead}, {string.Join(" ", world.Spells.Of(friend).Buffs.Select(b => b.Name))}");
    var since = world.Time;
    RunUntil(world, since + 60, () => !friend.IsDead);
    Check("and wears it when it comes back", !friend.IsDead && world.Spells.Of(friend).CountBuffs("BlessingoftheLizardElder") == 1, $"after {world.Time - since:0} s");

    // Filmed in October 2009 (Iqatz9bIzRA), each on the armor that the champion had then.
    foreach (var (character, armor, blow) in new[]
        { ("AncientGolem", 45, 52f), ("YoungLizard", 45, 8.5f), ("LizardElder", 49, 51f), ("Golem", 52, 29.5f), ("wolf", 45, 8.5f), ("Dragon", 61, 82f) })
    {
        Unit? Living() => world.Units.FirstOrDefault(u => !u.IsDead && u.Monster is not null && u.Character == character);
        for (var i = 0; i < 20 && Living() is null; i++) // four camps draw golems or wolves each time
        {
            foreach (var other in world.Units.Where(u => !u.IsDead && u.Monster?.Camp.Number is 2 or 5 or 8 or 11).ToArray()) Hit(annie, other, 1e6f);
            RunUntil(world, world.Time + 101);
        }
        var beast = Living();
        if (beast is null) { Check($"{character} is there for its blow", false); continue; }
        world.Spells.Of(annie).AddForever("FlatArmorMod", armor - annie.Armor);
        annie.Health = annie.MaxHealth;
        annie.Position = Beside(beast, 150, 0);
        RunUntil(world, world.Time + .3f);
        var from = seen.Hits.Count;
        for (var i = 0; i < 12; i++) { annie.Health = annie.MaxHealth; world.Spells.AttackLands(beast, annie); } // the wolves are critical one time in four
        var hit = seen.Hits.Skip(from).Where(h => h.Source == beast && h.Target == annie).Min(h => h.Damage);
        Check($"a blow of {character} on {armor} armor is the one that was filmed", Math.Abs(hit - blow) < 1.5f, $"{hit:0.0} for {blow}, armor {annie.Armor:0}");
    }

    // Dragon taken away at the last moment: the team of the last blow is paid, the other gets nothing.
    var dragon = Of(6, "Dragon");
    annie.Position = Beside(dragon, 0, 300);
    enemy.Position = Beside(dragon, 0, 400);
    Hit(annie, dragon, dragon.Health - 50);
    var before = (Ours: world.Spells.Of(annie).Gold, Theirs: world.Spells.Of(enemy).Gold);
    Hit(enemy, dragon, 1e6f);
    Check("a stolen dragon pays the thieves only", world.Spells.Of(annie).Gold == before.Ours && world.Spells.Of(enemy).Gold == before.Theirs + 190, $"{world.Spells.Of(annie).Gold - before.Ours:0}, {world.Spells.Of(enemy).Gold - before.Theirs:0}");
}

/// <summary>Baron Nashor uses every blow of the script of September: wrath, sweep, throw and spit. The sweep names no side, and in the client of the beta that means all sides (0x42af9b).</summary>
void BaronsBlows()
{
    if (args.Length < 2) return;
    var (world, seen) = NewGame();
    var hero = world.AddHero(Team.Order, "Minotaur");
    world.Spells.RaiseTo(hero, 18);
    world.Spells.Of(hero).AddForever("FlatHPPoolMod", 1e6f);
    RunUntil(world, 481);
    var baron = world.Units.First(u => u.Character == "Worm");
    var home = baron.Position;
    (baron.MaxHealth, baron.Health) = (1e6f, 1e6f);
    hero.Position = world.Nearest(home + new Vector2(300, -200));
    world.AttackWithHero(hero, baron);
    var told = new HashSet<string>();
    seen.Said.Clear();
    var (furthest, thrown, was) = (0f, 0, false);
    while (world.Time < 780)
    {
        world.Update();
        hero.Health = hero.MaxHealth;
        foreach (var buff in world.Spells.Of(baron).Buffs) told.Add(buff.Name);
        if (hero.ThrowSpeed > 0 && !was) thrown++;
        if (was && hero.ThrowSpeed <= 0) furthest = Math.Max(furthest, Vector2.Distance(hero.Position, home));
        was = hero.ThrowSpeed > 0;
        if (hero.Target is null && hero.Path.Count == 0 && !was) world.AttackWithHero(hero, baron);
    }
    var mine = seen.Hits.Where(h => h.Source == baron && h.Target == hero).Select(h => h.Damage).ToArray();
    Check("Baron Nashor sweeps, throws, and lets his wrath out", told.Contains("SweepTimer") && told.Contains("PropelTimer") && told.Contains("WrathTimer") && thrown > 5 && furthest is > 450 and < 750, $"thrown {thrown} times, down again {furthest:0} from him at most, {mine.Length} blows of {mine.Min():0} to {mine.Max():0}");
    Check("he stays where he is", baron.Position == home);
}

/// <summary>Patch of May 29, 2009: a champion leaves a camp alone until it attacked it, then goes on by itself from one monster to the next.</summary>
void ClearsTheCamp()
{
    var (world, seen) = NewGame();
    world.HeroesActAlone = true;
    var annie = world.AddHero(Team.Order, "Annie");
    world.Spells.Of(annie).AddForever("FlatHPPoolMod", 1e6f);
    world.Spells.Of(annie).AddForever("FlatPhysicalDamageMod", 500);
    RunUntil(world, 101);
    var camp = world.Units.Where(u => u.Monster?.Camp.Number == 3).ToArray();
    annie.Position = world.Nearest(camp[0].Position + new Vector2(0, 250));
    RunUntil(world, 110);
    Check("a champion told nothing leaves a calm camp alone", !seen.Attacks.Any(a => a.By == annie || camp.Contains(a.By)));
    world.AttackWithHero(annie, camp[0]);
    RunUntil(world, 140, () => camp.All(u => u.IsDead));
    Check("once it attacked one monster it goes on with the others", camp.All(u => u.IsDead), $"{camp.Count(u => u.IsDead)} of {camp.Length} dead after {world.Time - 110:0} s");
}

/// <summary>An order to go where somebody already stands comes to an end, and the players are not told of a new way ten times a second.</summary>
void ArrivesWhereSomebodyStands()
{
    if (args.Length < 2) return;
    foreach (var attacks in new[] { false, true })
    {
        var (world, told) = NewGame();
        world.HeroesActAlone = true;
        var place = world.Nearest(new(6500, 6700));
        var friend = world.AddHero(Team.Order, "Sivir");
        var hero = world.AddHero(Team.Order, "Annie");
        RunUntil(world, 1);
        (friend.Position, hero.Position) = (place, world.Nearest(place - new Vector2(700, 700)));
        world.MoveHero(hero, place, attacks);
        RunUntil(world, 8);
        told.Moves.Clear();
        RunUntil(world, 12);
        Check($"an {(attacks ? "attack-move" : "order to walk")} to where a friend stands comes to an end", told.Moves.Count(u => u == hero) == 0 && hero.Order == HeroOrder.Stand, $"{told.Moves.Count(u => u == hero)} new ways in 4 s, {Vector2.Distance(hero.Position, place):0} away, {hero.Order}");
    }
}

/// <summary>Seven who stand side by side: the search of the beta leads around them. A ghosted champion goes through.</summary>
void WalksAroundARow()
{
    foreach (var isGhosted in args.Length < 2 ? new[] { false } : [false, true])
    {
        var (world, _) = NewGame();
        var middle = world.Nearest(new(7000, 7100));
        var hero = world.AddHero(Team.Order, "Annie");
        for (var i = -3; i <= 3; i++) world.AddHero(Team.Chaos, "Ryze").Position = middle + new Vector2(50, -50) * i;
        if (isGhosted) world.Spells.Of(hero).SetState("Ghosted", true);
        hero.Position = middle - new Vector2(300, 300);
        var goal = middle + new Vector2(400, 400);
        world.MoveHero(hero, goal);
        var corners = hero.Path.Count;
        var straight = Vector2.Distance(hero.Position, goal) / hero.Speed;
        RunUntil(world, 15, () => Vector2.Distance(hero.Position, goal) < 60);
        Check(isGhosted ? "a ghosted champion walks straight through a row of others" : "a champion walks around a row of others", Vector2.Distance(hero.Position, goal) < 60 && world.Time < straight * 1.5f && corners == 1 == isGhosted,
            $"{world.Time:0.0} s, {straight:0.0} in a straight line, {corners} points");
    }
}

/// <summary>Those of the row step into the way once it is chosen: it is chosen again.</summary>
void WalksAroundWhoStepsIn()
{
    foreach (var champion in new[] { "Annie", "GemKnight", "Sion" })
    {
        var (world, _) = NewGame();
        var middle = world.Nearest(new(7000, 7100));
        var hero = world.AddHero(Team.Order, champion);
        var row = Enumerable.Range(-2, 5).Select(i => (Hero: world.AddHero(Team.Chaos, "Ryze"), Place: middle + new Vector2(50, -50) * i)).ToArray();
        hero.Position = middle - new Vector2(300, 300);
        var goal = middle + new Vector2(400, 400);
        world.MoveHero(hero, goal);
        RunUntil(world, .3f);
        foreach (var (other, place) in row) other.Position = place;
        RunUntil(world, 15, () => Vector2.Distance(hero.Position, goal) < 60);
        Check($"{champion} comes past those who step into the way", Vector2.Distance(hero.Position, goal) < 60 && world.Time < 7, $"{world.Time:0.0} s");
    }
}

/// <summary>Champions that stop close around a lane minion do not hold it there. Bots did so to one another's minion for more than a minute: each waited for it to go on.</summary>
void MinionLeavesAGroup()
{
    Vector2 middle = new(13184, 9269);
    Vector2[] around = [new(108, -19), new(-9, 89), new(-25, -97)]; // as seen in a game between bots
    foreach (var kind in new[] { "Red_Minion_MechCannon", "Red_Minion_Basic", "Red_Minion_Wizard" })
    {
        var held = new List<float>();
        foreach (var turn in Enumerable.Range(0, 12))
        {
            var (world, _) = NewGame(1);
            var heroes = new[] { "Tristana", "Pirate", "Judicator" }.Select(champion => world.AddHero(Team.Chaos, champion)).ToArray();
            Unit? minion = null;
            RunUntil(world, 200, () => (minion = world.Units.FirstOrDefault(u => u.Character == kind && !u.IsDead && Vector2.Distance(u.Position, middle) < 60)) is not null);
            if (minion is null) { held.Add(float.PositiveInfinity); continue; }
            var place = minion.Position;
            foreach (var (hero, offset) in heroes.Zip(around)) hero.Position = place + Vector2.Transform(offset, Matrix3x2.CreateRotation(turn * MathF.Tau / 12));
            var start = world.Time;
            RunUntil(world, start + 30, () => minion.IsDead || Vector2.Distance(minion.Position, place) > 300);
            held.Add(world.Time - start);
        }
        Check($"{kind} leaves the champions that stand around it", held.Max() < 8, string.Join(" ", held.Select(h => $"{h:0.0}")) + " s");
    }
}

/// <summary>Told to attack somebody within reach, a champion that walks away stops there, also when it cannot strike again yet.</summary>
void TurnsBackAtOnce()
{
    if (args.Length < 2) return;
    foreach (var attackMove in new[] { false, true })
    {
        var (world, _) = NewGame();
        world.HeroesActAlone = true;
        var hero = world.AddHero(Team.Order, "Bowmaster");
        var enemy = world.AddHero(Team.Chaos, "Sivir");
        world.Spells.Of(enemy).AddForever("FlatHPPoolMod", 1e6f);
        RunUntil(world, 1);
        (hero.Position, enemy.Position) = (world.Nearest(new(6500, 6700)), world.Nearest(new(6750, 6950)));
        world.StopHero(enemy, holds: true);
        RunUntil(world, 1.5f);
        world.AttackWithHero(hero, enemy);
        RunUntil(world, 10, () => hero.NextAttack > world.Time && float.IsPositiveInfinity(hero.HitAt));
        world.MoveHero(hero, new(5800, 6000));
        RunUntil(world, world.Time + .2f);
        var place = hero.Position;
        var ready = hero.NextAttack - world.Time;
        if (attackMove) world.MoveHero(hero, new(7500, 7600), attacks: true); else world.AttackWithHero(hero, enemy);
        RunUntil(world, hero.NextAttack);
        Check($"a champion that walks away turns to its {(attackMove ? "attack-move" : "target")} at once", Vector2.Distance(hero.Position, place) < 30, $"{Vector2.Distance(hero.Position, place):0} farther, {ready:0.00} s before it could strike again");
    }
}

/// <summary>Unseen, a champion that was told nothing leaves the enemy alone. On an attack-move it strikes, whether the enemy was there already or is met on the way.</summary>
void StrikesUnseen()
{
    if (args.Length < 2) return;
    foreach (var (order, away) in new[] { ("nothing", 300f), ("attack-move", 300f), ("attack-move", 1500f) })
    {
        var (world, _) = NewGame();
        world.HeroesActAlone = true;
        var hero = world.AddHero(Team.Order, "Bowmaster");
        var enemy = world.AddHero(Team.Chaos, "Sivir");
        RunUntil(world, 1);
        world.Spells.Of(hero).SetState("Stealthed", true);
        (hero.Position, enemy.Position) = (world.Nearest(new(6500, 6700)), world.Nearest(new Vector2(6500, 6700) + Vector2.Normalize(new(1, 1)) * away));
        world.StopHero(enemy, holds: true);
        RunUntil(world, 1.1f);
        var isUnseen = !hero.IsSeenBy(Team.Chaos);
        if (order != "nothing") world.MoveHero(hero, enemy.Position + new Vector2(600, 600), attacks: true);
        RunUntil(world, 8, () => { world.Spells.Of(hero).SetState("Stealthed", true); return hero.Target == enemy; });
        Check($"unseen and told {order}, {away:0} away from an enemy, a champion {(order == "nothing" ? "does nothing" : "attacks")}", isUnseen && hero.Target == enemy == (order != "nothing"), $"unseen {isUnseen}, target {hero.Target?.Character}");
    }
}

/// <summary>Two places where champions of whole games stood still for eight seconds and more, with the way out open.</summary>
void ComesOut()
{
    {
        // Between Singed, three minions and the wall of the river: each step ended where it began.
        var (world, _) = NewGame();
        world.HeroesActAlone = false;
        var at = new Vector2(12534.4f, 3361.6f);
        var teemo = world.AddHero(Team.Order, args.Length < 2 ? "Annie" : "Teemo");
        teemo.Position = at;
        foreach (var (team, x, y) in new[] { (Team.Chaos, 87, -34), (Team.Order, 89, 135), (Team.Order, 99, -113), (Team.Order, 30, -146) }) world.AddHero(team, "Annie").Position = at + new Vector2(x, y);
        world.MoveHero(teemo, new(16.6f, 248.2f));
        RunUntil(world, 2);
        Check("a champion comes out from between others and a wall", Vector2.Distance(teemo.Position, at) > 200, $"{Vector2.Distance(teemo.Position, at):0} away after 2 s");
    }
    {
        var (world, _) = NewGame();
        world.HeroesActAlone = false;
        var (kayle, tristana) = (world.AddHero(Team.Order, "Judicator"), world.AddHero(Team.Order, "Tristana"));
        RunUntil(world, 1);
        var (stuck, tries) = (0, 0);
        for (var x = -40; x <= 40; x += 10)
            for (var y = -40; y <= 40; y += 10, tries++)
            {
                (kayle.Position, tristana.Position) = (new(859.8796f, 1244.324f), new(916.2001f + x / 10f, 1182.7048f + y / 10f));
                var (a, b, start) = (kayle.Position, tristana.Position, world.Time);
                world.MoveHero(tristana, new(916, 4334)); // both walk already when they meet
                for (var i = 0; i < 6; i++) // as players do, and the bots: the same order again and again
                {
                    world.MoveHero(kayle, new(3619, 1265));
                    world.MoveHero(tristana, new(916, 4334));
                    RunUntil(world, start + (i + 1) * .5f);
                }
                if (Vector2.Distance(kayle.Position, a) < 200 || Vector2.Distance(tristana.Position, b) < 200) stuck++;
            }
        Check("two champions who meet beside a wall do not wait for each other", stuck == 0, $"{stuck} of {tries} times after 3 s");
    }
}

/// <summary>
/// In a whole game Alistar stood for six seconds between a wall and a minion that he touched, while both clients walked him on: every step was pushed into the wall, and those do not count.
/// </summary>
void ComesAlongAWall()
{
    if (args.Length < 2) return;
    var (world, _) = NewGame(5);
    world.HeroesActAlone = false;
    RunUntil(world, 45);
    var at = new Vector2(12255.24f, 3036.02f);
    var alistar = world.AddHero(Team.Order, "Minotaur");
    world.Spells.Of(alistar).AddForever("FlatHPPoolMod", 1e6f);
    alistar.Health = alistar.MaxHealth;
    world.AddHero(Team.Chaos, "SadMummy").Position = new(12439, 3029);
    // The one it touches comes first; the others make it look for another way.
    var minions = world.Units.Where(u => u is { Kind: UnitKind.Minion, Team: Team.Order, IsDead: false }).OrderByDescending(u => u.Character == "Blue_Minion_Wizard").Take(3).ToArray();
    Vector2[] places = [new(12232, 2949), new(12427, 2847), new(12351, 2900)];
    var random = new Random(2009);
    float About(float within) => within * (2 * random.NextSingle() - 1);
    var (stuck, tries) = (0, 0);
    for (; tries < 300; tries++)
    {
        var start = world.Time;
        alistar.Position = at + new Vector2(About(1), About(1));
        var from = alistar.Position;
        var there = places.Select(p => p + new Vector2(About(1), About(1))).ToArray();
        for (var i = 0; i < 8 && Vector2.Distance(alistar.Position, from) < 200; i++) // a bot repeats its order four times a second
        {
            for (var n = 0; n < 3; n++) { minions[n].Follow([]); minions[n].Position = there[n]; }
            world.MoveHero(alistar, new(16.6f, 248.2f));
            RunUntil(world, start + (i + 1) * .25f);
        }
        if (Vector2.Distance(alistar.Position, from) < 200) stuck++;
    }
    {
        var (open, _) = NewGame();
        open.HeroesActAlone = false;
        var middle = open.Nearest(new Vector2(6500, 6700));
        var annie = open.AddHero(Team.Order, "Annie");
        annie.Position = middle;
        for (var i = 0; i < 9; i++) open.AddHero(Team.Chaos, "Annie").Position = middle + 115 * new Vector2(MathF.Cos(MathF.Tau * i / 9), MathF.Sin(MathF.Tau * i / 9));
        for (var i = 0; i < 12; i++) { open.MoveHero(annie, middle + new Vector2(-2000, -2000)); RunUntil(open, (i + 1) * .25f); }
        Check("a champion whom others surround stays in their middle", Vector2.Distance(annie.Position, middle) < 115, $"{Vector2.Distance(annie.Position, middle):0} away after 3 s, {string.Join(' ', open.Units.Where(u => u.Kind == UnitKind.Hero && u != annie).Select(u => $"{Vector2.Distance(u.Position, middle):0}"))}");
    }
    Check("a champion comes along a wall past a minion", stuck == 0, $"{stuck} of {tries} times less than 200 away after 2 s");
}

/// <summary>In a whole game a minion stood for nineteen seconds between two champions who stood; the client, with the same rules but uneven steps, brought it through each time.</summary>
void PassesBetween()
{
    if (args.Length < 2) return;
    var (world, _) = NewGame(5);
    world.HeroesActAlone = false;
    RunUntil(world, 45);
    var place = new Vector2(11399.3f, 1260.7f);
    var minion = world.Units.Where(u => u is { Kind: UnitKind.Minion, Team: Team.Chaos, IsDead: false, Character: "Red_Minion_Basic" }).MinBy(u => Vector2.Distance(u.Position, place))!;
    var (stuck, tries) = (0, 0);
    foreach (var (name, x, y) in new[] { ("ChemicalMan", -26, -83), ("Minotaur", -3, 77) }) world.AddHero(Team.Chaos, name).Position = place + new Vector2(x, y);
    for (var y = -6; y <= 6; y += 2, tries++)
    {
        foreach (var enemy in world.Units.Where(u => u is { Kind: UnitKind.Minion, Team: Team.Order, IsDead: false }).ToArray()) world.Spells.Damage(minion, enemy, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_RAW"); // nobody to turn to
        minion.Position = place + new Vector2(0, y);
        minion.Follow([new(11025.5f, 1252), new(10099.9f, 1080.8f)]);
        // No further than that: a turret stands ahead, and a dead minion walks no more.
        RunUntil(world, world.Time + 4, () => Vector2.Distance(minion.Position, place) >= 200);
        if (minion.IsDead || Vector2.Distance(minion.Position, place) < 200) stuck++;
    }
    Check("a minion passes between two champions who stand", stuck == 0, $"{stuck} of {tries} times still there after 4 s");
}

/// <summary>What a champion was told before it died or went home is over: it stays at its fountain until it is told something else.</summary>
void ForgetsItsOrders()
{
    if (args.Length < 2) return;
    foreach (var order in new[] { "walk", "attack-move", "attack", "hold" })
        foreach (var dies in new[] { true, false })
        {
            var (world, _) = NewGame();
            world.HeroesActAlone = true;
            var hero = world.AddHero(Team.Order, "Annie");
            var enemy = world.AddHero(Team.Chaos, "Sivir");
            world.Spells.Of(enemy).AddForever("FlatHPPoolMod", 1e6f);
            new Shop(data.Items, data, world.Spells, _ => { }).Open(hero);
            RunUntil(world, 1);
            hero.Position = world.Nearest(new(6500, 6700));
            enemy.Position = world.Nearest(new(7600, 7700));
            RunUntil(world, 2);
            if (order == "attack") { enemy.Position = world.Nearest(new(6900, 7100)); RunUntil(world, 2.3f); world.AttackWithHero(hero, enemy); }
            else if (order == "hold") world.StopHero(hero, holds: true);
            else world.MoveHero(hero, new(7500, 7600), attacks: order == "attack-move");
            RunUntil(world, 2.8f);
            if (dies) world.Hurt(enemy, hero, 1e6f, HitResult.Normal); else world.Spells.Request(hero, Fighter.ItemSlots + Inventory.RecallSlot, hero.Position, hero.Position, hero.Id);
            RunUntil(world, 90, () => !hero.IsDead && Vector2.Distance(hero.Position, world.SpawnOf(Team.Order)) < 50);
            var back = world.Time;
            RunUntil(world, back + 6);
            Check($"after {(dies ? "its death" : "Recall")} a champion does not go on with an order to {order}", Vector2.Distance(hero.Position, world.SpawnOf(Team.Order)) < 50, $"back at {back:0} s, {Vector2.Distance(hero.Position, world.SpawnOf(Team.Order)):0} away 6 s later, {hero.Order}");
            enemy.Position = world.Nearest(hero.Position + new Vector2(300, 300));
            RunUntil(world, world.Time + 2, () => hero.Target == enemy);
            var fought = hero.Target == enemy;
            world.Hurt(hero, enemy, 1e8f, HitResult.Normal);
            RunUntil(world, world.Time + 4);
            Check("nor once it has fought there", fought && enemy.IsDead && Vector2.Distance(hero.Position, world.SpawnOf(Team.Order)) < 400, $"fought {fought}, {Vector2.Distance(hero.Position, world.SpawnOf(Team.Order)):0} from its fountain");
        }
}

/// <summary>Hero.lua and Minion.lua: a unit that is thrown or stunned keeps its target.</summary>
void KeepsItsTarget()
{
    if (library.ScriptOfCharacter("Worm") is null) return;
    var (world, seen) = NewGame();
    var hero = world.AddHero(Team.Order, "Sivir");
    world.Spells.Of(hero).AddForever("FlatHPPoolMod", 1e6f);
    world.VisitCamp(12);
    RunUntil(world, 1);
    var baron = world.Units.First(u => u.Character == "Worm");
    world.Spells.Of(baron).AddForever("FlatHPPoolMod", 1e6f);
    world.AttackWithHero(hero, baron);
    var (throws, inAir) = (0, false);
    RunUntil(world, 120, () => { if (hero.ThrowSpeed > 0 && !inAir) throws++; inAir = hero.ThrowSpeed > 0; return false; });
    var late = seen.Attacks.Count;
    RunUntil(world, 150, () => seen.Attacks.Skip(late).Any(a => a.By == hero && a.Target == baron)); // the way back can go around the wall
    Check("a champion thrown by Baron Nashor goes on with its attack", throws > 0 && hero.Target == baron && seen.Attacks.Skip(late).Any(a => a.By == hero && a.Target == baron), $"{throws} throws, target {hero.Target?.Character ?? "none"}, order {hero.Order}, at {hero.Position}, {Vector2.Distance(hero.Position, baron.Position):0} from him, dead {hero.IsDead}, sees him {baron.IsSeenBy(hero.Team)}, last blow {seen.Attacks.Count(a => a.By == hero)}");
    ThrownOutOfSight(0);
    ThrownOutOfSight(.2f);
    StrikesFromOutOfSight();
}

void StrikesFromOutOfSight()
{
    var (world, seen) = NewGame();
    world.HeroesActAlone = false;
    var hero = world.AddHero(Team.Order, "Sivir");
    world.Spells.Of(hero).AddForever("FlatHPPoolMod", 1e6f);
    world.VisitCamp(3);
    RunUntil(world, 1);
    var wraith = world.Units.First(u => u.Character == "Wraith");
    hero.Position = world.Nearest(new(6951, 5006)); // a corner between them
    RunUntil(world, world.Time + .3f);
    var hidden = !wraith.IsSeenBy(Team.Order);
    world.Spells.Damage(hero, wraith, 1, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
    RunUntil(world, world.Time + 10);
    var blows = seen.Attacks.Count(a => a.By == wraith && a.Target == hero);
    Check("a monster that strikes a champion from out of sight is shown before its attack", hidden && blows > 3 && seen.FromNowhere == 0, $"hidden {hidden}, {seen.FromNowhere} of {blows} not shown");
}

void ThrownOutOfSight(float stunned)
{
    var (world, seen) = NewGame();
    world.HeroesActAlone = false;
    var hero = world.AddHero(Team.Order, "Sivir");
    world.Spells.Of(hero).AddForever("FlatHPPoolMod", 1e6f);
    world.VisitCamp(12);
    RunUntil(world, 1);
    var baron = world.Units.First(u => u.Character == "Worm");
    world.Spells.Of(baron).AddForever("FlatHPPoolMod", 1e6f);
    var hidden = Vector2.Zero;
    for (var i = 0; i < 64 && hidden == Vector2.Zero; i++)
    {
        var (sin, cos) = MathF.SinCos(i * MathF.Tau / 16);
        hero.Position = world.Nearest(baron.Position + (400 + i / 16 * 100) * new Vector2(cos, sin));
        RunUntil(world, world.Time + .3f);
        if (!baron.IsSeenBy(Team.Order)) hidden = hero.Position;
    }
    hero.Position = world.Nearest(baron.Position + new Vector2(300, 0));
    RunUntil(world, world.Time + .3f);
    world.AttackWithHero(hero, baron);
    RunUntil(world, world.Time + 2);
    var struck = seen.Attacks.Any(a => a.By == hero);
    world.Throw(hero, hidden, 1000, 0);
    RunUntil(world, world.Time + 3, () => { if (stunned > 0) world.Spells.Of(hero).SetState("CanMove", false); return hero.ThrowSpeed <= 0; });
    var (lost, count) = (!baron.IsSeenBy(Team.Order), seen.Attacks.Count);
    var landed = world.Time;
    if (stunned > 0) world.Spells.Of(hero).SetState("CanMove", false);
    RunUntil(world, landed + stunned);
    if (stunned > 0) world.Spells.Of(hero).SetState("CanMove", true);
    RunUntil(world, landed + 30, () => seen.Attacks.Skip(count).Any(a => a.By == hero));
    Check($"a champion thrown out of sight of its target goes back to it{(stunned > 0 ? ", also when it is still stunned as it lands" : "")}", struck && hidden != Vector2.Zero && lost && hero.Target == baron && seen.Attacks.Skip(count).Any(a => a.By == hero), $"struck {struck}, lost {lost}, {hero.Target?.Character}, after {world.Time - landed:0.0} s, {Vector2.Distance(hero.Position, baron.Position):0} away, seen {baron.IsSeenBy(Team.Order)}, path {hero.Path.Count}, landed {Vector2.Distance(hidden, baron.Position):0} away");
}

/// <summary>OnTauntBegin and OnTauntEnd of Leashed.lua, with the taunt of Rammus.</summary>
void JungleTaunt()
{
    if (library.ScriptOfCharacter("AncientGolem") is null) return;
    var (world, seen) = NewGame();
    world.HeroesActAlone = false;
    var rammus = world.AddHero(Team.Order, "Armordillo");
    var annie = world.AddHero(Team.Order, "Annie");
    foreach (var hero in new[] { rammus, annie }) world.Spells.Of(hero).AddForever("FlatHPPoolMod", 1e6f);
    world.Spells.RaiseTo(rammus, 18);
    for (var i = 0; i < 5; i++) world.Spells.Upgrade(rammus, 2);
    RunUntil(world, 101);
    var golem = world.Units.First(u => u.Character == "AncientGolem");
    var (mind, home, body) = (golem.Monster!, golem.Position, world.Spells.Of(golem));
    void Taunt()
    {
        rammus.Position = world.Nearest(golem.Position + new Vector2(200, 0));
        world.Spells.Of(rammus).Slots[2].ReadyAt = 0;
        RunUntil(world, world.Time + .3f);
        world.Spells.Request(rammus, 2, golem.Position, golem.Position + new Vector2(1, 0), golem.Id);
        RunUntil(world, world.Time + 2, () => body.Is("Taunted"));
    }

    Taunt();
    RunUntil(world, world.Time + .2f);
    Check("a taunt wakes a monster at rest", body.Is("Taunted") && mind.Mood == MonsterMood.Taunted && golem.Target == rammus, $"{mind.Mood}, on {golem.Target?.Character}");
    world.Spells.Damage(annie, golem, 10, "TRUE_DAMAGE", "DAMAGESOURCE_ATTACK");
    RunUntil(world, world.Time + 1.5f);
    Check("it strikes the one who taunted it", golem.Target == rammus && seen.Attacks.Any(a => a.By == golem && a.Target == rammus) && !seen.Attacks.Any(a => a.By == golem && a.Target == annie));
    RunUntil(world, world.Time + 10, () => !body.Is("Taunted"));
    RunUntil(world, world.Time + .3f);
    Check("and goes on after the taunt", !body.Is("Taunted") && mind.Mood == MonsterMood.Fighting && golem.Target == rammus, $"{mind.Mood}");

    // Led away until it turns back, then called back by a taunt; beyond the leash it turns back again though still taunted.
    void LeadAway() { rammus.Position = world.Nearest(golem.Position + Vector2.Normalize(golem.Position - home + new Vector2(.1f, .1f)) * 500); }
    RunUntil(world, world.Time + 30, () => { LeadAway(); return mind.Mood == MonsterMood.GoingHome; });
    var led = mind.Mood == MonsterMood.GoingHome;
    RunUntil(world, world.Time + .8f);
    var stillAway = mind.Mood == MonsterMood.GoingHome;
    Taunt();
    var called = mind.Mood == MonsterMood.Taunted;
    RunUntil(world, world.Time + 3, () => { called |= mind.Mood == MonsterMood.Taunted; LeadAway(); return called && mind.Mood == MonsterMood.GoingHome; });
    Check("a taunt calls back one that walks home, but not beyond the leash", led && stillAway && called && body.Is("Taunted") && mind.Mood == MonsterMood.GoingHome,
        $"{Vector2.Distance(golem.Position, home):0} from home, {mind.Mood}, taunted {body.Is("Taunted")}, led {led}, called {called}");
    RunUntil(world, world.Time + 5, () => !body.Is("Taunted"));
    rammus.Position = annie.Position = world.SpawnOf(Team.Order);
    RunUntil(world, world.Time + 60, () => mind.Mood == MonsterMood.Idle);
    Check("then it rests at home in full health", mind.Mood == MonsterMood.Idle && golem.Health == golem.MaxHealth && Vector2.Distance(golem.Position, home) < 100, $"{mind.Mood}");
}

void CheckSpell(string name, int slot, string? summoner = null)
{
    // These need a minion: to eat, to strengthen, or to kill first.
    string[] onEnemyMinion = ["Consume", "SummonerSmite"], onFriendlyMinion = ["RaiseMorale", "SummonerPromote", "SummonerTeleport"], afterKill = ["Bloodlust", "TriumphantRoar"];
    // These cannot be cast: they act by themselves once learnt.
    string[] passives = ["RelentlessAssault", "ArchersMark", "VorpalSpikes", "NetherBlade", "ToxicShot", "BloodScent", "Thirst"];
    var spellName = summoner ?? data.Character(name).Text($"Data*Spell{slot + 1}") ?? "";
    bool In(string[] names) => names.Contains(spellName, StringComparer.OrdinalIgnoreCase);
    var (world, seen) = NewGame(In(onEnemyMinion) || In(onFriendlyMinion) || In(afterKill) ? 1 : 1e9f);
    var hero = world.AddHero(Team.Order, name);
    var friend = world.AddHero(Team.Order, "Annie");
    var enemy = world.AddHero(Team.Chaos, "Ryze");
    RunUntil(world, 1);
    var place = world.Nearest(new(7000, 7000));
    (hero.Position, friend.Position, enemy.Position) = (place, place - new Vector2(200, 0), place + new Vector2(250, 0));
    world.Spells.RaiseTo(hero, 18);
    if (summoner is not null)
    {
        world.Spells.SetSummonerSpells(hero, summoner, null);
        var first = world.Spells.Of(hero).Slots[Fighter.SummonerSlots];
        var wait = first.ReadyAt - world.Time;
        Check($"{summoner}: {(summoner == "SummonerPromote" ? "300 seconds to wait at the start" : "ready at the start")}", MathF.Abs(wait - (summoner == "SummonerPromote" ? 300 : 0)) < .1f || summoner != "SummonerPromote" && wait <= 0, $"{wait:0} s");
        first.ReadyAt = 0;
    }
    world.Spells.RaiseTo(enemy, 18);
    for (var i = 0; i < 5; i++) world.Spells.Upgrade(hero, slot);
    RunUntil(world, 2);
    var (fighter, victim) = (world.Spells.Of(hero), world.Spells.Of(enemy));
    var (mana, buffs, others) = (fighter.Mana, new HashSet<string>(), new HashSet<string>());
    var (from, enemyFrom) = (hero.Position, enemy.Position);
    hero.Health = hero.MaxHealth * .5f;
    friend.Health = friend.MaxHealth * .5f;
    var health = hero.Health;
    var target = enemy;
    var cast = false;
    Unit? minion = null;
    if (In(onEnemyMinion) || In(onFriendlyMinion) || In(afterKill))
    {
        var team = In(onFriendlyMinion) ? Team.Order : Team.Chaos;
        RunUntil(world, 6, () => (minion = world.Units.FirstOrDefault(u => u.Kind == UnitKind.Minion && u.Team == team && !u.IsDead)) is not null);
        minion!.Position = place + new Vector2(150, 0);
        if (In(afterKill)) { world.Hurt(hero, minion, 1e6f, HitResult.Normal); RunUntil(world, world.Time + .5f); minion = null; }
    }
    void Hit(int times)
    {
        var before = seen.Hits.Count(h => h.Target == hero);
        world.AttackWithHero(enemy, hero);
        RunUntil(world, world.Time + 40, () => { hero.Health = hero.MaxHealth * .5f; return seen.Hits.Count(h => h.Target == hero) >= before + times; });
    }
    switch (spellName.ToLowerInvariant())
    {
        case "tantrum": Hit(5); break; // "after being hit 5 times" at rank 5
        case "counterstrike": fighter.AddForever("FlatDodgeMod", 1); Hit(1); break; // after a dodge
        case "forcepulse": // after six casts nearby
            for (var i = 0; i < 70 && fighter.Slots[slot].Sealed; i++) { victim.Mana = victim.MaxMana; world.Spells.Request(enemy, 0, hero.Position, hero.Position, hero.Id); RunUntil(world, world.Time + 1); hero.Health = hero.MaxHealth * .5f; if (victim.Slots[0].Level == 0) world.Spells.Upgrade(enemy, 0); }
            break;
        case "maliceandspite": world.Spells.RaiseTo(friend, 2); RunUntil(world, world.Time + 2); var third = world.AddHero(Team.Chaos, "Annie"); RunUntil(world, world.Time + 2); third.Position = place + new Vector2(100, 0); world.Spells.Request(hero, 0, third.Position, third.Position, third.Id); world.Hurt(hero, third, 1e6f, HitResult.Normal); RunUntil(world, world.Time + .5f); break; // after the death of a champion
        case "summonerrevive": world.Hurt(enemy, hero, 1e6f, HitResult.Normal); break;
    }
    mana = fighter.Mana;
    health = hero.Health;
    foreach (var aim in minion is null ? new[] { enemy, hero, friend } : [minion, minion, minion])
    {
        target = aim;
        var askedAt = world.Time;
        world.Spells.Request(hero, slot, target.Position, target.Position + new Vector2(1, 0), target.Id);
        for (var end = world.Time + 1.5f; world.Time < end;)
        {
            world.Update();
            foreach (var buff in fighter.Buffs) buffs.Add(buff.Name);
            foreach (var buff in victim.Buffs) others.Add(buff.Name);
        }
        if (fighter.Slots[slot].ReadyAt > askedAt || fighter.Mana < mana - 1 || !In(passives) && fighter.Buffs.Any(b => b.Name.Equals(spellName, StringComparison.OrdinalIgnoreCase))) { cast = true; break; }
    }
    world.AttackWithHero(hero, enemy);
    RunUntil(world, world.Time + 4);
    var spell = fighter.Slots[slot].Spell;
    List<string> did = [];
    if (seen.Hits.Where(h => h.Target == enemy).Select(h => $"{h.Damage:0}").ToArray() is { Length: > 0 } hits) did.Add("damage " + string.Join(" ", hits.Take(8)));
    if (hero.Health > health + 60) did.Add($"heals itself {hero.Health - health:0}");
    string[] common = ["APBonusDamageToTowers", "ChampionChampionDelta", "DesperatePower_marker"];
    buffs.ExceptWith(common);
    others.ExceptWith(common);
    if (!cast) did.Add($"level {fighter.Slots[slot].Level}, points {fighter.Points}, can cast {fighter.CanCast}, allowed {fighter.Slots[slot].Allowed}, sealed {fighter.Slots[slot].Sealed}, mana {mana:0}");
    if (buffs.Count > 0) did.Add("on itself " + string.Join(" ", buffs));
    if (others.Count > 0) did.Add("on the enemy " + string.Join(" ", others));
    did.AddRange(seen.Said.Distinct());
    if (Vector2.Distance(enemyFrom, enemy.Position) > 50) did.Add("moves the enemy");
    if (In(passives)) did.Insert(0, "passive");
    Check($"{(slot < 4 ? "QWER"[slot] : ' ')} {spell?.Name} {spell?.Aim} {spell?.Kind}", cast != In(passives), $"cooldown {fighter.Slots[slot].ReadyAt - world.Time + 5.5:0}, {string.Join("; ", did)}");
    unknown.UnionWith(world.Spells.UnknownBlocks);
    if (world.Spells.UnknownBlocks.Count > 0) Console.WriteLine("       not carried out: " + string.Join(" ", world.Spells.UnknownBlocks));
}

// Half an hour of minions alone, with the left side of the blue base open. They used to stop by dozens around one point of their way, for the rest of the game.
void Crowds()
{
    var (world, _) = NewGame(20);
    world.AddHero(Team.Order, "Annie");
    var ryze = world.AddHero(Team.Chaos, "Ryze");
    var walls = world.Turrets.Where(t => t.Turret is { Team: Team.Order, Lane: Lane.Left, Position: >= 1 and <= 3 }).OrderByDescending(t => t.Turret.Position).Select(t => t.Unit).ToList();
    walls.Add(world.Units.Where(u => u is { Kind: UnitKind.Inhibitor, Team: Team.Order }).MinBy(u => Vector2.Distance(u.Position, walls[^1].Position))!);
    var (longest, most) = (0f, 0);
    for (var time = 600f; time <= 1800 && !world.Ended; time += 20)
    {
        RunUntil(world, time);
        if (walls.Find(w => !w.IsDead) is { } wall) world.Spells.Damage(ryze, wall, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_RAW");
        // Those that just came to life never walked freely yet.
        var stuck = world.Units.Where(u => u is { Kind: UnitKind.Minion, IsDead: false, Target: null, FreeSince: > 0 } && u.Path.Count > 0).Select(u => world.Time - u.FreeSince).Where(s => s > 30).ToArray();
        (longest, most) = (Math.Max(longest, stuck.DefaultIfEmpty().Max()), Math.Max(most, stuck.Length));
    }
    Check("minions do not stay stuck in a crowd", longest < 60, $"at most {most} held up for more than 30 s, the longest {longest:0} s");
    // They used to walk around the nexus along the wall, past its turrets, and die at the fountain.
    Check("minions bring down a base that is open", world.Ended && world.Time < 1200, $"over: {world.Ended}, {world.Time:0} s");
}

/// <summary>LinkVisibility: a team that sees one end of the Wall of Pain sees all of it.</summary>
void WallSeenWhole()
{
    if (args.Length < 2) return;
    var (world, _) = NewGame();
    var lich = world.AddHero(Team.Order, "Lich");
    var enemy = world.AddHero(Team.Chaos, "Annie");
    world.Spells.RaiseTo(lich, 18);
    for (var i = 0; i < 5; i++) world.Spells.Upgrade(lich, 1);
    RunUntil(world, 1);
    var along = Vector2.Normalize(new Vector2(1, 1));
    var middle = world.Nearest(new(7000, 7100));
    lich.Position = middle - new Vector2(along.Y, -along.X) * 400;
    world.Spells.Request(lich, 1, middle, middle + new Vector2(1, 0), 0);
    RunUntil(world, 3, () => world.Units.Count(u => u.Character == "TestCubeRender") == 3);
    var pieces = world.Units.Where(u => u.Character == "TestCubeRender").OrderBy(u => Vector2.Dot(u.Position, along)).ToArray();
    string Seen() => string.Join(" ", pieces.Select(p => p.IsSeenBy(Team.Chaos) ? "seen" : "hidden"));
    var before = Seen();
    if (pieces.Length == 3) enemy.Position = pieces[2].Position + along * (enemy.SightRange - 100);
    RunUntil(world, world.Time + .3f);
    var far = pieces.Length == 3 ? Vector2.Distance(enemy.Position, pieces[0].Position) : 0;
    Check("who sees one end of the Wall of Pain sees all of it", before == "hidden hidden hidden" && Seen() == "seen seen seen" && far > enemy.SightRange + 100, $"{before}, then {Seen()}, the other end {far:0} away, sight {enemy.SightRange:0}");
}

void HidingRules()
{
    Console.WriteLine("Out of hiding, and one spell after another");
    // The client of an enemy hears nothing of a hidden champion: the attack that ends the hiding must come after its end, or its gesture and its missile are missing.
    foreach (var (name, slot) in new[] { ("Twitch", 0), ("Evelynn", 1) })
    {
        var (world, seen) = NewGame();
        var hidden = world.AddHero(Team.Order, name);
        var enemy = world.AddHero(Team.Chaos, "Annie");
        world.Spells.RaiseTo(hidden, 6);
        world.Spells.Upgrade(hidden, slot);
        if (name == "Evelynn") world.Spells.Upgrade(hidden, 0);
        RunUntil(world, 1);
        (hidden.Position, enemy.Position) = (new(7000, 7100), new(7090, 7190));
        void Hide()
        {
            world.Spells.Request(hidden, slot, hidden.Position, hidden.Position, hidden.Id);
            RunUntil(world, world.Time + 12, () => world.Spells.IsHidden(hidden));
            RunUntil(world, world.Time + 1);
        }
        Hide();
        var (was, before) = (world.Spells.IsHidden(hidden) && !hidden.IsSeenBy(Team.Chaos), seen.Attacks.Count);
        world.AttackWithHero(hidden, enemy);
        RunUntil(world, world.Time + 3, () => seen.Attacks.Count > before);
        Check($"the attack that brings {name} out of hiding is told to the enemy", was && seen.Attacks.Count > before && seen.FromNowhere == 0, $"hidden {was}, {seen.FromNowhere} not told");
        if (name != "Evelynn") continue;
        world.StopHero(hidden);
        RunUntil(world, world.Time + 20);
        (hidden.Position, enemy.Position) = (new(7000, 7100), new(7090, 7190));
        Hide();
        was = world.Spells.IsHidden(hidden) && !hidden.IsSeenBy(Team.Chaos);
        var (told, missed) = (0, 0);
        seen.Told = (about, packet) => { if (about == hidden && packet.ToArray()[0] == (byte)PacketId.MissileReplication) { told++; if (!hidden.IsSeenBy(Team.Chaos)) missed++; } };
        world.Spells.Request(hidden, 0, enemy.Position, enemy.Position, 0);
        RunUntil(world, world.Time + 2);
        Check("so is the missile of the spell that does", was && told > 0 && missed == 0, $"hidden {was}, {missed} of {told} not told");
    }
    {
        var (world, seen) = NewGame();
        var annie = world.AddHero(Team.Order, "Annie");
        var enemy = world.AddHero(Team.Chaos, "Sion");
        world.Spells.RaiseTo(annie, 6);
        world.Spells.Upgrade(annie, 0);
        world.Spells.Upgrade(annie, 1);
        RunUntil(world, 1);
        (annie.Position, enemy.Position) = (new(7000, 7100), new(7300, 7400));
        RunUntil(world, 1.5f);
        world.Spells.Request(annie, 0, enemy.Position, enemy.Position, enemy.Id);
        RunUntil(world, world.Time + .1f);
        var during = world.Spells.IsCasting(annie);
        world.Spells.Request(annie, 1, enemy.Position, enemy.Position, 0);
        RunUntil(world, world.Time + 3);
        var hits = seen.Hits.Count(h => h.Source == annie);
        Check("a spell asked for during the gesture of another one follows it", during && hits == 2, $"in the gesture {during}, {hits} hits");
    }
}

void JournalRules()
{
    Console.WriteLine("The journal of the spells");
    var path = Path.Combine(Path.GetTempPath(), $"beta2009-{Guid.NewGuid():N}.log");
    SpellJournal.ToFile(path);
    var (world, seen) = NewGame();
    var ashe = world.AddHero(Team.Order, "Bowmaster");
    var annie = world.AddHero(Team.Chaos, "Annie");
    var lich = world.AddHero(Team.Chaos, "Lich");
    world.Spells.NameInJournal(ashe, "player");
    world.Spells.RaiseTo(ashe, 6);
    world.Spells.Upgrade(ashe, 1);
    world.Spells.Upgrade(ashe, 3);
    RunUntil(world, 1);
    foreach (var slot in new[] { 1, 3 })
    {
        (ashe.Position, annie.Position, lich.Position) = (new(7000, 7100), new(7300, 7400), new(7450, 7550));
        (annie.Health, lich.Health) = (annie.MaxHealth, lich.MaxHealth);
        seen.Hits.Clear();
        world.Spells.Request(ashe, slot, annie.Position, annie.Position, 0);
        RunUntil(world, world.Time + 8);
        string[] lines;
        using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) lines = reader.ReadToEnd().Split('\n');
        float On(Unit unit) => seen.Hits.Where(h => h.Source == ashe && h.Target == unit).Sum(h => h.Damage);
        if (slot == 1)
        {
            var line = lines.FirstOrDefault(l => l.Contains("VolleyAttack: ", StringComparison.Ordinal)) ?? "";
            Check("the arrows of Volley and what they do are in the journal", On(annie) > 0 && line.Contains($"Annie {On(annie):0}", StringComparison.Ordinal) && line.Contains($"Lich {On(lich):0}", StringComparison.Ordinal), line);
            continue;
        }
        var first = lines.FirstOrDefault(l => l.Contains("script EnchantedCrystalArrow: ", StringComparison.Ordinal)) ?? "";
        var others = lines.FirstOrDefault(l => l.Contains(" EnchantedCrystalArrow: 1 blows", StringComparison.Ordinal)) ?? "";
        Check("the one hit by a spell is in its line, the neighbours hurt with him in a second one, nobody in both",
            first.Contains("Annie -", StringComparison.Ordinal) && !others.Contains("Annie", StringComparison.Ordinal) && others.Contains($"Lich {On(lich):0}", StringComparison.Ordinal), $"{first} / {others}");
    }
}

void CollisionRules()
{
    (float Closest, float Seconds, bool Arrived) Pass(bool ghosted, bool bothWalk, float aside = 0)
    {
        var (world, _) = NewGame();
        var annie = world.AddHero(Team.Order, "Annie");
        var ryze = world.AddHero(Team.Chaos, "Ryze");
        RunUntil(world, 1);
        Vector2 middle = world.Nearest(new(6900, 7000)), way = Vector2.Normalize(new Vector2(1, 1));
        (annie.Position, ryze.Position) = (middle - way * 500, middle + new Vector2(-way.Y, way.X) * aside);
        if (bothWalk) ryze.Position = middle + way * 500;
        if (ghosted) world.Spells.Of(annie).AddForever("Ghosted", 1);
        // Beyond the other one: an order to where somebody stands ends beside them.
        var goal = middle + way * (bothWalk ? 750 : 500);
        world.MoveHero(annie, goal);
        if (bothWalk) world.MoveHero(ryze, middle - way * 750);
        var (closest, start) = (float.MaxValue, world.Time);
        RunUntil(world, start + 10, () => { closest = Math.Min(closest, Vector2.Distance(annie.Position, ryze.Position)); return annie.Path.Count == 0; });
        return (closest, world.Time - start, Vector2.Distance(annie.Position, goal) < 60);
    }
    foreach (var aside in new[] { 0f, 15, 40 })
    {
        var one = Pass(false, false, aside);
        Check($"a champion walks around one who stands {aside:0} beside the way", one.Arrived && one.Closest > 35 && one.Seconds < 6, $"closest {one.Closest:0}, {one.Seconds:0.0} s");
    }
    foreach (var count in new[] { 2, 3, 5 })
    {
        // Each stands in the way of the others, and none of them has arrived.
        var (longest, still) = (0f, 0);
        for (var turn = 0; turn < 24; turn++)
        {
            var (world, _) = NewGame();
            Vector2 place = world.Nearest(new(6900, 7000));
            var heroes = Enumerable.Range(0, count).Select(i => world.AddHero(Team.Order, "Annie")).ToArray();
            RunUntil(world, 1);
            for (var i = 0; i < count; i++)
            {
                var (y, x) = MathF.SinCos(MathF.Tau * (i + turn / 24f) / count);
                heroes[i].Position = place + new Vector2(x, y) * 400;
                world.MoveHero(heroes[i], place + new Vector2(y, -x) * (turn % 4) * 15);
            }
            var start = world.Time;
            RunUntil(world, start + 15, () => heroes.All(h => h.Path.Count == 0));
            longest = Math.Max(longest, world.Time - start);
            if (heroes.Any(h => h.Path.Count > 0)) still++;
        }
        Check($"{count} champions sent to one place come to rest beside each other", still == 0 && longest < 6, $"{still} of 24 still pushing after 15 s, longest {longest:0.0} s");
    }
    var two = Pass(false, true);
    Check("two champions who meet pass each other", two.Arrived && two.Closest > 35 && two.Seconds < 6, $"closest {two.Closest:0}, {two.Seconds:0.0} s");
    {
        // Turned to a far enemy, with another one in the way: the script of the beta turns to whom it walks into.
        var (world, _) = NewGame(1);
        var annie = world.AddHero(Team.Order, "Annie");
        RunUntil(world, 6);
        var mine = world.Units.First(u => u is { Birth.Kind: MinionKind.Melee, Team: Team.Order });
        var others = world.Units.Where(u => u is { Birth.Kind: MinionKind.Melee, Team: Team.Chaos }).Take(2).ToArray();
        foreach (var other in world.Units.Where(u => u.Birth is not null && u != mine && !others.Contains(u)).ToArray()) world.Hurt(annie, other, 1e6f, HitResult.Normal);
        Vector2 place = world.Nearest(new(6900, 7000)), way = Vector2.Normalize(new Vector2(1, 1));
        (mine.Position, others[0].Position, others[1].Position) = (place, place + way * 75, place + way * 700);
        foreach (var other in others) (other.Speed, other.MaxHealth, other.Health) = (0, 1e5f, 1e5f);
        (mine.Target, mine.GivesUpAt) = (others[1], world.Time + 4);
        world.Approach(mine, others[1]);
        RunUntil(world, world.Time + 2, () => mine.Target == others[0]);
        Check("a minion that walks into an enemy turns to it", mine.Target == others[0]);
    }
    {
        var (world, _) = NewGame(20);
        var annie = world.AddHero(Team.Order, "Annie");
        RunUntil(world, 12);
        foreach (var inhibitor in world.Units.Where(u => u.Kind == UnitKind.Inhibitor && u.Team == Team.Chaos).Take(1).ToArray()) { inhibitor.Invulnerable = false; world.Hurt(annie, inhibitor, 1e6f, HitResult.Normal); }
        RunUntil(world, 30, () => world.Units.Any(u => u is { Birth.Kind: MinionKind.Super }));
        var giant = world.Units.First(u => u is { Birth.Kind: MinionKind.Super });
        var plain = world.Units.First(u => u is { Birth.Kind: MinionKind.Archer, Team: Team.Order } && Vector2.Distance(u.Position, giant.Position) < 700); // of the same wave
        var enemy = world.Units.First(u => u is { Birth.Kind: MinionKind.Archer, Team: Team.Chaos });
        var before = annie.Speed;
        annie.Position = world.Nearest(giant.Position + new Vector2(200, 0));
        RunUntil(world, world.Time + .6f);
        static float Hasted(float speed) => Math.Min(400, speed * 1.3f) + Math.Max(0, speed * 1.3f - 400) * .8f; // what goes above 400 counts for 0.8
        Check("a super minion hastes its side by 30 % within 800", Math.Abs(plain.Speed - Hasted(enemy.Speed)) < 1 && Math.Abs(annie.Speed - Hasted(before)) < 1 && enemy.Speed == data.Character(enemy.Character).Number("Data*MoveSpeed", 300),
            $"minion {plain.Speed:0}, enemy minion {enemy.Speed:0}, champion {before:0} to {annie.Speed:0}");
        annie.Position = world.SpawnOf(Team.Order);
        foreach (var other in world.Units.Where(u => u is { Birth.Kind: MinionKind.Super }).ToArray()) world.Hurt(annie, other, 1e6f, HitResult.Normal);
        RunUntil(world, world.Time + 1.2f);
        Check("and no longer once it is dead or far", annie.Speed == before && plain.Speed == enemy.Speed, $"minion {plain.Speed:0}, champion {annie.Speed:0}");
    }
    {
        var (world, seen) = NewGame(1);
        var (pairs, close, samples) = (0, 0, 0);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        RunUntil(world, 400, () =>
        {
            if (++samples % 30 != 0) return false;
            var units = world.Units.Where(u => u.Kind == UnitKind.Minion && !u.IsDead && Vector2.Distance(u.Position, world.SpawnOf(u.Team)) > 2500).ToArray();
            for (var i = 0; i < units.Length; i++)
                for (var j = 0; j < i; j++)
                    if (Vector2.Distance(units[i].Position, units[j].Position) is < 100 and var d) { pairs++; if (d < 25) close++; }
            return false;
        });
        Check("minions do not stand in one another", close < pairs * .05f, $"{close} of {pairs} pairs of neighbors closer than 25");
        Check("the lanes go on", seen.Minions.Count > 200 && seen.Deaths.Count > seen.Minions.Count / 3, $"{seen.Minions.Count} minions, {seen.Deaths.Count} deaths, {seen.Moves.Count} ways told, {clock.Elapsed.TotalSeconds:0.0} s to compute");
    }
}

void WorldRules()
{
    foreach (var (team, places) in new (Team, Vector2[])[] { (Team.Order, [new(700, 900), new(843, 1144), new(2834, 827), new(637, 3151)]), (Team.Chaos, [new(12473, 12744), new(13450, 12300), new(12100, 13400)]) })
        foreach (var place in places)
        {
            // Open ground of the map beside the buildings, up to the foot of the fountain's steps.
            var (world, _) = NewGame();
            var annie = world.AddHero(team, "Annie");
            RunUntil(world, .1f);
            world.MoveHero(annie, place);
            RunUntil(world, 40, () => annie.Path.Count == 0);
            Check($"nothing closes the ground at {place}", Vector2.Distance(annie.Position, place) < 5, $"{annie.Position}");
        }
    {
        var (world, _) = NewGame();
        var annie = world.AddHero(Team.Order, "Annie");
        RunUntil(world, 1);
        var turret = world.Turrets.First(t => t.Turret is { Team: Team.Order, Position: 3, Lane: Lane.Center }).Unit;
        var away = Vector2.Normalize(turret.Position - annie.Position);
        annie.Position = turret.Position - away * 500;
        world.MoveHero(annie, turret.Position + away * 500);
        var closest = float.MaxValue;
        RunUntil(world, 8, () => { closest = Math.Min(closest, Vector2.Distance(annie.Position, turret.Position)); return false; });
        Check("a champion walks around a turret, not through it", closest > 125 && Vector2.Distance(annie.Position, turret.Position + away * 500) < 60, $"closest {closest:0}");
    }
    {
        var (world, seen) = NewGame(1);
        var annie = world.AddHero(Team.Order, "Annie");
        var ryze = world.AddHero(Team.Chaos, "Ryze");
        var turret = world.Turrets.First(t => t.Turret is { Team: Team.Chaos, Position: 3, Lane: Lane.Center }).Unit;
        var side = Vector2.Normalize(annie.Position - turret.Position);
        RunUntil(world, 20);
        var minion = world.Units.First(u => u.Kind == UnitKind.Minion && u.Team == Team.Order);
        minion.Health = minion.MaxHealth = 1e6f;
        minion.Position = turret.Position + side * 300;
        RunUntil(world, 21);
        var before = turret.Target?.Kind;
        annie.Position = turret.Position + side * 400;
        ryze.Position = annie.Position + new Vector2(100, 0);
        var called = world.Time;
        RunUntil(world, called + .2f);
        var stayed = turret.Target == minion;
        world.AttackWithHero(annie, ryze);
        RunUntil(world, called + 4, () => turret.Target == annie);
        Check("a turret leaves a minion for a champion that attacks its champion", before == UnitKind.Minion && stayed && turret.Target == annie && seen.Attacks.Any(a => a.By == annie), $"after {world.Time - called:0.0} s");
    }
    {
        var (world, _) = NewGame();
        var annie = world.AddHero(Team.Order, "Annie");
        var start = annie.Position;
        world.MoveHero(annie, start + new Vector2(1500, 1500));
        RunUntil(world, 3);
        var speed = Vector2.Distance(start, annie.Position) / 3;
        Check("a champion walks", speed > annie.Speed * .5f && speed < annie.Speed * 1.05f, $"{speed:0} a second, speed {annie.Speed:0}");
    }
    {
        var (world, seen) = NewGame();
        var annie = world.AddHero(Team.Order, "Annie");
        var ryze = world.AddHero(Team.Chaos, "Ryze");
        var spawn = ryze.Position;
        RunUntil(world, 1);
        annie.Position = ryze.Position = new Vector2(7000, 7000);
        RunUntil(world, 1.2f);
        world.AttackWithHero(annie, ryze);
        RunUntil(world, 90, () => ryze.IsDead);
        Check("a champion can kill a champion", ryze.IsDead && seen.Deaths.Count == 1, $"after {world.Time:0} s");
        var died = world.Time;
        RunUntil(world, died + 60, () => !ryze.IsDead);
        Check("it comes back after 30 s at its base with full health", MathF.Abs(world.Time - died - 30) < .2f && Vector2.Distance(ryze.Position, spawn) < 1 && ryze.Health == ryze.MaxHealth, $"{world.Time - died:0.0} s");
    }
    {
        var (world, seen) = NewGame();
        var annie = world.AddHero(Team.Order, "Annie");
        var ryze = world.AddHero(Team.Chaos, "Ryze");
        RunUntil(world, 1);
        var turret = world.Turrets.First(t => t.Turret is { Team: Team.Chaos, Position: 3, Lane: Lane.Center }).Unit;
        annie.Position = turret.Position - Vector2.Normalize(turret.Position - annie.Position) * 600;
        ryze.Position = annie.Position + new Vector2(150, 0);
        RunUntil(world, 6);
        Check("a turret attacks a champion in its range", seen.Attacks.Any(a => a.By == turret && a.Target == annie));
    }
    {
        var (world, seen) = NewGame(1);
        RunUntil(world, 1 + 30 * 3 - 1);
        var perWave = seen.Minions.Count / 3f;
        Check("waves on three lanes for both teams", perWave >= 36, $"{perWave:0.0} minions a wave");
        RunUntil(world, 240);
        Check("minions fight each other", seen.Deaths.Count > 20, $"{seen.Deaths.Count} deaths in 4 minutes");
    }
    {
        // Four buildings: the three turrets of the lane and the inhibitor, so that the game goes on.
        var (world, seen) = NewGame(100000);
        world.AddHero(Team.Order, "Annie");
        world.Siege(1, 4);
        RunUntil(world, 60, () => seen.Inhibitors.Count > 0);
        var fell = world.Time;
        RunUntil(world, fell + 400, () => seen.Inhibitors.Count > 1);
        Check("the inhibitor comes back", seen.Inhibitors is [{ Standing: false }, { Standing: true }], $"after {world.Time - fell:0} s, announced {seen.Inhibitors.FirstOrDefault().Seconds:0} s");
    }
    {
        // Annie stands near the middle and never attacks: the deaths of minions around her are enough to grow.
        var (world, seen) = NewGame(90);
        var annie = world.AddHero(Team.Order, "Annie");
        RunUntil(world, 1);
        Vector2 Outer(Team team) => world.Turrets.First(t => t.Turret is { Position: 3, Lane: Lane.Center } && t.Turret.Team == team).Unit.Position;
        var (own, other) = (Outer(Team.Order), Outer(Team.Chaos));
        annie.Position = (own + other) / 2 + Vector2.Normalize(own - other) * 600;
        var level2 = 0f;
        RunUntil(world, 300, () => { if (level2 == 0 && world.Spells.Of(annie).Level >= 2) level2 = world.Time; return level2 > 0; });
        Check("a champion near its wave gains a level", level2 > 0, $"level 2 at {level2:0} s, first wave at 90 s, outer turrets {Vector2.Distance(own, other):0} apart");
    }
    {
        var (world, seen) = NewGame(1);
        world.AddHero(Team.Order, "Annie");
        world.Siege(20);
        RunUntil(world, 60, () => seen.Inhibitors.Count > 0);
        var fell = world.Time;
        Check("an inhibitor falls after its turrets", seen.Inhibitors is [{ Standing: false }], string.Join(", ", seen.Inhibitors));
        RunUntil(world, 200);
        Check("the nexus ends the game", world.Ended && seen.Winner == Team.Order, $"winner {seen.Winner}");
        var supers = seen.Minions.Where(m => m.At > fell && m.Unit.Birth!.Kind == MinionKind.Super).Select(m => m.Unit.Team).Distinct();
        Console.WriteLine($"     super minions after the fall: {string.Join(", ", supers)}; chaos minions after it: {seen.Minions.Count(m => m.At > fell && m.Unit.Team == Team.Chaos)}");
    }
    {
        var (world, seen) = NewGame(90);
        world.AddHero(Team.Order, "Annie");
        var watch = Stopwatch.StartNew();
        for (var next = 120f; next <= 1800 && !world.Ended; next += 120)
        {
            RunUntil(world, next);
            string Side(Team team) => $"{team} minions {world.Units.Count(u => u.Kind == UnitKind.Minion && !u.IsDead && u.Team == team)}, turrets {string.Join(" ", world.Turrets.Where(t => t.Turret.Team == team && t.Turret.Position > 0).Select(t => t.Unit.IsDead ? "-" : $"{t.Unit.Health:0}"))}";
            Console.WriteLine($"     {world.Time / 60:0.0} min: {Side(Team.Order)} | {Side(Team.Chaos)}");
        }
        Check("30 minutes of play run without a fault", world.Time >= 1799 || world.Ended, $"{world.Time / 60:0.0} min of game, {watch.Elapsed.TotalSeconds:0.0} s of work, {seen.Minions.Count} minions, {world.Units.Count(u => u.Kind == UnitKind.Minion)} left, turrets down {world.Turrets.Count(t => t.Unit.IsDead)}");
    }
}

/// <summary>What the scripts Minion, Turret and Hero of the beta say, and the turret and minion scripts of September 2009.</summary>
void TargetRules()
{
    Unit Outer(World world, Team team) => world.Turrets.First(t => t.Turret is { Position: 3, Lane: Lane.Center } && t.Turret.Team == team).Unit;
    {
        var (world, seen) = NewGame();
        world.HeroesActAlone = true;
        var annie = world.AddHero(Team.Order, "Annie");
        var ryze = world.AddHero(Team.Chaos, "Ryze");
        RunUntil(world, 1);
        annie.Position = world.Nearest(new(7000, 7000));
        ryze.Position = annie.Position + new Vector2(3000, 0);
        RunUntil(world, 3);
        Check("a champion told nothing leaves far enemies alone", seen.Attacks.Count == 0);
        ryze.Position = annie.Position + new Vector2(400, 0);
        RunUntil(world, 6);
        Check("and attacks those that come close", seen.Attacks.Any(a => a.By == annie && a.Target == ryze));
        annie.Position = world.Nearest(new(7000, 7000));
        var goal = world.Nearest(new(8500, 8500));
        ryze.Position = (annie.Position + goal) / 2;
        world.Spells.Of(ryze).Unit.MaxHealth = 1e5f;
        world.MoveHero(annie, goal);
        seen.Attacks.Clear();
        RunUntil(world, world.Time + 9);
        Check("a champion told to walk does not stop to fight", !seen.Attacks.Any(a => a.By == annie && Vector2.Distance(a.By.Position, goal) > 700), $"{Vector2.Distance(annie.Position, goal):0} from the goal");
    }
    {
        var (world, seen) = NewGame(1);
        world.HeroesActAlone = true;
        var annie = world.AddHero(Team.Order, "Annie");
        RunUntil(world, 4);
        var minion = world.Units.First(u => u.Birth?.Kind == MinionKind.Archer && u.Team == Team.Chaos || u.Birth is not null && u.Team == Team.Chaos);
        foreach (var other in world.Units.Where(u => u.Birth is not null && u != minion).ToArray()) world.Hurt(annie, other, 1e6f, HitResult.Normal);
        annie.Position = world.Nearest(new(7000, 7000));
        minion.Position = annie.Position + new Vector2(350, 350);
        var goal = world.Nearest(new(7600, 7600)); // short of the turret
        world.MoveHero(annie, goal, attacks: true);
        RunUntil(world, 40, () => { annie.Health = annie.MaxHealth; return minion.IsDead; });
        var killed = minion.IsDead;
        RunUntil(world, world.Time + 10, () =>
        {
            foreach (var other in world.Units.Where(u => u is { Birth: not null, IsDead: false }).ToArray()) world.Hurt(annie, other, 1e6f, HitResult.Normal); // the next waves
            return Vector2.Distance(annie.Position, goal) < 50;
        });
        Check("an attack-move fights on its way, then goes on", killed && Vector2.Distance(annie.Position, goal) < 50, $"minion {(killed ? "dead" : "alive")}, {Vector2.Distance(annie.Position, goal):0} from the goal, {annie.Order}, dead {annie.IsDead}, {annie.Position}, may move {world.Spells.MayMove(annie)}");
    }
    foreach (var kind in new[] { MinionKind.Melee, MinionKind.Archer })
    {
        // Filmed on 17 October 2009, see World.Fight. The waits: the rest of the gesture, a thought, and the next gesture.
        var (world, seen) = NewGame(1);
        var annie = world.AddHero(Team.Order, "Annie");
        RunUntil(world, 6);
        var fighter = world.Units.First(u => u.Birth?.Kind == kind && u.Team == Team.Order);
        var prey = world.Units.Where(u => u.Birth is not null && u.Team == Team.Chaos).Take(2).ToArray();
        foreach (var other in world.Units.Where(u => u.Birth is not null && u != fighter && !prey.Contains(u)).ToArray()) world.Hurt(annie, other, 1e6f, HitResult.Normal);
        fighter.Position = world.Nearest(new(7000, 7000));
        fighter.Health = fighter.MaxHealth = 1e5f;
        for (var i = 0; i < 2; i++)
        {
            prey[i].Position = world.Nearest(fighter.Position + new Vector2(60, i == 0 ? 60 : -60));
            prey[i].Health = prey[i].MaxHealth = 1e5f;
        }
        seen.Attacks.Clear();
        RunUntil(world, 20, () => seen.Attacks.Count(a => a.By == fighter) == 2);
        var began = world.Time;
        RunUntil(world, world.Time + fighter.AttackWindup / 2);
        world.Hurt(annie, fighter.Target!, 1e6f, HitResult.Normal);
        RunUntil(world, world.Time + 5, () => seen.Attacks.Count(a => a.By == fighter) == 3);
        var waited = world.Time - began;
        Check($"a blow that never left does not count, {kind}", waited > fighter.AttackWindup - .04f && waited < fighter.AttackWindup + .2f, $"{waited:0.00} s after the one before, gesture {fighter.AttackWindup:0.00}, wait {fighter.AttackDelay:0.00}");
        RunUntil(world, world.Time + 5, () => seen.Attacks.Count(a => a.By == fighter) == 4);
    }
    {
        var (world, seen) = NewGame();
        world.HeroesActAlone = false;
        var (annie, enemy) = (world.AddHero(Team.Order, "Annie"), world.AddHero(Team.Chaos, "Annie"));
        (annie.Position, enemy.Position) = (world.Nearest(new(7000, 7000)), world.Nearest(new(7700, 7700)));
        RunUntil(world, 1);
        world.Spells.Of(annie).SetState("Disarmed", true);
        world.AttackWithHero(annie, enemy);
        RunUntil(world, 6, () => { world.Spells.Of(annie).SetState("Disarmed", true); return false; });
        var apart = Vector2.Distance(annie.Position, enemy.Position) - annie.Radius - enemy.Radius;
        Check("a champion that may not strike still walks to the target it was given, and stops there", apart <= annie.AttackRange && apart > annie.AttackRange - 60 && annie.Path.Count == 0 && !seen.Attacks.Any(a => a.By == annie), $"{apart:0} apart, range {annie.AttackRange:0}");
    }
    foreach (var isAfraid in new[] { true, false })
    {
        // Powerball throws at a speed of 200, and its stun is over before the flight.
        var (world, seen) = NewGame(1);
        world.HeroesActAlone = false;
        var (annie, enemy) = (world.AddHero(Team.Order, "Annie"), world.AddHero(Team.Chaos, "Annie"));
        (annie.Position, enemy.Position) = (world.Nearest(new(7000, 7000)), world.Nearest(new(7900, 7900)));
        world.AddEye(Team.Order, enemy, default, 500, 60, true);
        world.Spells.RaiseTo(annie, 3);
        world.Spells.Upgrade(annie, 0);
        RunUntil(world, 1);
        var to = world.Nearest(annie.Position + new Vector2(-160, -160));
        var mana = world.Spells.Of(annie).Mana;
        world.Throw(annie, to, 200, 10);
        RunUntil(world, world.Time + .6f);
        if (isAfraid) world.Spells.Of(annie).SetState("Feared", true); else world.Spells.Request(annie, 0, enemy.Position, enemy.Position, enemy.Id);
        RunUntil(world, world.Time + 2, () => annie.ThrowSpeed <= 0);
        var missed = Vector2.Distance(annie.Position, to);
        var walked = 0f; // the furthest: fear can bring somebody back to where it began
        RunUntil(world, world.Time + 5, () => { walked = Math.Max(walked, Vector2.Distance(annie.Position, to)); return !isAfraid && world.Spells.Of(annie).Mana < mana - 20; });
        Check($"who {(isAfraid ? "gets afraid" : "asks for a spell too far")} in the air lands where it was thrown, then walks", seen.TooHigh.Count == 0 && missed < 30 && walked > 30
            && (isAfraid || world.Spells.Of(annie).Mana < mana - 20), $"{missed:0} beside, then up to {walked:0} away; {string.Join(", ", seen.TooHigh.Take(2))}");
    }
    foreach (var isHeld in new[] { true, false })
    {
        // OnPathToTargetBlocked of Minion.lua. Held by a spell, or shut in by its own side, with its target far off and somebody else beside it.
        var (world, seen) = NewGame(1);
        world.HeroesActAlone = false;
        var annie = world.AddHero(Team.Order, "Annie");
        RunUntil(world, 6);
        var fighter = world.Units.First(u => u.Birth?.Kind == MinionKind.Melee && u.Team == Team.Order);
        var prey = world.Units.Where(u => u.Birth is not null && u.Team == Team.Chaos).Take(2).ToArray();
        foreach (var other in world.Units.Where(u => u.Birth is not null && u != fighter && !prey.Contains(u)).ToArray()) world.Hurt(annie, other, 1e6f, HitResult.Normal);
        fighter.Position = world.Nearest(new(7000, 7000));
        foreach (var unit in prey.Append(fighter)) unit.Health = unit.MaxHealth = 1e5f;
        void Place()
        {
            prey[0].Position = world.Nearest(fighter.Position + new Vector2(400, 0));
            prey[1].Position = fighter.Position + new Vector2(0, 120);
            foreach (var unit in prey) world.Spells.Of(unit).SetState("CanAttack", false); // who strikes it is its target anyway
            if (isHeld) world.Spells.Of(fighter).SetState("CanMove", false);
        }
        Place();
        if (!isHeld) foreach (var turn in new[] { -2, -1, 0, 1, 4, 5, 6 }) world.AddHero(Team.Order, "Annie").Position = fighter.Position + Vector2.Transform(new Vector2(85, 0), Matrix3x2.CreateRotation(turn * MathF.Tau / 9));
        RunUntil(world, world.Time + 1.5f, () => { Place(); return false; }); // both are seen, and calls for help are over
        fighter.HitAt = float.PositiveInfinity;
        (fighter.Target, fighter.GivesUpAt) = (prey[0], world.Time + 100);
        seen.Attacks.Clear();
        var began = world.Time;
        RunUntil(world, world.Time + 3, () => { Place(); return seen.Attacks.Any(a => a.By == fighter); });
        Check($"a minion that cannot get to its target strikes who stands beside it, {(isHeld ? "held" : "shut in")}", fighter.Target == prey[1] && seen.Attacks.Any(a => a.By == fighter), $"{world.Time - began:0.0} s, target {(fighter.Target == prey[0] ? "far" : "near")}");
    }
    {
        // What Hero.lua and GetAquisitionRange of the beta make of the last order. Yi strikes from 100 and looks 600 far.
        var (world, seen) = NewGame();
        var yi = world.AddHero(Team.Order, "MasterYi");
        var ryze = world.AddHero(Team.Chaos, "Ryze");
        var annie = world.AddHero(Team.Chaos, "Annie");
        RunUntil(world, 1);
        var place = world.Nearest(new(7000, 7000));
        yi.Position = place;
        annie.Position = world.SpawnOf(Team.Chaos);
        ryze.Position = place + new Vector2(300, 300);
        world.StopHero(ryze);
        world.HeroesActAlone = true;
        world.MoveHero(yi, place + new Vector2(20, 20));
        RunUntil(world, world.Time + 2);
        Check("after a walk a champion leaves alone whom it cannot reach", yi.Target is null, $"{yi.Target?.Character}");
        world.AttackWithHero(yi, ryze);
        RunUntil(world, world.Time + 1);
        ryze.Position = world.Nearest(yi.Position + new Vector2(-250, -250));
        RunUntil(world, world.Time + 1);
        world.Hurt(yi, ryze, 1e6f, HitResult.Normal);
        var struck = yi.Position;
        RunUntil(world, world.Time + 4);
        Check("with its target dead and nobody near, it stays where it is", Vector2.Distance(yi.Position, struck) < 1, $"{Vector2.Distance(yi.Position, struck):0} away");
        annie.Position = world.Nearest(yi.Position + new Vector2(300, 300));
        RunUntil(world, world.Time + .5f);
        Check("after an attack it turns to whom it sees farther off", yi.Target == annie, $"{yi.Target?.Character}");
        world.StopHero(yi);
        annie.Position = world.Nearest(yi.Position + new Vector2(300, 300));
        world.MoveHero(yi, yi.Position + new Vector2(-1500, -1500), attacks: true);
        Check("an attack-move with an enemy close turns to that one at once", yi.Target == annie && yi.Order != HeroOrder.AttackMove, $"{yi.Target?.Character}, {yi.Order}");
        world.StopHero(yi);
        RunUntil(world, world.Time + 1);
        Check("and one told to hold lets that one be", yi.Target is null, $"{yi.Target?.Character}");
    }
    {
        // Who a turret shoots, as in the game filmed on 17 October 2009. The units are held in place, and only the first shot of each layout counts.
        var (world, seen) = NewGame(1);
        var annie = world.AddHero(Team.Order, "Annie");
        world.Spells.Of(annie).AddForever("FlatHPPoolMod", 50000);
        var turret = Outer(world, Team.Chaos);
        RunUntil(world, 30, () => world.Units.Count(u => u.Birth?.Kind == MinionKind.Archer) >= 6);
        var ours = world.Units.Where(u => u.Birth?.Kind == MinionKind.Archer && u.Team == Team.Order).Take(2).ToArray();
        var theirs = world.Units.Where(u => u.Birth?.Kind == MinionKind.Archer && u.Team == Team.Chaos).Take(3).ToArray();
        foreach (var other in world.Units.Where(u => u.Birth is not null && !ours.Contains(u) && !theirs.Contains(u)).ToArray()) world.Hurt(annie, other, 1e6f, HitResult.Normal);
        var side = Vector2.Normalize(world.SpawnOf(Team.Order) - turret.Position);
        var across = new Vector2(-side.Y, side.X);
        Unit? First(Vector2 hero, Vector2 near, Vector2 far, bool fought)
        {
            void Hold()
            {
                (annie.Position, ours[0].Position, ours[1].Position) = (turret.Position + hero, turret.Position + near, turret.Position + far);
                foreach (var minion in ours) (minion.Health, minion.Target) = (minion.MaxHealth, null);
                for (var i = 0; i < theirs.Length; i++)
                {
                    theirs[i].Position = fought ? turret.Position + near - side * (120 + 60 * i) : world.SpawnOf(Team.Chaos);
                    theirs[i].Target = fought ? ours[0] : null;
                }
            }
            Hold();
            turret.Target = null;
            var before = seen.Attacks.Count;
            RunUntil(world, world.Time + 3, () => { Hold(); return seen.Attacks.Skip(before).Any(a => a.By == turret); });
            return seen.Attacks.Skip(before).FirstOrDefault(a => a.By == turret).Target;
        }
        string Name(Unit? unit) => unit == annie ? "the champion" : unit == ours[0] ? "the nearer minion" : unit == ours[1] ? "the farther minion" : "nobody";
        var foot = First(side * 200, side * 450, side * 550 + across * 200, false);
        Check("a turret leaves a champion at its foot for the nearest minion", foot == ours[0], Name(foot));
        var busy = First(side * 200, side * 450, side * 550 + across * 200, true);
        Check("it shoots a farther minion when its side fights the nearer one", busy == ours[1], Name(busy));
        var alone = First(side * 200, side * 3000, side * 3200, false);
        Check("and the champion when no minion is left in range", alone == annie, Name(alone));
        // The time it takes for its next target when the first one dies, against its rhythm on a single one. A blow is dated by the step that hears of it.
        var blows = new List<(float Time, Unit Target)>();
        var known = seen.Attacks.Count;
        void Watch(float seconds, bool nearer) => RunUntil(world, world.Time + seconds, () =>
        {
            foreach (var minion in ours) minion.Health = minion.IsDead ? 0 : minion.MaxHealth;
            annie.Position = world.SpawnOf(Team.Order);
            if (nearer) ours[0].Position = turret.Position + side * 450;
            ours[1].Position = turret.Position + side * 550 + across * 200;
            foreach (var minion in theirs) (minion.Position, minion.Target) = (world.SpawnOf(Team.Chaos), null);
            for (; known < seen.Attacks.Count; known++) if (seen.Attacks[known].By == turret) blows.Add((world.Time, seen.Attacks[known].Target));
            return false;
        });
        Watch(6, true);
        var same = blows.Where(b => b.Target == ours[0]).Select(b => b.Time).ToArray();
        var rhythm = same.Length > 2 ? (same[^1] - same[^3]) / 2 : 0;
        var died = world.Time;
        world.Hurt(annie, ours[0], 1e6f, HitResult.Normal);
        Watch(4, false);
        var next = blows.FirstOrDefault(b => b.Target == ours[1]);
        Check("a turret keeps its rhythm on one target", MathF.Abs(rhythm - turret.AttackDelay) < 0.1f, $"{rhythm:0.00} s for {turret.AttackDelay:0.00}");
        Check("and waits one attack after its target's death", next.Target is not null && next.Time - died >= turret.AttackDelay - 0.05f && next.Time - died < turret.AttackDelay + 0.3f, $"{next.Time - died:0.00} s");
    }
    {
        var (world, seen) = NewGame();
        var annie = world.AddHero(Team.Order, "Annie");
        RunUntil(world, 11);
        var (gold, experience) = (world.Spells.Of(annie).Gold, world.Spells.Of(annie).Experience);
        var minion = world.Units.First(u => u.Kind == UnitKind.Nexus && u.Team == Team.Order); // someone who is no champion
        world.Hurt(minion, Outer(world, Team.Chaos), 1e6f, HitResult.Normal);
        Check("a turret gives 100 gold and 300 experience to the other side", world.Spells.Of(annie).Gold == gold + 100 && world.Spells.Of(annie).Experience == experience + 300);
        var inhibitor = world.Units.First(u => u.Kind == UnitKind.Inhibitor);
        // Values 0 and 1 of its list: invulnerable, targetable. A client that never hears of them takes a click on the building for a walk.
        string Told(Unit unit) { var packet = new Packet((PacketId)0); unit.Stats.Write(packet, unit.Id, owner: false, everything: true); return Convert.ToHexString(packet.ToArray()[^16..]); }
        var closed = Told(inhibitor); inhibitor.Invulnerable = false; var open = Told(inhibitor); inhibitor.Invulnerable = true;
        Check("the client hears when an inhibitor can be attacked", closed.StartsWith("070000000100000000000000") && open.StartsWith("070000000000000001000000") && Told(inhibitor) == closed, $"{closed} then {open}");
        inhibitor.Health -= 100;
        RunUntil(world, world.Time + 4.1f);
        Check("an inhibitor heals 15 a second", inhibitor.Health == inhibitor.MaxHealth - 40, $"{inhibitor.Health} of {inhibitor.MaxHealth}");
        var shrine = world.Units.First(u => u.Character == "ChaosTurretShrine");
        Check("nothing attacks more often than every 0.4 s", shrine.AttackDelay == .4f, $"{shrine.AttackDelay}");
        Check("the turret of the fountain reaches 1500, as its file says", shrine.AttackRange == 1500,
            $"{shrine.AttackRange}, {Vector2.Distance(shrine.Position, world.SpawnOf(Team.Chaos)):0} from the middle of the fountain, {world.Units.Where(u => u.Kind == UnitKind.Nexus && u.Team == Team.Chaos).Min(u => Vector2.Distance(u.Position, shrine.Position)):0} from the nexus");
        // Life steal: on units, not on what is built.
        world.Spells.Of(annie).AddForever("PercentLifeStealMod", .5f);
        var ryze = world.AddHero(Team.Chaos, "Ryze");
        float Stolen(Unit target)
        {
            target.Invulnerable = false;
            annie.Health = 100;
            world.Spells.AttackLands(annie, target);
            return annie.Health - 100;
        }
        var (byHero, byTurret, byInhibitor, byNexus) = (Stolen(ryze), Stolen(world.Units.First(u => u is { Kind: UnitKind.Turret, IsDead: false } && u.Team == Team.Chaos)),
            Stolen(world.Units.First(u => u.Kind == UnitKind.Inhibitor && u.Team == Team.Chaos)), Stolen(world.Units.First(u => u.Kind == UnitKind.Nexus && u.Team == Team.Chaos)));
        Check("life steal heals on a champion, not on a turret, an inhibitor or a nexus", byHero > 0 && byTurret == 0 && byInhibitor == 0 && byNexus == 0, $"{byHero:0.#}, {byTurret:0.#}, {byInhibitor:0.#}, {byNexus:0.#}");
    }
    if (args.Length < 2) return;
    {
        var (world, seen) = NewGame();
        var annie = world.AddHero(Team.Order, "Annie");
        world.AddHero(Team.Chaos, "Ryze");
        var friends = new[] { "Sivir", "Minotaur" }.Select(name => world.AddHero(Team.Chaos, name)).ToArray();
        RunUntil(world, 2);
        var turret = Outer(world, Team.Chaos);
        var (health, damage) = (turret.MaxHealth, turret.AttackDamage);
        Check("an outer turret has 250 health more for each enemy champion", health == data.Character(turret.Character).Number("Data*BaseHP") + data.Character(turret.Character).Number("Data*HPPerLevel") + 250, $"{health}");
        var armor = turret.Armor;
        Check("a turret without enemy minions near has 175 armor more", armor > 175, $"{armor}");
        // The September game: 20 % faster and 8 minutes. The notes of 0.9.22.16 say that both changed then, after the beta.
        Check("a turret alone fires once a second", MathF.Abs(turret.AttackDelay - 1) < .001f, $"{turret.AttackDelay}");
        friends[0].Position = world.Nearest(turret.Position + new Vector2(300, 300));
        RunUntil(world, world.Time + 3);
        Check("a champion of its side near makes it a quarter faster, and no more with time", MathF.Abs(turret.AttackDelay - 1 / 1.25f) < .001f, $"{turret.AttackDelay}");
        friends[1].Position = world.Nearest(turret.Position + new Vector2(300, 100));
        RunUntil(world, world.Time + 3);
        Check("each one more adds 5 %", MathF.Abs(turret.AttackDelay - 1 / 1.3f) < .001f, $"{turret.AttackDelay}");
        foreach (var friend in friends) friend.Position = world.SpawnOf(Team.Chaos);
        RunUntil(world, world.Time + 3);
        Check("they take it away with them", MathF.Abs(turret.AttackDelay - 1) < .001f, $"{turret.AttackDelay}");
        RunUntil(world, 605);
        Check("an outer turret gains 5 damage a minute for 10 minutes", turret.AttackDamage == damage + 50, $"{damage} to {turret.AttackDamage}");
        RunUntil(world, 740);
        Check("and no more after", turret.AttackDamage == damage + 50, $"{turret.AttackDamage}");
    }
    {
        // Read on the target panel of two games of September 2009, three against three and five against five.
        var (world, _) = NewGame();
        foreach (var name in new[] { "Annie", "Ryze", "Sivir" }) { world.AddHero(Team.Order, name); world.AddHero(Team.Chaos, name); }
        Unit Of(int position) => world.Turrets.First(t => t.Turret.Team == Team.Chaos && t.Turret.Lane == Lane.Left && t.Turret.Position == position).Unit;
        var (inner, last) = (Of(2), Of(1));
        RunUntil(world, 765);
        var early = inner.AttackDamage;
        RunUntil(world, 844);
        Check("an inner turret does 227 at 12:45 and 237 at 14:04, with 2150 health against three", early == 227 && inner.AttackDamage == 237 && inner.MaxHealth == 2150, $"{early}, {inner.AttackDamage}, {inner.MaxHealth}");
        RunUntil(world, 1345);
        Check("it stops at 11 steps, and the turret of the inhibitor has 7 at 22:25", inner.AttackDamage == 252 && last.AttackDamage == 245, $"{inner.AttackDamage}, {last.AttackDamage}");
    }
    {
        var (world, seen) = NewGame(1);
        var annie = world.AddHero(Team.Order, "Annie");
        world.Spells.Of(annie).AddForever("FlatHPPoolMod", 5000);
        RunUntil(world, 30, () => world.Units.Any(u => u.Birth?.Kind == MinionKind.Melee && u.Team == Team.Chaos && world.Time > 10));
        var pursuer = world.Units.First(u => u.Birth?.Kind == MinionKind.Melee && u.Team == Team.Chaos);
        annie.Position = world.Nearest(pursuer.Position + Vector2.Normalize(pursuer.Destination - pursuer.Position) * 150);
        RunUntil(world, world.Time + 1);
        world.MoveHero(annie, annie.Position + (annie.Position - pursuer.Position) * 20);
        var before = seen.Hits.Count;
        RunUntil(world, world.Time + 4);
        Check("a minion strikes the champion it runs after, who is slower", seen.Hits.Skip(before).Any(h => h.Source == pursuer && h.Target == annie), $"{seen.Hits.Skip(before).Count(h => h.Target == annie)} blows");
    }
    {
        // The client repeats the attack of a minion by itself, and that stops the way it walks: it must be told before the minion goes, and before its next attack.
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var game = new GameServer(1, [new(1, "Tester", "Annie", 7, 6, Team.Order, Convert.ToBase64String(new byte[16]))], 0, data, 5);
        var world = (World)typeof(GameServer).GetField("_world", Hidden)!.GetValue(game)!;
        var repeating = (Dictionary<Unit, float>)typeof(GameServer).GetField("_attacking", Hidden)!.GetValue(game)!;
        var end = typeof(GameServer).GetMethod("EndRepetitions", Hidden)!.CreateDelegate<Action>(game);
        int fighting = 0, walking = 0, late = 0;
        while (world.Time < 60)
        {
            world.Update(); end();
            fighting += repeating.Count;
            walking += repeating.Keys.Count(u => u.Path.Count > 0);
            late += repeating.Keys.Count(u => u.IsDead || world.Time > u.NextAttack);
        }
        Check("a minion that walks on, or waits longer than for its next attack, is told to strike no more", fighting > 100 && walking == 0 && late == 0, $"{fighting} fighting, {walking} walking, {late} late");
    }
    {
        // Nor does the client know by itself that the attack of a champion is over: it would play the gesture on while the champion walks, and strike.
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        string Key() => Convert.ToBase64String(new byte[16]);
        var game = new GameServer(1, [new(1, "Tester", "Annie", 7, 6, Team.Order, Key()), new(2, "Other", "Ryze", 7, 6, Team.Chaos, Key())], 0, data, 1000);
        var world = (World)typeof(GameServer).GetField("_world", Hidden)!.GetValue(game)!;
        var attacking = (Dictionary<Unit, float>)typeof(GameServer).GetField("_attacking", Hidden)!.GetValue(game)!;
        var (annie, ryze) = (world.Units.First(u => u.Character == "Annie"), world.Units.First(u => u.Character == "Ryze"));
        annie.Position = world.Nearest(new(6950, 7050)); ryze.Position = annie.Position + new Vector2(300, 0); ryze.NextAttack = 1e9f;
        var told = new List<bool>();
        foreach (var after in new[] { .5f, 1.2f })
        {
            RunUntil(world, world.Time + 3);
            world.AttackWithHero(annie, ryze);
            RunUntil(world, world.Time + 2, () => !float.IsPositiveInfinity(annie.HitAt));
            RunUntil(world, world.Time + annie.AttackWindup * after);
            told.Add(attacking.ContainsKey(annie));
            world.MoveHero(annie, annie.Position - new Vector2(300, 0));
            told.Add(attacking.ContainsKey(annie));
            RunUntil(world, world.Time + 1.5f);
            world.MoveHero(annie, ryze.Position - new Vector2(300, 0));
        }
        Check("the client is told that the attack of a champion who walks away is over", told.SequenceEqual([true, false, true, false]), string.Join(" ", told));
    }
    {
        // Recalled from where it was thrown, a champion had no place on the screen: the client still computed the arc of the throw, with a speed of zero.
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var game = new GameServer(1, [new(1, "Tester", "Annie", 7, 6, Team.Order, Convert.ToBase64String(new byte[16]))], 0, data, 1000);
        var world = (World)typeof(GameServer).GetField("_world", Hidden)!.GetValue(game)!;
        var thrown = (HashSet<Unit>)typeof(GameServer).GetField("_thrown", Hidden)!.GetValue(game)!;
        var paths = typeof(GameServer).GetField("_pathId", Hidden)!;
        var annie = world.Units.First(u => u.Character == "Annie");
        annie.Position = world.Nearest(new(6950, 7050));
        world.Throw(annie, annie.Position + new Vector2(300, 0), 800, 25);
        RunUntil(world, world.Time + 2);
        var (still, before) = (thrown.Contains(annie), (int)paths.GetValue(game)!);
        world.Throw(annie, world.Nearest(new(300, 400)), 0, 0);
        var told = (int)paths.GetValue(game)! - before;
        Check("the client is told that a throw is over before the champion is put elsewhere", still && !thrown.Contains(annie) && told == 2, $"{told} messages");

        // The client lets the pet a champion has die when it is told of another.
        var packet = typeof(GameServer).GetMethod("SummonPacket", Hidden)!;
        byte Told(Unit pet) => ((Packet)packet.Invoke(game, [pet])!).ToArray()[0];
        var pets = Enumerable.Range(0, 3).Select(_ => world.Summon("AncientGolem", Team.Order, annie.Position, new("AncientGolem", annie, true, world.Time + 60, 1, 0, 0))).ToArray();
        Check("only the first of several pets is told as the pet", pets.Select(Told).SequenceEqual([(byte)PacketId.SpawnPet, (byte)PacketId.SpawnMinion, (byte)PacketId.SpawnMinion]), string.Join(" ", pets.Select(Told)));
    }
    {
        var (world, seen) = NewGame(1000);
        var (annie, ryze) = (world.AddHero(Team.Order, "Annie"), world.AddHero(Team.Chaos, "Ryze"));
        annie.Position = world.Nearest(new(6950, 7050)); ryze.NextAttack = 1e9f;
        RunUntil(world, 1);
        void Strike(string what, float after, bool drops, Action act)
        {
            ryze.Position = annie.Position + new Vector2(300, 0); ryze.Path.Clear();
            annie.NextAttack = 1e9f;
            RunUntil(world, world.Time + .3f); // to be seen
            annie.NextAttack = 0;
            world.AttackWithHero(annie, ryze);
            RunUntil(world, world.Time + 2, () => !float.IsPositiveInfinity(annie.HitAt));
            var (dropped, attacks, hits) = (seen.Dropped.Count, seen.Attacks.Count, seen.Hits.Count);
            RunUntil(world, world.Time + annie.AttackWindup * after);
            act();
            RunUntil(world, world.Time + World.Step);
            var told = seen.Dropped.Count - dropped;
            ryze.Position = annie.Position + new Vector2(3000, 0); // nothing but the blow that left may hit
            world.StopHero(annie, holds: true);
            RunUntil(world, world.Time + 5); // the ball flies after its target
            var blows = seen.Hits.Skip(hits).Count(h => h.Source == annie);
            Check($"an attack broken off by {what} is {(drops ? "" : "not ")}called off in the client", told == (drops ? 1 : 0) && blows == (drops ? 0 : 1) && seen.Attacks.Count == attacks, $"{told} told, {blows} blows");
        }
        Strike("a walk", .5f, true, () => world.MoveHero(annie, annie.Position - new Vector2(300, 0)));
        Strike("a walk after the blow", 1.2f, false, () => world.MoveHero(annie, annie.Position - new Vector2(300, 0)));
        Strike("the order to stop", .5f, true, () => world.StopHero(annie, holds: true));
        Strike("a stun", .5f, true, () => { world.Hold(annie, mayAttack: false); annie.NextAttack = 1e9f; });
        Strike("a target that got away", .5f, true, () => ryze.Position = annie.Position + new Vector2(3000, 0));
    }
    {
        // Ten seconds behind somebody 40 slower, at level 1, both with quick boots.
        (int Left, int Lost) Chase(string champion, bool closesIn)
        {
            var (world, seen) = NewGame(1000);
            world.ClosesInOnRunners = closesIn;
            var (hunter, prey) = (world.AddHero(Team.Order, champion), world.AddHero(Team.Chaos, "Ryze"));
            foreach (var team in new[] { Team.Order, Team.Chaos }) world.AddEye(team, null, new(6950, 7050), 9000, 1e6f, true);
            RunUntil(world, 1);
            world.Spells.Of(hunter).AddForever("FlatMovementSpeedMod", 110);
            RunUntil(world, 2);
            world.Spells.Of(prey).AddForever("FlatMovementSpeedMod", hunter.Speed - 40 - prey.Speed);
            world.Spells.Of(prey).AddForever("FlatHPPoolMod", 1e6f);
            var (from, to) = (new Vector2(1600, 1600), new Vector2(11500, 11800));
            (hunter.Position, prey.Position) = (from, from + Vector2.Normalize(to - from) * (hunter.AttackRange * .9f + hunter.Radius + prey.Radius));
            (prey.NextAttack, hunter.NextAttack) = (1e9f, 1e9f);
            RunUntil(world, world.Time + .5f);
            hunter.NextAttack = 0;
            world.MoveHero(prey, to);
            world.AttackWithHero(hunter, prey);
            RunUntil(world, world.Time + 10);
            return (seen.Attacks.Count(a => a.By == hunter) - seen.Dropped.Count, seen.Dropped.Count);
        }
        foreach (var champion in new[] { "Sion", "MasterYi", "Bowmaster" })
        {
            var (far, near) = (Chase(champion, false), Chase(champion, true));
            Check($"{champion} closes in on somebody who runs away, and loses no more blows", near.Lost == 0 && near.Left >= 1 && far.Lost > 0, $"(left, lost) from the edge {far}, closer {near}");
        }
        var standing = NewGame(1000);
        var (ashe, ryze) = (standing.World.AddHero(Team.Order, "Bowmaster"), standing.World.AddHero(Team.Chaos, "Ryze"));
        RunUntil(standing.World, 1);
        (ashe.Position, ryze.NextAttack) = (standing.World.Nearest(new(6950, 7050)), 1e9f);
        ryze.Position = ashe.Position + new Vector2(ashe.AttackRange + ashe.Radius, 0);
        RunUntil(standing.World, standing.World.Time + .3f);
        var place = ashe.Position;
        standing.World.AttackWithHero(ashe, ryze);
        RunUntil(standing.World, standing.World.Time + 1);
        Check("somebody who stands is still struck from the edge of the range", standing.Seen.Attacks.Any(a => a.By == ashe) && ashe.Position == place, $"{ashe.Position}");
    }
    if (args.Length >= 2)
    {
        // The hit comes when the missile the client shows gets there: at the speed of the attack that is shown, and after a target that moves.
        var (world, seen) = NewGame(1000);
        var (ashe, ryze) = (world.AddHero(Team.Order, "Bowmaster"), world.AddHero(Team.Chaos, "Ryze"));
        world.Spells.Of(ryze).AddForever("FlatHPPoolMod", 1e6f);
        ryze.NextAttack = 1e9f;
        RunUntil(world, 1);
        float Flight(Vector2 way)
        {
            world.StopHero(ashe, holds: true); world.StopHero(ryze, holds: true);
            RunUntil(world, world.Time + 2);
            (ashe.Position, ashe.NextAttack) = (world.Nearest(new(6950, 7050)), 1e9f);
            ryze.Position = ashe.Position + Vector2.Normalize(new(1, 1)) * 500;
            RunUntil(world, world.Time + .3f); // to be seen
            ashe.NextAttack = 0;
            world.AttackWithHero(ashe, ryze);
            RunUntil(world, world.Time + 2, () => !float.IsPositiveInfinity(ashe.HitAt));
            var (hits, leaves) = (seen.Hits.Count, ashe.HitAt);
            ashe.NextAttack = 1e9f;
            RunUntil(world, leaves);
            if (way != Vector2.Zero) world.MoveHero(ryze, ryze.Position + way);
            RunUntil(world, world.Time + 3, () => seen.Hits.Count > hits);
            return world.Time - leaves;
        }
        var away = Vector2.Normalize(new(1, 1)) * 1500;
        var plain = (Stands: Flight(default), Flees: Flight(away), Comes: Flight(-away));
        world.Spells.Upgrade(ashe, 0);
        world.Spells.Of(ashe).Mana = 1000;
        world.Spells.Request(ashe, 0, ashe.Position, ashe.Position, ashe.Id);
        RunUntil(world, world.Time + 1);
        var frost = (Stands: Flight(default), Flees: Flight(away), Comes: Flight(-away));
        Check("the plain arrow of Ashe hits after its flight at 2000", MathF.Abs(plain.Stands - 500 / 2000f) < .04f, $"{plain.Stands:0.000}");
        Check("her frost arrow hits after its flight at 1200", MathF.Abs(frost.Stands - 500 / 1200f) < .04f, $"{frost.Stands:0.000}");
        Check("an arrow takes longer to reach somebody who runs away, and less for one who comes", plain.Flees > plain.Stands + .02f && plain.Comes < plain.Stands - .02f && frost.Flees > frost.Stands + .02f && frost.Comes < frost.Stands - .02f, $"{plain} {frost}");
    }
    {
        var (world, seen) = NewGame(1);
        var annie = world.AddHero(Team.Order, "Annie");
        RunUntil(world, 70, () => world.Units.Count(u => u.Birth?.Kind == MinionKind.Caster) == 6);
        var cannon = world.Units.First(u => u.Birth?.Kind == MinionKind.Caster && u.Team == Team.Order);
        var turret = Outer(world, Team.Chaos);
        var armor = turret.Armor;
        cannon.Position = turret.Position + Vector2.Normalize(annie.Position - turret.Position) * 400;
        cannon.Health = cannon.MaxHealth = 1e6f;
        RunUntil(world, world.Time + 6);
        Check("an enemy minion near takes the 175 armor away", turret.Armor <= armor - 170, $"{armor} to {turret.Armor}");
        float Expected(Unit by, Unit to, float ratio) => by.AttackDamage * ratio * World.DamageRatio(by, to) * 100 / (100 + to.Armor);
        var onTurret = seen.Hits.LastOrDefault(h => h.Source == cannon && h.Target == turret).Damage;
        var onCannon = seen.Hits.LastOrDefault(h => h.Source == turret && h.Target == cannon).Damage;
        Check("a cannon minion does double to a turret", Math.Abs(onTurret - Expected(cannon, turret, 2)) < 1, $"{onTurret:0.0}, expected {Expected(cannon, turret, 2):0.0}");
        Check("a turret does half to a cannon minion", Math.Abs(onCannon - Expected(turret, cannon, .5f)) < 1, $"{onCannon:0.0}, expected {Expected(turret, cannon, .5f):0.0}");
    }
}

void SpellRules()
{
    var (world, seen) = NewGame();
    var annie = world.AddHero(Team.Order, "Annie");
    var ryze = world.AddHero(Team.Chaos, "Ryze");
    var fighter = world.Spells.Of(annie);
    RunUntil(world, 1);
    annie.Position = world.Nearest(new(7000, 7000));
    ryze.Position = annie.Position + new Vector2(300, 0);
    Check("a champion starts with one point and 475 gold", fighter is { Points: 1, Level: 1, Gold: 475 }, $"{fighter.Points} point, {fighter.Gold} gold");
    world.Spells.Request(annie, 0, ryze.Position, ryze.Position, ryze.Id);
    RunUntil(world, 2);
    Check("a spell that is not learned is refused", fighter.Mana == fighter.MaxMana && ryze.Health == ryze.MaxHealth);
    world.Spells.Upgrade(annie, 0);
    world.Spells.Upgrade(annie, 1);
    Check("one point learns one spell", fighter.Slots[0].Level == 1 && fighter.Slots[1].Level == 0 && fighter.Points == 0);
    RunUntil(world, 2.2f);
    var mana = fighter.Mana;
    world.Spells.Request(annie, 0, ryze.Position, ryze.Position, ryze.Id);
    RunUntil(world, 4);
    Check("Disintegrate costs mana and hurts", fighter.Mana < mana && seen.Hits.Exists(h => h.Source == annie && h.Target == ryze), $"mana {mana:0} to {fighter.Mana:0}, damage {seen.Hits.Where(h => h.Source == annie).Sum(h => h.Damage):0.0}");
    var hits = seen.Hits.Count;
    world.Spells.Request(annie, 0, ryze.Position, ryze.Position, ryze.Id);
    RunUntil(world, 5);
    Check("the cooldown is respected", seen.Hits.Count == hits);
    world.Spells.GiveExperience(fighter, 1);
    Check("a little experience gives no level", fighter.Level == 1);
    world.Spells.GiveExperience(fighter, 300);
    Check("enough experience gives a level and a point", fighter is { Level: 2, Points: 1 } && annie.MaxHealth > 0, $"level {fighter.Level}, {fighter.Experience} experience");
    world.Spells.RaiseTo(annie, 18);
    for (var i = 0; i < 4; i++) for (var j = 0; j < 5; j++) world.Spells.Upgrade(annie, i);
    RunUntil(world, 6);
    Check("levels raise the health one has, too", annie.Health == annie.MaxHealth, $"{annie.Health:0} of {annie.MaxHealth:0}");
    ryze.Position = annie.Position + new Vector2(300, 0);
    world.Spells.RaiseTo(ryze, 18);
    var stunnedAt = 0f;
    var casts = 0;
    while (world.Time < 60 && stunnedAt == 0)
    {
        ryze.Health = ryze.MaxHealth;
        if (fighter.Slots[2].ReadyAt <= world.Time) { world.Spells.Request(annie, 2, annie.Position, annie.Position, annie.Id); casts++; }
        else if (fighter.Slots[0].ReadyAt <= world.Time) { world.Spells.Request(annie, 0, ryze.Position, ryze.Position, ryze.Id); casts++; }
        var wait = world.Time + 1;
        RunUntil(world, wait, () => world.Spells.Of(ryze).Buffs.Exists(b => b.Type == "BUFF_Stun"));
        if (world.Spells.Of(ryze).Buffs.Find(b => b.Type == "BUFF_Stun") is { } stun) stunnedAt = stun.EndsAt - world.Time;
    }
    Check("Annie stuns after five spells", stunnedAt is > 1.6f and < 1.8f && !world.Spells.MayMove(ryze), $"{stunnedAt:0.00} s, after {casts} casts");
    Check("level 18 gives 18 points: 5, 5, 5 and 3", fighter.Slots.Where(s => s.Key < 4).Select(s => s.Value.Level).SequenceEqual([5, 5, 5, 3]) && fighter.Points == 0);
}

internal sealed class Recorder : IWorldEvents
{
    /// <summary>The delay of every player, in seconds.</summary>
    public float Delay { get; set; }
    float IWorldEvents.DelayOf(Unit champion) => Delay;
    public Func<float> Clock = () => 0;
    public readonly List<(float At, Unit Unit)> Minions = [];
    public readonly List<(Unit By, Unit Target)> Attacks = [];
    public readonly List<(Unit Unit, Unit Killer)> Deaths = [];
    public readonly List<(uint Id, bool Standing, float Seconds)> Inhibitors = [];
    public readonly List<(Unit Source, Unit Target, float Damage)> Hits = [];
    public readonly List<string> Said = [];
    public Team? Winner;
    public void MinionSpawned(Unit minion) { if (minion.Kind == UnitKind.Minion) Minions.Add((Clock(), minion)); }
    public void Seen(Unit unit, Team viewer) { }
    public void Lost(Unit unit, Team viewer) { }
    public readonly List<Unit> Moves = [];
    /// <summary>
    /// Throws whose arc rises above 1000 in the client (obj_AI_Base::HandleParabolicMovement, 0x66ea30: 150 times the gravity, from the place told to the last point of the way).
    /// A missile that follows somebody up there fails a check of the client, which wrote it in red in the chat of all.
    /// </summary>
    public List<string> TooHigh { get; } = [];
    public void Moved(Unit unit)
    {
        Moves.Add(unit);
        if (unit.ThrowSpeed <= 0 || unit.Path.Count == 0) return;
        var (seconds, length) = (Vector2.Distance(unit.Position, unit.Path[^1]) / unit.ThrowSpeed, Vector2.Distance(unit.Position, unit.Path[^1]));
        if (150 * unit.ThrowGravity * seconds * seconds / 8 is > 1000 and var height) TooHigh.Add($"{unit.Character} {height:0} high, {length:0} far at {unit.ThrowSpeed:0}, {unit.Path.Count} points");
    }
    public void Placed(Unit unit) => Moves.Add(unit);
    /// <summary>Attacks on a champion by a unit that its team does not see at that moment: the client is not told of them.</summary>
    public int FromNowhere { get; private set; }
    public void Attacked(Unit unit, Unit target)
    {
        Attacks.Add((unit, target));
        if (target.Kind == UnitKind.Hero && !unit.IsSeenBy(target.Team)) FromNowhere++;
    }
    public readonly List<Unit> Dropped = [];
    public void BlowDropped(Unit unit) => Dropped.Add(unit);
    public readonly List<(Unit Source, Unit Target, bool IsAttack)> Blows = [];
    public void Damaged(Unit source, Unit target, float damage, HitResult result, bool isAttack) { Hits.Add((source, target, damage)); Blows.Add((source, target, isAttack)); }
    public void Died(Unit unit, Unit killer, float seconds) => Deaths.Add((unit, killer));
    public void Revived(Unit unit) { }
    public void Summoned(Unit unit) => Said.Add($"summons {unit.Character}");
    /// <summary>The words that rose above units (packet 30).</summary>
    public List<string> Words { get; } = [];
    /// <summary>How many targets the last list of a chain names (PKT_S2C_ChainMissileSync).</summary>
    public int Route { get; private set; }
    /// <summary>Every packet, for a check that looks into them.</summary>
    public Action<Unit, Packet>? Told;
    public void Tell(Unit about, Packet packet)
    {
        Told?.Invoke(about, packet);
        var bytes = packet.ToArray();
        if (bytes[0] == (byte)PacketId.MessageToClient) Words.Add(System.Text.Encoding.UTF8.GetString(bytes[22..^1]));
        if (bytes[0] == (byte)PacketId.ChainTargets) Route = bytes[8];
    }
    public Action<Team, Packet>? ToldTeam;
    public void TellTeam(Team team, Packet packet) => ToldTeam?.Invoke(team, packet);
    public void TellOwner(Unit champion, Packet packet) { }
    public void InhibitorChanged(Unit inhibitor, bool standing, float seconds) => Inhibitors.Add((inhibitor.Id, standing, seconds));
    public void GameEnded(Team winner) => Winner = winner;
}
