namespace Amberline.Beta2009;

/// <summary>
/// Monsters and their character scripts of September 2009. The client of the beta holds these scripts emptied, so what they do is not certain for August:
/// the crest and the blessing the elders wear and lose to their killer, the health that grows with the level of the champions,
/// the burning of the dragon, and all that Baron Nashor does.
/// </summary>
internal sealed partial class Spells
{
    public void AddMonster(Unit unit)
    {
        var data = _data.Character(unit.Character);
        var fighter = new Fighter(unit, data) { Master = unit, Script = _library.ScriptOfCharacter(unit.Character) };
        for (var i = 0; i < 4; i++)
            if (data.Text($"Data*Spell{i + 1}") is { Length: > 0 } name and not "BaseSpell" && _library.Find(name) is { } spell) fighter.Slots[i] = new(spell) { Level = 1 };
        _fighters[unit] = fighter;
        RunCharacter(fighter, "CharOnActivate");
        UpdateStats(fighter, _host.Time);
        unit.Health = unit.MaxHealth;
    }

    /// <summary>
    /// Turrets, cannon minions and super minions have character scripts too: turrets that grow with time and with the number of enemies,
    /// that are hard to hurt without minions, and minions that suffer less from turrets.
    /// </summary>
    public void AddStructureOrMinion(Unit unit)
    {
        if (_library.ScriptOfCharacter(unit.Character) is not { } script) return;
        var fighter = _fighters[unit] = new Fighter(unit, _data.Character(unit.Character)) { Master = unit, Script = script };
        RunCharacter(fighter, "CharOnActivate");
        UpdateStats(fighter, _host.Time);
    }

    // Looks that last, such as the stones around the owner of a crest: who does not see the unit is not told of them, so they are shown again when it comes in sight.

    /// <summary>By the number that the scripts know. A client that lost sight of the effect knows it by a later one.</summary>
    private readonly Dictionary<uint, LastingEffect> _lasting = [];

    private sealed record LastingEffect(Unit Unit, Team? Team, Unit? Player, Func<uint, Packet> Packet)
    {
        public Dictionary<Unit, uint> Later { get; } = [];
        /// <summary>The champions whose clients draw it.</summary>
        public HashSet<Unit> Told { get; } = [];
        public bool EndsLate { get; init; }
    }

    /// <summary>
    /// The end of an effect takes the pillars of Event Horizon away at once, but leaves the ring until its own 3 seconds are over. The script asks for it after
    /// 3 seconds too, a little before the client is there, so the ring was seen for an instant without its pillars, as at the start. Told this much later,
    /// all has ended by itself. How the game of 2009 went about it is not known.
    /// </summary>
    private const float EndsLater = .15f;
    private static readonly HashSet<string> EndByThemselves = new(StringComparer.OrdinalIgnoreCase) { "permission_desecrate_green_cas", "permission_desecrate_red_cas" };
    private readonly List<(float At, Unit About, uint Id)> _endings = [];

    private void EndEffect(Unit about, uint id)
    {
        if (_lasting.TryGetValue(id, out var effect) && effect.EndsLate) _endings.Add((_host.Time + EndsLater, about, id));
        else foreach (var end in EndOf(id)) _host.Tell(about, end);
    }

    private void EndEffects(float now)
    {
        foreach (var (_, about, id) in _endings.Where(e => e.At <= now)) foreach (var end in EndOf(id)) _host.Tell(about, end);
        _endings.RemoveAll(e => e.At <= now);
    }

    private IEnumerable<Packet> EndOf(uint id) => (_lasting.Remove(id, out var effect) ? [id, .. effect.Later.Values] : new[] { id }).Select(number => new Packet(PacketId.KillEffect).U32(number));

    /// <summary>Afresh: for a client that enters the game or comes back to it, and may have nothing of what it was told.</summary>
    public void ShowLasting(Unit unit, Unit viewer, bool afresh, Action<Packet> tell)
    {
        foreach (var buffs in BuffsKnownToClients(unit)) tell(BuffPacket(buffs.Last(), buffs.Count()));
        foreach (var (id, effect) in _lasting)
        {
            if (effect.Unit != unit || effect.Team is { } team && team != viewer.Team || effect.Player is { } player && player != viewer) continue;
            // What a hidden helper shows stands on the ground, and the client goes on drawing it when the helper is out of its sight: a second one would start over.
            if (!effect.Told.Add(viewer) && unit.IsServerOnly && !afresh) continue;
            // An effect that was ended fades for a while under its number, and the client stops with an error when the number comes again.
            tell(new Packet(PacketId.KillEffect).U32(effect.Later.GetValueOrDefault(viewer, id)));
            tell(effect.Packet(effect.Later[viewer] = _host.NewId()));
        }
    }

    /// <summary>A client is not told how the buffs of a unit out of its sight change, so it forgets them until it sees the unit again.</summary>
    public void HideLasting(Unit unit, Action<Packet> tell)
    {
        foreach (var buffs in BuffsKnownToClients(unit)) tell(new Packet(PacketId.BuffRemove, unit.Id).U8(buffs.Key).U32(SpellLibrary.Hash(buffs.First().Name)));
    }

    private IEnumerable<IGrouping<int, Buff>> BuffsKnownToClients(Unit unit) =>
        _fighters.TryGetValue(unit, out var fighter) ? fighter.Buffs.Where(b => !b.Removed && b.Place >= 0).GroupBy(b => b.Place) : [];

    /// <summary>What turrets, the dragon and Baron Nashor give to every champion of the team, near or far (GlobalGoldGivenOnDeath and GlobalExpGivenOnDeath of the beta).</summary>
    public void GiveToTeam(Team team, Unit from, float gold, float experience)
    {
        foreach (var fighter in _fighters.Values.Where(f => f.IsChampion && f.Unit.Team == team).ToArray())
        {
            if (gold > 0) GiveGold(fighter.Unit, from, gold);
            GiveExperience(fighter, experience);
        }
    }
}
