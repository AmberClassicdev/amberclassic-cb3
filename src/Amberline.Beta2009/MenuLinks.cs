using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>
/// "Create Account", "Forgot My Password" and "Forgot My Username" on the login screen lead to sites of 2009 that are gone. Their addresses are
/// strings in the menu's language files (Flash programs), so the copy of a player gets this server's pages there. The files as they came are kept.
/// The home page also shows a page of news from there, which stays white now that it is gone: it gets an empty black one, on the player's computer.
/// </summary>
internal static class MenuLinks
{
    private const string KeptSuffix = ".origine";
    private const int CodeTag = 82, LongLength = 63;

    /// <summary>In American English, then in the four languages of the beta. The menu's files have the two of Recover in this order: the name, then the password.</summary>
    private static readonly string[] SignUp = ["http://signup.leagueoflegends.com", "https://dyn.goa.com/registration_lol.php?"],
        Recover = ["http://{0}/recover/username", "http://{0}/recover/password", "http://www.lol-europe.com/lostid.php"];

    private const string NewsPage = "home.html", News = "app:/assets/" + NewsPage, AmericanNews = "http://beta.leagueoflegends.com/airclient/landing";
    private static bool IsNews(string text) => text == AmericanNews || (text.StartsWith("http://www.lol-europe.com/airclient/", StringComparison.Ordinal) && text.EndsWith('/'));

    /// <param name="pages">Where the pages are, or null for the addresses of 2009, when no server is joined.</param>
    public static void Set(string client, string? pages)
    {
        var folder = Path.Combine(client, "Air", "assets", "locale");
        if (!Directory.Exists(folder)) return;
        var news = Path.Combine(client, "Air", "assets", NewsPage);
        if (!File.Exists(news)) File.WriteAllText(news, "<html><body bgcolor=\"#000000\"></body></html>");
        foreach (var file in Directory.GetFiles(folder, "resources-*.swf"))
        {
            var (kept, now) = (file + KeptSuffix, File.ReadAllBytes(file));
            var before = File.Exists(kept) ? File.ReadAllBytes(kept) : now;
            // A copy taken from another player can come without the kept file, and with the addresses of that player's server.
            var original = Change(before, Original(file)) ?? before;
            var changed = Change(original, text => IsNews(text) ? News : pages is null ? null : SignUp.Contains(text) ? pages + WebSite.SignUpPath : Recover.Contains(text) ? pages + WebSite.AccountPath : null) ?? original;
            if (changed.AsSpan().SequenceEqual(now)) continue;
            if (!File.Exists(kept)) File.WriteAllBytes(kept, original);
            File.SetAttributes(file, FileAttributes.Normal);
            File.WriteAllBytes(file + ".part", changed);
            File.Move(file + ".part", file, overwrite: true);
        }
    }

    /// <summary>Gives back the addresses of 2009 for those of a server. No other text of the menu is a whole address that ends like our pages.</summary>
    private static Func<string, string?> Original(string file)
    {
        var (isAmerican, recovered) = (file.EndsWith("en_US.swf", StringComparison.OrdinalIgnoreCase), 0);
        return text => text == News ? isAmerican ? AmericanNews : $"http://www.lol-europe.com/airclient/{Path.GetFileName(file)[10..12]}/"
            : !text.StartsWith("https://", StringComparison.Ordinal) || text.AsSpan().ContainsAny(' ', ',') ? null
            : text.EndsWith(WebSite.SignUpPath, StringComparison.Ordinal) ? SignUp[isAmerican ? 0 : 1]
            : text.EndsWith(WebSite.AccountPath, StringComparison.Ordinal) ? Recover[isAmerican ? Math.Min(recovered++, 1) : 2]
            : null;
    }

    /// <summary>The Flash file with other strings, or null when there is nothing to change in it.</summary>
    internal static byte[]? Change(byte[] file, Func<string, string?> other)
    {
        if (file.Length < 9 || file[1] != 'W' || file[2] != 'S' || file[0] is not ((byte)'C' or (byte)'F')) return null;
        var body = file[8..];
        if (file[0] == 'C')
        {
            using var open = new ZLibStream(new MemoryStream(body), CompressionMode.Decompress);
            using var all = new MemoryStream();
            open.CopyTo(all);
            body = all.ToArray();
        }
        var at = (5 + 4 * (body[0] >> 3) + 7) / 8 + 4; // the size of the picture, its speed and its number of frames
        using var made = new MemoryStream();
        made.Write(body, 0, at);
        var isChanged = false;
        while (at + 2 <= body.Length)
        {
            var (kind, length, start) = (BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(at)), 0, at);
            at += 2;
            if ((length = kind & LongLength) == LongLength) { length = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(at)); at += 4; }
            var tag = body.AsSpan(at, length);
            at += length;
            if (kind >> 6 != CodeTag || Strings(tag, other) is not { } code) { made.Write(body, start, at - start); continue; }
            isChanged = true;
            var head = new byte[6];
            BinaryPrimitives.WriteUInt16LittleEndian(head, CodeTag << 6 | LongLength);
            BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(2), code.Length);
            made.Write(head);
            made.Write(code);
        }
        if (!isChanged) return null;
        using var file2 = new MemoryStream();
        file2.Write([(byte)'C', (byte)'W', (byte)'S', file[3]]);
        var size = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size, (int)made.Length + 8);
        file2.Write(size);
        using (var pack = new ZLibStream(file2, CompressionLevel.Optimal, leaveOpen: true)) made.WriteTo(pack);
        return file2.ToArray();
    }

    /// <summary>The strings of a block of ActionScript: after its flags, name and version come the numbers it uses, and then its strings, each with its length.</summary>
    private static byte[]? Strings(ReadOnlySpan<byte> tag, Func<string, string?> other)
    {
        var at = 4;
        while (tag[at] != 0) at++;
        at += 1 + 4;
        for (var pool = 0; pool < 2; pool++)
            for (var left = Number(tag, ref at) - 1; left > 0; left--) Number(tag, ref at);
        if (Number(tag, ref at) is > 0 and var doubles) at += (doubles - 1) * 8;
        using var made = new MemoryStream();
        var (copied, isChanged) = (0, false);
        for (var left = Number(tag, ref at) - 1; left > 0; left--)
        {
            var start = at;
            var length = Number(tag, ref at);
            var text = Encoding.UTF8.GetString(tag.Slice(at, length));
            at += length;
            if (other(text) is not { } changed) continue;
            isChanged = true;
            made.Write(tag[copied..start]);
            var bytes = Encoding.UTF8.GetBytes(changed);
            for (var rest = bytes.Length; ; rest >>= 7)
            {
                made.WriteByte((byte)(rest > 127 ? rest & 127 | 128 : rest));
                if (rest <= 127) break;
            }
            made.Write(bytes);
            copied = at;
        }
        made.Write(tag[copied..]);
        return isChanged ? made.ToArray() : null;
    }

    private static int Number(ReadOnlySpan<byte> from, ref int at)
    {
        var number = 0;
        for (var shift = 0; shift < 35; shift += 7)
        {
            var part = from[at++];
            number |= (part & 127) << shift;
            if (part < 128) break;
        }
        return number;
    }
}
