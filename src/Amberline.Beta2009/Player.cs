using System.Text;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;

namespace Amberline.Beta2009;

/// <summary>Who takes part in a game, as decided in the lobby. Each player has a key of their own.</summary>
/// <param name="Bot">Set for a champion that the server plays: nobody can connect as this one.</param>
internal sealed record GamePlayer(int PlayerId, string Name, string Champion, int Spell1, int Spell2, Team Team, string KeyText, BotLevel? Bot = null)
{
    /// <summary>The masteries of the page the player uses: number and rank, such as 100 and 3.</summary>
    public IReadOnlyDictionary<int, int> Talents { get; init; } = new Dictionary<int, int>();
    /// <summary>The runes of the page the player uses: item numbers from 5001 on, up to 30 of them.</summary>
    public IReadOnlyList<int> Runes { get; init; } = [];
}

/// <summary>A player during the game. The connection comes and goes; the champion stays.</summary>
internal sealed class Player
{
    private readonly BlowfishEngine _encrypt = new(), _decrypt = new();

    public Player(GamePlayer setup, int clientId, Unit hero)
    {
        (Setup, ClientId, Hero) = (setup, clientId, hero);
        Ready = setup.Bot is not null; // it has nothing to load
        // This client does not decode the key text: its first 16 characters are the key.
        var key = new KeyParameter(Encoding.ASCII.GetBytes(setup.KeyText)[..16]);
        _encrypt.Init(true, key);
        _decrypt.Init(false, key);
    }

    public GamePlayer Setup { get; }
    /// <summary>The player's number in the game, from 0. The client uses it plus one as its owner number.</summary>
    public int ClientId { get; }
    public Unit Hero { get; }
    public Team Team => Setup.Team;
    public EnetServer.Peer? Peer { get; set; }
    /// <summary>The map is loaded and the client follows the game.</summary>
    public bool InGame { get; set; }
    /// <summary>Has been in the game, maybe over an earlier connection.</summary>
    public bool HasPlayed { get; set; }
    /// <summary>The map is loaded, the game may not have started.</summary>
    public bool Ready { get; set; }
    /// <summary>The player closed the game; a lost connection is not that.</summary>
    public bool HasQuit { get; set; }
    /// <summary>The game time up to which this player got everything, before the connection was lost.</summary>
    public float HeardAt { get; set; }
    /// <summary>The game ended while the player was away.</summary>
    public bool LeftBeforeTheEnd { get; set; }
    /// <summary>In game time: how far the lines this player wrote reach, each one counted for a while.</summary>
    public float TalksUntil { get; set; }
    /// <summary>Lines its client wrote about failed checks of its own.</summary>
    public int Complaints { get; set; }
    /// <summary>The game time of the last order, spell or purchase, and how many times the player was warned since.</summary>
    public float ActiveAt { get; set; }
    public int Warnings { get; set; }
    /// <summary>The next ping goes through from this game time on.</summary>
    public float NextPing { get; set; }
    /// <summary>When the game time is told to this player again.</summary>
    public float NextClock { get; set; }
    /// <summary>The clock value sent last.</summary>
    public float ClockTold { get; set; }
    /// <summary>On the loading screen: when the progress of this player is told to the others again, in milliseconds of the system.</summary>
    public long NextProgress { get; set; }
    /// <summary>On the loading screen: when the bots are shown again, in milliseconds of the system.</summary>
    public long NextBotProgress { get; set; }

    public byte[] Encrypt(byte[] data) => Crypt(_encrypt, data);
    public byte[] Decrypt(byte[] data) => Crypt(_decrypt, data);

    private static byte[] Crypt(BlowfishEngine engine, byte[] data)
    {
        var result = (byte[])data.Clone();
        for (var i = 0; i + 8 <= data.Length; i += 8) engine.ProcessBlock(data, i, result, i);
        return result;
    }
}
