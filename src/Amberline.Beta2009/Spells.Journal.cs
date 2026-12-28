namespace Amberline.Beta2009;

/// <summary>What the journal says of the spells of the players. See <see cref="SpellJournal"/>.</summary>
internal sealed partial class Spells
{
    /// <summary>Time for most spells to arrive. What a trap or a pet does later is not in the line.</summary>
    private const float JournalDelay = 4;

    private readonly Dictionary<Unit, string> _journaled = [];
    private readonly Dictionary<Fighter, string> _refused = []; // the last reason, since the wish to cast is tried again at every step
    private readonly List<(float At, float WriteAt, Cast Cast)> _toWrite = [];

    /// <summary>The spells of this champion go into the journal, under this name. Those of the bots do not.</summary>
    public void NameInJournal(Unit champion, string name) => _journaled[champion] = name;

    private bool IsJournaled(Fighter fighter) => SpellJournal.IsOn && _journaled.ContainsKey(fighter.Unit);

    private string Line(Fighter fighter, float at, int slot, Spell? spell, int level) =>
        $"{_journaled[fighter.Unit]} {(int)at / 60}:{at % 60:00.0} {fighter.Unit.Character} slot {slot} {spell?.Name ?? "-"} level {level}";

    private void Refused(Fighter fighter, Wish wish, Spell? spell, string why)
    {
        if (!IsJournaled(fighter) || _refused.TryGetValue(fighter, out var last) && last == why) return;
        _refused[fighter] = why;
        SpellJournal.Write($"{Line(fighter, _host.Time, wish.Slot, spell, fighter.Slots.GetValueOrDefault(wish.Slot)?.Level ?? 0)} on {wish.Target?.Character ?? "nobody"} at {wish.At.X:0} {wish.At.Y:0}: not cast, {why}");
    }

    /// <summary>A player puts a point in a spell. The client asks only when its own button or key allows it: no line here means that it never asked.</summary>
    private void JournalLearning(Fighter fighter, int slot, bool can)
    {
        if (!IsJournaled(fighter)) return;
        var known = fighter.Slots.GetValueOrDefault(slot);
        var why = can ? "learnt" : fighter.Points <= 0 ? "not learnt, no point left" : known?.Spell is null || slot is < 0 or > 3 ? "not learnt, no spell there"
            : known.Level >= (slot == 3 ? 3 : Spell.MaxLevel) ? "not learnt, already at its highest" : "not learnt, the champion's level is too low";
        SpellJournal.Write($"{Line(fighter, _host.Time, slot, known?.Spell, (known?.Level ?? 0) + (can ? 1 : 0))}: {why}, champion level {fighter.Level}, {fighter.Points - (can ? 1 : 0)} points left");
    }

    private void WriteJournal()
    {
        foreach (var (at, writeAt, cast) in _toWrite)
        {
            if (writeAt > _host.Time) break;
            var touched = cast.Touched.Count == 0 ? "touched nobody yet" : string.Join(", ", cast.Touched.GroupBy(t => t).Select(g => g.Count() == 1 ? g.Key : $"{g.Count()} x {g.Key}"));
            SpellJournal.Write($"{Line(cast.Caster, at, cast.Slot, cast.Spell, cast.Level)} on {cast.Target?.Character ?? "nobody"} at {cast.At.X:0} {cast.At.Y:0}, script {cast.Spell.Script?.Name ?? "none"}: {touched}");
        }
        _toWrite.RemoveAll(w => w.WriteAt <= _host.Time);
        foreach (var ((master, script), dealt) in _dealt.Where(d => d.Value.Last <= _host.Time - QuietTime).ToArray())
        {
            _dealt.Remove((master, script));
            SpellJournal.Write($"{Line(master, dealt.First, script)}: {dealt.Blows.Count} blows in {dealt.Last - dealt.First:0.0} s, {dealt.Blows.Sum(b => b.Lost):0} in all, on {string.Join(", ", dealt.Blows.GroupBy(b => b.On).Select(g => $"{g.Key} {g.Sum(b => b.Lost):0}"))}");
        }
    }

    // What lasts hurts after its cast: a buff such as Defile, or a helper such as those of Cannon Barrage. Its blows are added up in a second line.
    // So are those of a second spell that the first one casts, such as the arrows of Volley, and those on the neighbours of the one who is hit.

    /// <summary>Without a blow for this long, the line is written.</summary>
    private const float QuietTime = 3;

    private sealed class Dealt(float now) { public float First { get; } = now; public float Last { get; set; } = now; public List<(string On, float Lost)> Blows { get; } = []; }

    private readonly Dictionary<(Fighter Master, string Script), Dealt> _dealt = [];

    private string Line(Fighter master, float at, string script) => $"{_journaled[master.Unit]} {(int)at / 60}:{at % 60:00.0} {master.Unit.Character} {script}";

    private Fighter? JournaledMaster(Unit unit) => Known(Known(unit)?.Master ?? unit) is { } master && IsJournaled(master) ? master : null;

    /// <summary>The hit that is running.</summary>
    private (Cast? Cast, Unit? Target) _hit;

    /// <summary>Whether the line of the cast itself tells this blow: only what a cast of the player does to the one it hits is there.</summary>
    private bool IsInFirstLine(Context c, Unit target) =>
        c.Buff is null && c.Cast is { Caster.Unit.Kind: UnitKind.Hero } cast && (cast.IsAttack || cast == _hit.Cast && target == _hit.Target && _toWrite.Any(w => w.Cast == cast));

    private void NoteBlow(Context c, Unit attacker, Unit target, float lost)
    {
        if (target == attacker || IsInFirstLine(c, target) || JournaledMaster(attacker) is not { } master) return;
        if (!_dealt.TryGetValue((master, c.Script), out var dealt)) _dealt[(master, c.Script)] = dealt = new(_host.Time);
        dealt.Last = _host.Time;
        dealt.Blows.Add((target.Character, lost));
    }

    /// <summary>The attack that a champion has chosen, such as a card of Twisted Fate.</summary>
    private void NotePick(Fighter fighter)
    {
        if (IsJournaled(fighter)) SpellJournal.Write($"{Line(fighter, _host.Time, "picks")} {fighter.Slots.GetValueOrDefault(fighter.AttackSlot ?? -1)?.Spell?.Name}");
        _picked.Add(fighter);
    }

    private readonly HashSet<Fighter> _picked = [];

    private void NoteThrow(Fighter fighter, Cast cast)
    {
        if (cast.Slot != BasicAttackSlot && _picked.Remove(fighter) && IsJournaled(fighter)) SpellJournal.Write($"{Line(fighter, _host.Time, "throws")} {cast.Spell.Name} at {cast.Target?.Character}");
    }

    /// <summary>A buff that hurts others and is over without a blow: this too must be seen in the journal.</summary>
    private void NoteEnd(Buff buff)
    {
        if (!SpellJournal.IsOn || buff.Script is not { } script || _host.Time - buff.StartedAt < 1 || JournaledMaster(buff.Caster) is not { } master) return;
        if (_dealt.TryGetValue((master, script.Name), out var dealt) && dealt.Last >= buff.StartedAt || !script.Events.Where(e => e.Key.StartsWith("BuffOnUpdate", StringComparison.Ordinal)).SelectMany(e => e.Value).Any(Hurts)) return;
        SpellJournal.Write($"{Line(master, buff.StartedAt, script.Name)}: over after {_host.Time - buff.StartedAt:0.0} s, hurt nobody in the last {QuietTime:0} s");
        static bool Hurts(Block block) => block.Kind == "ApplyDamage" || block.Inner.Any(Hurts);
    }

    private void Unknown(Context c, string what, string name)
    {
        _unknown.Add(name);
        SpellJournal.Once($"{c.Owner.Character}: script {what} not known: {name}");
    }
}
