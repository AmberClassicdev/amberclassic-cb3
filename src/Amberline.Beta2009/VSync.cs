using System.Text;

namespace Amberline.Beta2009;

/// <summary>
/// The game of 2009 never waits for the screen and has no option for it. A small d3d9.dll of ours beside it asks Windows' own to wait
/// (src/Amberline.Beta2009.VSync), unless game.cfg says VSync=0 under [General]. The same file puts right what is typed on a keyboard that is not American,
/// and makes the effects of the spells move with every picture instead of 30 times a second (unless game.cfg says SmoothEffects=0), so it stays there
/// without VSync too. The game's program is not changed.
/// </summary>
internal static class VSync
{
    private const string Library = "d3d9.dll";

    /// <param name="client">A copy made for this server, never the player's own beta.</param>
    /// <returns>What to write in the log.</returns>
    public static string Set(string client)
    {
        var game = Path.Combine(client, "Game");
        var library = Path.Combine(game, Library);
        if (!File.Exists(Path.Combine(game, ClientSetup.GameProgram))) return "VSync left alone: the game is not here";
        if (File.Exists(library) && !IsOurs(File.ReadAllBytes(library))) return $"VSync left alone: there is another {Library} beside the game";
        var isWanted = IsWanted(Path.Combine(game, "DATA", "CFG", "game.cfg"));
        var ours = Ours();
        if (!File.Exists(library) || !ours.AsSpan().SequenceEqual(File.ReadAllBytes(library)))
        {
            File.WriteAllBytes(library + ".part", ours);
            File.Move(library + ".part", library, overwrite: true);
        }
        return isWanted ? "VSync on" : "VSync off, as game.cfg says";
    }

    /// <summary>Reads the choice, and writes it down when it is not there, so that a player finds the line to change. Nothing else in the file changes.</summary>
    private static bool IsWanted(string path)
    {
        var text = File.Exists(path) ? File.ReadAllText(path, Encoding.Latin1) : "";
        if (Choice(text) is { } choice) return choice.TrimStart('0') is [>= '1' and <= '9', ..]; // as Windows reads a number, and so our d3d9.dll
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".part", WithChoice(text), Encoding.Latin1);
        if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
        File.Move(path + ".part", path, overwrite: true);
        return true;
    }

    internal static string? Choice(string text)
    {
        var section = "";
        foreach (var line in text.Split('\n').Select(l => l.Trim()))
            if (line.StartsWith('[')) section = line;
            else if (section.Equals("[General]", StringComparison.OrdinalIgnoreCase) && line.Split('=', 2) is [var name, var value] && name.Trim().Equals("VSync", StringComparison.OrdinalIgnoreCase)) return value.Trim();
        return null;
    }

    internal static string WithChoice(string text)
    {
        const string title = "[General]", line = "VSync=1\r\n";
        var lines = text.Split('\n');
        var at = Array.FindIndex(lines, l => l.Trim().Equals(title, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return $"{title}\r\n{line}{text}";
        var end = lines.Take(at + 1).Sum(l => l.Length + 1);
        return end > text.Length ? $"{text}\r\n{line}" : text.Insert(end, line);
    }

    private static bool IsOurs(byte[] file) => file.AsSpan().IndexOf("Beta2009VSync"u8) >= 0;

    private static byte[] Ours()
    {
        using var from = typeof(VSync).Assembly.GetManifestResourceStream("vsync.dll")!;
        using var all = new MemoryStream();
        from.CopyTo(all);
        return all.ToArray();
    }
}
