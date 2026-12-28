using System.Net;
using System.Net.Sockets;

namespace Amberline.Beta2009;

/// <summary>
/// The ports of the launcher on this computer. The menu of 2009 asks for the same ones as the later versions of the game (2099, 5222, 8393), and a
/// player may have their launchers open too. So a copy made for this launcher gets its own, written in its settings at every start: first those below,
/// then the next ones when another program has them. The menu cannot change the port of the chat, only its address, so the chat has an address of its
/// own on this computer. Playing alone and playing on a server start from different ones, so that both can be open.
/// </summary>
internal static class LocalPorts
{
    private const int Lobby = 24210, Launcher = 24220, GameLauncher = 24230, Game = 24240, Chat = 5222, ChatAddress = 209, Choices = 10, Alone = 5;

    public static Options Choose(Options options)
    {
        var first = options.Join is null ? Alone : 0;
        return options with
        {
            LobbyPort = FreePort(Lobby, first), MaestroPort = FreePort(Launcher, first), GameMaestroPort = FreePort(GameLauncher, first),
            GamePort = Order(first).Select(i => Game + i).FirstOrDefault(IsFreeForGames, Game + first),
            ChatPort = Chat, ChatAt = Order(first).Select(i => new IPAddress([127, 0, 0, (byte)(ChatAddress + i)])).FirstOrDefault(a => IsFree(new(a, Chat)), IPAddress.Loopback),
        };
    }

    /// <summary>None free: the first one, and its listener says so.</summary>
    private static int FreePort(int from, int first) => Order(first).Select(i => from + i).FirstOrDefault(p => IsFree(new(IPAddress.Loopback, p)), from + first);

    private static IEnumerable<int> Order(int first) => Enumerable.Range(0, Choices).Select(i => (first + i) % Choices);

    private static bool IsFree(IPEndPoint place)
    {
        var listener = new TcpListener(place);
        try { listener.Start(); return true; }
        catch (SocketException) { return false; }
        finally { listener.Stop(); }
    }

    private static bool IsFreeForGames(int port)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try { socket.Bind(new IPEndPoint(IPAddress.Loopback, port)); return true; }
        catch (SocketException) { return false; }
    }
}
