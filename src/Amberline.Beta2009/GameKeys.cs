using System.Text;
using System.Text.Json;

namespace Amberline.Beta2009;

/// <summary>
/// The keys of the game. The client reads DATA\CFG\Input.ini before DATA\CFG\defaults\Input.ini, line by line, but nothing ever writes the first
/// one: it is where a player's choices go, and the file of the game stays as it came. The choices themselves are kept with the Windows account, so
/// that every copy of the beta on the computer has them, and they outlive an update or a new installation.
/// A key is a place on the keyboard, the scan code that DirectInput uses: [q] is the key marked A on a French one.
/// </summary>
internal static class GameKeys
{
    /// <summary>An action of the game. In Lines, ? is the key; the first line is the action itself and the others follow it.</summary>
    internal sealed record Item(string Id, string Group, string Name, int Key, params string[] Lines);

    public const string Argument = "--keys";
    private const string OurSection = "[Beta2009]", KeptSuffix = ".origine";
    private const int KeyA = 0x1E, KeyS = 0x1F, KeyD = 0x20, KeyF = 0x21, KeyM = 0x32, RightOfL = 0x27;

    /// <summary>With the keys of 2009.</summary>
    public static readonly Item[] All =
    [
        new("Spell1", "Spells", "Spell 1", 0x10, "evtCastSpell1=?", "evtLevelSpell1=[Alt]?"),
        new("Spell2", "Spells", "Spell 2", 0x11, "evtCastSpell2=?", "evtLevelSpell2=[Alt]?"),
        new("Spell3", "Spells", "Spell 3", 0x12, "evtCastSpell3=?", "evtLevelSpell3=[Alt]?"),
        new("Spell4", "Spells", "Spell 4", 0x13, "evtCastSpell4=?", "evtLevelSpell4=[Alt]?"),
        new("Summoner1", "Summoner spells", "Summoner spell 1", KeyA, "evtCastAvatarSpell1=?"),
        new("Summoner2", "Summoner spells", "Summoner spell 2", KeyS, "evtCastAvatarSpell2=?"),
        new("AttackMove", "Orders", "Attack move", 0x2D, "evtPlayerAttackMove=?"),
        new("Hold", "Orders", "Stop and hold position", 0x23, "evtPlayerHoldPosition=?", "evtDisplayHudText=?"),
        new("Ping", "Orders", "Ping", 0x22, "evntPlayerPingCursor=?"),
        new("ChampionsOnly", "Orders", "Target champions only", 0x29, "evtChampionOnly=?"),
        new("Item1", "Items", "Item 1", 0x02, "evtUseItem1=?"),
        new("Item2", "Items", "Item 2", 0x03, "evtUseItem2=?"),
        new("Item3", "Items", "Item 3", 0x04, "evtUseItem3=?"),
        new("Item4", "Items", "Item 4", 0x05, "evtUseItem4=?"),
        new("Item5", "Items", "Item 5", 0x06, "evtUseItem5=?"),
        new("Item6", "Items", "Item 6", 0x07, "evtUseItem6=?"),
        new("Recall", "Items", "Recall", 0x30, "evtUseItem7=[7],?"),
        new("Names", "Display", "Summoner names", 0x2F, "evtShowSummonerNames=?"),
        new("MinionBars", "Display", "Minion health bars", 0x26, "evtToggleMinionHealthBars=?", "evtShowHealthBars=[Shift]?"),
        new("HoldScore", "Windows", "Scores, while held", 0x0F, "HUDEvents/evtHoldShowScoreBoard=?"),
        new("Score", "Windows", "Scores", 0x18, "evtShowScoreBoard=?"),
        new("Shop", "Windows", "Shop", 0x19, "evtOpenShop=?"),
        new("Character", "Windows", "Champion details", 0x2E, "evtShowCharacterMenu=?"),
        new("Map", "Windows", "Large map", KeyM, "HUDEvents/evtToggleMap=?"),
        new("CameraLock", "Camera", "Lock or unlock", 0x15, "evtCameraLockToggle=?"),
        new("CameraSnap", "Camera", "Back to my champion", 0x39, "evtCameraSnap=?"),
        new("Up", "Camera", "Move up", 0xC8, "evtScrollUp=?"),
        new("Down", "Camera", "Move down", 0xD0, "evtScrollDown=?"),
        new("Left", "Camera", "Move left", 0xCB, "evtScrollLeft=?"),
        new("Right", "Camera", "Move right", 0xCD, "evtScrollRight=?"),
    ];

    /// <summary>The keys that later versions of the game gave to summoner spells. The beta has nothing on them but a cheat of its developers with Alt, which is off.</summary>
    public static readonly IReadOnlyDictionary<string, int> DAndF = new Dictionary<string, int> { ["Summoner1"] = KeyD, ["Summoner2"] = KeyF };

    /// <summary>The same on a French keyboard, where the key marked M is to the right of L.</summary>
    public static readonly IReadOnlyDictionary<string, int> DAndFAzerty = new Dictionary<string, int>(DAndF) { ["Map"] = RightOfL };

    /// <summary>Other keys the game uses, which cannot be changed here.</summary>
    public static readonly IReadOnlyDictionary<int, string> Taken = new Dictionary<int, string> { [0x01] = "the game's menu", [0x08] = "Recall", [0x1C] = "the chat", [0x9C] = "the chat", [0x58] = "screenshots" };

    /// <summary>The names that the client knows. Without the comma, which separates keys and did not work when tried in the game, and the key beside the left Shift, not tried.</summary>
    private static readonly Dictionary<int, string> Names = MakeNames();

    private static Dictionary<int, string> MakeNames()
    {
        var names = new Dictionary<int, string>
        {
            [0x0E] = "Back", [0x0F] = "Tab", [0x2B] = "Backslash", [0x37] = "*", [0x39] = "Space", [0x3A] = "CapsLock", [0x57] = "F11", [0xB5] = "Num/",
            [0xC7] = "Home", [0xC8] = "Up Arrow", [0xC9] = "PgUp", [0xCB] = "Left Arrow", [0xCD] = "Right Arrow", [0xCF] = "End", [0xD0] = "Down Arrow", [0xD1] = "PgDn", [0xD2] = "Ins", [0xD3] = "Del",
        };
        void Row(int first, params string[] row) { for (var i = 0; i < row.Length; i++) names[first + i] = row[i]; }
        Row(0x02, "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=");
        Row(0x10, "q", "w", "e", "r", "t", "y", "u", "i", "o", "p", "[", "]");
        Row(0x1E, "a", "s", "d", "f", "g", "h", "j", "k", "l", ";", "'", "`");
        Row(0x2C, "z", "x", "c", "v", "b", "n", "m");
        Row(0x34, ".", "/");
        Row(0x3B, "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10");
        Row(0x47, "Num7", "Num8", "Num9", "Num-", "Num4", "Num5", "Num6", "Num+", "Num1", "Num2", "Num3", "Num0", "Num.");
        return names;
    }

    public static bool CanBeUsed(int key) => Names.ContainsKey(key) && !Taken.ContainsKey(key);

    /// <summary>What is written on a key whose place alone does not tell a letter, as the window shows it.</summary>
    public static string NameOf(int key) => Names.GetValueOrDefault(key, "?") switch { "Back" => "Backspace", "CapsLock" => "Caps Lock", "PgUp" => "Page Up", "PgDn" => "Page Down", "Ins" => "Insert", "Del" => "Delete", "Backslash" => "\\", var name => name.Length == 1 ? name.ToUpperInvariant() : name };

    /// <summary>All the keys: those of 2009 with these changes.</summary>
    public static Dictionary<string, int> With(IReadOnlyDictionary<string, int> changes) => All.ToDictionary(i => i.Id, i => changes.TryGetValue(i.Id, out var key) && CanBeUsed(key) ? key : i.Key);

    /// <summary>What else a key does, for each action that shares its key.</summary>
    public static Dictionary<string, string> UsedTwice(IReadOnlyDictionary<string, int> keys) => All
        .Select(i => (i.Id, Other: All.FirstOrDefault(o => o != i && keys[o.Id] == keys[i.Id])?.Name)).Where(i => i.Other is not null).ToDictionary(i => i.Id, i => i.Other!);

    public static string DefaultStore => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Beta 2009", "keys.json");

    /// <summary>What the player changed, or null when they never did.</summary>
    public static Dictionary<string, int>? Read(string store)
    {
        if (!File.Exists(store)) return null;
        try { return JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllBytes(store)); }
        catch (JsonException error) { Log.Write("keys", $"{store} cannot be read, the keys of 2009 are used: {error.Message}"); return null; }
    }

    /// <summary>Keeps only what differs from 2009, and nothing at all when nothing does.</summary>
    public static void Write(string store, IReadOnlyDictionary<string, int> keys)
    {
        var changes = All.Where(i => keys[i.Id] != i.Key).ToDictionary(i => i.Id, i => keys[i.Id]);
        if (changes.Count == 0) { if (File.Exists(store)) File.Delete(store); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(store)!);
        Replace(store, JsonSerializer.SerializeToUtf8Bytes(changes));
    }

    /// <summary>The keys that this player chose, and the file that writes them on the icons.</summary>
    public static void Put(string client)
    {
        if (!OperatingSystem.IsWindows()) return;
        Apply(client, Read(DefaultStore), KeysWindow.NameOf);
        VSync.Set(client);
    }

    /// <summary>Puts the player's keys in a copy of the game, for the next game that starts.</summary>
    /// <param name="client">A copy made for this server, never the player's own beta.</param>
    /// <param name="shown">What a key is called on this keyboard.</param>
    public static void Apply(string client, IReadOnlyDictionary<string, int>? changes, Func<int, string> shown)
    {
        var folder = Path.Combine(client, "Game", "DATA", "CFG");
        var (file, kept) = (Path.Combine(folder, "Input.ini"), Path.Combine(folder, "Input.ini" + KeptSuffix));
        if (!Directory.Exists(folder)) return;
        var before = File.Exists(file) ? File.ReadAllText(file, Encoding.Latin1) : null;
        var isOurs = before?.Contains(OurSection, StringComparison.Ordinal) == true;
        if (changes is not { Count: > 0 })
        {
            // Back to 2009, or to what somebody had written there by hand.
            if (!isOurs) return;
            if (File.Exists(kept)) File.Move(kept, file, overwrite: true); else File.Delete(file);
            return;
        }
        var text = TextOf(With(changes), shown);
        if (text == before) return;
        if (before is not null && !isOurs) File.Copy(file, kept, overwrite: true);
        Replace(file, Encoding.Latin1.GetBytes(text));
    }

    /// <summary>Whether this copy has keys of its own, whose letters our d3d9.dll writes on the icons.</summary>
    public static bool AreIn(string client) => Path.Combine(client, "Game", "DATA", "CFG", "Input.ini") is var file && File.Exists(file) && File.ReadAllText(file, Encoding.Latin1).Contains(OurSection, StringComparison.Ordinal);

    internal static string TextOf(IReadOnlyDictionary<string, int> keys, Func<int, string> shown)
    {
        var lines = All.SelectMany(i => i.Lines.Select(l => (Section: l.Split('/') is [var section, _] ? section : "GameEvents", Line: l[(l.IndexOf('/') + 1)..].Replace("?", $"[{Names[keys[i.Id]]}]")))).ToLookup(l => l.Section, l => l.Line);
        var text = new StringBuilder("; Written by the launcher of the beta from the keys chosen in its window. Changes made here are lost.\r\n");
        foreach (var section in lines) text.Append($"\r\n[{section.Key}]\r\n").AppendJoin("\r\n", section).Append("\r\n");
        // The game shows Q, W, E, R, A and S on its icons whatever the keys are; our d3d9.dll reads these instead.
        text.Append($"\r\n{OurSection}\r\n").AppendJoin("\r\n", All.Take(6).Select(i => $"{i.Id}={Label(shown(keys[i.Id]))}")).Append("\r\n");
        return text.ToString();
    }

    /// <summary>There is room for three letters on an icon, and only for those the game can draw.</summary>
    internal static string Label(string name) => name switch
    {
        "Space" => "Spc", "Backspace" => "Bck", "Caps Lock" => "Cap", "Page Up" => "PUp", "Page Down" => "PDn", "Insert" => "Ins", "Delete" => "Del", "Home" => "Hom",
        "Up Arrow" => "Up", "Down Arrow" => "Dwn", "Left Arrow" => "Lft", "Right Arrow" => "Rgt",
        _ when name.StartsWith("Num", StringComparison.Ordinal) => "N" + name[3..],
        _ => name.Length is > 0 and <= 3 && name.All(c => c is > ' ' and <= '~' and not (',' or '"' or '\'' or ';')) ? name : "_",
    };

    private static void Replace(string path, byte[] content)
    {
        File.WriteAllBytes(path + ".part", content);
        if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
        File.Move(path + ".part", path, overwrite: true);
    }
}
