using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>
/// The six champions of the closed beta 1 that never came out. Their files come in an archive of their own, beside this program and never inside it:
/// A tool that is not in this repository makes it from the two betas. The server reads it as if it were in HeroPak_client.zip. The client does not, so a launcher puts it into
/// the player's copy: the files of the game, their texts, and the menu with their names and pictures. Without the archive nothing changes and nobody can pick them.
/// </summary>
internal static class OldChampions
{
    public const string PackName = "champions-abandonnes.zip";
    private const string Menu = "Air/LolClient.swf", MenuBefore = "Air/LolClient.txt", Texts = "textes.txt", GamePictures = "DATA/", MenuPictures = "menu/";
    private const long Largest = 100_000_000;

    public static string PackPath => Path.Combine(AppContext.BaseDirectory, PackName);

    /// <summary>Puts the archive into a copy of the game. True when something changed; a second time nothing does.</summary>
    public static bool Put(string client, string pack)
    {
        using var zip = ZipFile.OpenRead(pack);
        var changed = PutGameFiles(zip, Path.Combine(client, "Game", "HeroPak_client.zip"));
        // One file for each language of the client: ours are in English in all of them.
        foreach (var file in Directory.GetFiles(Path.Combine(client, "Game", "DATA", "Menu"), "fontconfig*.txt")) changed |= PutTexts(Read(zip.GetEntry(Texts)!), file);
        foreach (var picture in zip.Entries.Where(e => e.FullName.StartsWith(MenuPictures, StringComparison.Ordinal) && e.Length > 0))
            changed |= Write(Path.Combine(client, "Air", Path.Combine(picture.FullName[MenuPictures.Length..].Split('/'))), Read(picture));
        return changed | PutMenu(zip, Path.Combine(client, "Air", "LolClient.swf"));
    }

    /// <summary>The client only reads its files in there. A copy is changed and then takes the place of the archive, which stays whole if this is cut.</summary>
    private static bool PutGameFiles(ZipArchive pack, string archive)
    {
        var files = pack.Entries.Where(e => e.FullName.StartsWith(GamePictures, StringComparison.Ordinal)).ToDictionary(e => e.FullName.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase);
        Dictionary<string, byte[]> lists;
        using (var there = ZipFile.OpenRead(archive))
        {
            var known = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in there.Entries) known.TryAdd(entry.FullName.Replace('/', '\\'), entry.Crc32);
            lists = Lists(there, files.Keys);
            if (lists.Count == 0 && files.All(f => known.TryGetValue(f.Key, out var sum) && sum == f.Value.Crc32)) return false;
        }
        var part = archive + ".part";
        File.Copy(archive, part, overwrite: true);
        File.SetAttributes(part, FileAttributes.Normal);
        using (var zip = ZipFile.Open(part, ZipArchiveMode.Update))
        {
            // The lists, and the files of an earlier version of the archive.
            foreach (var old in zip.Entries.Where(e => e.FullName.Replace('/', '\\') is var name && (files.ContainsKey(name) || lists.ContainsKey(name))).ToArray()) old.Delete();
            foreach (var (name, content) in files.Select(f => (f.Key, Read(f.Value))).Concat(lists.Select(l => (l.Key, l.Value))))
            {
                using var to = zip.CreateEntry(name).Open();
                to.Write(content);
            }
        }
        File.Move(part, archive, overwrite: true);
        return true;
    }

    /// <summary>
    /// The server names an effect, a spell or a state by a number, and the client finds the name back in the list of its folder: prt.filelist, lua.filelist...
    /// Without a line there it says "Match not found" and draws nothing. Gives the lists that lack some of these files, with them.
    /// </summary>
    private static Dictionary<string, byte[]> Lists(ZipArchive archive, IEnumerable<string> files)
    {
        var lists = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in files.GroupBy(f => (Path: f[..(f.LastIndexOf('\\') + 1)], Kind: f[(f.LastIndexOf('.') + 1)..].ToLowerInvariant() switch { "prtbin" => "prt", "troybin" => "troy", "inibin" => "ini", "luaobj" => "lua", _ => "" })))
        {
            if (folder.Key.Kind.Length == 0 || archive.Entries.FirstOrDefault(e => e.FullName.Replace('/', '\\').Equals($"{folder.Key.Path}{folder.Key.Kind}.filelist", StringComparison.OrdinalIgnoreCase)) is not { } list) continue;
            var there = Encoding.Latin1.GetString(Read(list));
            var known = there.Split('\0').ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = folder.Select(f => $"{f[folder.Key.Path.Length..f.LastIndexOf('.')]}.{folder.Key.Kind}").Where(n => !known.Contains(n)).ToArray();
            if (missing.Length > 0) lists[list.FullName.Replace('/', '\\')] = Encoding.Latin1.GetBytes(there + string.Concat(missing.Select(n => n + "\0")));
        }
        return lists;
    }

    /// <summary>One line for each text: tr "name" = "text". Those of the archive go at the end, and take the place of their earlier version.</summary>
    private static bool PutTexts(byte[] texts, string path)
    {
        static string NameOf(string line) => line.StartsWith("tr \"", StringComparison.Ordinal) ? line.Split('"')[1] : "";
        var ours = Encoding.Latin1.GetString(texts).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var names = ours.Select(NameOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bytes = File.ReadAllBytes(path);
        // American English is plain text, the others are UTF-16.
        Encoding form = bytes is [0xFF, 0xFE, ..] ? Encoding.Unicode : Encoding.Latin1;
        var there = form.GetString(bytes);
        // The files without a language in their name hold several, and the client has no use for them.
        if (there.Split("[FontConfig ").Length != 2) return false;
        var others = there.Split("\r\n").Where(l => !names.Contains(NameOf(l))).ToList();
        while (others.Count > 0 && others[^1].Length == 0) others.RemoveAt(others.Count - 1);
        return Write(path, form.GetBytes(string.Join("\r\n", [.. others, .. ours, "", "", "", ""])));
    }

    /// <summary>The menu keeps the names and the pictures of the champions inside its program. Only the program they were added to is replaced, and it is kept.</summary>
    private static bool PutMenu(ZipArchive pack, string path)
    {
        if (pack.GetEntry(Menu) is not { } menu) return false;
        var kept = path + ".origine";
        var before = File.ReadAllBytes(File.Exists(kept) ? kept : path);
        if (Convert.ToHexString(SHA256.HashData(before)) is var sum && !sum.Equals(Encoding.ASCII.GetString(Read(pack.GetEntry(MenuBefore)!)), StringComparison.OrdinalIgnoreCase))
        {
            Log.Write("champions", "the menu is not the one of the beta: the old champions have no name and no picture there");
            return false;
        }
        if (!File.Exists(kept)) File.WriteAllBytes(kept, before);
        return Write(path, Read(menu));
    }

    private static bool Write(string path, byte[] content)
    {
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(content)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path + ".part", content);
        if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
        File.Move(path + ".part", path, overwrite: true);
        return true;
    }

    private static byte[] Read(ZipArchiveEntry entry)
    {
        using var from = entry.Open();
        var data = new MemoryStream();
        from.CopyTo(data);
        return data.ToArray();
    }
}
