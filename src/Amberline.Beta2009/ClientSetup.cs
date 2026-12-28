using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Amberline.Beta2009;

/// <summary>
/// Makes the copy of the beta that plays on this server, out of the player's own one, which is only read. The changes are the settings of the
/// menu and of the game, the developer keys, and a DirectX library that comes with the beta.
/// </summary>
internal static partial class ClientSetup
{
    internal const string GameProgram = "RiotLOL_Client_AB.exe";
    private const string Library = "d3dx9_39.dll", LibraryCab = "Aug2008_d3dx9_39_x86.cab", MenuProgram = "LolClient.swf";

    private static readonly (string, string)[] Menu = [("host", "127.0.0.1"), ("channel_protocol", "rtmp"), ("messaging_channel", "my-rtmp"), ("xmpp_server_url", "127.0.0.1"), ("xmpp_use_ssl", "false"), ("startChat", "true"), ("saveUsername", "true")];

    /// <summary>
    /// The whole screen (Screen says at which size), as the client does by itself on a first start, or a window when the screen is not known. The other qualities are those the client
    /// sets for a medium computer (OptionsManager::ApplyAutoPerformanceSettings); left to itself it takes the highest on any computer of today.
    /// Only for a new copy: afterwards the options of the game write here.
    /// </summary>
    internal static (string, string, string)[] Game((int Width, int Height)? screen) =>
    [
        ("General", "Windowed", screen is null ? "1" : "0"), ("General", "UserSetResolution", "1"), ("General", "Width", $"{screen?.Width ?? 1024}"), ("General", "Height", $"{screen?.Height ?? 768}"), ("General", "Colors", "32"),
        ("Sound", "DefaultMusicVolume", "200.0000"), ("Performance", "AutoPerformanceSettings", "0"), ("Performance", "CharacterQuality", "2"), ("Performance", "EnvironmentQuality", "2"),
        ("Performance", "ShadowsEnabled", "1"), ("Performance", "Full3DModeEnabled", "0"), ("Performance", "GammaEnabled", "1"), ("Performance", "EffectsQuality", HighEffects), ("General", EffectsAreRaised, "1"),
    ];

    /// <summary>
    /// The effects of the spells have their own clock (ParticleSystem::Manager::SetQuality): 15 pictures a second in low quality, 20 in medium, with half
    /// of the detail, 30 in high. In medium they are jerky beside the rest of the game. High is also what the client chooses for a computer of today.
    /// </summary>
    private const string HighEffects = "3", EffectsAreRaised = "EffectsRaised";

    /// <summary>For the copies made in medium quality: raises the effects once. Who lowers them afterwards in the options keeps that.</summary>
    /// <param name="client">A copy made for this server, never the player's own beta.</param>
    public static bool RaiseEffects(string client)
    {
        var path = Path.Combine(client, "Game", "DATA", "CFG", "game.cfg");
        if (!File.Exists(path)) return false;
        var text = File.ReadAllText(path, Encoding.Latin1);
        if (Get(text, "General", EffectsAreRaised) is not null) return false;
        var isLower = !int.TryParse(Get(text, "Performance", "EffectsQuality"), out var quality) || quality < 3;
        File.SetAttributes(path, FileAttributes.Normal);
        Change(path, t => Set(isLower ? Set(t, "Performance", "EffectsQuality", HighEffects) : t, "General", EffectsAreRaised, "1"));
        return isLower;
    }

    /// <summary>
    /// The announcer. The client looks for its recordings under the language of game.cfg (LoL_Audio_[language].fev), and the beta of Europe says en_GB there
    /// although it only has the bank en_US: every announcement was silent. The champions' own lines are always asked for in en_US.
    /// </summary>
    /// <param name="client">A copy made for this server, never the player's own beta.</param>
    public static bool GiveTheAnnouncerItsVoice(string client)
    {
        const string section = "General", name = "LanguageLocaleRegion", shipped = "en_US";
        var path = Path.Combine(client, "Game", "DATA", "CFG", "game.cfg");
        string Bank(string language) => Path.Combine(client, "Game", "DATA", "Sounds", "FMOD", $"LoL_Audio_{language}.fev");
        if (!File.Exists(path) || !File.Exists(Bank(shipped))) return false;
        if (Get(File.ReadAllText(path, Encoding.Latin1), section, name) is not { Length: > 0 } language || File.Exists(Bank(language))) return false;
        File.SetAttributes(path, FileAttributes.Normal);
        Change(path, t => Set(t, section, name, shipped));
        return true;
    }

    private static string? Get(string text, string section, string name)
    {
        var current = "";
        foreach (var line in text.Split('\n').Select(l => l.Trim()))
            if (line.StartsWith('[')) current = line;
            else if (current.Equals($"[{section}]", StringComparison.OrdinalIgnoreCase) && line.Split('=', 2) is [var key, var value] && key.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) return value.Trim();
        return null;
    }

    // The same keys as deploiement/client/touches.py turns off.
    private static readonly HashSet<string> DeveloperKeys = [.. "evtShowTools evtHideTools evtShowCameraSliders evtInsertLight evtDeleteLight evtBakeLights evtDrawNavGrid evtShowSimClockStatus evtToggleProfiler evtDrawHud evtAIDrawDebug evtFPSForward evtFPSBackwoods evtFPSStrafeLeft evtFPSStrafeRight evtFPSPitchUp evtFPSPitchDown evtFPSYawLeft evtFPSYawRight evtFPSToggleXZConstrainedMovement evtKeyboardEntryBegin evtToggleTROYFiles evtReloadScripts".Split(' '),
        .. Enumerable.Range(0, 10).Select(i => $"evtDebugEvent{i}")];

    /// <summary>Asks where the beta is until the copy is made. False when the player gives up.</summary>
    public static bool Ask(string root)
    {
        Console.WriteLine("First start: your own copy of the 0.9.22.14 beta is needed, the folder that holds \"Air\" and \"Game\".");
        Console.WriteLine("It is only read. A separate copy, of about 600 MB, is made beside this program.");
        while (true)
        {
            Console.WriteLine();
            Console.Write("Drag the beta's folder into this window, then press Enter (nothing: quit): ");
            if (Console.ReadLine()?.Trim().Trim('"') is not { Length: > 0 } typed) return false;
            try
            {
                if (Find(typed) is not { } beta) { Console.WriteLine($"The 0.9.22.14 beta is not in {typed}."); continue; }
                Console.WriteLine($"Copying {beta}...");
                foreach (var warning in Make(beta, Path.Combine(root, "Client"))) Console.WriteLine(warning);
                Console.WriteLine("Ready.");
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { Console.WriteLine($"The copy failed: {error.Message}"); }
        }
    }

    /// <summary>The folder with Air and Game: the one given, or one just inside or around it.</summary>
    public static string? Find(string given)
    {
        given = Path.GetFullPath(given);
        if (!Directory.Exists(given)) return null;
        IEnumerable<string?> places = [given, Path.GetDirectoryName(given), .. Directory.EnumerateDirectories(given), .. Directory.EnumerateDirectories(given).SelectMany(Inside)];
        return places.FirstOrDefault(p => p is not null && File.Exists(Path.Combine(p, "Air", MenuProgram)) && File.Exists(Path.Combine(p, "Game", GameProgram)));

        static IEnumerable<string> Inside(string folder) { try { return Directory.GetDirectories(folder); } catch (UnauthorizedAccessException) { return []; } }
    }

    /// <summary>Makes the copy, whole or not at all. Returns what the player should know.</summary>
    public static List<string> Make(string beta, string client)
    {
        List<string> warnings = [];
        if (Path.GetFullPath(client + Path.DirectorySeparatorChar).StartsWith(Path.GetFullPath(beta + Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) throw new IOException("this program is inside the beta's folder: move it somewhere else");
        var part = client + ".part";
        if (Directory.Exists(part)) Directory.Delete(part, recursive: true);
        foreach (var name in new[] { "Air", "Game" }) Copy(Path.Combine(beta, name), Path.Combine(part, name));

        Change(Path.Combine(part, "Air", "lol.properties"), text => Menu.Aggregate(text, (t, s) => Set(t, null, s.Item1, s.Item2)));
        Change(Path.Combine(part, "Game", "DATA", "CFG", "game.cfg"), text => Game(Screen.SizeForTheGame()).Aggregate(text, (t, s) => Set(t, s.Item1, s.Item2, s.Item3)));
        Change(Path.Combine(part, "Game", "DATA", "CFG", "defaults", "Input.ini"), WithoutDeveloperKeys);

        var library = Path.Combine(part, "Game", Library);
        if (!File.Exists(library) && !Extract(Path.Combine(beta, "directx_mar2009_redist", LibraryCab), library) && !File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), Library)))
            warnings.Add($"{Library} (DirectX 9) is missing. If the game does not open, install \"DirectX End-User Runtimes (June 2010)\" from Microsoft's website.");
        Directory.Move(part, client);
        return warnings;
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var folder in Directory.EnumerateDirectories(from)) Copy(folder, Path.Combine(to, Path.GetFileName(folder)));
        foreach (var file in Directory.EnumerateFiles(from))
        {
            var copy = Path.Combine(to, Path.GetFileName(file));
            File.Copy(file, copy);
            File.SetAttributes(copy, FileAttributes.Normal); // a copy from a disc is read-only
        }
    }

    // Latin-1 gives every byte back as it was. The menu only understands Windows line endings.
    private static void Change(string path, Func<string, string> change)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var text = File.Exists(path) ? File.ReadAllText(path, Encoding.Latin1) : "";
        File.WriteAllText(path, change(text.Replace("\r\n", "\n", StringComparison.Ordinal)).Replace("\n", "\r\n", StringComparison.Ordinal), Encoding.Latin1);
    }

    /// <summary>Gives a setting its value in a section, or in the whole text when there are no sections. Lines end with \n.</summary>
    internal static string Set(string text, string? section, string name, string value)
    {
        var lines = text.Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        var start = 0;
        if (section is not null)
        {
            start = lines.FindIndex(l => l.Trim().Equals($"[{section}]", StringComparison.OrdinalIgnoreCase)) + 1;
            if (start == 0) { lines.Add($"[{section}]"); start = lines.Count; }
        }
        var end = section is null ? lines.Count : lines.FindIndex(start, l => l.TrimStart().StartsWith('['));
        if (end < 0) end = lines.Count;
        var at = lines.FindIndex(start, end - start, l => l.Split('=')[0].Trim().Equals(name, StringComparison.OrdinalIgnoreCase) && l.Contains('=', StringComparison.Ordinal));
        if (at >= 0) lines[at] = $"{name}={value}"; else lines.Insert(end, $"{name}={value}");
        return string.Join('\n', lines) + "\n";
    }

    /// <summary>Puts ";" in front of the keys that open the editors and the cheats; nothing else changes.</summary>
    internal static string WithoutDeveloperKeys(string text)
    {
        var section = "";
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (Section().Match(lines[i]) is { Success: true } title) section = title.Groups[1].Value;
            if (Key().Match(lines[i]) is { Success: true } key && (section == "CheatEvents" || section == "GameEvents" && DeveloperKeys.Contains(key.Groups[1].Value))) lines[i] = ";" + lines[i];
        }
        return string.Join('\n', lines);
    }

    [GeneratedRegex(@"^\s*\[(\w+)\]\s*$")]
    private static partial Regex Section();

    [GeneratedRegex(@"^\s*(ev\w+)\s*=")]
    private static partial Regex Key();

    /// <summary>Takes the library out of the DirectX files that came with the beta, with the tool of Windows for these archives.</summary>
    private static bool Extract(string cab, string to)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(cab)) return false;
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "expand.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (var argument in new[] { cab, "-F:" + Library, Path.GetDirectoryName(to)! }) start.ArgumentList.Add(argument);
            using var tool = Process.Start(start)!;
            tool.StandardOutput.ReadToEnd();
            tool.WaitForExit();
            return File.Exists(to);
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}

/// <summary>The game this player is in, kept on the disk until it is over: a launcher started again can go back to it.</summary>
internal sealed class UnfinishedGame(string path)
{
    public string? Read()
    {
        try { return File.Exists(path) && File.ReadAllText(path) is var arguments && arguments.Split(' ').Length == 4 && !arguments.Contains('"') ? arguments : null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Write(string? arguments)
    {
        try { if (arguments is null) File.Delete(path); else File.WriteAllText(path, arguments); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("maestro", $"the game is not remembered: {error.Message}"); }
    }
}
