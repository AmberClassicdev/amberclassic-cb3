namespace Amberline.Beta2009;

/// <summary>
/// Players who come back. The client of 2009 has two ways: after a lost connection it asks "Would you like to reconnect?" and connects again
/// with the map and the units it still has; after a restart it loads everything. It says which one in its first packet of the game.
/// Between the packets Reconnect and ReconnectDone it ignores the birth of units it knows and the death of units it does not know.
/// </summary>
internal sealed partial class GameServer
{
    /// <summary>What every player is told and a client that lost its connection must still learn: deaths, returns to life, kills, assists, inhibitors, other bodies and fades.</summary>
    private readonly List<(float Time, PacketId Id, uint About, byte[] Bytes)> _told = [];
    /// <summary>The last death of each champion. A champion who is still dead is told as such, so this death must not be counted a second time.</summary>
    private readonly Dictionary<Unit, (float Time, Unit Killer, Packet Counted)> _deaths = [];

    private void Remember(byte[] packet)
    {
        var id = (PacketId)packet[0];
        if (id is PacketId.NpcDie or PacketId.HeroReincarnate or PacketId.DampenerSwitchStates
            or PacketId.ChangeCharacterData or PacketId.PopCharacterData or PacketId.FadePush or PacketId.FadePop or PacketId.KillEffect
            || id == PacketId.OnEvent && packet.Length > 8 && packet[8] is EventOnDeathAssist or EventOnMinionKill or EventOnNeutralMinionKill or EventOnSuperMonsterKill or EventOnDie)
            _told.Add((_world.Time, id, BitConverter.ToUInt32(packet, 4), packet));
    }

    /// <summary>What was sent from this time on has not reached the client, or it had no use for it yet: it is told again when the client is back.</summary>
    private void NoteWhatItMissed(Player player, EnetServer.Peer line)
    {
        if (player.InGame) player.HeardAt = line.MissesFrom((byte)Channel.Broadcast) ?? _world.Time;
    }

    /// <summary>The connection was lost and the client is back with what it had: it needs what happened since, and what is true now.</summary>
    private void Resume(Player player)
    {
        Log.Write("game", $"{player.Setup.Name} is back in the game after a lost connection");
        Send(player, new Packet(PacketId.Reconnect).I32(player.ClientId));
        foreach (var (time, id, about, bytes) in _told.Where(t => t.Time >= player.HeardAt))
            if (id != PacketId.NpcDie || !_deaths.Any(d => d.Key.IsDead && d.Key.Id == about && d.Value.Time == time)) Send(player, bytes);
        SendClock(player, _world.Time);
        TellWorld(player, resumes: true);
        foreach (var unit in _world.Units.Where(u => !u.IsDead && !u.IsSeenBy(player.Team) && !u.LetsThrough && u.Kind is not (UnitKind.Inhibitor or UnitKind.Nexus)))
        {
            Send(player, new Packet(PacketId.OnLeaveLocalVisiblity, unit.Id));
            Send(player, new Packet(PacketId.OnLeaveVisiblity, unit.Id));
        }
        Send(player, new Packet(PacketId.ReconnectDone));
        if (Winner is { } winner) Send(player, new Packet(PacketId.EndGame).U8(winner == Team.Order ? 1 : 0));
    }

    private void Send(Player player, byte[] packet) => player.Peer?.Send((byte)Channel.Broadcast, player.Encrypt(packet));
}
