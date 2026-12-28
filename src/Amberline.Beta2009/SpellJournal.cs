namespace Amberline.Beta2009;

/// <summary>
/// "sorts.log", beside the log of the server: one line for each spell a player casts or is refused, so that a real game can be looked at again, and one
/// for each part of a script that this program does not know. It holds no chat and no address.
/// </summary>
internal static class SpellJournal
{
    private const int MaxFile = 10 * 1024 * 1024, MostOnce = 5000;
    private static readonly Lock Gate = new();
    private static readonly HashSet<string> Said = [];
    private static StreamWriter? file;
    private static string path = "";

    public static bool IsOn => file is not null;

    public static void ToFile(string to)
    {
        lock (Gate)
        {
            file?.Dispose();
            file = null;
            path = to;
            Open();
        }
    }

    public static void Write(string text)
    {
        lock (Gate)
        {
            if (file is null) return;
            try
            {
                file.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {string.Concat(text.Take(600).Select(c => char.IsControl(c) ? ' ' : c))}");
                if (file.BaseStream.Length < MaxFile) return;
                file.Dispose();
                file = null;
                File.Move(path, path + ".1", overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { file = null; Log.Write("spells", $"no spell journal: {error.Message}"); return; }
            Open();
        }
    }

    /// <summary>The first time only, until the program starts again.</summary>
    public static void Once(string text)
    {
        lock (Gate) if (file is null || Said.Count >= MostOnce || !Said.Add(text)) return;
        Write(text);
    }

    private static void Open()
    {
        try { file = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true }; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("spells", $"no spell journal: {error.Message}"); }
    }
}
