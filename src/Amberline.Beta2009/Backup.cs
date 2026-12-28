using System.Globalization;
using System.IO.Compression;

namespace Amberline.Beta2009;

/// <summary>Copies of what cannot be made again: accounts, friends, the server's key and the settings, one archive each, in "sauvegardes".</summary>
internal static class Backup
{
    private const int Kept = 14;
    private const string AutoPrefix = "auto-";
    private static readonly string[] Folders = ["comptes", "amis"], Files = ["cle-du-serveur.pfx", "reglages.json"];

    public static string FolderOf(string folder) => Path.Combine(folder, "sauvegardes");

    /// <summary>Makes the backup of the day unless there is one, and removes the oldest of its kind. A server that starts again and again makes no more than that.</summary>
    public static void Daily(string folder)
    {
        try
        {
            Directory.CreateDirectory(FolderOf(folder));
            var mine = Directory.GetFiles(FolderOf(folder), AutoPrefix + "*.zip").Order(StringComparer.Ordinal).ToList();
            if (mine.Count > 0 && DateTime.UtcNow - File.GetLastWriteTimeUtc(mine[^1]) < TimeSpan.FromHours(23.5)) return;
            mine.Add(Make(folder, Path.Combine(FolderOf(folder), $"{AutoPrefix}{Now()}.zip")));
            foreach (var old in mine.Distinct().SkipLast(Kept)) File.Delete(old);
            Log.Write("server", $"backup made: {Path.GetFileName(mine[^1])}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("server", $"backup FAILED: {error.Message}"); }
    }

    public static string Now() => DateTime.Now.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);

    /// <summary>Writes an archive; the server may be running.</summary>
    public static string Make(string folder, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(to))!);
        using (var zip = new ZipArchive(new FileStream(to + ".part", FileMode.Create), ZipArchiveMode.Create))
        {
            foreach (var name in Files) if (File.Exists(Path.Combine(folder, name))) Add(name);
            foreach (var part in Folders.Where(f => Directory.Exists(Path.Combine(folder, f))))
                foreach (var file in Directory.EnumerateFiles(Path.Combine(folder, part))) if (Belongs(part, Path.GetFileName(file))) Add($"{part}/{Path.GetFileName(file)}");

            void Add(string name)
            {
                byte[] content;
                // An account deleted at this moment, or a file being replaced.
                try { content = ReadShared(Path.Combine(folder, name)); } catch (FileNotFoundException) { return; }
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        }
        File.Move(to + ".part", to, overwrite: true);
        return to;
    }

    /// <summary>The files of the accounts in a backup, or in a copy of their folder.</summary>
    public static List<(string Name, byte[] Content)> AccountsIn(string from)
    {
        if (Directory.Exists(from)) return [.. Directory.GetFiles(from, "*.json").Select(path => (Path.GetFileName(path), File.ReadAllBytes(path)))];
        if (!File.Exists(from)) throw new FileNotFoundException("Copie introuvable.");
        using var zip = ZipFile.OpenRead(from);
        List<(string, byte[])> files = [];
        foreach (var entry in zip.Entries.Where(e => e.FullName.Replace('\\', '/') is var name && name.StartsWith("comptes/", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal)))
        {
            using var read = entry.Open();
            var content = new MemoryStream();
            read.CopyTo(content);
            files.Add((entry.FullName.Replace('\\', '/')["comptes/".Length..], content.ToArray()));
        }
        return files.Count > 0 ? files : throw new InvalidDataException("Cette archive ne contient pas de comptes.");
    }

    private static bool Belongs(string part, string name) => name.EndsWith(".json", StringComparison.Ordinal) || part == "comptes" && name.EndsWith(".txt", StringComparison.Ordinal);

    /// <summary>Reads without stopping the server from replacing the file.</summary>
    private static byte[] ReadShared(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var content = new byte[file.Length];
        file.ReadExactly(content);
        return content;
    }

    /// <summary>
    /// Puts accounts, friends and key back as they were; the present ones go into a backup of their own first. The settings are only put
    /// back where there are none. The server must be stopped. Returns the backup of the present state.
    /// </summary>
    public static string Restore(string folder, string from)
    {
        var (fresh, before) = (Path.Combine(folder, "retour"), Path.Combine(FolderOf(folder), $"avant-retour-{Now()}.zip"));
        if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
        foreach (var part in Folders) Directory.CreateDirectory(Path.Combine(fresh, part));
        using (var zip = ZipFile.OpenRead(from))
        {
            if (!zip.Entries.Any(e => e.FullName.StartsWith("comptes/", StringComparison.Ordinal))) throw new InvalidDataException("Cette archive ne contient pas de comptes.");
            foreach (var entry in zip.Entries)
            {
                // Only the names this program writes: an archive cannot put a file anywhere else.
                var name = entry.FullName.Replace('\\', '/');
                if (Files.Contains(name) || name.Split('/') is [var part, var file] && Folders.Contains(part) && file == Path.GetFileName(file) && Belongs(part, file)) entry.ExtractToFile(Path.Combine(fresh, name));
            }
        }
        Make(folder, before);
        foreach (var part in Folders)
        {
            var (now, old) = (Path.Combine(folder, part), Path.Combine(fresh, "ancien-" + part));
            if (Directory.Exists(now)) Directory.Move(now, old);
            Directory.Move(Path.Combine(fresh, part), now);
        }
        foreach (var name in Files)
            if (File.Exists(Path.Combine(fresh, name)) && (name != "reglages.json" || !File.Exists(Path.Combine(folder, name)))) File.Move(Path.Combine(fresh, name), Path.Combine(folder, name), overwrite: true);
        Directory.Delete(fresh, recursive: true);
        return before;
    }
}
