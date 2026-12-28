using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Amberline.Beta2009;

/// <summary>The archive of the unreleased champions: how it goes into a copy of the game, and from the server to its launchers. With stand-in files.</summary>
internal static class OldChampionChecks
{
    public static async Task Run()
    {
        var folder = Checks.NewFolder("beta2009-champions-");
        var client = Path.Combine(folder, "Client");
        string In(params string[] path) => Path.Combine([client, .. path]);
        void Write(string path, byte[] content) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, content); }
        static byte[] Zip(params (string Name, string Text)[] files)
        {
            var made = new MemoryStream();
            using (var zip = new ZipArchive(made, ZipArchiveMode.Create, leaveOpen: true))
                foreach (var (name, text) in files) { using var to = zip.CreateEntry(name).Open(); to.Write(Encoding.Latin1.GetBytes(text)); }
            return made.ToArray();
        }
        static string[] Inside(string path)
        {
            using var zip = ZipFile.OpenRead(path);
            return [.. zip.Entries.Select(e => { using var reader = new StreamReader(e.Open()); return $"{e.FullName}={reader.ReadToEnd()}"; }).Order(StringComparer.Ordinal)];
        }
        const string english = "[FontConfig \"English\"]\r\ntr \"game_character_displayname_Annie\" = \"Annie\"\r\ntr \"game_character_displayname_Averdrian\" = \"Heimerdinger\"\r\n\r\n";
        var menu = "the menu of the beta";
        Write(In("Game", "HeroPak_client.zip"), Zip(("DATA\\Characters\\Annie\\Annie.inibin", "annie"), ("DATA\\Characters\\Averdrian\\Averdrian.skl", "bones"), ("DATA\\Particles\\prt.filelist", "Cursor_Cast.prt\0")));
        Write(In("Game", "DATA", "Menu", "fontconfig_en_US.txt"), Encoding.Latin1.GetBytes(english));
        Write(In("Game", "DATA", "Menu", "fontconfig_en_GB.txt"), [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(english)]);
        Write(In("Game", "DATA", "Menu", "fontconfig.txt"), Encoding.Latin1.GetBytes(english + english));
        Write(In("Air", "LolClient.swf"), Encoding.Latin1.GetBytes(menu));
        byte[] Pack(string skin, string name) => Zip(("DATA/Characters/Averdrian/Averdrian.inibin", skin), ("DATA/Particles/Lockdown_cas.prtbin", "rays"), ("textes.txt", $"tr \"game_character_displayname_Averdrian\" = \"{name}\"\r\n"),
            ("menu/assets/images/champions/Averdrian.png", "picture"), ("Air/LolClient.swf", "the menu with " + name), ("Air/LolClient.txt", Convert.ToHexString(SHA256.HashData(Encoding.Latin1.GetBytes(menu))).ToLowerInvariant()));
        var pack = Path.Combine(folder, "pack.zip");

        File.WriteAllBytes(pack, Pack("one", "Averdrian"));
        Checks.That("the unreleased champions go into the game", OldChampions.Put(client, pack)
            && Inside(In("Game", "HeroPak_client.zip")).SequenceEqual(["DATA\\Characters\\Annie\\Annie.inibin=annie", "DATA\\Characters\\Averdrian\\Averdrian.inibin=one", "DATA\\Characters\\Averdrian\\Averdrian.skl=bones",
                "DATA\\Particles\\Lockdown_cas.prtbin=rays", "DATA\\Particles\\prt.filelist=Cursor_Cast.prt\0Lockdown_cas.prt\0"])); // out of the list the client does not know them
        var wanted = "[FontConfig \"English\"]\r\ntr \"game_character_displayname_Annie\" = \"Annie\"\r\ntr \"game_character_displayname_Averdrian\" = \"Averdrian\"\r\n\r\n\r\n\r\n";
        Checks.That("with their names, in the form of each language's file", File.ReadAllText(In("Game", "DATA", "Menu", "fontconfig_en_US.txt"), Encoding.Latin1) == wanted
            && File.ReadAllText(In("Game", "DATA", "Menu", "fontconfig_en_GB.txt"), Encoding.Unicode) == wanted && File.ReadAllBytes(In("Game", "DATA", "Menu", "fontconfig_en_GB.txt"))[0] == 0xFF && File.ReadAllText(In("Game", "DATA", "Menu", "fontconfig.txt")) == english + english);
        Checks.That("and with the menu, whose first form is kept", File.ReadAllText(In("Air", "LolClient.swf")) == "the menu with Averdrian" && File.ReadAllText(In("Air", "LolClient.swf.origine")) == menu && File.Exists(In("Air", "assets", "images", "champions", "Averdrian.png")));
        Checks.That("a second time changes nothing", !OldChampions.Put(client, pack));
        File.WriteAllBytes(pack, Pack("two", "Averdian"));
        Checks.That("a new archive takes the place of the old one", OldChampions.Put(client, pack) && Inside(In("Game", "HeroPak_client.zip")).Contains("DATA\\Characters\\Averdrian\\Averdrian.inibin=two") && Inside(In("Game", "HeroPak_client.zip")).Length == 5
            && File.ReadAllText(In("Game", "DATA", "Menu", "fontconfig_en_US.txt")).Contains("Averdian", StringComparison.Ordinal) && File.ReadAllText(In("Air", "LolClient.swf")) == "the menu with Averdian" && File.ReadAllText(In("Air", "LolClient.swf.origine")) == menu);
        File.Delete(In("Air", "LolClient.swf.origine"));
        Checks.That("a menu that is not the one of the beta is left alone", !OldChampions.Put(client, pack) && File.ReadAllText(In("Air", "LolClient.swf")) == "the menu with Averdian");
    }
}
