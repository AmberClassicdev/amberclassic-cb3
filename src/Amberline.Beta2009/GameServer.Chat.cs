using System.Buffers.Binary;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>
/// The chat of the game, the pings and the gestures. A line is (NetApp::Payloads::Chat): client number, to whom, length, text with a zero at its end.
/// A client shows nothing of what it says before the server sends it back.
/// </summary>
internal sealed partial class GameServer
{
    /// <summary>CHATTYPE of the client. It has Private = 2 too, which nothing in it sends.</summary>
    private const int ToAll = 0, ToTeam = 1;
    /// <summary>
    /// The server speaks as a client of its own, in no team. The client can show a line without a name (client -1), but in dark blue that is hard to read on
    /// the map, and it lets no other color through.
    /// </summary>
    private const int Herald = 32;
    private const long HeraldNumber = int.MaxValue;
    private const string HeraldName = "Server";
    /// <summary>The field of the client takes 128 characters.</summary>
    private const int MostText = 128;
    private const int LinesAtOnce = 8;
    private const float SecondsPerLine = 1;
    private const int Emotes = 4;

    private readonly Cheats _cheats;

    /// <summary>People on one side only: alone, or friends against bots. Who left still counts, since they may come back.</summary>
    private bool AllowsCheats => _players.Where(p => p.Setup.Bot is null).Select(p => p.Team).Distinct().Count() == 1;

    private void Hear(Player player, ReadOnlySpan<byte> data)
    {
        if (!player.InGame || data.Length < 13) return;
        var to = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        var text = data[12..];
        if (text.IndexOf((byte)0) is >= 0 and var end) text = text[..end];
        if (to is not (ToAll or ToTeam)) return;
        if (IsComplaint(Encoding.Latin1.GetString(text)))
        {
            if (player.Complaints++ < MostComplaints) Log.Write("client", $"{player.Setup.Name} ({player.Hero.Character}, {_world.Time / 60:0.0} min): {Encoding.Latin1.GetString(text[..Math.Min(text.Length, MostLogged)])}");
            return;
        }
        // The text goes on byte by byte, in the characters of the client's Windows; only what is no character is left out.
        byte[] line = [.. text[..Math.Min(text.Length, MostText)].ToArray().Where(c => c >= ' ' && c != 127)];
        if (line.All(c => c == ' ')) return;

        // Nobody fills the screens of the others.
        player.TalksUntil = Math.Max(player.TalksUntil, _world.Time) + SecondsPerLine;
        if (player.TalksUntil > _world.Time + LinesAtOnce * SecondsPerLine) { player.TalksUntil -= SecondsPerLine; return; }

        var words = Encoding.Latin1.GetString(line);
        if (GestureIn(words) is { } emote) { Gesture(player, emote); return; }
        if (Cheats.IsCommand(words)) { Command(player, words); return; }
        foreach (var other in _players) if (other.InGame && (to == ToAll || other.Team == player.Team)) Say(other, player.ClientId, to, Harmless(line));
    }

    private const int MostComplaints = 300, MostLogged = 512;

    /// <summary>
    /// A check that fails in the client says so in the chat, to all, in a few lines (soft_assert_log, 0x65aa70): what is wrong, the file, "At line: 156". That was for
    /// the makers of the game. Nobody else can do anything with it, so it goes to our journal, and not to the players.
    /// </summary>
    internal static bool IsComplaint(string text) => text.StartsWith("[SOFT_ASSERT]", StringComparison.Ordinal) || text == "Something unexpected occurred. Please report!"
        || text.StartsWith(@"C:\Builds\CB1_Build\", StringComparison.OrdinalIgnoreCase)
        || text.StartsWith("At line: ", StringComparison.Ordinal) && int.TryParse(text["At line: ".Length..], out _);

    /// <summary>The chat box reads its lines as HTML: without this, a tag typed by a player would break the chat of the others.</summary>
    private static byte[] Harmless(byte[] line) => [.. line.SelectMany(c => c switch { (byte)'<' => "&lt;"u8.ToArray(), (byte)'>' => "&gt;"u8.ToArray(), (byte)'&' => "&amp;"u8.ToArray(), _ => [c] })];

    /// <summary>Only the player reads the answer; the friends on the same side are told that a cheat was used.</summary>
    private void Command(Player player, string text)
    {
        if (Winner is not null) return;
        if (!AllowsCheats) { Say(player, "Cheats work only in games against bots."); return; }
        var answer = _cheats.Run(player.Hero, text);
        foreach (var line in answer.Lines) Say(player, line);
        if (answer.Done is not { } done) return;
        Log.Write("game", $"{player.Setup.Name} used a cheat: {done}");
        foreach (var other in _players) if (other.InGame && other != player) Say(other, $"{player.Setup.Name} used a cheat: {done}");
    }

    /// <summary>To the team, for the color: green on the screen of who reads it.</summary>
    private void Say(Player to, string line) => Say(to, Herald, ToTeam, Harmless(Encoding.Latin1.GetBytes(line)));

    private void Say(Player to, int from, int type, byte[] line) =>
        Send(to, new Packet().I32(from).I32(type).I32(line.Length).Bytes(line).U8(0), channel: Channel.Chat);

    /// <summary>
    /// A ping: a mark on the two maps and a sound, for the player and the team; "Defend" or "Attack" in the chat when a unit was clicked, which the client writes itself.
    /// (PKT_C2S_MapPing_s: place, unit; PKT_S2C_MapPing_s: the same and the champion of who asked.)
    /// </summary>
    private void Ping(Player player, ReadOnlySpan<byte> data)
    {
        float x = BinaryPrimitives.ReadSingleLittleEndian(data[8..]), y = BinaryPrimitives.ReadSingleLittleEndian(data[12..]), z = BinaryPrimitives.ReadSingleLittleEndian(data[16..]);
        // The client itself waits half a second between two.
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) || _world.Time < player.NextPing) return;
        player.NextPing = _world.Time + .4f;
        var target = _world.Find(BinaryPrimitives.ReadUInt32LittleEndian(data[20..])) is { } unit && unit.IsSeenBy(player.Team) ? unit.Id : 0;
        Tell(player.Team, new Packet(PacketId.MapPingS2C).F32(x).F32(y).F32(z).U32(target).U32(player.Hero.Id));
    }

    /// <summary>The client does these itself after a "/", which a French keyboard has not in this game; after a "!" they come as a line of the chat.</summary>
    private static uint? GestureIn(string line) => line.TrimEnd().ToLowerInvariant() switch { "!dance" => 0, "!taunt" => 1, "!laugh" => 2, "!joke" => 3, _ => null };

    /// <summary>/dance, /taunt, /laugh and /joke: the client asks, and moves only when the server says so.</summary>
    private void Gesture(Player player, uint emote)
    {
        if (emote >= Emotes || player.Hero.IsDead || player.Hero.ThrowSpeed > 0 || _spells.IsCasting(player.Hero) || !_spells.MayMove(player.Hero)) return;
        _world.StopHero(player.Hero, holds: player.Hero.Order == HeroOrder.Hold);
        TellViewers(player.Hero, new Packet(PacketId.PlayEmoteS2C, player.Hero.Id).U32(emote));
    }
}
