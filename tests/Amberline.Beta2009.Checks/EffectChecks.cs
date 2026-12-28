using System.Numerics;
using Amberline.Beta2009;

/// <summary>How many times an effect is shown, and for how long.</summary>
internal sealed partial class BetaChecks
{
    /// <summary>One effect told to clients: its name, the unit it is for, its number, and when it began and ended.</summary>
    private sealed record Shown(uint Name, uint Target, uint Id, float At) { public float? EndedAt { get; set; } }

    private List<Shown> Watch()
    {
        var shown = new List<Shown>();
        void Look(Packet packet)
        {
            var bytes = packet.ToArray();
            if (bytes[0] == (byte)PacketId.KillEffect && shown.Find(s => s.Id == BitConverter.ToUInt32(bytes, 8) && s.EndedAt is null) is { } over) over.EndedAt = _world.Time;
            // The end of the packet: target, number, unit it is bound to, and two places of 12 bytes.
            if (bytes[0] == (byte)PacketId.CreateEffects) shown.Add(new(BitConverter.ToUInt32(bytes, 9), BitConverter.ToUInt32(bytes, bytes.Length - 36), BitConverter.ToUInt32(bytes, bytes.Length - 32), _world.Time));
        }
        _seen.Told = (_, packet) => Look(packet);
        _seen.ToldTeam = (_, packet) => Look(packet);
        return shown;
    }

    public void Effects()
    {
        // The file names the effect of the hit twice, or the script shows it as well and writes it without its ending.
        foreach (var (champion, slot, effect) in new[] { ("Pirate", 0, "pirate_parley_tar"), ("Permission", 0, "permission_shadowbolt_tar"), ("Armordillo", 1, "DefensiveBallCurl_buf") })
        {
            Scene(champion); Learn(slot);
            var shown = Watch();
            var on = _world.Spells.Suits(_fighter.Slots[slot].Spell!, _hero, _enemy) ? _enemy : _hero;
            _world.Spells.Request(_hero, slot, on.Position, on.Position, on.Id); Wait(3);
            var count = shown.Count(s => s.Name == SpellLibrary.Hash(effect));
            check($"{champion}: {effect} is seen once", count == 1, $"{count} times");
        }

        Scene("Permission"); Learn(2);
        var ring = SpellLibrary.Hash("permission_desecrate_green_cas");
        var cage = Watch();
        _world.Spells.Request(_hero, 2, _enemy.Position, _enemy.Position, 0); Wait(1);
        var cube = _world.Units.Last(u => u.IsServerOnly && !u.IsDead);
        var (again, afresh) = (0, 0);
        _world.Spells.ShowLasting(cube, _hero, afresh: false, p => again += p.ToArray()[0] is (byte)PacketId.CreateEffects or (byte)PacketId.KillEffect ? 1 : 0);
        _world.Spells.ShowLasting(cube, _hero, afresh: true, _ => afresh++);
        Wait(5);
        var rings = cage.Where(s => s.Name == ring).ToArray();
        check("the cage of Veigar is shown once, and is ended once its image is over", rings.Length == 1 && rings[0].EndedAt - rings[0].At is > 3.1f and < 3.25f,
            $"{rings.Length} times, for {rings.FirstOrDefault()?.EndedAt - rings.FirstOrDefault()?.At:0.00} s");
        check("who sees the cage again keeps the one it has, and who comes back to the game gets it", again == 0 && afresh > 0, $"{again} and {afresh} packets");
    }
}
