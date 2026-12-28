using System.Text;
using System.Text.RegularExpressions;

namespace Amberline.Beta2009;

/// <summary>
/// Air\lol.properties, the settings of the lobby client. The client of 2009 only understands Windows line endings: with others it takes the whole file
/// for one bad entry and looks for the old official server. An editor or a script can change them without anybody noticing.
/// </summary>
internal static partial class LobbySettings
{
    /// <summary>
    /// Whether this is a copy made for this server, recognised by its host, 127.0.0.1: the file of an untouched client names the official server and is left alone.
    /// </summary>
    public static bool IsOurs(string client) => PathOf(client) is var path && File.Exists(path) && IsOursText(File.ReadAllText(path, Encoding.Latin1));

    /// <summary>Gives the file its Windows line endings back and changes nothing else; true if it had to.</summary>
    public static bool RepairLineEndings(string client) => IsOurs(client) && Change(PathOf(client), text => text);

    /// <summary>
    /// Tells the menu where the launcher listens, and gives it a name of its own: AIR runs one program of a name at a time and keeps its files by
    /// name, and every version of the game calls it "LolClient".
    /// </summary>
    public static void Prepare(string client, Options options)
    {
        if (!IsOurs(client)) return;
        Change(PathOf(client), text => new[]
        {
            ("remoting_port", $"{options.LobbyPort}"), ("messaging_port", $"{options.LobbyPort}"), ("maestro_port", $"{options.MaestroPort}"), ("xmpp_server_url", $"{options.ChatAt}"),
        }.Aggregate(text, (t, s) => ClientSetup.Set(t, null, s.Item1, s.Item2)));
        var description = Path.Combine(client, "Air", "META-INF", "AIR", "application.xml");
        if (File.Exists(description)) Change(description, text => ProgramId().Replace(text, $"<id>LolClient2009{(options.Join is null ? "-Seul" : "")}</id>", 1), keepLineEndings: true);
    }

    private static string PathOf(string client) => Path.Combine(client, "Air", "lol.properties");

    private static bool IsOursText(string text) => text.Split('\n').Any(line => line.Trim() == "host=127.0.0.1");

    /// <summary>Latin-1 gives every byte back as it was.</summary>
    private static bool Change(string path, Func<string, string> change, bool keepLineEndings = false)
    {
        var text = File.ReadAllText(path, Encoding.Latin1);
        var changed = keepLineEndings ? change(text) : change(text.Replace("\r\n", "\n")).Replace("\n", "\r\n");
        if (changed == text) return false;
        var part = path + ".part";
        File.WriteAllText(part, changed, Encoding.Latin1);
        File.SetAttributes(path, FileAttributes.Normal); // a file that came from a disc is read-only
        File.Move(part, path, overwrite: true);
        return true;
    }

    [GeneratedRegex(@"<id>\s*LolClient[\w-]*\s*</id>")]
    private static partial Regex ProgramId();
}
