using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Amberline.Beta2009;

/// <summary>
/// What a player downloads: this program and the address of the server. The game files are not in it, each player has a copy of the beta.
/// The files of the folder "joueur" beside the accounts go in too, such as the AIR folder, if the owner of the server puts some there.
/// </summary>
internal sealed class PlayerPack
{
    public const string WebPath = "/beta-2009-joueur.zip", FileName = "beta-2009-joueur.zip", ExtrasFolder = "joueur", Root = "Beta 2009/";
    private const int MaxAtOnce = 8, MaxAtOncePerAddress = 2;
    private readonly Throttle _downloads = new(10, TimeSpan.FromHours(1));
    private readonly Dictionary<string, int> _now = [];

    /// <summary>The archive, or null when this server has none to offer.</summary>
    public string? Path { get; private set; }
    public long Megabytes => Path is null ? 0 : (new FileInfo(Path).Length + 999_999) / 1_000_000;

    /// <summary>
    /// The program for the players, which is the one for Windows: this program itself on a Windows server, else the one in the folder "lanceur" beside it.
    /// </summary>
    public static string? Launcher(string? program, string beside) =>
        program is not null && program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? program
        : System.IO.Path.Combine(beside, "lanceur", "Beta2009Server.exe") is var given && File.Exists(given) ? given : null;

    /// <summary>Makes the archive again when something in it has changed.</summary>
    public void Build(string folder, ServerCard card, string? program, string pageAddress = "")
    {
        card = card with { Page = pageAddress.Length > 0 ? pageAddress.TrimEnd('/') : $"https://{card.Address}:{card.Port}" };
        var extras = System.IO.Path.Combine(folder, ExtrasFolder);
        Dictionary<string, string> files = [];
        if (Directory.Exists(extras))
            foreach (var file in Directory.EnumerateFiles(extras, "*", SearchOption.AllDirectories)) files[Root + System.IO.Path.GetRelativePath(extras, file).Replace('\\', '/')] = file;
        // Only the program for Windows is of use to a player.
        if (program is not null && program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) files[Root + "Serveur/Beta2009Server.exe"] = program;
        if (!files.ContainsKey(Root + "Serveur/Beta2009Server.exe")) { Log.Write("server", "no launcher to offer to the players: this program is not the one for Windows, and there is no lanceur/Beta2009Server.exe beside it"); return; }
        var texts = new Dictionary<string, byte[]>
        {
            [Root + "Serveur/serveur.json"] = JsonSerializer.SerializeToUtf8Bytes(card),
            [Root + "README.txt"] = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(ReadMe(card).ReplaceLineEndings("\r\n"))],
        };
        var state = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key} {new FileInfo(f.Value).Length} {File.GetLastWriteTimeUtc(f.Value).Ticks}")
            .Concat(texts.Select(t => t.Key + Convert.ToHexString(SHA256.HashData(t.Value))))))));
        var (archive, mark) = (System.IO.Path.Combine(folder, FileName), System.IO.Path.Combine(folder, FileName + ".etat"));
        try
        {
            if (!File.Exists(archive) || !File.Exists(mark) || File.ReadAllText(mark) != state)
            {
                using (var zip = new ZipArchive(new FileStream(archive + ".part", FileMode.Create), ZipArchiveMode.Create))
                {
                    foreach (var (name, content) in texts) { using var entry = zip.CreateEntry(name).Open(); entry.Write(content); }
                    foreach (var (name, file) in files)
                    {
                        using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using var entry = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
                        source.CopyTo(entry);
                    }
                }
                File.Move(archive + ".part", archive, overwrite: true);
                File.WriteAllText(mark, state);
            }
            Path = archive;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("server", $"the players' archive was not made: {error.Message}"); }
    }

    /// <summary>A place to download, given back when disposed; null when there are too many already.</summary>
    public IDisposable? Take(string from)
    {
        lock (_now)
        {
            if (_now.Values.Sum() >= MaxAtOnce || _now.GetValueOrDefault(from) >= MaxAtOncePerAddress || !_downloads.TryAdd(from)) return null;
            _now[from] = _now.GetValueOrDefault(from) + 1;
        }
        return new Place(() => { lock (_now) if (--_now[from] == 0) _now.Remove(from); });
    }

    private sealed class Place(Action leave) : IDisposable { public void Dispose() => leave(); }

    private static string ReadMe(ServerCard card) => $"""
        BETA 2009, SERVER {card.Address}

        1. Unpack this whole folder where you want, for example on the desktop.
        2. Start Serveur\Beta2009Server.exe. Windows may say that it does not recognise this app: "More info", then "Run anyway".
        3. The first time, it asks where your copy of the 0.9.22.14 beta is (the folder that holds "Air" and "Game").
           It makes a separate copy and changes nothing in yours.
        4. Create your account on {card.Page}{WebSite.SignUpPath}, or in the launcher's window.
        5. Press Enter in the launcher's window. The game's menu opens: type your username and password.

        The first time, the game opens in full screen, in medium quality, with the effects of the spells in high quality. All of it can be changed in the game's options.
        Serveur\Beta2009Server.exe --keys changes the keys, for example D and F for summoner spells.
        You can leave other versions of the game and their launchers open.

        Keep the launcher's window open while you play. If the game crashes or loses the server, the launcher brings you back.
        If the PC restarts, start the launcher again: it offers to go back as long as the game goes on.
        If something goes wrong, the details are in Serveur\server.log.
        """;
}
