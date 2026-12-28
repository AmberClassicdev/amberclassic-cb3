using System.Text;
using Amberline.Beta2009;

/// <summary>The keys that a player chooses, and the file the game reads them from.</summary>
internal static class KeyChecks
{
    public static void Run()
    {
        var folder = Checks.NewFolder("beta2009-keys-");
        var (store, client) = (Path.Combine(folder, "compte", "keys.json"), Path.Combine(folder, "Client"));
        var cfg = Directory.CreateDirectory(Path.Combine(client, "Game", "DATA", "CFG")).FullName;
        var file = Path.Combine(cfg, "Input.ini");
        string Shown(int key) => key switch { 0x10 => "A", 0x11 => "Z", 0x27 => "M", _ => GameKeys.NameOf(key) }; // a French keyboard
        void Apply() => GameKeys.Apply(client, GameKeys.Read(store), Shown);
        bool Has(string line) => File.ReadAllText(file, Encoding.Latin1).Contains($"\r\n{line}\r\n", StringComparison.Ordinal);

        Checks.That("the ready layouts use no key twice", new[] { new Dictionary<string, int>(), GameKeys.DAndF, GameKeys.DAndFAzerty }.All(l => GameKeys.UsedTwice(GameKeys.With(l)).Count == 0));
        Checks.That("every key of 2009 can be chosen again", GameKeys.All.All(i => GameKeys.CanBeUsed(i.Key)));
        Checks.That("not Enter, Esc, 7, F12, a comma or Shift", new[] { 0x1C, 0x01, 0x08, 0x58, 0x33, 0x2A }.All(k => !GameKeys.CanBeUsed(k)));

        Apply();
        Checks.That("who changed nothing keeps the game as it was", GameKeys.Read(store) is null && !File.Exists(file));
        GameKeys.Write(store, GameKeys.With(GameKeys.DAndFAzerty));
        Apply();
        Checks.That("D and F cast the summoner spells", Has("evtCastAvatarSpell1=[d]") && Has("evtCastAvatarSpell2=[f]") && Has("evtToggleMap=[;]") && Has("evtLevelSpell1=[Alt][q]") && Has("evtUseItem7=[7],[b]"));
        Checks.That("the large map is in the section where the game looks for it", File.ReadAllText(file).Split("[HUDEvents]") is [var game, var hud] && hud.Contains("evtToggleMap", StringComparison.Ordinal) && !game.Contains("evtToggleMap", StringComparison.Ordinal));
        Checks.That("the icons get what is written on the keys", Has("Spell1=A") && Has("Spell2=Z") && Has("Summoner1=D") && Has("Summoner2=F"));
        Checks.That("no key of the developers comes back", !File.ReadAllText(file).Contains("Cheat", StringComparison.Ordinal) && !File.ReadAllText(file).Contains("evtShowTools", StringComparison.Ordinal));

        var keys = GameKeys.With(GameKeys.Read(store)!);
        keys["AttackMove"] = 0x10;
        var twice = GameKeys.UsedTwice(keys);
        Checks.That("a key used twice is noticed on both sides", twice.Count == 2 && twice["Spell1"] == "Attack move" && twice["AttackMove"] == "Spell 1");
        Checks.That("names of keys fit the icons", GameKeys.Label("Space") == "Spc" && GameKeys.Label("Num+") == "N+" && GameKeys.Label("F5") == "F5" && GameKeys.Label("É") == "_" && GameKeys.Label(";") == "_");

        // The file that writes them on the icons is the one of VSync.
        File.WriteAllText(Path.Combine(client, "Game", ClientSetup.GameProgram), "");
        File.WriteAllText(Path.Combine(cfg, "game.cfg"), "[General]\r\nVSync=0\r\n");
        VSync.Set(client);
        Checks.That("it is there without VSync too, for the letters", File.Exists(Path.Combine(client, "Game", "d3d9.dll")));

        GameKeys.Write(store, GameKeys.With(new Dictionary<string, int>()));
        Apply();
        VSync.Set(client);
        Checks.That("the keys of 2009 leave nothing behind", !File.Exists(store) && !File.Exists(file));

        const string byHand = "[GameEvents]\r\nevtOpenShop=[k]\r\n";
        File.WriteAllText(file, byHand);
        Apply();
        Checks.That("a file made by hand is left alone", File.ReadAllText(file) == byHand);
        GameKeys.Write(store, GameKeys.With(GameKeys.DAndF));
        Apply(); Apply();
        Checks.That("until keys are chosen in the window", Has("evtOpenShop=[p]"));
        File.Delete(store);
        Apply();
        Checks.That("and comes back after them", File.ReadAllText(file) == byHand);

        File.WriteAllText(store, """{"Summoner1":28,"Spell1":9999,"Inconnu":3}""");
        Checks.That("a key that cannot be used, or an unknown action, changes nothing", GameKeys.With(GameKeys.Read(store)!).All(k => GameKeys.All.Single(i => i.Id == k.Key).Key == k.Value));
        File.WriteAllText(store, "pas du json");
        Checks.That("a spoilt file is the keys of 2009", GameKeys.Read(store) is null);
    }
}
