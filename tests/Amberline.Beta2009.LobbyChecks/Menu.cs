using System.IO.Compression;
using System.Text;
using Amberline.Beta2009;

/// <summary>The links of the login screen.</summary>
internal static class Menu
{
    public static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("beta2009-").FullName;
        var locale = Directory.CreateDirectory(Path.Combine(folder, "menu", "Air", "assets", "locale")).FullName;
        var flash = Path.Combine(locale, "resources-en_GB.swf");
        string[] Texts(string first) => ["createAccountURL", first + "/register", "recoverPasswordURL", first + "/account", "siteURL"];
        File.WriteAllBytes(flash, MakeFlash("createAccountURL", "https://dyn.goa.com/registration_lol.php?", "recoverPasswordURL", "http://www.lol-europe.com/lostid.php", "siteURL"));
        MenuLinks.Set(Path.Combine(folder, "menu"), "https://beta.exemple.fr");
        Checks.That("the links of the login screen lead to the pages of the server", Unpacked(File.ReadAllBytes(flash)).AsSpan().SequenceEqual(Unpacked(MakeFlash(Texts("https://beta.exemple.fr")))));
        var longer = "https://un-nom-plus-long-qui-demande-deux-octets-pour-dire-sa-longueur-et-meme-un-peu-plus.exemple.fr:24090/et-encore-un-chemin/pour-depasser";
        MenuLinks.Set(Path.Combine(folder, "menu"), "https://b.fr");
        Checks.That("also after a change of address", Unpacked(File.ReadAllBytes(flash)).AsSpan().SequenceEqual(Unpacked(MakeFlash(Texts("https://b.fr")))));
        MenuLinks.Set(Path.Combine(folder, "menu"), longer);
        Checks.That("and with a long one", Encoding.ASCII.GetString(Unpacked(File.ReadAllBytes(flash))).Contains(longer + "/register", StringComparison.Ordinal));
        Directory.Delete(folder, recursive: true);
    }

    /// <summary>A Flash file with one block of ActionScript, compressed as in the beta.</summary>
    private static byte[] MakeFlash(params string[] strings)
    {
        List<byte> code = [0, 0, 0, 0, (byte)'x', 0, 16, 0, 46, 0, 2, 0xFF, 0x7F, 1, 2, 0, 0, 0, 0, 0, 0, 0xF0, 0x3F, (byte)(strings.Length + 1)];
        foreach (var text in strings) { code.Add((byte)text.Length); code.AddRange(Encoding.UTF8.GetBytes(text)); }
        code.AddRange([1, 1, 7, 7]);
        List<byte> body = [0, 0, 24, 1, 0, 0x44, 0x11, 1, 2, 3, 4, .. BitConverter.GetBytes((ushort)(82 << 6 | 63)), .. BitConverter.GetBytes(code.Count), .. code, 0x40, 0, 0, 0];
        using var file = new MemoryStream();
        file.Write([(byte)'C', (byte)'W', (byte)'S', 9, .. BitConverter.GetBytes(body.Count + 8)]);
        using (var pack = new ZLibStream(file, CompressionLevel.Fastest, leaveOpen: true)) pack.Write([.. body]);
        return file.ToArray();
    }

    private static byte[] Unpacked(byte[] flash)
    {
        using var open = new ZLibStream(new MemoryStream(flash[8..]), CompressionMode.Decompress);
        using var all = new MemoryStream();
        open.CopyTo(all);
        return all.ToArray();
    }
}
