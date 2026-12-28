using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Amberline.Beta2009;

/// <summary>
/// Cuts what a chat client sends into whole pieces: the opening of the stream, each message, the end of the stream. It keeps no more
/// than one message, and refuses what a chat client has no reason to send (document types, comments, deep nesting).
/// </summary>
internal sealed class ChatFramer
{
    public const int MaxLength = 32 * 1024;
    private const int MaxDepth = 16;
    private const string DataStart = "<![CDATA[", DataEnd = "]]>";

    private enum Place { Text, Tag, Data }

    private readonly StringBuilder _piece = new();
    private Place _place;
    private char _quote;
    private int _depth, _tagStart;

    /// <summary>One piece: the start tag of the stream, "&lt;/stream&gt;" for its end, or a whole message.</summary>
    public IEnumerable<string> Read(string text)
    {
        foreach (var c in text)
        {
            if (_place == Place.Text && c != '<')
            {
                if (_depth > 0) Keep(c); // between messages there is only white space: the client's sign of life
                continue;
            }
            if (_place == Place.Text) (_place, _tagStart, _quote) = (Place.Tag, _piece.Length, '\0');
            Keep(c);
            if (_place == Place.Data)
            {
                if (c == '>' && EndsWith(DataEnd)) _place = Place.Text;
                continue;
            }
            if (_piece.Length - _tagStart == DataStart.Length && _depth > 0 && EndsWith(DataStart)) { _place = Place.Data; continue; }
            if (_quote != '\0') { if (c == _quote) _quote = '\0'; continue; }
            if (c is '"' or '\'') { _quote = c; continue; }
            if (c != '>') continue;

            _place = Place.Text;
            var tag = _piece.ToString(_tagStart, _piece.Length - _tagStart);
            if (tag[1] == '!') throw new XmlException("not allowed in a stream");
            if (tag[1] == '?')
            {
                if (_depth > 0) throw new XmlException("not allowed in a message");
                _piece.Clear();
                continue;
            }
            if (tag[1] == '/')
            {
                if (_depth == 0) { _piece.Clear(); yield return "</stream>"; continue; }
                _depth--;
            }
            else if (_depth == 0 && tag.StartsWith("<stream:stream", StringComparison.Ordinal)) { _piece.Clear(); yield return tag; continue; }
            else if (tag[^2] != '/' && ++_depth > MaxDepth) throw new XmlException("too deep");
            if (_depth > 0) continue;
            var whole = _piece.ToString();
            _piece.Clear();
            yield return whole;
        }
    }

    private void Keep(char c)
    {
        if (_piece.Length >= MaxLength) throw new XmlException("too long");
        _piece.Append(c);
    }

    private bool EndsWith(string end)
    {
        if (_piece.Length < end.Length) return false;
        for (var i = 0; i < end.Length; i++) if (_piece[_piece.Length - end.Length + i] != end[i]) return false;
        return true;
    }

    private static readonly XmlReaderSettings Strict = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * MaxLength };

    public static XElement Parse(string message)
    {
        using var reader = XmlReader.Create(new StringReader($"<r xmlns=\"jabber:client\" xmlns:stream=\"http://etherx.jabber.org/streams\">{message}</r>"), Strict);
        return XElement.Load(reader).Elements().Single();
    }

    /// <summary>Text for an attribute or an element.</summary>
    public static string Escape(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var result = new StringBuilder(text.Length + 16);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '&') result.Append("&amp;");
            else if (c == '<') result.Append("&lt;");
            else if (c == '>') result.Append("&gt;");
            else if (c == '"') result.Append("&quot;");
            else if (c == '\'') result.Append("&apos;");
            else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) result.Append(c).Append(text[++i]);
            else if (XmlConvert.IsXmlChar(c)) result.Append(c);
        }
        return result.ToString();
    }
}
