using System.Buffers.Binary;
using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>Links the spells to the players.</summary>
internal sealed partial class GameServer
{
    private readonly Spells _spells;

    /// <summary>For trials: spells that wait for something, such as a dodge or a death, can always be cast.</summary>
    public void MeetConditions() => _spells.ConditionsMet = true;

    /// <summary>For trials: the bots do nothing, so that a spell meets several champions that do not move.</summary>
    public void HoldBots() => _bots.Still = true;

    /// <summary>For tests with --play: the champions start in the middle lane, at a chosen level.</summary>
    public void PutInLane(int level)
    {
        foreach (var team in _players.GroupBy(p => p.Team))
        foreach (var (i, player) in team.Index())
        {
            // One beside the other across the lane.
            player.Hero.Position = _world.Nearest((team.Key == Team.Order ? new Vector2(6200, 6300) : new(7600, 7700)) + new Vector2(140, -140) * i);
            _spells.RaiseTo(player.Hero, level);
        }
    }

    /// <summary>For trials: player 1 starts at a place, with items, or with a part of its health only.</summary>
    public void PrepareFirst(Vector2? place, IEnumerable<int> items, float health)
    {
        var hero = _players[0].Hero;
        if (place is { } at) hero.Position = _world.Nearest(at);
        foreach (var item in items) { _spells.Of(hero).Gold += 5000; if (_shop.Of(hero)?.Buy(item) != true) Log.Write("trial", $"item {item} was not bought"); }
        _spells.Prepare(hero, health);
    }

    private void AskForSpell(Unit champion, ReadOnlySpan<byte> data)
    {
        if (data.Length < 37) return;
        var isSummoner = (data[8] & 1) != 0;
        var slot = data[8] >> 1;
        _spells.Request(champion, isSummoner ? Fighter.SummonerSlots + slot : slot, Point(data[9..]), Point(data[21..]), BinaryPrimitives.ReadUInt32LittleEndian(data[33..]));
        static Vector2 Point(ReadOnlySpan<byte> at) => new(BinaryPrimitives.ReadSingleLittleEndian(at), BinaryPrimitives.ReadSingleLittleEndian(at[8..]));
    }

    /// <summary>
    /// What changes the look of a unit for a while goes to everybody, seen or not: a client that missed the end would show it that way for the rest of
    /// the game, such as Armordillo as a ball that has no movement for an attack. The client still holds the sending half of these packets
    /// (NetVisibilityObject::SendVariableSizeInternal): the six below are given to TryBroadcast, a level or a heal to TrySendLocalView.
    /// The end of a missile goes the same way, since its caster may have left the sight of a client that shows it, and so does the end of an effect:
    /// who saw a cage of Veigar open and then lost sight of it kept it, and saw its ring start anew each time the camera came back to the place.
    /// </summary>
    void IWorldEvents.Tell(Unit about, Packet packet)
    {
        if (about.LetsThrough && (PacketId)packet.ToArray()[0] is PacketId.CastSpellAns or PacketId.MissileReplication) Reveal(about);
        // The spell takes the place of an attack whose blow is over, and to stop the attack would now end the spell. An instant one leaves an attack before its blow alone.
        if ((PacketId)packet.ToArray()[0] == PacketId.CastSpellAns && float.IsPositiveInfinity(about.HitAt)) _attacking.Remove(about);
        if ((PacketId)packet.ToArray()[0] == PacketId.KillEffect || !about.IsServerOnly && (PacketId)packet.ToArray()[0] is PacketId.ChangeCharacterData or PacketId.PopCharacterData or PacketId.FadePush or PacketId.FadePop
            or PacketId.PlayAnimation or PacketId.StopAnimation or PacketId.DestroyClientMissile) Tell(packet);
        else TellViewers(about, packet);
    }
    void IWorldEvents.TellTeam(Team team, Packet packet) => Tell(team, packet);
    void IWorldEvents.TellOwner(Unit champion, Packet packet) { if (_players.FirstOrDefault(p => p.Hero == champion) is { InGame: true } player) Send(player, packet); }
    float IWorldEvents.DelayOf(Unit champion) => _players.FirstOrDefault(p => p.Hero == champion)?.Peer?.RoundTrip ?? 0;
    void IWorldEvents.Summoned(Unit unit) => Tell(SummonPacket(unit));

    /// <summary>
    /// In the client a champion has one pet: when told of the next (the PKT_CHAR_SpawnPet_s of obj_AI_Base::OnNetworkPacket, 0x72a070) it lets the one before die, and shows its corpse
    /// while ours fights on. So the others of a champion that has several, such as Priscilla's spiderlings, come as summoned minions.
    /// </summary>
    private Packet SummonPacket(Unit unit)
    {
        var how = unit.Summoning!;
        var isPet = how.IsPet && !_world.Units.Any(u => u != unit && u.Id < unit.Id && !u.IsDead && u.Summoning is { IsPet: true } other && other.Master == how.Master);
        var packet = new Packet(isPet ? PacketId.SpawnPet : PacketId.SpawnMinion, how.Master.Id).U32(unit.Id).U8(ServerNode)
            .F32(unit.Position.X).F32(_world.HeightAt(unit.Position)).F32(unit.Position.Y);
        return isPet
            ? packet.I32(how.Level).F32(how.EndsAt - _world.Time).I32((int)how.DamageBonus).I32((int)how.HealthBonus).Text(how.Name, 32).Text(unit.Character, 32).Text("", 64).U32(0)
            : packet.Text(how.Name, 64).Text(unit.Character, 64).U32(0).I32((int)unit.Team).U8(1);
    }
}
