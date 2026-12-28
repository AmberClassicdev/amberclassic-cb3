using System.Globalization;
using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>Runs the building blocks of the 2009 scripts. The meaning of each block was read in the runtime shipped with the beta (BuildingBlocksBase).</summary>
internal sealed partial class Spells
{
    private const int MaxDepth = 24, MaxSteps = 20000;

    /// <summary>What a running script sees: its variables, and the cast or buff it belongs to.</summary>
    private sealed class Context(string script, Unit owner, Fighter? fighter)
    {
        private readonly Table _values = [];

        public string Script { get; } = script;
        public Unit Owner { get; } = owner;
        public Cast? Cast { get; set; }
        public Buff? Buff { get; init; }
        public string DamageSource { get; set; } = "";
        public Table Instance { get; init; } = [];
        public Table Next { get; } = [];
        public Table Character { get; } = fighter?.Vars ?? [];
        public Fighter? CasterFighter { get; init; }

        // Rnd1 is given to every script: none of September sets it, and Pick a Card, the only one that reads it, takes its first card from it.
        public object? Get(string name) => _values.GetValueOrDefault(name) ?? (name == "Rnd1" ? _values[name] = Random.Shared.NextSingle() : null);
        public void Set(string name, object? value) => _values[name] = value;

        public Table In(string? table) => table switch
        {
            null or "" => _values,
            "InstanceVars" => Instance,
            "NextBuffVars" => Next,
            "CharVars" => Character,
            "SpellVars" => SpellValues(),
            "AvatarVars" => (CasterFighter ?? fighter)?.Avatar ?? [],
            _ => _values.GetValueOrDefault(table) as Table ?? NewTable(table),
        };

        private Table NewTable(string name) { var table = new Table(); _values[name] = table; return table; }

        /// <summary>The plain values of the script being cast, such as DoesntBreakShields.</summary>
        private Table SpellValues()
        {
            var table = new Table();
            foreach (var (key, value) in Cast?.Spell.Script?.Values ?? []) table[key] = value;
            return table;
        }

        public object? Read(string? table, string name) => string.IsNullOrEmpty(table) ? Get(name) : In(table).GetValueOrDefault(name) ?? (table == "CharVars" ? CasterFighter?.Vars.GetValueOrDefault(name) : table == "AvatarVars" ? 0f : null);
        public int Level => Get("Level") is float level ? (int)level : 0;
    }

    private uint _look; // number of the last change of looks
    private readonly HashSet<string> _unknown = [];
    /// <summary>Told once each, since a buff can fail ten times a second.</summary>
    private readonly HashSet<string> _faults = [];
    private int _depth, _steps;

    /// <summary>Kinds of block met that the server does not carry out.</summary>
    public IReadOnlyCollection<string> UnknownBlocks => _unknown;

    private Context ContextOf(Cast cast, Unit? target = null, Table? memory = null)
    {
        var unit = cast.Caster.Unit;
        var context = new Context(cast.Spell.Name, unit, cast.Caster) { Cast = cast, Instance = memory ?? cast.Vars, CasterFighter = cast.Caster };
        context.Set("Owner", unit); context.Set("Attacker", unit); context.Set("Caster", unit); context.Set("Target", target ?? cast.Target);
        context.Set("Level", (float)cast.Level); context.Set("HitResult", new ScriptName("HIT_Normal")); context.Set("MissileNetworkID", cast.Missile);
        context.Set("CastPosition", cast.At); // the only one to read it without having set it: Twisted Fate's Gate, when its three seconds are over
        return context;
    }

    private Context ContextOf(Buff buff)
    {
        var context = new Context(buff.Name, buff.Owner, Known(buff.Owner)) { Buff = buff, Instance = buff.Vars, CasterFighter = Known(buff.Caster) };
        context.Set("Owner", buff.Owner); context.Set("Attacker", buff.Caster); context.Set("Caster", buff.Caster); context.Set("Target", buff.Owner);
        context.Set("LifeTime", _host.Time - buff.StartedAt); context.Set("GameTime", _host.Time);
        if (buff.Level > 0) context.Set("Level", (float)buff.Level);
        return context;
    }

    private static void Describe(Context context, Cast cast, Unit? target)
    {
        context.Set("Target", target); context.Set("SpellSlot", (float)cast.Slot); context.Set("HitResult", new ScriptName("HIT_Normal"));
        context.Set("SpellName", cast.Spell.Name);
        context.Cast = cast;
    }

    /// <summary>Runs an event in every buff of a unit.</summary>
    private void ForBuffs(Unit unit, string name, Action<Context> fill, Cast? cast = null, Action<Context>? after = null)
    {
        if (Known(unit) is not { } fighter) return;
        ItemsHear(fighter, name, fill, cast, after);
        foreach (var buff in fighter.Buffs.ToArray())
        {
            if (buff.Removed || buff.Script?.Events.ContainsKey(name) != true) continue;
            var context = ContextOf(buff);
            context.Cast = cast;
            fill(context);
            Run(buff.Script, name, context);
            after?.Invoke(context);
        }
    }

    private void RunCharacter(Fighter fighter, string name, Action<Context>? fill = null, Cast? cast = null, Action<Context>? after = null)
    {
        RunCharacter(fighter, fighter.Script, 0, fighter.Memory, name, fill, cast, after);
        foreach (var talent in fighter.Talents) RunCharacter(fighter, talent.Script, talent.Rank, talent.Memory, name, fill, cast, after);
    }

    private void RunCharacter(Fighter fighter, Script? script, int talentRank, Table memory, string name, Action<Context>? fill, Cast? cast, Action<Context>? after)
    {
        if (script?.Events.ContainsKey(name) != true) return;
        var context = new Context(script.Name, fighter.Unit, fighter) { Cast = cast, CasterFighter = fighter, Instance = memory };
        context.Set("TalentLevel", (float)talentRank);
        context.Set("Owner", fighter.Unit); context.Set("Attacker", fighter.Unit); context.Set("Caster", fighter.Unit); context.Set("Target", fighter.Unit);
        context.Set("Level", (float)fighter.Level);
        fill?.Invoke(context);
        Run(script, name, context);
        after?.Invoke(context);
    }

    /// <summary>Runs an event that answers yes or no; yes when it says nothing.</summary>
    private bool Allows(Script? script, string name, Context context)
    {
        if (script?.Events.ContainsKey(name) != true) return true;
        context.Set("ReturnValue", null);
        Run(script, name, context);
        return context.Get("ReturnValue") is not false;
    }

    private void Run(Script? script, string name, Context context)
    {
        if (script is null || !script.Events.TryGetValue(name, out var blocks)) return;
        if (_depth >= MaxDepth) { Log.Write("spells", $"{script.Name}.{name}: scripts call each other without end"); return; }
        if (_depth++ == 0) _steps = 0;
        try { Run(blocks, context); }
        catch (Exception e) // one spell that fails never stops the game
        {
            var fault = $"{context.Owner.Character}: {script.Name}.{name} failed, {e.GetType().Name} {e.Message}";
            if (_faults.Add(fault)) { Log.Write("spells", fault); SpellJournal.Once(fault); }
        }
        finally { _depth--; }
    }

    private void Run(List<Block> blocks, Context context)
    {
        foreach (var block in blocks)
        {
            if (++_steps > MaxSteps) { SpellJournal.Once($"{context.Owner.Character}: a script with more than {MaxSteps} steps was cut"); return; }
            Run(block, context);
        }
    }

    // Values

    private static float Value(object? value, int level) => value switch
    {
        float number => number,
        object?[] list when level > 0 && list.Length > 0 => list[Math.Min(level, list.Length) - 1] is float number ? number : 0,
        _ => 0,
    };

    /// <summary>A number given to the engine: the value, plus the one for this level, plus a variable.</summary>
    private static float Amount(Context c, Block b, string key)
    {
        var sum = b.Params.GetValueOrDefault(key) is float number ? number : 0;
        sum += Value(b.Params.GetValueOrDefault(key + "ByLevel"), c.Level);
        if (b.Params.GetValueOrDefault(key + "Var") is string name && c.Read(b.Params.GetValueOrDefault(key + "VarTable") as string, name) is { } value)
            sum += value switch { float f => f, uint u => u, _ => 0 };
        return sum;
    }

    /// <summary>One side of a comparison or a sum: the variable if one is named, else the value.</summary>
    private static object? Side(Context c, Block b, string side, bool orValue = false)
    {
        if (b.Params.GetValueOrDefault(side + "Var") is not string name) return b.Params.GetValueOrDefault(side + "Value") ?? b.Params.GetValueOrDefault(side.Replace("Src", "Value"));
        var value = c.Read(b.Params.GetValueOrDefault(side + "VarTable") as string, name);
        return value ?? (orValue ? b.Params.GetValueOrDefault(side + "Value") : null);
    }

    private static string Text(Block b, string key) => b.Params.GetValueOrDefault(key) as string ?? "";
    private static bool Yes(Block b, string key) => b.Params.GetValueOrDefault(key) is true;
    private static string Name(Block b, string key) => b.Params.GetValueOrDefault(key) is ScriptName name ? name.Text : "";
    private static Unit? UnitOf(Context c, Block b, string key) => b.Params.GetValueOrDefault(key) is string name ? c.Get(name) as Unit : null;

    private static Vector2? PlaceOf(Context c, Block b, string key) =>
        b.Params.GetValueOrDefault(key) is not string name ? null : c.Read(b.Params.GetValueOrDefault(key + "Table") as string, name) switch { Unit unit => unit.Position, Vector2 place => place, _ => null };

    private static void Store(Context c, Block b, string key, object? value)
    {
        if (b.Params.GetValueOrDefault(key) is string name) c.In(b.Params.GetValueOrDefault(key + "Table") as string)[name] = value;
    }

    private static int SlotOf(Block b, string key = "SpellSlotValue")
    {
        var slot = b.Params.GetValueOrDefault(key) is float number ? (int)number : 0;
        if (Name(b, "SpellbookType") == "SPELLBOOK_SUMMONER") return Fighter.SummonerSlots + slot;
        return Name(b, "SlotType") switch { "ExtraSlots" => Fighter.ExtraSlots + slot, "InventorySlots" => 4 + slot, _ => slot };
    }

    private static Affects ReadFlags(string flags)
    {
        Affects result = 0;
        foreach (var word in flags.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            result |= word switch
            {
                "AffectEnemies" => Affects.Enemies, "AffectFriends" => Affects.Friends, "AffectBuildings" => Affects.Buildings, "NotAffectSelf" => Affects.NotSelf,
                "AffectNeutral" => Affects.Neutral, "AffectMinions" => Affects.Minions, "AffectHeroes" => Affects.Heroes, "AffectTurrets" => Affects.Turrets,
                "AlwaysSelf" => Affects.AlwaysSelf, "AffectDead" => Affects.Dead, "AffectBarrackOnly" => Affects.LaneMinionsOnly, _ => 0,
            };
        return result;
    }

    /// <summary>As in Lua, a value that is not there is not False: a spell that does not say whether it breaks stealth breaks it.</summary>
    private static bool Same(object? a, object? b) => a is null || b is null ? a is null && b is null : Number(a).Equals(Number(b));

    /// <summary>One script writes the team Order as 100, another the kinds of damage as numbers.</summary>
    private static object Number(object value) => value is not ScriptName name ? value : name.Text switch
    {
        "TEAM_ORDER" => 100f, "TEAM_CHAOS" => 200f, "PHYSICAL_DAMAGE" => 0f, "MAGIC_DAMAGE" => 1f, "TRUE_DAMAGE" => 2f, _ => value,
    };

    private bool Compare(Context c, Block b)
    {
        object? left = Side(c, b, "Src1"), right = Side(c, b, "Src2");
        float Of(object? side) => side is not null && Number(side) is float number ? number : 0;
        var unit = left as Unit;
        switch (Name(b, "CompareOp"))
        {
            case "CO_EQUAL": return Same(left, right);
            case "CO_NOT_EQUAL": return !Same(left, right);
            case "CO_LESS_THAN": return Of(left) < Of(right);
            case "CO_GREATER_THAN": return Of(left) > Of(right);
            case "CO_LESS_THAN_OR_EQUAL": return Of(left) <= Of(right);
            case "CO_GREATER_THAN_OR_EQUAL": return Of(left) >= Of(right);
            case "CO_SAME_TEAM": return unit?.Team == (right as Unit)?.Team;
            case "CO_DIFFERENT_TEAM": return unit?.Team != (right as Unit)?.Team;
            case "CO_DAMAGE_SOURCETYPE_IS": return left is ScriptName source && source.Text == c.DamageSource;
            case "CO_DAMAGE_SOURCETYPE_IS_NOT": return left is ScriptName other && other.Text != c.DamageSource;
            case "CO_IS_TYPE_AI": return unit is not null and not { Kind: UnitKind.Inhibitor or UnitKind.Nexus }; // obj_AI_Base: turrets too
            case "CO_IS_NOT_AI": return unit is null;
            case "CO_IS_TYPE_HERO": return unit?.Kind == UnitKind.Hero;
            case "CO_IS_NOT_HERO": return unit is not null && unit.Kind != UnitKind.Hero;
            case "CO_IS_TYPE_TURRET": return unit?.Kind == UnitKind.Turret;
            case "CO_IS_NOT_TURRET": return unit is not null && unit.Kind != UnitKind.Turret;
            case "CO_IS_DEAD": return unit?.IsDead != false;
            case "CO_IS_NOT_DEAD": return unit?.IsDead == false;
            case "CO_IS_MELEE": return unit is { MissileSpeed: 0 };
            case "CO_RANDOM_CHANCE_LESS_THAN": return Of(left) > Random.Shared.NextSingle();
            case "CO_IS_TARGET_IN_FRONT_OF_ME": return unit is not null && right is Unit seen && Vector2.Dot(seen.Position - unit.Position, this.Of(unit).Facing) > 0;
            case "CO_IS_TARGET_BEHIND_ME": return unit is not null && right is Unit unseen && Vector2.Dot(unseen.Position - unit.Position, this.Of(unit).Facing) < 0;
            default: Unknown(c, "comparison", Name(b, "CompareOp")); return false;
        }
    }

    /// <summary>Nobody gets a card back that was out longer ago than this, whatever the line. Our own number.</summary>
    private const float LongestDelay = .4f;

    // Blocks

    private void Branch(Context c, Block b, bool condition)
    {
        if (condition) Run(b.Inner, c);
        c.Set("LastIfSucceeded", condition);
    }

    private void Run(Block b, Context c)
    {
        switch (b.Kind)
        {
            // Flow and variables
            case "RequireVar" or "PreloadSpell" or "PreloadParticle" or "PreloadCharacter" or "DebugSay" or "Alert": break;
            case "If": Branch(c, b, Compare(c, b)); break;
            case "ElseIf": if (c.Get("LastIfSucceeded") is false) Branch(c, b, Compare(c, b)); break;
            case "Else": if (c.Get("LastIfSucceeded") is false) Branch(c, b, true); break;
            case "While": while (_steps < MaxSteps && Compare(c, b)) { _steps++; Run(b.Inner, c); } break;
            case "IfHasBuff" or "IfNotHasBuff":
            {
                var owner = UnitOf(c, b, "OwnerVar") ?? c.Owner;
                var count = Known(owner)?.CountBuffs(Text(b, "BuffName"), UnitOf(c, b, b.Params.ContainsKey("AttackerVar") ? "AttackerVar" : "CasterVar")) ?? 0;
                Branch(c, b, count > 0 == (b.Kind == "IfHasBuff"));
                break;
            }
            case "SetVarInTable" or "SetReturnValue":
            {
                var value = c.Level > 0 && b.Params.GetValueOrDefault("SrcValueByLevel") is object?[] list ? list[Math.Min(c.Level, list.Length) - 1]
                    : b.Params.GetValueOrDefault("SrcVar") is string name ? c.Read(b.Params.GetValueOrDefault("SrcVarTable") as string, name) : b.Params.GetValueOrDefault("SrcValue");
                if (b.Kind == "SetReturnValue") c.Set("ReturnValue", value); else Store(c, b, "DestVar", value);
                break;
            }
            case "Math":
            {
                float left = Side(c, b, "Src1", orValue: true) is float x ? x : 0, right = Side(c, b, "Src2", orValue: true) is float y ? y : 0;
                Store(c, b, "DestVar", Name(b, "MathOp") switch
                {
                    "MO_ADD" => left + right, "MO_SUBTRACT" => left - right, "MO_MULTIPLY" => left * right,
                    "MO_DIVIDE" => right == 0 ? 0 : left / right, "MO_MIN" => Math.Min(left, right), "MO_MAX" => Math.Max(left, right), _ => 0f,
                });
                break;
            }
            case "ExecutePeriodically":
            {
                var period = Math.Max(World.Step, b.Params.ContainsKey("TickTimeVar") ? Amount(c, b, "TickTime") : Amount(c, b, "TimeBetweenExecutions"));
                var table = c.In(b.Params.GetValueOrDefault("TrackTimeVarTable") as string);
                var key = Text(b, "TrackTimeVar");
                if (table.GetValueOrDefault(key) is not float last)
                {
                    table[key] = last = _host.Time;
                    if (Yes(b, "ExecuteImmediately")) Run(b.Inner, c);
                }
                if (_host.Time < last + period - .001f) break;
                table[key] = last + period;
                Run(b.Inner, c);
                break;
            }
            case "GetTime": Store(c, b, "DestVar", _host.Time); break;
            case "GetGameTime": Store(c, b, "SecondsVar", _host.Time); break;

            // Units and places
            case "ForEachUnitInTargetArea" or "ForEachUnitInTargetAreaRandom" or "ForNClosestUnitsInTargetArea" or "ForEachUnitInTargetAreaAddBuff":
            {
                if (UnitOf(c, b, "AttackerVar") is not { } attacker || PlaceOf(c, b, "CenterVar") is not { } center) break;
                var found = Around(attacker, center, Amount(c, b, "Range"), ReadFlags(Text(b, "Flags")));
                if (b.Kind == "ForEachUnitInTargetAreaRandom") Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(found));
                if (Amount(c, b, "MaximumUnitsToPick") is > 0 and var most) found = [.. found.Take((int)most)];
                if (b.Kind == "ForEachUnitInTargetAreaAddBuff")
                {
                    foreach (var unit in found)
                        AddBuff(unit, UnitOf(c, b, "BuffAttackerVar") ?? attacker, Text(b, "BuffName"), Name(b, "BuffAddType"), Name(b, "BuffType"), (int)Amount(c, b, "BuffNumberStacks"),
                            (int)Amount(c, b, "BuffMaxStack"), Amount(c, b, "BuffDuration"), Amount(c, b, "TickRate"), c.Level, c.Next);
                    break;
                }
                foreach (var unit in found) { c.Set(Text(b, "IteratorVar"), unit); Run(b.Inner, c); }
                break;
            }
            // Ours, see OwnScripts: units that bear a buff of someone, the nearest first.
            case "ForEachUnitWithBuff":
            {
                if (PlaceOf(c, b, "CenterVar") is not { } middle) break;
                var bearers = _fighters.Values.Where(f => !f.Unit.IsDead && f.CountBuffs(Text(b, "BuffName"), UnitOf(c, b, "CasterVar")) > 0 && Vector2.Distance(f.Unit.Position, middle) <= Amount(c, b, "Range"))
                    .Select(f => f.Unit).OrderBy(u => Vector2.DistanceSquared(u.Position, middle)).ToList();
                if (Amount(c, b, "MaximumUnitsToPick") is > 0 and var limit) bearers = [.. bearers.Take((int)limit)];
                foreach (var unit in bearers) { c.Set(Text(b, "IteratorVar"), unit); Run(b.Inner, c); }
                break;
            }
            // Ours: 1 when the unit walks straight away from the center, 0 across, -1 toward it or when it stands.
            case "MovementAngle":
            {
                if (UnitOf(c, b, "TargetVar") is not { } walker || PlaceOf(c, b, "CenterVar") is not { } hub) break;
                Vector2 step = walker.Path.Count > 0 ? walker.Path[0] - walker.Position : default, outward = walker.Position - hub;
                Store(c, b, "DestVar", step.LengthSquared() < 1 || outward.LengthSquared() < 1 ? -1f : Vector2.Dot(Vector2.Normalize(step), Vector2.Normalize(outward)));
                break;
            }
            // Ours: how far a unit stands from a line of this length.
            case "DistanceToLine":
            {
                if (UnitOf(c, b, "ObjectVar") is not { } aside || PlaceOf(c, b, "FromVar") is not { } start || PlaceOf(c, b, "ToVar") is not { } toward) break;
                var line = toward == start ? Of(c.Owner).Facing : Vector2.Normalize(toward - start);
                var along = Math.Clamp(Vector2.Dot(aside.Position - start, line), 0, Amount(c, b, "Length"));
                Store(c, b, "DestVar", Vector2.Distance(aside.Position, start + line * along));
                break;
            }
            case "ForEachChampion":
                foreach (var unit in _host.Units.Where(u => u.Kind == UnitKind.Hero && TeamName(u.Team).Text == Name(b, "Team")).ToArray()) { c.Set(Text(b, "IteratorVar"), unit); Run(b.Inner, c); }
                break;
            case "ForEachPointOnLine":
            {
                if (PlaceOf(c, b, "CenterVar") is not { } from || PlaceOf(c, b, "FaceTowardsPosVar") is not { } towards) break;
                var way = towards == from ? Of(c.Owner).Facing : Vector2.Normalize(towards - from);
                var across = new Vector2(-way.Y, way.X);
                var middle = from + way * Amount(c, b, "PushForward");
                var (size, count) = (Amount(c, b, "Size"), (int)Amount(c, b, "Iterations"));
                for (var i = 0; i < Math.Min(count, 64); i++)
                {
                    // From one step past the first end to the other end (0x6f30a0): not quite even about the middle.
                    c.Set(Text(b, "IteratorVar"), middle + across * size * ((i + 1f) / count - .5f));
                    Run(b.Inner, c);
                }
                break;
            }
            case "GetCastSpellTargetPos": Store(c, b, "DestVar", c.Cast?.At); break;
            case "GetUnitPosition": Store(c, b, "PositionVar", UnitOf(c, b, "UnitVar")?.Position); break;
            case "GetPointByUnitFacingOffset":
            {
                if (UnitOf(c, b, "UnitVar") is not { } unit) break;
                var (sin, cos) = MathF.SinCos(Amount(c, b, "OffsetAngle") * MathF.PI / 180);
                var facing = Of(unit).Facing;
                Store(c, b, "PositionVar", unit.Position + new Vector2(facing.X * cos - facing.Y * sin, facing.X * sin + facing.Y * cos) * Amount(c, b, "Distance"));
                break;
            }
            case "GetRandomPointInAreaUnit" or "GetRandomPointInAreaPosition":
            {
                if (PlaceOf(c, b, b.Kind.EndsWith("Unit") ? "TargetVar" : "PosVar") is not { } center) break;
                float inner = Amount(c, b, "InnerRadius"), outer = Math.Max(inner, Amount(c, b, "Radius"));
                var (sin, cos) = MathF.SinCos(Random.Shared.NextSingle() * MathF.Tau);
                // Any distance is as likely as another (0x6edb50), so the places are closer together near the middle.
                Store(c, b, "ResultVar", center + new Vector2(cos, sin) * float.Lerp(inner, outer, Random.Shared.NextSingle()));
                break;
            }
            case "DistanceBetweenObjects": Store(c, b, "DestVar", UnitOf(c, b, "ObjectVar1") is { } one && UnitOf(c, b, "ObjectVar2") is { } two ? Vector2.Distance(one.Position, two.Position) : 0f); break;
            case "DistanceBetweenObjectAndPoint": Store(c, b, "DestVar", UnitOf(c, b, "ObjectVar") is { } object1 && PlaceOf(c, b, "PointVar") is { } point ? Vector2.Distance(object1.Position, point) : 0f); break;
            case "DistanceBetweenPoints": Store(c, b, "DestVar", PlaceOf(c, b, "Point1Var") is { } p1 && PlaceOf(c, b, "Point2Var") is { } p2 ? Vector2.Distance(p1, p2) : 0f); break;
            case "FaceDirection":
                if (UnitOf(c, b, "TargetVar") is { } turning && PlaceOf(c, b, "LocationVar") is { } facingTo && facingTo != turning.Position)
                {
                    var way = Of(turning).Facing = Vector2.Normalize(facingTo - turning.Position);
                    _host.Tell(turning, new Packet(PacketId.FaceDirection, turning.Id).F32(way.X).F32(0).F32(way.Y));
                }
                break;
            case "Move":
            {
                if (UnitOf(c, b, "UnitVar") is not { } unit || PlaceOf(c, b, "TargetVar") is not { } to) break;
                var distance = Vector2.Distance(unit.Position, to);
                if (Amount(c, b, "MoveBackBy") is > 0 and var back && distance > 0) to = Vector2.Lerp(to, unit.Position, Math.Min(1, back / distance));
                Throw(unit, to, Amount(c, b, "Speed"), Amount(c, b, "Gravity"));
                break;
            }
            case "MoveAway":
            {
                if (UnitOf(c, b, "UnitVar") is not { } unit || PlaceOf(c, b, "AwayFromVar") is not { } from) break;
                var way = unit.Position == from ? -Of(unit).Facing : Vector2.Normalize(unit.Position - from);
                // Buster Shot and Powerball add the distance between the two to their own: the distance is counted from the one who pushes.
                Throw(unit, from + way * Math.Max(Amount(c, b, "Distance"), Vector2.Distance(unit.Position, from)), Amount(c, b, "Speed"), Amount(c, b, "Gravity"));
                break;
            }
            case "IssueOrder": // only the script of Alpha Strike has it, with AI_ATTACKTO
                if (UnitOf(c, b, "WhomToOrderVar") is { } ordered && UnitOf(c, b, "TargetOfOrderVar") is { } aimed) _host.GoOnTo(ordered, aimed);
                break;
            case "TeleportToPosition": if (UnitOf(c, b, "OwnerVar") is { } traveler && PlaceOf(c, b, "CastPositionName") is { } goal) _host.Throw(traveler, _host.Nearest(goal), 0, 0); break;
            case "TeleportToKeyLocation": if (UnitOf(c, b, "OwnerVar") is { } leaving) _host.Throw(leaving, _host.SpawnOf(leaving.Team), 0, 0); break;
            case "GetMissilePosFromID":
            {
                var id = c.Read(b.Params.GetValueOrDefault("TargetIDVarTable") as string, Text(b, "TargetIDVar"));
                Store(c, b, "ResultVar", _missiles.FirstOrDefault(m => id is uint number && m.Cast.Missile == number)?.Position ?? c.Get("MissileEndPosition"));
                break;
            }
            case "DestroyMissile":
            {
                var id = c.Read(b.Params.GetValueOrDefault("MissileIDVarTable") as string, Text(b, "MissileIDVar"));
                foreach (var missile in _missiles) if (id is uint number && missile.Cast.Missile == number) missile.Gone = true;
                break;
            }

            // What a unit is
            case "GetTeamID": Store(c, b, "DestVar", (UnitOf(c, b, "TargetVar") ?? c.Owner) is var member ? TeamName(member.Team) : null); break;
            case "GetLevel": Store(c, b, "DestVar", (float)LevelOf(UnitOf(c, b, "TargetVar") ?? c.Owner)); break;
            case "GetArmor": Store(c, b, "DestVar", (UnitOf(c, b, "TargetVar") ?? c.Owner).Armor); break;
            case "GetUnitSkinName": Store(c, b, "DestVar", UnitOf(c, b, "TargetVar")?.Character); break;
            case "GetTotalAttackDamage": Store(c, b, "DestVar", (UnitOf(c, b, "TargetVar") ?? c.Owner).AttackDamage); break;
            case "GetStat": Store(c, b, "DestVar", Stat(UnitOf(c, b, "TargetVar") ?? c.Owner, Name(b, "Stat"))); break;
            case "GetStatus": Store(c, b, "DestVar", UnitOf(c, b, "TargetVar") is { } asked && Status(asked, Name(b, "Status"))); break;
            case "GetManaOrHealth":
            {
                if (UnitOf(c, b, "OwnerVar") is not { } unit) break;
                var fighter = Of(unit);
                Store(c, b, "DestVar", Name(b, "Function") switch
                {
                    "GetHealth" => unit.Health, "GetMaxHealth" => unit.MaxHealth, "GetHealthPercent" => unit.Health / unit.MaxHealth,
                    "GetMana" => fighter.Mana, "GetMaxMana" => fighter.MaxMana, "GetManaPercent" => fighter.MaxMana > 0 ? fighter.Mana / fighter.MaxMana : 0, _ => 0f,
                });
                break;
            }
            case "GetNumberOfHeroesOnTeam": Store(c, b, "DestVar", (float)_host.Units.Count(u => u.Kind == UnitKind.Hero && TeamName(u.Team).Text == Name(b, "Team") && (Yes(b, "ConnectedFromStart") || !u.IsAway))); break;
            case "GetChampionBySkinName": Store(c, b, "DestVar", _host.Units.FirstOrDefault(u => u.Kind == UnitKind.Hero && u.Character.Equals(Text(b, "Skin"), StringComparison.OrdinalIgnoreCase))); break;
            case "CanSeeTarget": Store(c, b, "ResultVar", UnitOf(c, b, "ViewerVar") is { } viewer && UnitOf(c, b, "TargetVar") is { } hidden && Vector2.Distance(viewer.Position, hidden.Position) <= viewer.SightRange && MayBeTarget(hidden)); break;
            case "GetSlotSpellInfo":
            {
                var slot = UnitOf(c, b, "OwnerVar") is { } unit ? Of(unit).Slots.GetValueOrDefault(SlotOf(b)) : null;
                Store(c, b, "DestVar", Name(b, "Function") switch
                {
                    "GetSlotSpellLevel" => (float)(slot?.Level ?? 0),
                    "GetSlotSpellCooldownTime" => Math.Max(0, (slot?.ReadyAt ?? 0) - _host.Time),
                    "GetSlotSpellName" => slot?.Spell?.Name,
                    _ => null,
                });
                break;
            }
            case "GetCastInfo":
                Store(c, b, "DestVar", Name(b, "Info") switch
                {
                    "GetSpellName" => c.Cast?.Spell.Name, "GetCastSpellTargetsHitPlusOne" => (float)(c.Cast?.Hits ?? 0), "GetCastSpellLevelPlusOne" => (float)(c.Cast?.Level ?? 0),
                    "GetManaCost" => c.Cast?.ManaCost ?? 0, "GetSpellSlot" => (float)(c.Cast?.Slot ?? 0), "GetIsAttackOverride" => c.Cast?.IsAttack == true, _ => null,
                });
                break;

            // Stats and states
            case "IncStat": if ((UnitOf(c, b, "TargetVar") ?? c.Owner) is var raised) Of(raised).Add(StatName(Name(b, "Stat")), Amount(c, b, "Delta")); break;
            case "IncPermanentStat": if ((UnitOf(c, b, "TargetVar") ?? c.Owner) is var grown) Of(grown).AddForever(StatName(Name(b, "Stat")), Amount(c, b, "Delta")); break;
            case "SetStatus":
                if (UnitOf(c, b, "TargetVar") is not { } changed || Name(b, "Status") is not { Length: > 3 } status) break;
                Of(changed).SetState(status[3..], b.Params.GetValueOrDefault("SrcVar") is string source ? c.Read(b.Params.GetValueOrDefault("SrcVarTable") as string, source) is true : Yes(b, "SrcValue"));
                if (!Of(changed).CanMove) _host.Hold(changed, Of(changed).CanAttack);
                break;
            case "SetScaleSkinCoef": if (UnitOf(c, b, "OwnerVar") is { } sized) Of(sized).Size = Amount(c, b, "Scale"); break;
            case "SetDodgePiercing": break; // not in the beta: see Damage

            // Health, mana, gold
            case "ApplyDamage":
            {
                if (UnitOf(c, b, "TargetVar") is not { } target || (UnitOf(c, b, "AttackerVar") ?? c.Owner) is not { } attacker) break;
                var amount = Amount(c, b, "Damage") * Amount(c, b, "PercentOfAttack");
                var type = Name(b, "DamageType");
                if (Name(b, "SourceDamageType") is var from && type != "TRUE_DAMAGE" && Amount(c, b, "SpellDamageRatio") is > 0 and var ratio) amount += ratio * (Known(Known(attacker)?.Master ?? attacker)?.AbilityPower ?? 0);
                var health = target.Health;
                Damage(attacker, target, amount, type, from, c.Cast);
                NoteBlow(c, attacker, target, health - target.Health);
                break;
            }
            case "IncHealth":
            {
                if (UnitOf(c, b, "TargetVar") is not { IsDead: false } target) break;
                var amount = Amount(c, b, "Delta");
                amount = Heal(target, amount);
                if (amount > 1) _host.Tell(target, new Packet(PacketId.ApplyHeal, target.Id).F32(target.MaxHealth).F32(amount));
                break;
            }
            case "IncMana":
                if (UnitOf(c, b, "TargetVar") is { } drinker && Of(drinker) is var reserve) reserve.Mana = Math.Clamp(reserve.Mana + Amount(c, b, "Delta"), 0, reserve.MaxMana);
                break;
            case "IncGold": if (UnitOf(c, b, "TargetVar") is { } rich && Amount(c, b, "Delta") is not 0 and var gold) GiveGold(rich, c.Owner, gold); break;

            // Buffs
            case "SpellBuffAdd":
            {
                if (UnitOf(c, b, "TargetVar") is not { } target) break;
                var name = c.Get(Text(b, "BuffNameVar")) as string ?? (Text(b, "BuffName") is { Length: > 0 } given ? given : c.Script); // BuffNameVar: ours
                AddBuff(target, UnitOf(c, b, "AttackerVar") ?? c.Owner, name, Name(b, "BuffAddType"), Name(b, "BuffType"), (int)Amount(c, b, "NumberStacks"), (int)Amount(c, b, "MaxStack"),
                    Amount(c, b, "Duration"), Amount(c, b, "TickRate"), c.Level, c.Next);
                break;
            }
            case "SpellBuffRemove": RemoveBuffs(UnitOf(c, b, "TargetVar"), Text(b, "BuffName"), UnitOf(c, b, "AttackerVar"), 1); break;
            case "SpellBuffRemoveStacks": RemoveBuffs(UnitOf(c, b, "TargetVar"), Text(b, "BuffName"), UnitOf(c, b, "AttackerVar"), Amount(c, b, "NumStacks") is > 0 and var some ? (int)some : int.MaxValue); break;
            case "SpellBuffRemoveCurrent": if (c.Buff is not null) Remove(c.Buff); break;
            case "SpellBuffRemoveType":
                // In the client of the beta this is BuffManager::DispellRemoveByType, beside DispellNegative and DispellPositive, with nothing left inside. So it is
                // taken to spare what a script calls Nondispellable, as those do: else Kayle, Alistar, Taric or Gangplank lose their passive once Chrono Shift brings them back.
                if (UnitOf(c, b, "TargetVar") is { } cured && Known(cured) is { } patient) foreach (var buff in patient.Buffs.Where(x => x.Type == Name(b, "Type") && !IsLasting(x)).ToArray()) Remove(buff);
                break;
            case "DispellNegativeBuffs" or "DispellPositiveBuffs":
                if (UnitOf(c, b, "AttackerVar") is { } cleaned && Known(cleaned) is { } washed)
                    foreach (var buff in washed.Buffs.Where(x => x.Type != "BUFF_Internal" && !IsLasting(x) && IsHarmful(x.Type) == (b.Kind == "DispellNegativeBuffs")).ToArray()) Remove(buff);
                break;
            case "GetBuffCountFromCaster" or "GetBuffCountFromAll":
                Store(c, b, "DestVar", (float)(UnitOf(c, b, "TargetVar") is { } bearer ? Known(bearer)?.CountBuffs(Text(b, "BuffName"), b.Kind.EndsWith("All") ? null : UnitOf(c, b, "CasterVar")) ?? 0 : 0));
                break;
            case "SetBuffCasterUnit": if (c.Buff is not null) c.Set(Text(b, "CasterVar"), c.Buff.Caster); break;
            case "SetTriggerUnit": c.Set(Text(b, "TriggerVar"), c.Cast?.Caster.Unit ?? c.Get("Attacker")); break;
            case "BreakSpellShields": if (UnitOf(c, b, "TargetVar") is { } shielded) AddBuff(shielded, shielded, "SpellShieldMarker", "BUFF_REPLACE_EXISTING", "BUFF_Internal", 1, 1, 37037, 0, c.Level, []); break;
            case "ApplyStun": State(c, b, "Stun", "BUFF_Stun"); break;
            case "ApplyRoot": State(c, b, "Root", "BUFF_Snare"); break;
            case "ApplySilence": State(c, b, "Silence", "BUFF_Silence"); break;
            case "ApplyTaunt": State(c, b, "Taunt", "BUFF_Taunt"); break;
            case "ApplyFear": State(c, b, "Fear", "BUFF_Fear"); break;
            case "ApplyStealth": State(c, b, "Stealth", "BUFF_Invisibility"); break;

            // Such as "Endless Rage!". A number may follow.
            case "Say": if (UnitOf(c, b, "OwnerVar") is { } speaker) Say(speaker, Text(b, "ToSay") + (Side(c, b, "Src") is float count ? count.ToString("0.##", CultureInfo.InvariantCulture) : "")); break;

            // Spells
            case "SetSlotSpellCooldownTime":
            {
                if (UnitOf(c, b, "OwnerVar") is not { } unit || Of(unit).Slots.GetValueOrDefault(SlotOf(b)) is not { } slot) break;
                var seconds = Of(unit).HasNoCooldowns ? 0 : Math.Max(0, Side(c, b, "Src", orValue: true) is float value ? value : 0);
                slot.ReadyAt = _host.Time + seconds;
                if (SlotOf(b) is var index && (index < 4 || index >= Fighter.SummonerSlots))
                    _host.TellOwner(unit, new Packet(PacketId.SetCooldown, unit.Id).U8(index < 4 ? index : index - Fighter.SummonerSlots | 0x80).F32(seconds));
                break;
            }
            case "SilenceSpellSlot": if (UnitOf(c, b, "TargetVar") is { } muted && Of(muted).Slots.GetValueOrDefault(SlotOf(b, "SpellSlot")) is { } sealing) sealing.Sealed = Yes(b, "State"); break;
            case "SetManaCostInc":
                if (UnitOf(c, b, "SpellSlotOwnerVar") is { } payer && Of(payer).Slots.GetValueOrDefault(SlotOf(b, "SpellSlot")) is { } priced)
                    priced.ExtraMana = Amount(c, b, "Cost");
                break;
            case "SetSpellCastRange": if (c.Cast is not null) c.Cast.Range = Amount(c, b, "NewRange"); break;
            case "SetTargetingType": if (UnitOf(c, b, "TargetVar") is { } aiming) _host.TellOwner(aiming, new Packet(PacketId.ChangeSlotSpellType, aiming.Id).U8(SlotOf(b, "SlotNumber")).U8(AimNumber(Name(b, "TargetType")))); break;
            case "OverrideAutoAttack":
                if (UnitOf(c, b, "OwnerVar") is { } fencer && Of(fencer) is var armed)
                {
                    (armed.AttackSlot, armed.AttackLevel) = (SlotOf(b, "SpellSlot"), Math.Max(1, (int)Amount(c, b, "AutoAttackSpellLevel")));
                    if (!Yes(b, "CancelAttack")) break;
                    NotePick(armed);
                    // An attack whose blow has not left yet starts anew as this one.
                    if (!float.IsPositiveInfinity(fencer.HitAt)) _host.Hold(fencer, mayAttack: false);
                }
                break;
            // Ours. The player picks the card that is on the screen, and that one left us a moment ago: on a slow line the next may be out here already.
            case "TakeCardAsSeen":
                if (c.Buff is { Period: > 0 } cards && c.Cast?.Spell.Name.Equals("PickACard", StringComparison.OrdinalIgnoreCase) == true && c.Instance.GetValueOrDefault("Counter") is float shown && c.Instance.GetValueOrDefault("Frozen") is 0f)
                {
                    var (seenAt, turnedAt, card) = (_host.Time - Math.Min(_host.DelayOf(c.Owner), LongestDelay), cards.NextUpdate - cards.Period, shown);
                    for (; turnedAt > seenAt && turnedAt - cards.Period >= cards.StartedAt - .01f; turnedAt -= cards.Period) card = (card + 5) % 6;
                    if (MathF.Floor(card / 2) == MathF.Floor(shown / 2)) break;
                    c.Instance["Counter"] = card;
                    Run(b.Inner, c);
                }
                break;
            case "RemoveOverrideAutoAttack": if (UnitOf(c, b, "OwnerVar") is { } disarmed) Of(disarmed).AttackSlot = null; break;
            case "StopChanneling": if (UnitOf(c, b, "CasterVar") is { } singer) StopChannel(Of(singer), Name(b, "StopCondition") != "ChannelingStopCondition_Cancel"); break;
            case "SpellCast": CastFromScript(c, b); break;

            // Units made by spells
            case "SpawnMinion" or "SpawnPet" or "CloneUnitPet": SummonFromScript(c, b); break;
            case "ReincarnateHero":
                if (UnitOf(c, b, "TargetVar") is not { } reborn) break;
                if (reborn.IsDead) _host.Raise(reborn); else { reborn.Health = reborn.MaxHealth; Of(reborn).Mana = Of(reborn).MaxMana; }
                break;
            case "RedirectGold": if (UnitOf(c, b, "RedirectSourceVar") is { } earner) Of(earner).GoldGoesTo = UnitOf(c, b, "RedirectTargetVar"); break;

            // Sight
            case "AddPosPerceptionBubble" when PlaceOf(c, b, "PosVar") is { } spot:
                Store(c, b, "BubbleIDVar", _host.AddEye(TeamOf(c, b), null, spot, Amount(c, b, "Radius"), Amount(c, b, "Duration"), Yes(b, "RevealSteath")));
                break;
            case "AddUnitPerceptionBubble" when UnitOf(c, b, "TargetVar") is { } eye:
                Store(c, b, "BubbleIDVar", _host.AddEye(TeamOf(c, b), eye, eye.Position, Amount(c, b, "Radius") is > 0 and var wide ? wide : eye.SightRange, Amount(c, b, "Duration"), Yes(b, "RevealSteath")));
                break;
            // Only the Wall of Pain, for its three pieces. What it does is deduced from its name.
            case "LinkVisibility" when UnitOf(c, b, "Unit1Var") is { } end && UnitOf(c, b, "Unit2Var") is { } rest:
                end.SeenWith.Add(rest);
                rest.SeenWith.Add(end);
                break;
            case "RemovePerceptionBubble": if (c.Read(b.Params.GetValueOrDefault("BubbleIDVarTable") as string, Text(b, "BubbleIDVar")) is uint and not 0 and var bubble) _host.RemoveEye(bubble); break;

            // Looks
            // Ours: twenty-three plants that grow at once each heal the same thirty units. The looks all lie in the same place, and with a message for each the client got no way
            // of any unit for up to nineteen seconds.
            case "SpellEffectCreate" when Amount(c, b, "OnceIn") is > 0 and var pause && UnitOf(c, b, "BindObjectVar") is { } healed && IsShownAlready(Text(b, "EffectName"), healed, pause): break;
            case "SpellEffectCreate":
                Store(c, b, "EffectIDVar", ShowEffect(Text(b, "EffectName"), (int)Amount(c, b, "Flags"), UnitOf(c, b, "BindObjectVar"), UnitOf(c, b, "TargetObjectVar"), PlaceOf(c, b, "PosVar"), Text(b, "BoneName"), Text(b, "TargetBoneName"),
                    lasts: Text(b, "EffectIDVarTable") == "InstanceVars",
                    // Some looks are for one team, such as the green and the red of Tormented Soil, or for one player.
                    team: Name(b, "SpecificTeamOnly") switch { "TEAM_ORDER" => Team.Order, "TEAM_CHAOS" => Team.Chaos, _ => null },
                    player: Yes(b, "UseSpecificUnit") && UnitOf(c, b, "SpecificUnitOnlyVar") is { } sole ? Of(sole).Master : null));
                break;
            case "SpellEffectRemove":
                if (c.Read(b.Params.GetValueOrDefault("EffectIDVarTable") as string, Text(b, "EffectIDVar")) is uint and not 0 and var effect)
                {
                    EndEffect(c.Owner, effect);
                }
                break;
            case "PlayAnimation": if (UnitOf(c, b, "TargetVar") is { } dancer) _host.Tell(dancer, new Packet(PacketId.PlayAnimation, dancer.Id).U32(Yes(b, "Loop") ? 1u : 0).F32(Amount(c, b, "ScaleTime")).Text(Text(b, "AnimationName"), 64)); break;

            case "StopCurrentOverrideAnimation": if (UnitOf(c, b, "TargetVar") is { } still) _host.Tell(still, new Packet(PacketId.StopAnimation, still.Id).U32(0x40)); break;
            case "PushCharacterFade" when UnitOf(c, b, "TargetVar") is { } faded:
                Store(c, b, "IDVar", ++_look);
                _host.Tell(faded, new Packet(PacketId.FadePush, faded.Id).I16((int)_look).F32(Amount(c, b, "fadeTime")).F32(Amount(c, b, "FadeAmount")));
                break;
            // Another body. The stats stay those of the champion.
            case "PushCharacterData" when UnitOf(c, b, "TargetVar") is { } shaped:
                Store(c, b, "IDVar", ++_look);
                Of(shaped).Bodies.Add(_look);
                _host.Tell(shaped, new Packet(PacketId.ChangeCharacterData, shaped.Id).U32(_look).Text(Text(b, "SkinName"), Text(b, "SkinName").Length + 1));
                break;
            case "PopAllCharacterData" when UnitOf(c, b, "TargetVar") is { } undone:
                foreach (var body in Of(undone).Bodies) _host.Tell(undone, new Packet(PacketId.PopCharacterData, undone.Id).U32(body));
                Of(undone).Bodies.Clear();
                break;
            case "PopCharacterFade" or "PopCharacterData":
                if (UnitOf(c, b, "TargetVar") is { } plain && c.Read(b.Params.GetValueOrDefault("IDVarTable") as string, Text(b, "IDVar")) is uint look)
                {
                    if (b.Kind == "PopCharacterData") Of(plain).Bodies.Remove(look);
                    _host.Tell(plain, b.Kind == "PopCharacterFade" ? new Packet(PacketId.FadePop, plain.Id).I16((int)look) : new Packet(PacketId.PopCharacterData, plain.Id).U32(look));
                }
                break;

            // A number for the text of a buff. No such text of the beta has a place for one, and its client no packet for it.
            case "SetBuffToolTipVar": break;

            // The camera of the player jumps there: Recall and the scroll take it along to the base.
            case "SetCameraPosition" when UnitOf(c, b, "Owner") is { } watcher && PlaceOf(c, b, "PositionVar") is { } at:
                _host.TellOwner(watcher, new Packet(PacketId.CameraBehavior, watcher.Id).F32(at.X).F32(_host.HeightAt(at)).F32(at.Y));
                break;
            default: Unknown(c, "function", b.Kind); break;
        }
    }

    private void Throw(Unit unit, Vector2 to, float speed, float gravity)
    {
        if (unit.Kind != UnitKind.Turret && !unit.IsDead) _host.Throw(unit, _host.Nearest(to), speed, gravity);
    }

    /// <summary>The throw or the dash is over.</summary>
    public void Landed(Unit unit)
    {
        ForBuffs(unit, "BuffOnMoveSuccess", _ => { });
        ForBuffs(unit, "BuffOnMoveEnd", _ => { });
    }

    /// <summary>Another throw took the place of this one: what waits for the landing waits in vain. That a leap whose end hurts everyone near loses nothing here is ours.</summary>
    public void BrokenOff(Unit unit)
    {
        if (Known(unit) is not { } fighter) return;
        foreach (var buff in fighter.Buffs.Where(b => b.Script?.Events.ContainsKey("BuffOnMoveSuccess") == true).ToArray()) Remove(buff);
    }

    private void State(Context c, Block b, string buff, string type)
    {
        if (UnitOf(c, b, "TargetVar") is { } target && Amount(c, b, "Duration") is > 0 and var seconds)
            AddBuff(target, UnitOf(c, b, "AttackerVar") ?? c.Owner, buff, "BUFF_RENEW_EXISTING", type, 1, 1, seconds, 0, c.Level, []);
    }

    private void RemoveBuffs(Unit? unit, string name, Unit? caster, int count)
    {
        if (unit is null || Known(unit) is not { } fighter) return;
        foreach (var buff in fighter.Buffs.Where(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && (caster is null || b.Caster == caster)).Take(count).ToArray()) Remove(buff);
    }

    /// <summary>The scripts write the word in two ways.</summary>
    private static bool IsLasting(Buff buff) => buff.Script?.Is("Nondispellable") == true || buff.Script?.Is("NonDispellable") == true;
    private static bool IsHarmful(string type) => type is "BUFF_CombatDehancer" or "BUFF_Stun" or "BUFF_Silence" or "BUFF_Taunt" or "BUFF_Polymorph" or "BUFF_Slow" or "BUFF_Snare" or
        "BUFF_Damage" or "BUFF_Sleep" or "BUFF_NearSight" or "BUFF_Fear" or "BUFF_Net";

    private static ScriptName TeamName(Team team) => new(team switch { Team.Order => "TEAM_ORDER", Team.Chaos => "TEAM_CHAOS", _ => "TEAM_NEUTRAL" });
    public int LevelOf(Unit unit) => Known(unit) is { IsChampion: true } fighter ? fighter.Level : 1;
    private static Team TeamOf(Context c, Block b)
    {
        static Team? Named(string? name) => name switch { "TEAM_ORDER" => Team.Order, "TEAM_CHAOS" => Team.Chaos, _ => null };
        return Named(Name(b, "Team")) ?? Named((c.Get(Text(b, "TeamVar")) as ScriptName)?.Text) ?? c.Owner.Team;
    }

    private static string StatName(string name) => name.StartsWith("IncPermanent", StringComparison.Ordinal) ? name[12..] : name[3..];
    private static int AimNumber(string name) => name switch { "TTYPE_Target" => 1, "TTYPE_Area" => 2, "TTYPE_Cone" => 3, "TTYPE_SelfAOE" => 4, "TTYPE_TargetOrLocation" => 5, "TTYPE_Location" => 6, _ => 0 };

    private float Stat(Unit unit, string name)
    {
        var fighter = Of(unit);
        return name switch
        {
            "GetBaseAttackDamage" => unit.AttackDamage, // the scripts of basic attacks use this, so it must hold the whole damage
            "GetFlatMagicDamageMod" => fighter.AbilityPower,
            "GetCritDamage" => fighter.CritDamage, // ours, not a name of the scripts
            "GetMovementSpeed" => unit.Speed,
            "GetCritChance" => fighter.CritChance, // ours: the whole chance
            _ => fighter[StatName(name)],
        };
    }

    private bool Status(Unit unit, string name) => name switch
    {
        "GetStealthed" => Of(unit).Is("Stealthed"), "GetCanMove" => Of(unit).CanMove, "GetCanCast" => Of(unit).CanCast, "IsMoving" => unit.Path.Count > 0, _ => false,
    };

    /// <summary>A script casts another spell, often a hidden one that holds the missile.</summary>
    private void CastFromScript(Context c, Block b)
    {
        if (UnitOf(c, b, "CasterVar") is not { IsDead: false } unit) return;
        var fighter = Of(unit);
        var index = SlotOf(b, "SlotNumber");
        if (!fighter.Slots.TryGetValue(index, out var slot) && fighter.Slots.Count == 0)
        {
            AddExtraSlots(fighter, _data.Character(unit.Character));
            slot = fighter.Slots.GetValueOrDefault(index);
        }
        if (slot?.Spell is not { } spell) return;
        var level = Amount(c, b, "OverrideForceLevel") is > 0 and var forced ? (int)forced : Math.Max(1, slot.Level);
        var target = UnitOf(c, b, "TargetVar");
        var at = PlaceOf(c, b, "PosVar") ?? target?.Position ?? unit.Position;
        var cast = new Cast(fighter, spell, index, level, target, at, PlaceOf(c, b, "EndPosVar") ?? at, ++_castId, _host.NewId());
        if (!Yes(b, "FireWithoutCasting")) { Start(cast); return; }
        if (spell.Kind != CastKind.Instant && spell.MissileSpeed > 0) TellMissile(cast, unit.Position, target);
        Execute(cast);
    }

    private readonly List<(Unit Unit, float Until)> _helpers = [];

    private void EndHelpers()
    {
        foreach (var (unit, _) in _helpers.Where(h => _host.Time >= h.Until && !h.Unit.IsDead).ToArray()) Damage(unit, unit, 1e6f, "TRUE_DAMAGE", "DAMAGESOURCE_INTERNALRAW");
        _helpers.RemoveAll(h => h.Unit.IsDead || _host.Time >= h.Until);
    }

    private readonly Dictionary<(string Effect, Unit On), float> _shownUntil = [];

    private bool IsShownAlready(string effect, Unit on, float pause)
    {
        if (_shownUntil.TryGetValue((effect, on), out var until) && _host.Time < until) return true;
        if (_shownUntil.Count > 1000) foreach (var (key, end) in _shownUntil.ToArray()) if (_host.Time >= end) _shownUntil.Remove(key);
        _shownUntil[(effect, on)] = _host.Time + pause;
        return false;
    }

    private void SummonFromScript(Context c, Block b)
    {
        var isPet = b.Kind != "SpawnMinion";
        var summoner = UnitOf(c, b, "MasterVar") ?? c.Owner; // MasterVar: ours, for what comes out of an enemy
        var master = Known(summoner)?.Master ?? summoner;
        var place = PlaceOf(c, b, "PosVar") ?? c.Owner.Position;
        var character = b.Kind == "CloneUnitPet" ? UnitOf(c, b, "UnitToCloneVar")?.Character ?? c.Owner.Character : Text(b, "Skin");
        var team = summoner == c.Owner ? TeamOf(c, b) : summoner.Team;
        var unit = _host.Summon(character, team, isPet || character == "SightWard" ? _host.Nearest(place) : place, // a ward inside a wall would see nothing
            new(Text(b, "Name"), master, isPet, _host.Time + Amount(c, b, "Duration"), c.Level, Amount(c, b, "HealthBonus"), Amount(c, b, "DamageBonus")));
        var data = _data.Character(character);
        var fighter = _fighters[unit] = new Fighter(unit, data) { Master = master };
        AddExtraSlots(fighter, data);
        if (Text(b, "AiScript").Equals("idle.lua", StringComparison.OrdinalIgnoreCase)) fighter.SetState("CanAttack", false);
        if (Yes(b, "Stunned") || Yes(b, "Rooted")) fighter.SetState("CanMove", false);
        if (Yes(b, "Stunned")) fighter.SetState("CanAttack", false);
        if (Yes(b, "Silenced")) fighter.SetState("CanCast", false);
        if (Yes(b, "MagicImmune")) fighter.SetState("MagicImmune", true);
        if (Yes(b, "Invulnerable")) { unit.Invulnerable = true; fighter.SetState("Targetable", false); }
        if (isPet && Text(b, "Buff") is { Length: > 0 } buff) AddBuff(unit, master, buff, "BUFF_REPLACE_EXISTING", "BUFF_CombatEnchancer", 1, 1, Amount(c, b, "Duration"), 0, c.Level, c.Next);
        Store(c, b, "DestVar", unit);
        // The scripts of September 2009 take their helpers away themselves; ours say how long they stay.
        if (b.Params.ContainsKey(OwnScripts.Ours) && Amount(c, b, "Duration") is > 0 and var stay) _helpers.Add((unit, _host.Time + stay));
    }
}
