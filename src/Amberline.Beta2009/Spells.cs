using System.Numerics;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>What the spells need from the map and the network.</summary>
internal interface ISpellHost
{
    float Time { get; }
    IReadOnlyList<Unit> Units { get; }
    uint NewId();

    /// <summary>To every player who sees the unit.</summary>
    void Tell(Unit about, Packet packet);
    /// <summary>To the players of one team, when they see the unit.</summary>
    void TellTeam(Team team, Unit about, Packet packet);
    /// <summary>To the player of this champion only.</summary>
    void TellOwner(Unit champion, Packet packet);
    /// <summary>How many seconds pass between what we tell the player of this champion and the answer to it.</summary>
    float DelayOf(Unit champion);

    float HeightAt(Vector2 position);
    Vector2 Nearest(Vector2 position);
    Vector2 SpawnOf(Team team);
    void Walk(Unit unit, Vector2 to);
    void Halt(Unit unit);
    /// <summary>Stops a champion for the gesture of a spell: it goes on afterwards with what it did.</summary>
    void Pause(Unit unit);
    /// <summary>Stops a unit that may not move for a while. It keeps its target.</summary>
    void Hold(Unit unit, bool mayAttack);
    void Attack(Unit unit, Unit target);
    /// <summary>Who attacks or casts at someone shows itself to the other side for a moment.</summary>
    void Reveal(Unit attacker, Unit target);
    /// <summary>Which teams see this unit now, without waiting for the next look around.</summary>
    void LookAgain(Unit unit);
    /// <summary>Moves at once, or in a straight line at the given speed when it is above zero.</summary>
    void Throw(Unit unit, Vector2 to, float speed, float gravity);
    /// <summary>The champion goes on to attack, unless its player has asked for something else in the meantime.</summary>
    void GoOnTo(Unit champion, Unit target);

    /// <summary>Takes health after every reduction, and handles the death.</summary>
    void Hurt(Unit source, Unit target, float amount, HitResult result, bool isAttack);
    /// <summary>Brings a champion back before its time.</summary>
    void Raise(Unit champion);
    /// <summary>A place, or a unit, from which a team sees. Hidden units show only when the eye says so.</summary>
    uint AddEye(Team team, Unit? on, Vector2 at, float radius, float seconds, bool showsHidden);
    void RemoveEye(uint id);
    Unit Summon(string character, Team team, Vector2 position, Summoning summoning);
}

/// <summary>The numbers of the packet, which choose the text the client shows with the damage (AttackableUnit::OnNetworkPacket). 1 shows nothing.</summary>
internal enum HitResult { Invulnerable = 0, Dodge = 2, Critical = 3, Normal = 4, Miss = 5 }

/// <summary>A spell on its way: who cast it, at what, and what it hit.</summary>
internal sealed class Cast(Fighter caster, Spell spell, int slot, int level, Unit? target, Vector2 at, Vector2 end, uint id, uint missile)
{
    public Fighter Caster { get; } = caster;
    public Spell Spell { get; } = spell;
    /// <summary>The slot as the client numbers it: 0 to 3 for a champion's spells, from 41 for the hidden ones.</summary>
    public int Slot { get; } = slot;
    public int Level { get; } = level;
    public Unit? Target { get; } = target;
    public Vector2 At { get; set; } = at;
    public Vector2 End { get; } = end;
    public uint Id { get; } = id;
    public uint Missile { get; } = missile;
    public float Cooldown { get; set; }
    public float ManaCost { get; set; }
    public float Range { get; set; } = spell.Range;
    public bool IsAttack { get; init; }
    /// <summary>For an attack: decided when it starts, so that the client can show the gesture that goes with it.</summary>
    public bool? IsCritical { get; set; }
    public int Hits { get; set; }
    /// <summary>For the journal: whom it touched, with the health each lost or gained at once.</summary>
    public List<string> Touched { get; } = [];
    /// <summary>The targets of a chain, in order, as told to the client.</summary>
    public List<Unit> Route { get; } = [];
    public Table Vars { get; } = [];
}

/// <summary>
/// Champions and their spells, by the rules of the server: every request of a client is checked here (level, points, mana, cooldown,
/// range, target). Works for any number of champions on both teams. Runs on the network thread, like the world.
/// </summary>
internal sealed partial class Spells
{
    // Constants.var of the map: ai_StartingGold, ai_AmbientGoldDelay, ai_AmbientGoldInterval, ai_AmbientGoldAmount.
    private const float StartingGold = 475, AmbientGoldDelay = 90, AmbientGoldPeriod = 5, AmbientGold = 7;
    private const float StatsPeriod = .25f, BuffPeriod = .1f;
    private const int MaxClientBuffs = 32;
    /// <summary>SPELLS_BASICATTACKSLOT1 of the client.</summary>
    private const int BasicAttackSlot = 64;
    /// <summary>Flag of an effect that stays where it was made (Client_spellEffectCreate).</summary>
    private const int UnboundEffect = 8;

    private sealed class Missile(Cast cast, Vector2 from)
    {
        public Cast Cast { get; } = cast;
        public Vector2 Position { get; set; } = from;
        public Unit? Target { get; set; }
        public Vector2 End { get; set; }
        public bool Returning { get; set; }
        public bool Gone { get; set; }
        public HashSet<Unit> Hit { get; } = [];
        public Unit? Last { get; set; }
        public int Jumps { get; set; }
    }

    /// <summary>Time is a sum of steps, so the last step before an end can fall a hair short of it.</summary>
    private const float Late = .002f;

    /// <summary>Two renewals closer than this belong to a script that renews at every update. The client hears of the last one this long before the end it knows of.</summary>
    private const float ConstantRenewal = .6f, RenewalMargin = .3f;
    /// <summary>A buff replaced by itself sooner than this comes from a script that gives it all the time, most of them once a second.</summary>
    private const float Repeated = 1.3f;

    /// <summary>
    /// How long after its end the client is told to drop a missile. Its own missile touches a little after ours, and the sound of the hit is played then: told earlier, it would play none.
    /// Told later, the missile is seen to go on, at 120 for each tenth of a second, as if it hit who stands behind.
    /// </summary>
    private static readonly float[] LineEnds = [.1f, .5f];

    /// <summary>When the client is told the targets of a chain, after the missile leaves. A client with few images a second makes its missile late, and drops a list that comes before; the same list twice does no harm.</summary>
    private static readonly float[] RouteTold = [0, .1f, .3f, .6f];

    /// <summary>Flag 4 of InstantStopAttack: without it the client asks itself whether the spell may be stopped, and answers "Cant move while channeling!".</summary>
    private const int ForcedStop = 4;

    private sealed class Channel(Cast cast, float endsAt) { public Cast Cast { get; } = cast; public float EndsAt { get; } = endsAt; public bool Stopped { get; set; } }

    private sealed record Wish(int Slot, Unit? Target, Vector2 At, Vector2 End, bool Walks = false);

    private readonly ISpellHost _host;
    private readonly ClientData _data;
    private readonly SpellLibrary _library;
    private readonly RuneCatalog _runes;
    private readonly float[] _experience;
    private readonly Dictionary<Unit, Fighter> _fighters = [];
    private readonly List<Missile> _missiles = [];
    private readonly List<(float At, Unit Caster, uint Missile)> _ended = [];
    private readonly List<(float At, Cast Cast)> _routes = [];
    private readonly Dictionary<Fighter, Channel> _channels = [];
    /// <summary>Casts between the start of the gesture and the moment the spell leaves.</summary>
    private readonly Dictionary<Fighter, (Cast Cast, float At)> _gestures = [];
    /// <summary>Spells asked for from too far away: the champion walks first.</summary>
    private readonly Dictionary<Fighter, Wish> _wishes = [];
    /// <summary>The last spell asked for during the gesture of another, and those whose turn it is.</summary>
    private readonly Dictionary<Fighter, Wish> _next = [];
    /// <summary>Those of <see cref="_next"/> that must still let the wait after the first spell go by.</summary>
    private readonly Dictionary<Fighter, Wish> _soon = [];
    private readonly List<(Fighter Fighter, Wish Wish)> _then = [];
    private float _last, _nextGold = AmbientGoldDelay;
    private uint _castId;

    public Spells(ISpellHost host, ClientData data, SpellLibrary library)
    {
        (_host, _data, _library) = (host, data, library);
        var curve = new CharacterData(data.Read("Map1.zip", "LEVELS/Map1/ExpCurve.inibin"));
        _runes = new(data);
        _experience = [.. Enumerable.Range(1, Fighter.MaxLevel).Select(level => curve.Number($"EXP*Level{level}"))];
    }

    public Fighter Of(Unit unit)
    {
        if (_fighters.TryGetValue(unit, out var fighter)) return fighter;
        return _fighters[unit] = new Fighter(unit, DataOf(unit)) { Master = unit };
    }

    private CharacterData DataOf(Unit unit) => unit.Character.Length > 0 ? _data.Character(unit.Character) : CharacterData.None;

    public bool IsChanneling(Unit unit) => Known(unit) is { } f && _channels.ContainsKey(f);
    public bool IsLed(Unit unit) => Known(unit)?.IsLed == true;

    private Fighter? Known(Unit unit) => _fighters.GetValueOrDefault(unit);

    private readonly List<Fighter> _newcomers = [];

    /// <summary>Prepares a champion: its four spells, the two of the summoner, and the hidden ones its scripts use.</summary>
    public Fighter AddChampion(Unit unit)
    {
        var data = _data.Character(unit.Character);
        var fighter = new Fighter(unit, data) { Master = unit, Script = _library.ScriptOfCharacter(unit.Character), Gold = StartingGold };
        for (var i = 0; i < 4; i++) fighter.Slots[i] = new(data.Text($"Data*Spell{i + 1}") is { Length: > 0 } name ? _library.Find(name) : null);
        AddExtraSlots(fighter, data);
        fighter.BasicAttack = _library.Find(unit.Character + "BasicAttack") is { Script: { } script } attack && script.Events.ContainsKey("TargetExecute") ? attack : null;
        _fighters[unit] = fighter;
        fighter.Apply();
        unit.Health = unit.MaxHealth;
        SetVarsByLevel(fighter);
        _newcomers.Add(fighter);
        return fighter;
    }

    /// <summary>The masteries of a player: for each number, the points put into it. The tree and its limits are checked where they are chosen.</summary>
    public void SetTalents(Unit champion, IReadOnlyDictionary<int, int> ranks)
    {
        var fighter = Of(champion);
        fighter.Talents.Clear();
        fighter.Avatar.Clear();
        foreach (var (id, rank) in ranks)
            if (rank > 0 && _library.ScriptOfTalent(id) is { } script) fighter.Talents.Add(new(id, rank, script));
        SetVarsByLevel(fighter);
        fighter.StatsChanged = true;
    }

    /// <summary>Gives a champion the runes of the page its player uses. Unknown numbers and more than a page holds are left out.</summary>
    public void SetRunes(Unit champion, IEnumerable<int> runes)
    {
        var fighter = Of(champion);
        fighter.Runes.Clear();
        foreach (var (stat, now, perLevel) in runes.Select(_runes.Find).OfType<Rune>().Take(RuneCatalog.Slots).SelectMany(rune => rune.Stats))
        {
            var sum = fighter.Runes.GetValueOrDefault(stat);
            fighter.Runes[stat] = (sum.Now + now, sum.PerLevel + perLevel);
        }
        fighter.StatsChanged = true;
    }

    private void AddExtraSlots(Fighter fighter, CharacterData data)
    {
        for (var i = 0; i < 4; i++)
            if (data.Text($"Data*ExtraSpell{i + 1}") is { Length: > 1 } name) fighter.Slots[Fighter.ExtraSlots + i] = new(_library.Find(name)) { Level = 1 };
    }

    public void SetSummonerSpells(Unit champion, string? first, string? second)
    {
        var fighter = Of(champion);
        SpellSlot Slot(string? name) => (name is null ? null : _library.Find(name)) is var spell ? new(spell) { Level = 1, ReadyAt = _host.Time + (spell?.StartCooldown ?? 0) } : new(null) { Level = 1 };
        fighter.Slots[Fighter.SummonerSlots] = Slot(first);
        fighter.Slots[Fighter.SummonerSlots + 1] = Slot(second);
    }

    /// <summary>What a client must hear when it enters the game or comes back: level and spells. Buffs come with the units it sees (ShowLasting).</summary>
    public void Introduce(Unit champion, Action<Packet> tell)
    {
        var fighter = Of(champion);
        if (fighter.Level > 1) tell(new Packet(PacketId.LevelUp, champion.Id).U8(fighter.Level).U8(fighter.Points));
        foreach (var (slot, spell) in fighter.Slots.Where(s => s.Key < 4 && s.Value.Level > 0))
        {
            tell(new Packet(PacketId.UpgradeSpellAns, champion.Id).U8(slot).U8(spell.Level).U8(fighter.Points));
            if (spell.ReadyAt > _host.Time) tell(new Packet(PacketId.SetCooldown, champion.Id).U8(slot).F32(spell.ReadyAt - _host.Time));
        }
        // The client counts StartCooldown from the moment it builds the slots, and knows nothing of what was cast before it came back.
        foreach (var (slot, spell) in fighter.Slots.Where(s => s.Key >= Fighter.SummonerSlots && (s.Value.ReadyAt > _host.Time || s.Value.Spell?.StartCooldown > 0)))
            tell(new Packet(PacketId.SetCooldown, champion.Id).U8(slot - Fighter.SummonerSlots | 0x80).F32(Math.Max(0, spell.ReadyAt - _host.Time)));
    }

    /// <summary>The two spells of the summoner. Runes and masteries are left empty: this client shows them nowhere in a game.</summary>
    public Packet SummonerPacket(Unit champion)
    {
        var fighter = Of(champion);
        const int runes = 30, talents = 100, level = 30;
        var packet = new Packet(PacketId.AvatarInfo, fighter.Unit.Id).Bytes(new byte[runes * 4]);
        for (var i = 0; i < 2; i++) packet.U32(fighter.Slots.GetValueOrDefault(Fighter.SummonerSlots + i)?.Spell is { } spell ? SpellLibrary.Hash(spell.Name) : 0);
        return packet.Bytes(new byte[talents * 4]).U8(level);
    }

    /// <summary>For other parts of the game, such as items.</summary>
    public Spell? FindSpell(string name) => _library.Find(name);

    // Requests of the players

    public void Upgrade(Unit champion, int slot)
    {
        var fighter = Of(champion);
        var can = fighter.CanLearn(slot);
        JournalLearning(fighter, slot, can);
        if (!can) return;
        fighter.Points--;
        var level = ++fighter.Slots[slot].Level;
        _host.Tell(champion, new Packet(PacketId.UpgradeSpellAns, champion.Id).U8(slot).U8(level).U8(fighter.Points));
        fighter.StatsChanged = true;
        ForBuffs(champion, "BuffOnLevelUpSpell", c => c.Set("Slot", (float)slot));
    }

    /// <summary>A client asks for a spell. Whatever it sends, only an allowed cast goes on.</summary>
    public void Request(Unit champion, int slot, Vector2 at, Vector2 end, uint targetId)
    {
        if (!float.IsFinite(at.X + at.Y + end.X + end.Y)) return;
        var fighter = Of(champion);
        var target = _host.Units.FirstOrDefault(u => u.Id == targetId && targetId != 0);
        _wishes.Remove(fighter);
        _refused.Remove(fighter);
        Tell($"{champion.Character} asks for spell {slot} on {target?.Character ?? "nobody"}, {at.X:0.0} {at.Y:0.0} to {end.X:0.0} {end.Y:0.0}");
        Try(fighter, new(slot, target, at, end));
    }

    /// <summary>True during a channel that its own player cannot end.</summary>
    private bool IsHeld(Fighter fighter) => _channels.TryGetValue(fighter, out var channel) && channel.Cast.Spell.HoldsItsCaster;

    /// <summary>Refuses an order given during such a channel. Asked to stop without force, the client of the player says why itself, see ForcedStop.</summary>
    public bool Refuses(Unit unit)
    {
        if (Known(unit) is not { } fighter || !IsHeld(fighter)) return false;
        _host.TellOwner(unit, new Packet(PacketId.InstantStopAttack, unit.Id).U8(0));
        return true;
    }

    /// <summary>The player gave another order: forget the spell the champion was walking for, and end a channel.</summary>
    public void Interrupt(Unit unit)
    {
        if (Known(unit) is not { } fighter) return;
        _wishes.Remove(fighter);
        // Gate of Twisted Fate: its first second and its last hold him, and an order does not end it then. See BetaTexts.
        if (fighter.CountBuffs("GateFix") == 0) StopChannel(fighter, completed: false);
    }

    /// <summary>Whether an order that cannot be carried out now is kept for later. OnOrder of Hero drops those given in fear or when taunted;
    /// one given in the gesture of a channel, or while Gate holds Twisted Fate, would end the channel later.</summary>
    public bool MayPostpone(Unit unit) => Known(unit) is not { } f || !f.IsLed && !_channels.ContainsKey(f) && f.CountBuffs("GateFix") + f.CountBuffs("Gate") == 0
        && !(_gestures.TryGetValue(f, out var gesture) && gesture.Cast.Spell.ChannelTime > 0);

    /// <summary>False while a gesture holds the unit in place.</summary>
    public bool MayMove(Unit unit) => Known(unit) is not { } f || f.CanMove && (!f.IsLed || unit.Kind == UnitKind.Monster && !f.Is("Feared")) && !_gestures.ContainsKey(f); // a taunted monster runs to its taunter
    public bool MayAttack(Unit unit) => Known(unit) is not { } f || f.CanAttack && !_gestures.ContainsKey(f) && !_channels.ContainsKey(f);
    public bool MayBeTarget(Unit unit) => Known(unit) is not { } f || f.Targetable;
    /// <summary>Walks through others.</summary>
    public bool IsGhosted(Unit unit) => Known(unit)?.Is("Ghosted") == true;
    /// <summary>A state that scripts give and take, by its name in SetStatus.</summary>
    public bool Has(Unit unit, string state) => Known(unit)?.Is(state) == true;
    public bool IsHidden(Unit unit) => Known(unit)?.Is("Stealthed") == true;
    /// <summary>
    /// An attack or a spell may just have ended the hiding of a champion. The scripts note it and end it at the next count of its values: that is done here,
    /// before the missile is told, since the client of an enemy hears nothing of what a hidden champion does.
    /// </summary>
    public void EndHiding(Unit unit)
    {
        if (Known(unit) is not { IsChampion: true } fighter || !fighter.Is("Stealthed")) return;
        UpdateStats(fighter, _host.Time);
        if (!fighter.Is("Stealthed")) _host.LookAgain(unit);
    }
    /// <summary>In the gesture of a spell, or channeling one.</summary>
    public bool IsCasting(Unit unit) => Known(unit) is { } f && (_gestures.ContainsKey(f) || _channels.ContainsKey(f));
    public bool Suits(Spell spell, Unit caster, Unit target) => IsAffected(spell.Affects, caster, target);
    public bool IsStuck(Unit unit) => Known(unit) is { CanMove: false };

    private void TryAgain(Fighter fighter, Wish wish)
    {
        _refused.Remove(fighter);
        Try(fighter, wish);
    }

    private void Try(Fighter fighter, Wish wish)
    {
        if (!fighter.Slots.TryGetValue(wish.Slot, out var slot) || slot.Spell is not { } spell) { Refused(fighter, wish, null, "nothing in this slot"); return; }
        var champion = fighter.Unit;
        var refusal = champion.IsDead && !spell.WorksWhileDead ? "dead" : slot.Level == 0 ? "not learned" : slot.Sealed ? "sealed by a script" : !slot.IsCharged ? "not charged"
            : _gestures.ContainsKey(fighter) ? "waits for the gesture of another spell" : _host.Time < slot.ReadyAt - .05f ? "not ready"
            : !fighter.CanCast && !spell.WorksWhileDisabled ? "cannot cast now" : IsHeld(fighter) ? "held by a channel" : null;
        // PostponeSpellCast stands in the same class of the server as PostponeOrder, see World._postponed.
        if (_gestures.ContainsKey(fighter)) _next[fighter] = wish;
        if (refusal is not null) { Refused(fighter, wish, spell, refusal); return; }
        var cost = Math.Max(0, spell.ManaCost(slot.Level) + slot.ExtraMana);
        if (fighter.Mana < cost) { Refused(fighter, wish, spell, "not enough mana"); return; }

        Unit? target = null;
        var at = wish.At;
        switch (spell.Aim)
        {
            case Aim.Target:
                if (wish.Target is not { } chosen || !IsAffected(spell.Affects, champion, chosen) || IsLost(champion, chosen))
                {
                    Refused(fighter, wish, spell, wish.Target is null ? "no target" : IsLost(champion, wish.Target) ? "target out of sight" : "not a target for this spell");
                    return;
                }
                (target, at) = (chosen, chosen.Position);
                break;
            case Aim.Self or Aim.SelfArea:
                (target, at) = (champion, champion.Position);
                break;
            case Aim.Cone:
                at = wish.End; // the client gives first the champion's own place, a little late when it walks, then the place of the mouse
                break;
            case Aim.TargetOrLocation when wish.Target is { } aimed && IsAffected(spell.Affects, champion, aimed):
                at = aimed.Position;
                break;
        }
        var cast = new Cast(fighter, spell, wish.Slot, slot.Level, target, at, wish.End, ++_castId, _host.NewId()) { ManaCost = cost };
        var context = ContextOf(cast);
        if (!Allows(spell.Script, "CanCast", context)) { Refused(fighter, wish, spell, "CanCast of the script says no"); return; }
        Run(spell.Script, "AdjustCastInfo", context);
        cast.Cooldown = fighter.HasNoCooldowns ? 0 : CooldownOf(cast, context);

        // Too far: walk there, then cast. A place is held to the range too: between the beta and September 2009 only the range of Clairvoyance changed, from 1200 to 25000,
        // and Flash or Wild Cards have a range of 10000 with another one for the picture. That the champion walks there, rather than casting at the limit, is a guess.
        if ((spell.Aim is Aim.Target or Aim.Area || spell.Aim is Aim.TargetOrLocation or Aim.Location && spell.Kind == CastKind.Instant) && target != champion)
        {
            var reach = cast.Range + (target?.Radius ?? 0);
            if (Vector2.Distance(champion.Position, at) > reach)
            {
                if (!MayMove(champion)) { Refused(fighter, wish, spell, "too far, and cannot walk"); return; }
                Refused(fighter, wish, spell, "too far, walks there first");
                // In the air it goes where it was thrown first.
                if (champion.ThrowSpeed <= 0 && (!wish.Walks || target is not null)) _host.Walk(champion, at);
                _wishes[fighter] = wish with { Walks = champion.ThrowSpeed <= 0 };
                return;
            }
        }
        if (wish.Slot < 4) _soon.Remove(fighter); // another spell was pressed since, and could go first
        if (_wishes.Remove(fighter)) _host.Halt(champion); // it only walked to get there; spells without a gesture do not stop it themselves
        if (target is not null) _host.Reveal(champion, target);
        if (ShowsTheCaster.Contains(spell.Name) && _host.Units.FirstOrDefault(u => u.Kind == UnitKind.Hero && u.Team != champion.Team) is { } other) _host.Reveal(champion, other);
        if (IsJournaled(fighter)) _toWrite.Add((_host.Time, _host.Time + JournalDelay, cast));
        Tell($"{champion.Character} casts {spell.Name}{(target is null ? "" : " on " + target.Character)} at {cast.At.X:0} {cast.At.Y:0}");
        Start(cast);
    }

    /// <summary>
    /// 1.0.0.63 of 17 December 2009: these four "no longer" show their caster to the enemies when cast. For how long they did is not said: as long as an attack does.
    /// </summary>
    private static readonly HashSet<string> ShowsTheCaster = ["EnchantedCrystalArrow", "CannonBarrage", "Destiny", "FallenOne"];

    /// <summary>An enemy in the fog, in the brush or hidden: nobody can choose it, and who walked towards it to cast gives up.</summary>
    private static bool IsLost(Unit caster, Unit target) => target.Team != caster.Team && !target.IsSeenBy(caster.Team);

    /// <summary>
    /// 26 June 2009: "[text not copied]", and no more spells on dead units.
    /// How far is too far is a guess: what the Constants.var of the map leaves to attacks, ar_StopAttackRangeModifier.
    /// </summary>
    private static bool IsOutOfReach(Cast cast) => cast.Spell.Aim == Aim.Target && cast.Target is { } target && target != cast.Caster.Unit
        && (target.IsDead || Vector2.Distance(cast.Caster.Unit.Position, target.Position) > cast.Range + target.Radius + 100);

    private float CooldownOf(Cast cast, Context context)
    {
        var cooldown = cast.Spell.Cooldown(cast.Level);
        if (cast.Spell.Script?.Events.ContainsKey("AdjustCooldown") == true)
        {
            context.Set("BaseCooldown", cooldown);
            context.Set("ReturnValue", null);
            Run(cast.Spell.Script, "AdjustCooldown", context);
            if (context.Get("ReturnValue") is float value) return Math.Max(0, value);
        }
        return cooldown * cast.Caster.CooldownFactor;
    }

    // From the gesture to the effect

    private void Start(Cast cast)
    {
        var (fighter, unit) = (cast.Caster, cast.Caster.Unit);
        StopChannel(fighter, completed: false);
        var instant = cast.Spell.Affects.HasFlag(Affects.Instant);
        if (cast.At != unit.Position) fighter.Facing = Vector2.Normalize(cast.At - unit.Position);
        // Who channels stays there afterwards.
        if (!instant) { if (cast.Spell.ChannelTime > 0) _host.Halt(unit); else _host.Pause(unit); }
        _host.Tell(unit, CastPacket(new Packet(PacketId.CastSpellAns, unit.Id), cast, unit.Position));
        if (instant || cast.Spell.CastTime <= 0) Leave(cast);
        else _gestures[fighter] = (cast, _host.Time + cast.Spell.CastTime);
    }

    /// <summary>The spell leaves the caster: it is paid now, as the client does on its side.</summary>
    private void Leave(Cast cast)
    {
        var fighter = cast.Caster;
        if (fighter.Slots.TryGetValue(cast.Slot, out var slot)) (slot.ReadyAt, slot.Charge) = (_host.Time + cast.Cooldown, 0);
        ShareWait(fighter, cast.Spell);
        fighter.Mana = Math.Max(0, fighter.Mana - cast.ManaCost);
        if (cast.Slot is >= Fighter.ItemSlots and < Fighter.ItemSlots + Fighter.ItemSlotCount) fighter.ItemUsed?.Invoke(cast.Slot);
        ForBuffs(fighter.Unit, "BuffOnSpellCast", c => Describe(c, cast, cast.Target), cast);
        RunCharacter(fighter, "CharOnSpellCast", c => Describe(c, cast, cast.Target), cast);
        EndHiding(fighter.Unit);
        Execute(cast);
    }

    /// <summary>sg_SpellGlobalCooldown and sg_SpellGlobalCooldown_Avatar of Constants.var, in seconds. Patch 0.9.22.16, just after the beta, took them away.</summary>
    private const float CommonWait = .5f, CommonWaitOfSummoner = .25f;

    /// <summary>
    /// After a spell the others must wait a moment too; the file of each spell says whether it starts this wait and whether it shares it.
    /// That the spells of the champion and those of the summoner do not wait for each other is a guess, and so is the start of the wait, when the spell leaves.
    /// </summary>
    private void ShareWait(Fighter fighter, Spell cast)
    {
        if (!fighter.IsChampion || !cast.StartsCommonWait || fighter.HasNoCooldowns) return;
        var wait = cast.IsOfSummoner ? CommonWaitOfSummoner : CommonWait;
        foreach (var (index, slot) in fighter.Slots)
        {
            if (slot.Spell is not { SharesCommonWait: true } spell || spell.IsOfSummoner != cast.IsOfSummoner || slot.Level == 0 || slot.ReadyAt >= _host.Time + wait) continue;
            slot.ReadyAt = _host.Time + wait;
            if (index is < Fighter.ItemSlots + Fighter.ItemSlotCount or >= Fighter.SummonerSlots)
                _host.TellOwner(fighter.Unit, new Packet(PacketId.SetCooldown, fighter.Unit.Id).U8(index < Fighter.SummonerSlots ? index : index - Fighter.SummonerSlots | 0x80).F32(wait));
        }
    }

    private void Execute(Cast cast)
    {
        var (spell, unit) = (cast.Spell, cast.Caster.Unit);
        // Spells that take no unit as their target are cast on oneself: Flash Frost gives its buff to "Target" this way.
        ShowPoint(cast);
        Run(spell.Script, "SelfExecute", ContextOf(cast, spell.Aim is Aim.Target or Aim.TargetOrLocation ? cast.Target : unit));
        if (spell.ChannelTime > 0 && spell.Script is not null)
        {
            _channels[cast.Caster] = new(cast, _host.Time + spell.ChannelTime);
            Run(spell.Script, "ChannelingStart", ContextOf(cast));
            return;
        }
        if (spell.Kind is CastKind.Missile or CastKind.Chain && cast.Target is { } aimed && spell.MissileSpeed > 0)
        {
            if (spell.Kind == CastKind.Chain) PlanChain(cast, aimed);
            _missiles.Add(new(cast, unit.Position) { Target = aimed });
            return;
        }
        if (spell.Kind == CastKind.Line && spell.MissileSpeed > 0)
        {
            var way = cast.At - unit.Position;
            way = way.LengthSquared() > 1 ? Vector2.Normalize(way) : cast.Caster.Facing;
            _missiles.Add(new(cast, unit.Position) { End = unit.Position + way * cast.Range });
            ForBuffs(unit, "BuffOnLaunchMissile", c => { Describe(c, cast, null); c.Set("MissileNetworkID", cast.Missile); c.Set("missileId", cast.Missile); }, cast);
            return;
        }
        foreach (var target in Targets(cast)) HitWith(cast, target);
    }

    private List<Unit> Targets(Cast cast)
    {
        var (spell, unit) = (cast.Spell, cast.Caster.Unit);
        switch (spell.Aim)
        {
            case Aim.Self: return [unit];
            case Aim.Target or Aim.TargetOrLocation: return cast.Target is { IsDead: false } target ? [target] : [];
            case Aim.Area: return Around(unit, cast.At, spell.Radius, spell.Affects);
            case Aim.SelfArea: return Around(unit, unit.Position, spell.Radius, spell.Affects);
            case Aim.Cone:
                // As the client marks who stands in a cone (0x71e900): the middle of the unit is no farther than the cone is long, and no more than
                // its reach outside either side. CastConeAngle is the angle on each side of the middle.
                var middle = cast.At - unit.Position;
                middle = middle.LengthSquared() > 1 ? Vector2.Normalize(middle) : cast.Caster.Facing;
                var (sin, cos) = MathF.SinCos(spell.ConeAngle * MathF.PI / 180);
                return [.. Around(unit, unit.Position, spell.ConeDistance, spell.Affects).Where(u =>
                {
                    var to = u.Position - unit.Position;
                    var (along, aside) = (Vector2.Dot(to, middle), MathF.Abs(to.X * middle.Y - to.Y * middle.X));
                    var reach = Reach(u);
                    return along > -reach && aside * cos - along * sin < reach;
                })];
            default: return [];
        }
    }

    /// <summary>
    /// Who stands in a round area, as the client of the beta finds them for ForEachUnitInTargetArea (0x71e630): the middle of the unit is inside, its
    /// size does not count. An area that names no kind of unit is for all but buildings, one that names no side is for all sides (0x71e6d0).
    /// </summary>
    private List<Unit> Around(Unit caster, Vector2 center, float radius, Affects affects)
    {
        if ((affects & (Affects.AnyKind | Affects.Buildings)) == 0) affects |= Affects.AnyKind;
        if ((affects & Affects.AnySide) == 0) affects |= Affects.AnySide;
        return [.. _host.Units.Where(u => Vector2.Distance(u.Position, center) <= radius && IsAffected(affects, caster, u)).OrderBy(u => Vector2.DistanceSquared(u.Position, center))];
    }

    private bool IsAffected(Affects affects, Unit caster, Unit unit)
    {
        if (unit.IsDead && !affects.HasFlag(Affects.Dead)) return false;
        if (unit == caster && affects.HasFlag(Affects.AlwaysSelf)) return true;
        if (unit == caster && affects.HasFlag(Affects.NotSelf)) return false;
        if (!affects.HasFlag(unit.Team == caster.Team ? Affects.Friends : unit.Team is Team.Order or Team.Chaos ? Affects.Enemies : Affects.Neutral)) return false;
        if (unit != caster && Known(unit) is { } fighter && (!fighter.Targetable || fighter.Is("NoTarget"))) return false;
        if (affects.HasFlag(Affects.LaneMinionsOnly) && unit.Birth is null) return false;
        return affects.HasFlag(unit.Kind switch { UnitKind.Hero => Affects.Heroes, UnitKind.Turret => Affects.Turrets, UnitKind.Inhibitor or UnitKind.Nexus => Affects.Buildings, _ => Affects.Minions });
    }

    private void HitWith(Cast cast, Unit target)
    {
        cast.Hits++;
        if (target != cast.Caster.Unit)
        {
            ForBuffs(cast.Caster.Unit, "BuffOnSpellHit", c => Describe(c, cast, target), cast);
            ForBuffs(target, "BuffOnBeingSpellHit", c => { Describe(c, cast, target); c.Set("Attacker", cast.Caster.Unit); }, cast);
        }
        ShowHit(cast, target);
        var health = target.Health;
        var before = _hit;
        _hit = (cast, target);
        Run(cast.Spell.Script, "TargetExecute", ContextOf(cast, target));
        _hit = before;
        if (!cast.IsAttack && IsJournaled(cast.Caster)) cast.Touched.Add($"{target.Character} {target.Health - health:+0;-0;0}");
    }

    /// <summary>
    /// The two effects that the file of a spell gives for a hit, and the one for the place it is cast at. The client draws the first two by itself for an
    /// attack alone (SpellManager::CastSpell); for a spell this was the work of the server: its functions, such as DrawDefaultHitEffects, are still in
    /// the client with nothing inside. An effect that the script shows too is left to the script; how the game kept them apart is not known.
    /// </summary>
    private void ShowHit(Cast cast, Unit target)
    {
        if (cast.IsAttack) return;
        var (spell, from) = (cast.Spell, cast.Caster.Unit);
        if (spell.HitEffect is { } hit && !Shows(spell, hit))
        {
            // On the bone of the file, or on the side of the target that faces the caster.
            var side = target.Position == from.Position ? target.Position : target.Position + Vector2.Normalize(from.Position - target.Position) * target.Radius;
            if (spell.HitBone.Length > 0) ShowEffect(hit, 0, target, null, null, spell.HitBone, "");
            else ShowEffect(hit, UnboundEffect, target, null, side, "", "");
        }
        // Parley and Shadow Bolt name the same effect twice: it is seen once.
        if (spell.AfterEffect is { } after && !SameEffect(after, spell.HitEffect) && !Shows(spell, after)) ShowEffect(after, 0, target, null, null, "", "");
    }

    private void ShowPoint(Cast cast)
    {
        if (cast.Spell.PointEffect is { } effect && !Shows(cast.Spell, effect)) ShowEffect(effect, 0, null, null, cast.At, "", "");
    }

    private static bool Shows(Spell spell, string effect)
    {
        static IEnumerable<Block> All(IEnumerable<Block> blocks) => blocks.SelectMany(b => All(b.Inner).Prepend(b));
        // What it shows on the caster at a hit is not for the target: Imbue shows its light on Taric itself, and leaves that of the target to the file.
        return spell.Script is { } script && script.Events.SelectMany(e => All(e.Value).Where(b => e.Key != "TargetExecute" || b.Params.GetValueOrDefault("BindObjectVar") as string != "Owner"))
            .Any(b => b.Kind == "SpellEffectCreate" && SameEffect(effect, b.Params.GetValueOrDefault("EffectName") as string));
    }

    /// <summary>Scripts write a name with its ending or without: DefensiveBallCurl_buf is DefensiveBallCurl_buf.troy in the file of the spell.</summary>
    private static bool SameEffect(string one, string? other) => Path.GetFileNameWithoutExtension(one).Equals(Path.GetFileNameWithoutExtension(other), StringComparison.OrdinalIgnoreCase);

    // Time

    public void Update()
    {
        var now = _host.Time;
        var seconds = now - _last;
        _last = now;
        // Some of these scripts count the champions of each side, so they wait until all are there.
        foreach (var fighter in _newcomers) RunCharacter(fighter, "CharOnActivate");
        _newcomers.Clear();
        EndHelpers();
        EndEffects(now);

        foreach (var (fighter, (cast, at)) in _gestures.ToArray())
        {
            // A stun or a silence does not end a gesture that has begun. The client's own loop (SpellCaster_Client::Update, 0x674100) ends one when the caster is gone or
            // the target dead, and never looks at what the caster may do; of the later game the wiki says "[text not copied]".
            // That the server of the beta did the same is deduced. A channel ends at its first moment.
            var canceled = fighter.Unit.IsDead && !cast.Spell.WorksWhileDead || now >= at && IsOutOfReach(cast);
            if (canceled) _host.Tell(fighter.Unit, new Packet(PacketId.InstantStopAttack, fighter.Unit.Id).U8(ForcedStop));
            else if (now < at) continue;
            _gestures.Remove(fighter);
            if (_next.Remove(fighter, out var next) && !canceled) _then.Add((fighter, next));
            if (!canceled) Leave(cast);
            else cast.Touched.Add("stopped before the end of its gesture");
        }
        // The first spell has just left, and all the others must wait half a second now. Asked for at once the second one would be refused each time, and lost.
        // That it is kept until then is deduced: else there would be no use in keeping it at all.
        foreach (var (fighter, wish) in _then)
            if (fighter.Slots.TryGetValue(wish.Slot, out var slot) && slot.ReadyAt - now is > 0 and <= CommonWait + .01f) _soon[fighter] = wish;
            else TryAgain(fighter, wish);
        _then.Clear();
        foreach (var (fighter, wish) in _soon.ToArray())
        {
            if (fighter.Slots.TryGetValue(wish.Slot, out var slot) && slot.ReadyAt > now) continue;
            _soon.Remove(fighter);
            TryAgain(fighter, wish);
        }
        foreach (var (fighter, wish) in _wishes.ToArray())
            if (fighter.Unit.IsDead || wish.Target is { } sought && (sought.IsDead || IsLost(fighter.Unit, sought))) _wishes.Remove(fighter);
            else Try(fighter, wish);
        WriteJournal();
        foreach (var missile in _missiles.ToArray()) Fly(missile, seconds);
        _missiles.RemoveAll(m => m.Gone);
        foreach (var (_, caster, missile) in _ended.Where(e => e.At <= now)) _host.Tell(caster, new Packet(PacketId.DestroyClientMissile, missile));
        _ended.RemoveAll(e => e.At <= now);
        foreach (var (_, cast) in _routes.Where(r => r.At <= now)) _host.Tell(cast.Caster.Unit, RoutePacket(cast));
        _routes.RemoveAll(r => r.At <= now);
        foreach (var (fighter, channel) in _channels.ToArray())
        {
            if (channel.Stopped) continue;
            // "Silence no longer interrupts channels", 11 April 2009. The script of Teleport ends by itself.
            if (fighter.Unit.IsDead || !fighter.MayChannel) StopChannel(fighter, completed: false);
            else if (now >= channel.EndsAt - Late) StopChannel(fighter, completed: true);
            else Run(channel.Cast.Spell.Script, "ChannelingUpdateActions", ContextOf(channel.Cast));
        }
        foreach (var fighter in _fighters.Values.ToArray()) Update(fighter, now, seconds);
        if (now >= _nextGold)
        {
            _nextGold += AmbientGoldPeriod;
            foreach (var fighter in _fighters.Values) if (fighter.IsChampion) fighter.Gold += AmbientGold + GoldForAbsentMate * MatesAway(fighter.Unit.Team) + fighter["FlatGoldPer10Mod"] * AmbientGoldPeriod / 10;
        }
        foreach (var unit in _fighters.Keys.Where(u => u is { IsDead: true, Kind: not UnitKind.Hero } && !_host.Units.Contains(u)).ToArray()) _fighters.Remove(unit);
    }

    private void Update(Fighter fighter, float now, float seconds)
    {
        var unit = fighter.Unit;
        if (unit.Path.Count > 0 && unit.Path[0] != unit.Position) fighter.Facing = Vector2.Normalize(unit.Path[0] - unit.Position);
        foreach (var buff in fighter.Buffs.ToArray())
        {
            if (buff.Removed) continue;
            if (buff.Grows && now >= buff.NextGrowth) UpdateStats(fighter, now); // also just before its end
            if (now >= buff.EndsAt - Late) { Remove(buff); continue; }
            if (now >= buff.ToldEnd - RenewalMargin) TellRenewal(buff, buff.EndsAt - now);
            if (now < buff.NextUpdate) continue;
            buff.NextUpdate = now + (buff.Period > 0 ? buff.Period : BuffPeriod);
            Run(buff.Script, "BuffOnUpdateActions", ContextOf(buff));
        }
        if (fighter.IsChampion && !unit.IsDead)
        {
            // Constants.var: the spawn point gives back 8.5 % of the mana a second within 1100.
            var fountain = Vector2.Distance(unit.Position, _host.SpawnOf(unit.Team)) <= 1100 ? .085f * fighter.MaxMana : 0;
            fighter.Mana = Math.Clamp(fighter.Mana + (fighter.ManaRegen + fountain) * seconds, 0, fighter.MaxMana);
        }
        if (float.IsPositiveInfinity(unit.HitAt)) fighter.Swings.RemoveAll(s => s.LeavesAt > now); // broken off
        foreach (var swing in fighter.Swings.ToArray()) if (now >= swing.LeavesAt) Launch(unit, swing);
        // An attack that flies in a line hits whatever stands in its way.
        foreach (var swing in fighter.Swings)
        {
            if (swing.Flies || now < swing.LeavesAt || swing.Cast is not { Spell: { Kind: CastKind.Line, MissileSpeed: > 0 } } cast) continue;
            swing.Flies = true;
            var way = swing.Target.Position - unit.Position;
            _missiles.Add(new(cast, unit.Position) { End = unit.Position + (way.LengthSquared() > 1 ? Vector2.Normalize(way) : fighter.Facing) * cast.Range });
        }
        if (ConditionsMet && fighter.IsChampion && !unit.IsDead && now >= fighter.NextTrial) { fighter.NextTrial = now + StatsPeriod; MeetConditions(fighter); }
        if (fighter.StatsChanged || now >= fighter.NextStats) UpdateStats(fighter, now);
        if (!fighter.Is("Feared")) fighter.FearPlace = null;
        if (fighter.IsLed && !unit.IsDead) Lead(fighter, now);
        if (fighter.IsChampion) ShowChampion(fighter); else if (unit.Kind is UnitKind.Minion or UnitKind.Monster) ShowMinion(fighter);
    }

    /// <summary>For trials only: every condition of a spell is met all the time.</summary>
    public bool ConditionsMet { get; set; }

    /// <summary>In trials, what the pictures of the client are compared with.</summary>
    private void Tell(string what) { if (ConditionsMet) Log.Write("trial", what); }

    private readonly Dictionary<Unit, float> _wounded = [];

    /// <summary>For trials: the champion starts with a part of its health, such as .35, and is not healed when it gets low.</summary>
    public void Prepare(Unit champion, float health) { if (health > 0) _wounded[champion] = health; }

    private void MeetConditions(Fighter fighter)
    {
        foreach (var slot in fighter.Slots.Values) slot.Charge = 99;
        var unit = fighter.Unit;
        if (unit.Health < unit.MaxHealth * .3f && !_wounded.ContainsKey(unit)) unit.Health = unit.MaxHealth; // a trial is not to end with a death
        Tell($"{unit.Character} is at {unit.Position.X:0} {unit.Position.Y:0}, health {unit.Health:0}, mana {fighter.Mana:0}, "
            + $"speed {unit.Speed:0}, attack {unit.AttackDamage:0.0}, power {fighter.AbilityPower:0}, resist {fighter.MagicResist:0}, haste {fighter.AttackHaste:0.00}, gold {fighter.Gold:0}, experience {fighter.Experience:0}");
        if (_wounded.GetValueOrDefault(unit) is > 0 and var part) (unit.Health, _wounded[unit]) = (unit.MaxHealth * part, 0);
        foreach (var (spell, buff) in new[] { ("CounterStrike", "CounterStrikeCanCast"), ("ForcePulse", "ForcePulseCanCast"), ("MaliceAndSpite", "MaliceandSpiteCanCast"), ("Bloodlust", "Bloodlust") })
            if (fighter.Slots.Values.Any(s => s.Level > 0 && s.Spell?.Name.Equals(spell, StringComparison.OrdinalIgnoreCase) == true) && fighter.CountBuffs(buff) == 0)
                GiveBuff(fighter.Unit, fighter.Unit, buff, 60);
    }

    private void UpdateStats(Fighter fighter, float now)
    {
        fighter.StatsChanged = false;
        fighter.NextStats = now + StatsPeriod;
        fighter.Reset();
        foreach (var (stat, (atOnce, perLevel)) in fighter.Runes) fighter.Add(stat, atOnce + perLevel * fighter.Level);
        foreach (var buff in fighter.Buffs.ToArray())
        {
            if (buff.Removed) continue;
            // A buff that adds for good at each update does so once per period of its own.
            if (buff.Grows)
            {
                if (now < buff.NextGrowth) continue;
                buff.NextGrowth += buff.Period;
            }
            Run(buff.Script, "BuffOnUpdateStats", ContextOf(buff));
        }
        foreach (var (index, slot) in fighter.Slots)
        {
            if (index >= 4 || slot is not { Level: > 0, Spell: { Script: { } script } spell }) continue;
            var cast = new Cast(fighter, spell, index, slot.Level, fighter.Unit, fighter.Unit.Position, fighter.Unit.Position, 0, 0);
            Run(script, "UpdateSelfBuffStats", ContextOf(cast, memory: slot.Memory));
            Run(script, "UpdateSelfBuffActions", ContextOf(cast, memory: slot.Memory));
            slot.Allowed = slot.IsCharged && Allows(script, "CanCast", ContextOf(cast));
        }
        RunCharacter(fighter, "UpdateSelfBuffStats");
        if (now < fighter.Unit.HastedUntil) fighter.Add("PercentMultiplicativeMovementSpeedMod", SummonersRift.SuperMinionHaste);
        RunCharacter(fighter, "UpdateSelfBuffActions");
        fighter.Apply();
    }

    private const float FearPeriod = 1, FearWander = 500; // TimerFeared and FEAR_WANDER_DISTANCE of Hero and Minion

    /// <summary>Fear makes a unit wander, taunt makes it attack the one who taunted.</summary>
    private void Lead(Fighter fighter, float now)
    {
        if (now < fighter.Unit.NextThought || fighter.Unit.Kind == UnitKind.Monster) return; // monsters: Monsters.Think
        fighter.Unit.NextThought = now + (fighter.Is("Feared") ? FearPeriod : .5f);
        if (fighter.Is("Taunted") && fighter.Buffs.FirstOrDefault(b => b.Type == "BUFF_Taunt")?.Caster is { IsDead: false } caster) _host.Attack(fighter.Unit, caster);
        else if (fighter.Is("Feared"))
        {
            // Hero and Minion: every second a new point around the place where the fear began. That it can be anywhere within the distance is a guess.
            var place = fighter.FearPlace ??= fighter.Unit.Position;
            var (y, x) = MathF.SinCos(Random.Shared.NextSingle() * MathF.Tau);
            _host.Walk(fighter.Unit, _host.Nearest(place + new Vector2(x, y) * FearWander * Random.Shared.NextSingle()));
        }
    }

    private void Fly(Missile missile, float seconds)
    {
        var (cast, spell) = (missile.Cast, missile.Cast.Spell);
        var step = spell.MissileSpeed * seconds;
        var caster = cast.Caster.Unit;
        if (spell.Kind != CastKind.Line)
        {
            var target = missile.Target!;
            var left = Vector2.Distance(missile.Position, target.Position);
            if (left > step) { missile.Position += (target.Position - missile.Position) * (step / left); return; }
            missile.Position = target.Position;
            missile.Gone = true;
            missile.Last = target;
            missile.Hit.Add(target);
            if (!target.IsDead) HitWith(cast, target);
            if (spell.Kind == CastKind.Chain) Jump(missile);
            if (missile.Gone) EndMissile(missile);
            return;
        }

        if (missile.Returning) missile.End = caster.Position;
        var (from, distance) = (missile.Position, Vector2.Distance(missile.Position, missile.End));
        var arrives = distance <= step;
        missile.Position = arrives ? missile.End : from + (missile.End - from) * (step / distance);
        // Who is met first is hit first: several can be passed in one step.
        foreach (var (unit, _) in _host.Units.Select(u => (Unit: u, Met: Meets(u, from, missile.Position, spell.LineWidth))).Where(m => m.Met >= 0).OrderBy(m => m.Met).ToArray())
        {
            if (missile.Gone) break;
            if (missile.Hit.Contains(unit) || unit == caster || !IsAffected(spell.Affects, caster, unit)) continue;
            // 0.9.22.15: skill shots do not hit invisible units. One that the caster's team sees is not invisible to it.
            if (IsHidden(unit) && !unit.IsSeenBy(caster.Team) && unit.Team != caster.Team) continue;
            missile.Hit.Add(unit);
            HitWith(cast, unit);
        }
        if (!arrives || missile.Gone) { if (missile.Gone) EndMissile(missile); return; }
        if (spell.ComesBack && !missile.Returning)
        {
            missile.Returning = true;
            missile.Hit.Clear();
            return;
        }
        missile.Gone = true;
        EndMissile(missile);
    }

    private float Reach(Unit unit) => ModelRadius.Of(unit) * (Known(unit)?.Size ?? 1);

    /// <summary>
    /// The part of this step, from 0 to 1, after which a line meets a unit; less than 0 when it does not. The width is that of the client, which has the same test to show the hit
    /// (obj_SpellLineMissile::UpdateProjectile, 0x7070e6 and 0x40c930): LineWidth on each side, and no round ends. The client leaves out the way the unit makes in the same step, so
    /// that one who walks towards the missile can be passed without being touched, about one time in four at the speed of a champion. Here both move: that is ours.
    /// </summary>
    private float Meets(Unit unit, Vector2 from, Vector2 to, float width)
    {
        const float jump = 100; // no way on foot or thrown is that long in one step: the unit was put there
        var way = to - from;
        if (way.LengthSquared() < .01f) return -1;
        way = Vector2.Normalize(way);
        var before = Vector2.Distance(unit.Before, unit.Position) < jump ? unit.Before : unit.Position;
        float ahead = Vector2.Dot(before - from, way), left = Vector2.Dot(unit.Position - to, way);
        if (ahead < 0 || left > 0) return -1;
        var part = ahead - left > 0 ? ahead / (ahead - left) : 0;
        return Vector2.Distance(Vector2.Lerp(before, unit.Position, part), Vector2.Lerp(from, to, part)) < width + Reach(unit) ? part : -1;
    }

    /// <summary>
    /// The client flies a chain by itself, from one target to the next, plays each hit and ends the missile: it only has to be told all the targets once
    /// (obj_SpellChainMissile::UpdateProjectile). Without that list it waits for it after the first target and flies on for ever. So the targets are chosen when the
    /// missile leaves; one that dies before its turn is still flown to, unhurt. The client takes the list only once its missile is there: see <see cref="RouteTold"/>.
    /// ChainMissileParameters of the script: how many targets, and which may be hit again.
    /// </summary>
    private void PlanChain(Cast cast, Unit first)
    {
        var (spell, caster, route, from) = (cast.Spell, cast.Caster.Unit, cast.Route, first.Position);
        route.Add(first);
        if (spell.Script?.Values.GetValueOrDefault("ChainMissileParameters") is not Dictionary<string, object?> rules) rules = [];
        bool Rule(string name) => rules.GetValueOrDefault(name) is float and not 0 or true;
        foreach (var delay in RouteTold) _routes.Add((_host.Time + delay, cast));
        var most = Math.Min(MostTargets, Value(rules.GetValueOrDefault("MaximumHits"), cast.Level));
        while (route.Count < most)
        {
            var next = Around(caster, from, spell.BounceRadius, spell.Affects | (Rule("CanHitCaster") ? Affects.AlwaysSelf : 0))
                .FirstOrDefault(u => u != route[^1] && (u != caster || Rule("CanHitCaster")) && (Rule("CanHitSameTarget") || !route.Contains(u)));
            if (next is null) break;
            route.Add(next);
            from = next.Position;
        }
    }

    private static Packet RoutePacket(Cast cast)
    {
        var packet = new Packet(PacketId.ChainTargets, cast.Missile).U32((uint)cast.Route.Count).U32(cast.Caster.Unit.Id);
        for (var i = 0; i < MostTargets; i++) packet.U32(i < cast.Route.Count ? cast.Route[i].Id : 0);
        return packet;
    }

    private static void Jump(Missile missile)
    {
        if (++missile.Jumps >= missile.Cast.Route.Count) return;
        missile.Gone = false;
        missile.Target = missile.Cast.Route[missile.Jumps];
    }

    private void EndMissile(Missile missile)
    {
        var cast = missile.Cast;
        ForBuffs(cast.Caster.Unit, "BuffOnMissileEnd", c =>
        {
            Describe(c, cast, missile.Last);
            c.Set("MissileEndPosition", missile.Position);
        }, cast);
        // It plays the sound of the hit when its own missile gets there, a little after ours: told at once, it would drop the missile without a sound.
        // A line goes on behind its target until it is told, and one that hits at once may not have left yet for the client, so it is told twice.
        foreach (var delay in cast.Spell.Kind switch { CastKind.Line => LineEnds, _ => [] }) _ended.Add((_host.Time + delay, cast.Caster.Unit, cast.Missile));
    }

    private void StopChannel(Fighter fighter, bool completed)
    {
        if (!_channels.Remove(fighter, out var channel)) return;
        channel.Stopped = true;
        var script = channel.Cast.Spell.Script;
        Run(script, completed ? "ChannelingSuccessStop" : "ChannelingCancelStop", ContextOf(channel.Cast));
        Run(script, "ChannelingStop", ContextOf(channel.Cast));
        // Recall leaves its light to end by itself when it succeeds: it must not be shown again later.
        foreach (var effect in channel.Cast.Vars.Values.OfType<uint>()) _lasting.Remove(effect);
        // Infinite Duress ends with its sixth blow, before its time: the client must hear of it, or it refuses the attack that follows with "Cant move while channeling!".
        if (!completed || _host.Time < channel.EndsAt - Late) _host.Tell(fighter.Unit, new Packet(PacketId.InstantStopAttack, fighter.Unit.Id).U8(ForcedStop));
        if (completed) foreach (var target in Targets(channel.Cast)) if (script!.Events.ContainsKey("TargetExecute")) HitWith(channel.Cast, target);
    }

    // Damage

    /// <summary>The basic attack of a unit lands.</summary>
    public void AttackLands(Unit source, Unit target)
    {
        bool? critical = null;
        if (Known(source) is { } attacker && attacker.Swings.FindIndex(s => s.Target == target) is >= 0 and var at)
        {
            var swing = attacker.Swings[at];
            Launch(source, swing);
            attacker.Swings.Remove(swing);
            if (swing.Flies) return;
            critical = swing.IsCritical;
            if (swing.Cast is { } cast)
            {
                HitWith(cast, target);
                if (cast.Spell.Kind != CastKind.Chain || cast.Spell.MissileSpeed <= 0) return;
                var missile = new Missile(cast, target.Position) { Last = target, Gone = true };
                missile.Hit.Add(target);
                Jump(missile);
                if (!missile.Gone) _missiles.Add(missile);
                return;
            }
        }
        Damage(source, target, source.AttackDamage, "PHYSICAL_DAMAGE", "DAMAGESOURCE_ATTACK", critical: critical);
    }

    /// <summary>
    /// How fast the missile of the attack that leaves now flies. An attack shown as a spell of its own flies at the speed in the file of that spell, and that is what the client
    /// goes by: 1200 for the FrostArrow of Ashe, against 2000 for her plain arrow.
    /// </summary>
    public float ShotSpeed(Unit source, Unit target) =>
        Known(source)?.Swings.LastOrDefault(s => s.Target == target) is { } swing && ShownAs(swing) is { Spell.MissileSpeed: > 0 } shown ? shown.Spell.MissileSpeed : source.MissileSpeed;

    private static Cast? ShownAs(Swing swing) => swing.Look ?? (swing.Cast is { Slot: not BasicAttackSlot } own ? own : null);

    /// <summary>The attack leaves. One that was broken off before has used up nothing: the picked card of Twisted Fate waits for the next.</summary>
    private void Launch(Unit source, Swing swing)
    {
        if (swing.HasLeft) return;
        swing.HasLeft = true;
        // A card picked while the arm was already up: this attack is still a plain one, and the card stays for the next.
        if (swing.Cast is null or { Slot: BasicAttackSlot } && Known(source)?.AttackSlot is not null) return;
        if (swing.Cast is { } own) NoteThrow(own.Caster, own);
        ForBuffs(source, "BuffOnLaunchAttack", c => c.Set("Target", swing.Target));
        if (swing.Cast is { Spell: { Kind: CastKind.Chain, MissileSpeed: > 0 } } cast) PlanChain(cast, swing.Target);
    }

    /// <summary>Before the gesture of a basic attack.</summary>
    public void AttackStarts(Unit source, Unit target)
    {
        ForBuffs(source, "BuffOnPreAttack", c => c.Set("Target", target));
        if (Known(source) is { } fighter)
        {
            if (target.Position != source.Position) fighter.Facing = Vector2.Normalize(target.Position - source.Position);
            fighter.Swings.RemoveAll(s => s.LeavesAt > _host.Time || s.Target.IsDead); // an attack broken off before the blow
            Cast? cast = null;
            // Some attack spells have a price of their own, such as Ricochet with its "6 Mana per Attack". Without the mana the attack is a plain one.
            if (fighter.AttackSlot is { } index && fighter.Slots.GetValueOrDefault(index)?.Spell is { Script: not null } spell && spell.ManaCost(fighter.AttackLevel) is var price && fighter.Mana >= price)
            {
                fighter.Mana -= price;
                cast = new Cast(fighter, spell, index, fighter.AttackLevel, target, target.Position, target.Position, ++_castId, _host.NewId()) { IsAttack = true, ManaCost = price };
            }
            else if (fighter.BasicAttack is { } own) cast = new Cast(fighter, own, BasicAttackSlot, 1, target, target.Position, target.Position, ++_castId, 0) { IsAttack = true };
            var lucky = IsLucky(source, target);
            if (cast is not null) cast.IsCritical = lucky;
            // The beta names an attack for the critical blows of five champions, with its own gesture, missile and hit.
            // Those of Singed (the hit) and Alistar (MinotaurCriticalAttack_cas, in the .fx file of the gesture) name an effect the client does not have
            // and draws another one for: theirs stays the plain attack.
            var look = lucky && cast is null && _data.Character(source.Character).Text("Data*CriticalAttack") is { Length: > 0 } name && name != "MinotaurCriticalAttack" && _library.Find(name) is { } named && (named.HitEffect is null || _library.ClientHasEffect(named.HitEffect))
                ? new Cast(fighter, named, BasicAttackSlot, 1, target, target.Position, target.Position, ++_castId, _host.NewId()) { IsAttack = true } : null;
            fighter.Swings.Add(new(target, _host.Time + source.AttackWindup, cast) { IsCritical = lucky, Look = look });
        }
        if (Known(source) is { IsChampion: true }) Tell($"{source.Character} attacks {target.Character}, the blow leaves after {source.AttackWindup:0.000}, the next after {source.AttackDelay:0.000}");
    }

    /// <summary>
    /// What the client is shown for an attack: a spell of its own, or null for the plain attack, whose only gesture is the one its file names. The client could take
    /// others (ExtraAttack1 to 3, CritAttack and so on, FillBasicAttackNames), but the beta gives none to anybody. Attack2 and Crit of Animations.ini are not for us to
    /// play over it: the client ends the plain gesture then, and with it the second one, a third of a second later.
    /// </summary>
    public Packet? AttackPacket(Unit source) =>
        Known(source)?.Swings.LastOrDefault() is { } swing && ShownAs(swing) is { } cast
            ? CastPacket(new Packet(PacketId.CastSpellAns, source.Id), cast, source.Position) : null;

    private bool IsLucky(Unit source, Unit target) =>
        Known(source) is { } attacker && (attacker.IsChampion || source.Kind == UnitKind.Monster) && target.Kind != UnitKind.Turret && Random.Shared.NextSingle() < attacker.CritChance;

    public void Damage(Unit source, Unit target, float amount, string type, string from, Cast? cast = null, bool? critical = null)
    {
        if (target.IsDead) return;
        var (attacker, victim) = (Known(source), Known(target));
        var isAttack = from == "DAMAGESOURCE_ATTACK";
        var result = "HIT_Normal";
        if (isAttack && attacker is not null)
        {
            // Turrets too: the patch of 29 September 2009, "[text not copied]", is what put SetDodgePiercing in their scripts.
            if (Random.Shared.NextSingle() < attacker["FlatMissChanceMod"]) result = "HIT_Miss";
            else if (victim is not null && Random.Shared.NextSingle() < victim.Dodge) result = "HIT_Dodge";
            else if (critical ?? (cast is { IsAttack: true, IsCritical: { } decided } && cast.Target == target ? decided : IsLucky(source, target))) (result, amount) = ("HIT_Critical", amount * attacker.CritDamage);
            if (result is "HIT_Miss" or "HIT_Dodge") amount = 0;
        }

        // Scripts may change the amount on its way.
        void Pass(Unit unit, string name)
        {
            if (Known(unit) is not { } fighter) return;
            // In the beta, effects on hit also work when the attack is dodged or misses: the patch of 2 September 2009 took that away, and wrote it into the scripts.
            var told = name == "OnHitUnit" && result is "HIT_Miss" or "HIT_Dodge" ? "HIT_Normal" : result;
            void Fill(Context c)
            {
                c.Set("Attacker", source); c.Set("Target", target); c.Set("DamageAmount", amount); c.Set("DamageType", new ScriptName(type)); c.Set("HitResult", new ScriptName(told));
                c.DamageSource = from;
            }
            void Take(Context c) { if (c.Get("DamageAmount") is float value) amount = value; if (c.Get("HitResult") is ScriptName hit && hit.Text != told) result = hit.Text; }
            ForBuffs(unit, "Buff" + name, Fill, cast, Take);
            RunCharacter(fighter, "Char" + name, Fill, cast, Take);
        }
        if (isAttack)
        {
            Pass(source, "OnHitUnit");
            Pass(target, "OnBeingHit");
            if (victim is not null && amount > 0) Charge(victim, "Tantrum");
        }
        if (result is "HIT_Miss" or "HIT_Dodge")
        {
            if (result == "HIT_Dodge" && victim is not null) RunCharacter(victim, "CharOnDodge", c => c.Set("Attacker", source), cast);
            Tell($"{target.Character} is not hurt by {source.Character}: {result}");
            _host.Hurt(source, target, 0, result == "HIT_Dodge" ? HitResult.Dodge : HitResult.Miss, isAttack);
            return;
        }

        // Ours, for Enfeeble of Tabu. What Tattoo passes on was already paid for by whoever dealt it, and Astral Beam "[text not copied]".
        if ((type, from) is not ("TRUE_DAMAGE", "DAMAGESOURCE_REACTIVE" or "DAMAGESOURCE_INTERNALRAW")) amount *= 1 + (attacker?["PercentDamageDealtMod"] ?? 0);
        if (type != "TRUE_DAMAGE")
        {
            var isMagic = type == "MAGIC_DAMAGE";
            var resist = isMagic ? victim?.MagicResist ?? DataOf(target).Number("Data*SpellBlock") : target.Armor;
            // What is ignored never goes below zero. 1.0.0.86 of 1 June 2010: "[text not copied]".
            if (resist > 0 && attacker is not null)
                resist = Math.Max(0, resist * (1 - Math.Min(1, attacker[isMagic ? "PercentMagicPenetrationMod" : "PercentArmorPenetrationMod"])) - attacker[isMagic ? "FlatMagicPenetrationMod" : "FlatArmorPenetrationMod"]);
            amount *= resist >= 0 ? 100 / (100 + resist) : 2 - 100 / (100 - resist);
            if (victim is not null)
            {
                amount = amount * (1 - victim[isMagic ? "PercentMagicReduction" : "PercentPhysicalReduction"]) - victim[isMagic ? "FlatMagicReduction" : "FlatPhysicalReduction"];
                if (victim.Is(isMagic ? "MagicImmune" : "PhysicalImmune")) amount = 0;
            }
        }
        var kills = from == "DAMAGESOURCE_INTERNALRAW";
        if (victim?.Is("Invulnerable") == true && !kills)
        {
            _host.Hurt(source, target, 0, HitResult.Invulnerable, isAttack);
            return;
        }
        if (target.Invulnerable && !kills || target.IsProtected && source != target) return;
        amount = Math.Max(0, amount) * World.DamageRatio(source, target);
        // After armor and resistance: Undying Rage and Guardian Angel set the damage to the health left minus one here.
        if (amount > 0) Pass(target, "OnPreDamage");
        if (amount > 0)
        {
            target.Invulnerable = false;
            RememberHurt(source, target, amount, type);
            Tell($"{source.Character} hurts {target.Character}: {amount:0.#} {type} {from}");
            _host.Hurt(source, target, amount, result == "HIT_Critical" ? HitResult.Critical : HitResult.Normal, isAttack);
            // Not on a turret, an inhibitor or a nexus: CanBeAffectedByLifesteal of the client is false for turrets (0x435120) and for all that is no AI unit, true for the others (0x4021c0).
            if (isAttack && attacker?["PercentLifeStealMod"] is > 0 and var steal && !source.IsDead && !target.IsBuilding) Heal(source, amount * steal);
        }
        Pass(source, "OnDealDamage");
        if (!target.IsDead) Pass(target, "OnTakeDamage");
    }

    public float Heal(Unit unit, float amount)
    {
        if (unit.IsDead) return 0;
        if (amount > 0) ForBuffs(unit, "BuffOnHeal", c => c.Set("Health", amount), after: c => { if (c.Get("ReturnValue") is float left) amount = left; });
        if (amount >= 1 && unit.Kind == UnitKind.Hero) Tell($"{unit.Character} is healed by {amount:0.#}");
        unit.Health = Math.Clamp(unit.Health + amount, 1, unit.MaxHealth);
        return amount;
    }

    /// <summary>
    /// A killed champion is worth 60 % of what its next level would have cost, shared equally by the champions near. Worked out from four numbers shown in official
    /// videos of August and September 2009: 855 for a level 10, 285 each for three; 253 each for four at level 13; 341 each for three at level 14.
    /// Level 18 has no next level: that it is worth as much as 17 is a guess.
    /// </summary>
    private const float ChampionExperienceShare = .6f;
    private float ExperienceOf(Fighter champion)
    {
        var level = Math.Clamp(champion.Level, 1, Fighter.MaxLevel - 1);
        return ChampionExperienceShare * (_experience[level] - _experience[level - 1]);
    }

    /// <summary>What the two elders wear and leave to a hero.</summary>
    private static bool IsSigil(string? buff) => buff is "CrestoftheAncientGolem" or "BlessingoftheLizardElder";

    /// <summary>The world reports each death once: scripts first, then gold and experience. What a summoned unit kills counts for its master.</summary>
    public void Died(Unit unit, ref Unit killer)
    {
        // A helper of a spell ends its own life when its work is done. That is no kill of its master: Cho'Gath would be healed by each Rupture and Karthus given mana by each Lay Waste.
        var isOver = unit.Summoning is not null && killer == unit;
        var given = Known(killer)?.GoldGoesTo;
        var pet = killer is { Summoning.IsPet: true } ? killer : null;
        var winnerUnit = killer = KillerOf(unit, Known(killer)?.Master ?? killer);
        // The scripts of the two elders give their buff to a hero only, and Tibbers is none: "[text not copied]" came after the beta (patch of October 10, 2009).
        ForBuffs(unit, "BuffOnDeath", c => c.Set("Attacker", pet is not null && IsSigil(c.Buff?.Name) ? pet : winnerUnit));
        if (!isOver) ForBuffs(killer, "BuffOnKill", c => c.Set("Target", unit));
        if (!isOver && Known(killer) is { } winner)
        {
            RunCharacter(winner, "CharOnKillUnit", c => c.Set("Target", unit));
            if ((winner.IsChampion || given is not null) && unit.Kind != UnitKind.Hero && unit.Team != killer.Team && unit.Gold > 0) GiveGold(given ?? killer, unit, unit.Gold);
        }
        if (unit.Kind == UnitKind.Hero) SettleKill(unit, killer, given);
        var shared = unit.Birth is not null ? SummonersRift.MinionExperienceRadius : unit.Kind == UnitKind.Monster ? Monsters.ExperienceRadius : SummonersRift.ExperienceRadius;
        var experience = unit.Kind == UnitKind.Hero ? ExperienceOf(Known(unit)!) : unit.Experience;
        if (experience > 0)
        {
            var near = _fighters.Values.Where(f => f.IsChampion && (unit.Kind == UnitKind.Monster ? f.Unit.Team == winnerUnit.Team : f.Unit.Team != unit.Team) && !f.Unit.IsDead && Vector2.Distance(f.Unit.Position, unit.Position) <= shared
                || unit.Kind == UnitKind.Monster && f.IsChampion && f.Unit == winnerUnit).ToArray(); // LuaScriptHelper::GiveExpToNearHeroesFromNeutral of the client counts the killer wherever they are, dead or alive
            foreach (var fighter in near) GiveExperience(fighter, experience / near.Length);
        }
        foreach (var fighter in _fighters.Values.Where(f => !isOver && f.IsChampion && f.Unit.Team != unit.Team && !f.Unit.IsDead && Vector2.Distance(f.Unit.Position, unit.Position) <= shared)) Charge(fighter, "TriumphantRoar");
        foreach (var fighter in _fighters.Values.Where(f => !isOver && f.Script?.Events.ContainsKey("CharOnNearbyDeath") == true && f.Unit.Team != unit.Team && !f.Unit.IsDead).ToArray())
            if (Vector2.Distance(fighter.Unit.Position, unit.Position) <= shared) RunCharacter(fighter, "CharOnNearbyDeath", c => c.Set("Target", unit));
        // What is drawn on a unit goes with it, but what a hidden helper shows stands on the ground: that is left to its script.
        foreach (var id in _lasting.Where(e => e.Value.Unit == unit && unit.Kind != UnitKind.Hero && !unit.IsServerOnly).Select(e => e.Key).ToArray()) _lasting.Remove(id);
        if (Known(unit) is not { } fallen) return;
        foreach (var buff in fallen.Buffs.ToArray())
            if (buff.Script?.Is("PersistsThroughDeath") != true && buff.Script?.Is("PermeatesThroughDeath") != true) Remove(buff);
        _gestures.Remove(fallen);
        _wishes.Remove(fallen);
        _next.Remove(fallen);
        _soon.Remove(fallen);
        StopChannel(fallen, completed: false);
    }

    /// <summary>The champion is back at the fountain.</summary>
    public void Revived(Unit champion)
    {
        var fighter = Of(champion);
        fighter.Mana = fighter.MaxMana;
        fighter.StatsChanged = true;
    }

    // Gold and experience

    public void GiveGold(Unit champion, Unit from, float amount)
    {
        var master = Of(champion).Master;
        var fighter = Of(master);
        fighter.Gold = Math.Max(0, fighter.Gold + amount);
        if (amount > 0) _host.TellOwner(master, new Packet(PacketId.UnitAddGold, master.Id).U32(master.Id).U32(from.Id).F32(amount));
    }

    /// <summary>
    /// Patch of August 19, 2009: when a mate has left, the others get 5 gold and 10 % experience more for each one missing. It does not say how often the gold comes:
    /// with each payment of the game, every 5 s, is a guess. The gold went on 2 September and the experience fell to 5 % on the 19th.
    /// </summary>
    private const float GoldForAbsentMate = 5, ExperienceForAbsentMate = .1f;
    private int MatesAway(Team team) => _fighters.Keys.Count(u => u is { Kind: UnitKind.Hero, IsAway: true } && u.Team == team);
    private float ExperienceFactor(Fighter fighter) => 1 + fighter["PercentEXPBonus"] + ExperienceForAbsentMate * MatesAway(fighter.Unit.Team);

    public void GiveExperience(Fighter fighter, float amount)
    {
        amount *= ExperienceFactor(fighter);
        if (amount <= 0 || fighter.Level >= Fighter.MaxLevel) return;
        fighter.Experience += amount;
        _host.TellOwner(fighter.Unit, new Packet(PacketId.UnitAddExp, fighter.Unit.Id).U32(fighter.Unit.Id).F32(amount));
        while (fighter.Level < Fighter.MaxLevel && fighter.Experience >= _experience[fighter.Level])
        {
            fighter.Level++;
            fighter.Points++;
            _host.Tell(fighter.Unit, new Packet(PacketId.LevelUp, fighter.Unit.Id).U8(fighter.Level).U8(fighter.Points));
            fighter.Apply();
            fighter.StatsChanged = true;
            SetVarsByLevel(fighter);
        }
    }

    public void RaiseTo(Unit champion, int level)
    {
        var fighter = Of(champion);
        // What masteries add to experience is taken out first, or the champion would end above that level.
        if (level > fighter.Level && level <= Fighter.MaxLevel) GiveExperience(fighter, (_experience[level - 1] - fighter.Experience) / ExperienceFactor(fighter) + .1f);
    }

    /// <summary>From now on no spell waits, not even one that waits already; or all do again from the next cast on.</summary>
    public void SetNoCooldowns(Unit champion, bool on)
    {
        var fighter = Of(champion);
        fighter.HasNoCooldowns = on;
        if (!on) return;
        foreach (var (index, slot) in fighter.Slots.Where(s => s.Value.ReadyAt > _host.Time))
        {
            slot.ReadyAt = _host.Time;
            if (index is < Fighter.ItemSlots + Fighter.ItemSlotCount or >= Fighter.SummonerSlots)
                _host.TellOwner(champion, new Packet(PacketId.SetCooldown, champion.Id).U8(index < Fighter.SummonerSlots ? index : index - Fighter.SummonerSlots | 0x80).F32(0));
        }
    }

    private static void Charge(Fighter fighter, string spell)
    {
        foreach (var slot in fighter.Slots.Values.Where(s => s.Spell?.Name.Equals(spell, StringComparison.OrdinalIgnoreCase) == true)) slot.Charge++;
    }

    private void SetVarsByLevel(Fighter fighter) => RunCharacter(fighter, "SetVarsByLevel", c => c.Set("Level", (float)fighter.Level));

    // Buffs

    /// <summary>For other parts of the game: gives a buff by the name of its script, such as Lizardbuff on a monster.</summary>
    public void GiveBuff(Unit target, Unit source, string script, float seconds) =>
        AddBuff(target, source, script, "BUFF_REPLACE_EXISTING", "BUFF_CombatEnchancer", 1, 1, seconds, 0, 1, []);

    /// <summary>Buffs the character scripts of September 2009 give, of which the beta has no file: turrets that hit harder at each blow.</summary>
    private static readonly string[] NotInBeta = ["TurretDamageManager"];

    /// <summary>
    /// The count is sent again, with the new time. At BuffReplace the client destroys the effect of the buff and starts it from its beginning
    /// (BuffInstance::RestartTorch), so an aura that is given every second blinked every second. At BuffUpdateCount it leaves the effect alone,
    /// and starts it again only when it has come to its end (BuffInstance::ResizeClient).
    /// </summary>
    private void TellRenewal(Buff buff, float left)
    {
        if (buff.Place < 0 || buff.EndsAt - buff.ToldEnd < left * .05f) return;
        buff.ToldEnd = buff.EndsAt;
        _host.Tell(buff.Owner, CountPacket(buff, Of(buff.Owner).Buffs.Count(b => b.Place == buff.Place), left));
    }

    private static Packet CountPacket(Buff buff, int count, float left) =>
        new Packet(PacketId.BuffUpdateCount, buff.Owner.Id).U8(buff.Place).U8(Math.Clamp(count, 1, 255)).F32(left).U32(buff.Caster.Id);

    /// <summary>
    /// The text of Black Shield says that it keeps off "negative status effects". Its script of September 2009 refuses everything from an enemy, also what a spell only counts
    /// with: Volley then hit with all its arrows at once, 1575 instead of 175, Slash hit several times, and a kill gave neither gold nor power. 1.0.0.132 lets these through,
    /// and so do we. These here carry the name of such a count but hold, slow or move whoever has them.
    /// </summary>
    private static readonly HashSet<string> HoldsUnseen = new(StringComparer.OrdinalIgnoreCase)
        { "Slow", "Stun", "BandageToss", "RocketJumpInternal", "HextechMicroRockets", "InfiniteDuress", "MoveAway", "RevileMarker", "UnstoppableForceStun" };

    private void AddBuff(Unit owner, Unit caster, string name, string addType, string type, int stacks, int maxStacks, float duration, float period, int level, Table vars)
    {
        // Death Defied gives Karthus the buff that ends his spells when he is already dead.
        // The two elders give theirs to the dead as well: "[text not copied]" came with the patch of October 10, 2009.
        if (owner.IsDead && _library.ScriptOf(name)?.Is("PersistsThroughDeath") != true && !IsSigil(name) || duration < 0 || NotInBeta.Contains(name)) return;
        duration = LengthenedByMastery(owner, name, ShortenedByItems(owner, caster, type, duration));
        var fighter = Of(owner);
        var script = _library.ScriptOf(name);

        foreach (var other in fighter.Buffs.ToArray())
        {
            if (other.Removed || other.Script?.Events.ContainsKey("BuffOnAllowAdd") != true) continue;
            if (type == "BUFF_Internal" && !HoldsUnseen.Contains(name) && other.Name.Equals("BlackShield", StringComparison.OrdinalIgnoreCase)) continue;
            var context = ContextOf(other);
            context.Set("Attacker", caster); context.Set("Duration", duration); context.Set("Type", new ScriptName(type)); context.Set("BuffName", name);
            if (!Allows(other.Script, "BuffOnAllowAdd", context)) return;
        }
        if (type != "BUFF_Internal" && owner.Kind == UnitKind.Hero) Tell($"{owner.Character} gets {name} for {duration:0.##} s");

        var same = fighter.Buffs.Where(b => !b.Removed && b.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && b.Caster == caster).ToList();
        var endsAt = _host.Time + duration;
        if (same.Count > 0 && addType == "BUFF_RENEW_EXISTING")
        {
            foreach (var buff in same) buff.EndsAt = endsAt;
            if (script?.Is(OwnScripts.Ours) == true) same[0].Level = level; // a passive that grows with its champion
            // Some scripts renew a buff at every update: the client is told of such a one only when the end it knows of comes near, see Update.
            var keepsOn = _host.Time - same[0].RenewedAt < ConstantRenewal;
            same[0].RenewedAt = _host.Time;
            if (!keepsOn) TellRenewal(same[0], duration);
            return;
        }
        // One that a script gives again and again stays where it is for the client, without the sounds and the effect of a new one.
        var goesOn = addType == "BUFF_REPLACE_EXISTING" && maxStacks <= 1 && same is [{ Place: >= 0 } last] && _host.Time - last.StartedAt < Repeated ? last.Place : -1;
        if (addType == "BUFF_REPLACE_EXISTING") foreach (var buff in same) Remove(buff, isTold: goesOn < 0);
        for (var i = 0; i < Math.Max(1, stacks); i++)
        {
            same.RemoveAll(b => b.Removed);
            foreach (var buff in same) buff.EndsAt = endsAt;
            var isFull = same.Count >= Math.Max(1, maxStacks);
            if (isFull)
            {
                same[0].Removed = true;
                fighter.Buffs.Remove(same[0]);
                // The one it replaces takes its permanent values back, or they would add up without end.
                if (same[0].Script?.Events.GetValueOrDefault("OnBuffDeactivate") is { } undo && undo.TrueForAll(b => b.Kind == "IncPermanentStat")) Run(same[0].Script, "OnBuffDeactivate", ContextOf(same[0]));
            }
            var place = goesOn >= 0 ? goesOn : same.Count > 0 ? same[0].Place : _library.ClientHasBuff(name) ? FreePlace(fighter, BuffTypeNumber(type) == 0) : -1;
            var added = new Buff(name, script, owner, caster, type, level, new Table(vars)) { StartedAt = _host.Time, EndsAt = endsAt, ToldEnd = endsAt, Period = period, NextUpdate = _host.Time, NextGrowth = _host.Time + period, Place = place };
            fighter.Buffs.Add(added);
            fighter.StatsChanged = true;
            if (place >= 0)
                _host.Tell(owner, same.Count == 0 && goesOn < 0 ? BuffPacket(added, 1) : CountPacket(added, same.Count + (isFull ? 0 : 1), duration));
            same.Add(added);
            if (same.Count == 1 && WordsFor(script) is { } words) Say(owner, words);
            Run(script, "OnBuffActivate", ContextOf(added));
        }
    }

    /// <summary>
    /// "Stunned!", "Slowed!"... above a unit when it begins. The scripts of September name the text (PopupMessage1), those of the beta do not. The
    /// beta has these texts, one for each state a unit can be in, but nothing in its client uses them: that its server sent them, and at that moment, is a guess. It has none for a throw in the air, and "Rooted!" where September says "Snared!".
    /// </summary>
    private static string? WordsFor(Script? script) => script?.Values.GetValueOrDefault("PopupMessage1") switch
    {
        "game_floatingtext_Snared" => "game_floatingtext_Rooted",
        "game_floatingtext_Knockup" => null,
        var words => words as string,
    };

    /// <summary>
    /// Words that rise above a unit. The client puts its own text in place of the name of one. The 2 and the zeros are what
    /// LuaScriptHelper::SendMessageToClient writes there: seconds, a slot for debugging (0 for a rising text), its colour, and no error.
    /// </summary>
    private void Say(Unit unit, string words) =>
        _host.Tell(unit, new Packet(PacketId.MessageToClient, unit.Id).U32(unit.Id).F32(2).I32(0).U8(0).U8(0).Bytes(Encoding.UTF8.GetBytes(words)).U8(0));

    private Packet BuffPacket(Buff buff, int count) => new Packet(PacketId.BuffAdd, buff.Owner.Id).U8(buff.Place).U8(BuffTypeNumber(buff.Type)).U8(count)
        .U32(SpellLibrary.Hash(buff.Name)).F32(Math.Max(0, buff.EndsAt - _host.Time)).U32(buff.Caster.Id);

    private static int BuffTypeNumber(string type) => type switch
    {
        "BUFF_Aura" => 1, "BUFF_CombatEnchancer" => 2, "BUFF_CombatDehancer" => 3, "BUFF_Stun" => 4, "BUFF_Invisibility" => 5, "BUFF_Silence" => 6,
        "BUFF_Taunt" => 7, "BUFF_Polymorph" => 8, "BUFF_Slow" => 9, "BUFF_Snare" => 10, "BUFF_Damage" => 11, "BUFF_Heal" => 12, "BUFF_Haste" => 13,
        "BUFF_SpellImmunity" => 14, "BUFF_PhysicalImmunity" => 15, "BUFF_Invulnerability" => 16, "BUFF_Sleep" => 17, "BUFF_NearSight" => 18,
        "BUFF_Frenzy" => 19, "BUFF_Fear" => 20, "BUFF_Net" => 21, _ => 0,
    };

    /// <summary>The client draws the icons in the order of the buffs that have one, but hides them by place: buffs without an icon take places from the end.</summary>
    private static int FreePlace(Fighter fighter, bool isInternal)
    {
        var used = fighter.Buffs.Where(b => !b.Removed).Select(b => b.Place).ToHashSet();
        for (var i = 0; i < MaxClientBuffs; i++)
        {
            var place = isInternal ? MaxClientBuffs - 1 - i : i;
            if (!used.Contains(place)) return place;
        }
        return -1;
    }

    private void Remove(Buff buff, bool isTold = true)
    {
        if (buff.Removed) return;
        buff.Removed = true;
        var fighter = Of(buff.Owner);
        fighter.Buffs.Remove(buff);
        fighter.StatsChanged = true;
        if (buff.Place >= 0 && isTold)
        {
            var left = fighter.Buffs.Count(b => b.Place == buff.Place);
            _host.Tell(buff.Owner, left == 0 ? new Packet(PacketId.BuffRemove, buff.Owner.Id).U8(buff.Place).U32(SpellLibrary.Hash(buff.Name))
                : CountPacket(buff, left, Math.Max(0, buff.EndsAt - _host.Time)));
        }
        Run(buff.Script, "OnBuffDeactivate", ContextOf(buff));
        NoteEnd(buff);
    }

    /// <summary>The player of a champion is gone: the champion does what its script says, which is to recall.</summary>
    public void Abandon(Unit hero)
    {
        if (hero.IsDead || Known(hero) is not { } fighter) return;
        RunCharacter(fighter, "CharOnDisconnect");
    }

    // Packets

    private Packet Position(Packet packet, Vector2 position) => packet.F32(position.X).F32(_host.HeightAt(position)).F32(position.Y);

    /// <summary>A guess: two pictures of a slow client.</summary>
    private const float ChannelMargin = .15f;

    /// <summary>The client keeps the targets of a cast in a table of 32 and does not check how many it is told.</summary>
    private const int MostTargets = 32;

    private Packet CastPacket(Packet packet, Cast cast, Vector2 from, Unit? target = null)
    {
        var info = new Packet();
        info.U32(SpellLibrary.Hash(cast.Spell.Name)).U32(cast.Id).U8(cast.Level - 1).F32(Math.Clamp(cast.Caster.AttackHaste, .05f, 9)).U32(cast.Caster.Unit.Id).U32(cast.Missile);
        Position(info, target?.Position ?? cast.At);
        Position(info, cast.End);
        // The client plays the sound "OnHit" of a spell at each unit named here (SpellManager::CastSpell), and does nothing else with them unless it is an
        // attack. So an area without a chosen target names all that stand in it when the gesture starts. One that comes later is hit without the sound.
        List<Unit> hit = (target ?? cast.Target) is { } one ? [one] : cast.Spell.Kind == CastKind.Instant ? Targets(cast) : [];
        info.U8(Math.Min(hit.Count, MostTargets));
        foreach (var unit in hit.Take(MostTargets)) info.U32(unit.Id).U8(0);
        // An attack leaves when an attack of this champion leaves: OnCommonBasicAttack of the client gives its cast the same two times. The file of the spell has others.
        var (leaves, lasts) = cast.IsAttack ? (cast.Caster.Unit.AttackWindup, cast.Caster.Unit.AttackDelay)
            // A channel lasts until its end: when the second time is over the client stops the loop of the gesture and shows its last part.
            // It is told an instant less: an order or an attack that reaches it before its own end makes it say "Cant move while channeling!".
            : (cast.Spell.CastTime, cast.Spell.ChannelTime > 0 ? cast.Spell.CastTime + cast.Spell.ChannelTime - ChannelMargin : cast.Spell.TotalTime);
        info.F32(Math.Max(.01f, leaves)).F32(0).F32(Math.Max(.01f, lasts)).F32(cast.Cooldown).U8(cast.IsAttack ? 1 : 0)
            .U8(cast.Slot >= Fighter.SummonerSlots ? cast.Slot - Fighter.SummonerSlots : cast.Slot).F32(cast.ManaCost);
        Position(info, from);
        var bytes = info.ToArray();
        return packet.I16(bytes.Length + 2).Bytes(bytes);
    }

    /// <summary>A missile the client did not see leave through a cast: one made by a script.</summary>
    private void TellMissile(Cast cast, Vector2 from, Unit? target)
    {
        var caster = cast.Caster.Unit;
        var to = target?.Position ?? cast.At;
        var way = to == from ? cast.Caster.Facing : Vector2.Normalize(to - from);
        var packet = Position(Position(new Packet(PacketId.MissileReplication, caster.Id), from), caster.Position).F32(way.X).F32(0).F32(way.Y).U8(0);
        _host.Tell(caster, CastPacket(packet, cast, from, target));
    }

    private uint ShowEffect(string name, int flags, Unit? bind, Unit? target, Vector2? position, string bone, string targetBone, bool lasts = false, Team? team = null, Unit? player = null)
    {
        if (!_library.ClientHasEffect(name) || (bind ?? target ?? _host.Units.FirstOrDefault()) is not { } about) return 0;
        var id = _host.NewId();
        Packet Made(uint number)
        {
            var at = position ?? bind?.Position ?? about.Position;
            // The client draws nothing on a helper it keeps no values for, such as the hidden cube in the middle of Tormented Soil: there the place alone counts.
            var (on, toward) = (bind is { IsServerOnly: true } ? null : bind, target is { IsServerOnly: true } ? null : target);
            if (on is null) bone = "";
            var packet = new Packet(PacketId.CreateEffects).U8(1).U32(SpellLibrary.Hash(Path.GetFileNameWithoutExtension(name))).I16(flags)
                .U32(targetBone.Length > 0 ? SpellLibrary.Hash(targetBone) : 0).U32(bone.Length > 0 ? SpellLibrary.Hash(bone) : 0).U8(1).U32(toward?.Id ?? 0).U32(number).U32(on?.Id ?? 0);
            return Position(Position(packet, at), target?.Position ?? at);
        }
        if (player is not null) _host.TellOwner(player, Made(id)); else if (team is { } side) _host.TellTeam(side, about, Made(id)); else _host.Tell(about, Made(id));
        if (lasts && bind is not null)
        {
            _lasting[id] = new(bind, team, player, Made) { EndsLate = EndByThemselves.Contains(Path.GetFileNameWithoutExtension(name)) };
            foreach (var viewer in _host.Units.Where(u => u.Kind == UnitKind.Hero && bind.IsSeenBy(u.Team))) _lasting[id].Told.Add(viewer);
        }
        return id;
    }

    /// <summary>The values the client shows for a champion. Order and meaning were read in its replication lists.</summary>
    private void ShowChampion(Fighter f)
    {
        var unit = f.Unit;
        uint castable = 0;
        foreach (var (index, slot) in f.Slots) if (index < Fighter.ItemSlots + Fighter.ItemSlotCount && slot is { Level: > 0, Sealed: false, Allowed: true }) castable |= 1u << index;
        void Number(int group, int index, float value) => unit.Stats.Show((StatGroup)group, index, value);
        void Bits(int group, int index, uint value) => unit.Stats.Show((StatGroup)group, index, value);

        Number(1, 0, f.Experience); Number(1, 1, f.Gold); Bits(1, 2, castable);
        // What each spell costs now. The client compares it with the mana before it asks, and asserts when it is negative.
        foreach (var (index, slot) in f.Slots) if (index < 4 && slot is { Spell: { } spell, Level: > 0 }) Number(1, 4 + index, Math.Max(0, spell.ManaCost(slot.Level) + slot.ExtraMana));
        Number(2, 1, f.Mana); Number(2, 3, f.MaxMana);
        Bits(2, 4, StateOf(f));
        Bits(2, 7, f.Targetable ? 1u : 0);
        // The client shows the damage of the level, which it works out alone, plus the flat bonus: a bonus in percent of all has to be told in the flat one.
        float[] stats = [0, 0, f.BaseDamage, 0, f.Dodge, f.Size, f.CritChance, unit.Armor, f.MagicResist, f.HealthRegen, f.ManaRegen, unit.Speed,
            unit.AttackRange, unit.AttackDamage - f.BaseDamage, 0, f.AbilityPower, 0, f["FlatMagicReduction"], f["PercentMagicReduction"], f.AttackHaste, f["FlatCastRangeMod"], f["PercentCooldownMod"]];
        for (var i = 2; i < stats.Length; i++) Number(4, i, stats[i]);
        Bits(8, 2, (uint)f.Level);
    }

    /// <summary>The same for a minion or a summoned unit. The client gives a pet a hundredth of its size until it hears otherwise.</summary>
    private static void ShowMinion(Fighter f)
    {
        var stats = f.Unit.Stats;
        stats.Show(StatGroup.Local1, 4, StateOf(f));
        stats.Show(StatGroup.Local1, 7, f.Targetable ? 1u : 0);
        float[] values = [f.Unit.AttackDamage - f["FlatPhysicalDamageMod"], f.Unit.Armor, f.MagicResist, f.Unit.Speed, f.AttackHaste, f.Size, f["FlatPhysicalDamageMod"]];
        for (var i = 0; i < values.Length; i++) stats.Show(StatGroup.Local1, 9 + i, values[i]);
    }

    private static uint StateOf(Fighter f)
    {
        bool[] states = [f.CanAttack, f.CanCast, f.CanMove, f.Is("Stealthed"), f.Is("RevealSpecificUnit"), f.Is("Taunted"), f.Is("Feared"),
            f.Is("Sleep"), f.Is("NearSight"), f.Is("Ghosted"), f.Is("Charmed"), f.Is("NoRender"), f.Is("ForceRenderParticles")];
        uint state = 0;
        for (var i = 0; i < states.Length; i++) if (states[i]) state |= 1u << i;
        return state;
    }
}
