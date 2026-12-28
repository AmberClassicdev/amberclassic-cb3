namespace Amberline.Beta2009;

/// <summary>
/// Players who do nothing are disconnected after 8 minutes: notes of July 24 and August 7, 2009. The client of the beta has the line for the chat, a box for
/// the warning (packet 181) and one for the end (reason 6 of a closed connection). When the two warnings come is not known; the line says that the box follows it "shortly".
/// </summary>
internal sealed partial class GameServer
{
    private const uint ReasonAway = 6; // NetApp::ClientFacade::ProcessNetworkStatusEvent, 0x6d1f90
    private const float LineBefore = .75f, BoxBefore = .875f; // 6 and 7 minutes of 8: ours

    public bool WasPutOut(long accountId) => _players.Any(p => p.Setup.PlayerId == accountId && p is { InGame: false, Warnings: LastWarning });
    private const int LastWarning = 3;

    private void IsActive(Player player)
    {
        if (player.Warnings > 0) Say(player, "Welcome back. The away clock starts again.");
        (player.ActiveAt, player.Warnings) = (_world.Time, 0);
    }

    private void WatchForAway()
    {
        // Alone, or alone with bots, nobody waits for the player.
        if (MinutesAway <= 0 || Winner is not null || _players.Count(p => p.Setup.Bot is null) < 2) return;
        foreach (var player in _players)
        {
            if (!player.InGame || player.Peer is not { } peer) continue;
            var share = (_world.Time - player.ActiveAt) / (MinutesAway * 60);
            if (share >= LineBefore && player.Warnings == 0)
            {
                player.Warnings = 1;
                // The box takes 128 characters.
                Say(player, "You have been away for a while.");
                Say(player, "Move or act soon, or you will leave this game.");
                Say(player, "A window will ask you once more before that.");
            }
            else if (share >= BoxBefore && player.Warnings == 1) { player.Warnings = 2; Send(player, new Packet(PacketId.AwayWarning)); }
            else if (share >= 1 && player.Warnings == 2)
            {
                player.Warnings = LastWarning;
                Log.Write("game", $"{player.Setup.Name} did nothing for {MinutesAway} minutes and is disconnected");
                peer.Close(ReasonAway);
            }
        }
    }
}
