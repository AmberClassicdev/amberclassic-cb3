using System.Globalization;
using System.IO.Compression;

namespace Amberline.Beta2009;

/// <summary>How the player aims a spell (names from the client's symbol file).</summary>
internal enum Aim { Self = 0, Target = 1, Area = 2, Cone = 3, SelfArea = 4, TargetOrLocation = 5, Location = 6 }

/// <summary>What leaves the caster: nothing, a missile, a missile that jumps from target to target, or one that hits all on its line.</summary>
internal enum CastKind { Instant = 0, Missile = 1, Chain = 2, Line = 3 }

[Flags]
internal enum Affects
{
    Instant = 4, Enemies = 1 << 10, Friends = 1 << 11, Buildings = 1 << 12, NotSelf = 1 << 13, Neutral = 1 << 14,
    Minions = 1 << 15, Heroes = 1 << 16, Turrets = 1 << 17, AlwaysSelf = 1 << 18, Dead = 1 << 19, LaneMinionsOnly = 1 << 21,
    AnyKind = Minions | Heroes | Turrets, AnySide = Enemies | Friends | Neutral,
}

/// <summary>A spell of the beta: the numbers come from its own .inibin file, the effects from the script.</summary>
internal sealed class Spell(string name, CharacterData data, Script? script)
{
    public const int MaxLevel = 5;

    public string Name { get; } = name;
    public CharacterData Data { get; } = data;
    public Script? Script { get; } = script;

    // Where a file leaves a number out, the client takes the one given here (read in its code).
    public Aim Aim { get; } = (Aim)(int)data.Number("SpellData*TargettingType");
    public CastKind Kind { get; } = (CastKind)(int)Setting(script, data, "CastType");
    public Affects Affects { get; } = (Affects)(int)data.Number("SpellData*Flags");
    public float Range { get; } = data.Number("SpellData*CastRange", 400);
    public float Radius { get; } = data.Number("SpellData*CastRadius");
    public float ConeAngle { get; } = data.Number("SpellData*CastConeAngle", 45);
    public float ConeDistance { get; } = data.Number("SpellData*CastConeDistance", 400);
    public float LineWidth { get; } = Setting(script, data, "LineWidth");
    public float MissileSpeed { get; } = data.Number("SpellData*MissileSpeed", 500);
    public bool WorksWhileDead { get; } = data.Number("SpellData*IsDisabledWhileDead", 1) == 0;
    public bool WorksWhileDisabled { get; } = data.Number("SpellData*CanCastWhileDisabled") != 0;
    /// <summary>No order of its own player ends its channel: Infinite Duress, Crowstorm, Requiem. The client answers "Cant move while channeling!".</summary>
    public bool HoldsItsCaster { get; } = data.Number("SpellData*CantCancelWhileChanneling") != 0;
    // The client reads these three and never uses them: the wait was the work of the server.
    public bool StartsCommonWait { get; } = data.Number("SpellData*TriggersGlobalCooldown", 1) != 0;
    public bool SharesCommonWait { get; } = data.Number("SpellData*SubjectToGlobalCooldown", 1) != 0;
    /// <summary>Seconds a spell waits at the start of the game (SpellDataInst::SetSpellData adds it to the time it is ready at). Only Promote has one: 300.</summary>
    public float StartCooldown { get; } = data.Number("SpellData*StartCooldown");
    public bool IsOfSummoner { get; } = data.Number("SpellData*BelongsToAvatar") != 0;
    public float BounceRadius { get; } = data.Number("SpellData*BounceRadius", 450);
    public bool ComesBack { get; } = data.Number("SpellData*LineMissileBounces") != 0;

    /// <summary>Shown at the target when the spell hits, on this bone if there is one; the second one follows the target.</summary>
    public string? HitEffect { get; } = EffectOf(data, "HaveHitEffect", "HitEffectName");
    public string HitBone { get; } = data.Number("SpellData*HaveHitBone") != 0 ? data.Text("SpellData*HitBoneName") ?? "" : "";
    public string? AfterEffect { get; } = EffectOf(data, "HaveAfterEffect", "AfterEffectName");
    /// <summary>Shown at the place the spell is cast at.</summary>
    public string? PointEffect { get; } = EffectOf(data, "HavePointEffect", "PointEffectName");

    private static string? EffectOf(CharacterData data, string has, string name) => data.Number($"SpellData*{has}") != 0 && data.Text($"SpellData*{name}") is { Length: > 0 } effect ? effect : null;

    // The base of 0.5 s before the spell leaves and 2 s in all is known from later clients, not read in the beta.
    public float CastTime { get; } = Math.Max(0, .5f * (1 + data.Number("SpellData*DelayCastOffsetPercent")));
    public float TotalTime { get; } = Math.Max(0, 2 * (1 + data.Number("SpellData*DelayTotalTimePercent")));

    public float ChannelTime { get; } = script?.Number("ChannelDuration") ?? 0;
    public bool HasLevels => Data.Number("SpellData*ManaCost1", -1) >= 0 || Data.Number("SpellData*Cooldown1", -1) >= 0;

    /// <summary>Our own scripts may give a value of the file themselves: Crushing Wave is aimed at a unit and goes on past it, which the file cannot say.</summary>
    private static float Setting(Script? script, CharacterData data, string key) => script?.Values.GetValueOrDefault(key) is float value ? value : data.Number("SpellData*" + key);

    private float ByLevel(string key, int level, float otherwise) => Math.Max(0, Data.Number($"SpellData*{key}{level}", Data.Number($"SpellData*{key}", otherwise)));
    public float Cooldown(int level) => ByLevel("Cooldown", level, 10);
    public float ManaCost(int level) => ByLevel("ManaCost", level, 0);
}

/// <summary>
/// Finds spells by name. The beta files hold every number of a spell but not what it does: that was on the server.
/// The scripts come from an archive of the live game of 30 September 2009, the oldest one that contains them.
/// Where a number of a script is the live value of something that the beta defines differently, the beta wins.
/// </summary>
internal sealed class SpellLibrary
{
    private const string Pack = "HeroPak_client.zip";

    /// <summary>Where the server looks for the scripts. They are files of the game, so they are not in the repository.</summary>
    public static string ScriptArchive { get; } = Path.Combine(AppContext.BaseDirectory, "sorts-2009.zip");

    private readonly ClientData _data;
    private readonly Dictionary<string, byte[]> _live = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _names;
    private readonly Dictionary<string, Spell?> _spells = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Script?> _scripts = new(StringComparer.OrdinalIgnoreCase);

    public SpellLibrary(ClientData data, string? scripts)
    {
        _data = data;
        _names = data.Names(Pack).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (scripts is null || !File.Exists(scripts))
        {
            Log.Write("spells", "no script archive: champions gain levels, but their spells do nothing");
            return;
        }
        using var zip = ZipFile.OpenRead(scripts);
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            var content = new MemoryStream();
            stream.CopyTo(content);
            _live[entry.FullName.Replace('\\', '/')] = content.ToArray();
        }
        Log.Write("spells", $"{_live.Keys.Count(k => k.EndsWith(".luaobj", StringComparison.OrdinalIgnoreCase))} scripts loaded");
    }

    /// <summary>Values that the beta changed in a script, for the record.</summary>
    public List<string> Changes { get; } = [];

    private readonly Lock _gate = new(); // several games share this

    /// <summary>Reads every spell and script. Those of champions refer to each other, so a game would else read some in the middle of a fight.</summary>
    public void Warm()
    {
        const string folder = "DATA/Spells/", end = ".inibin";
        foreach (var name in _names) if (name.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && name.EndsWith(end, StringComparison.OrdinalIgnoreCase)) Find(name[folder.Length..^end.Length]);
        foreach (var name in _live.Keys)
            // TaskCastSpell and its like are not made of building blocks: they steered the bots.
            if (name.EndsWith(".luaobj", StringComparison.OrdinalIgnoreCase) && !name.Contains("/Task", StringComparison.OrdinalIgnoreCase)) lock (_gate) Script(Path.GetFileNameWithoutExtension(name) is var file && name.StartsWith("DATA/Talents/", StringComparison.OrdinalIgnoreCase) ? "Talent" + file : file, name[..^".luaobj".Length]);
    }

    private bool _hasItemTexts;
    /// <summary>Changes the scripts of the items, for the first game only: later ones share the scripts.</summary>
    public void ChangeItems(Action change) { lock (_gate) if (!_hasItemTexts) { _hasItemTexts = true; change(); } }

    public Spell? Find(string name)
    {
        lock (_gate) return Load(name);
    }

    private Spell? Load(string name)
    {
        if (_spells.TryGetValue(name, out var spell)) return spell;
        var path = $"DATA/Spells/{name}.inibin";
        return _spells[name] = _names.Contains(path) ? new Spell(name, new CharacterData(_data.Read(Pack, path)), ScriptOf(name)) : null;
    }

    public Script? ScriptOf(string name) { lock (_gate) return Script(name, $"DATA/Spells/{name}"); }
    public Script? ScriptOfCharacter(string name) { lock (_gate) return Script("CharScript" + name, $"DATA/Characters/{name}/Scripts/CharScript{name}")
        ?? Script(name, $"DATA/Characters/{name}/Scripts/{name}"); } // the turrets of the fountains

    public Script? ScriptOfTalent(int id) { lock (_gate) return Script("Talent" + id, $"DATA/Talents/{id}"); }

    /// <summary>The client asserts on a buff it has no file for, so those stay on the server.</summary>
    public bool ClientHasBuff(string name) => _names.Contains($"DATA/Spells/{name}.luaobj") && !ForgottenLooks.Contains(name);

    /// <summary>
    /// Marks that a spell leaves on its own hidden helper, and whose files still name looks for a champion: Wild Cards has those of the older Seal Fate, three
    /// cards that turn and the sign of a silence for 5 seconds; Mega Adhesive has the tar of a root, a quarter of a second in the middle of the glue. Not told,
    /// since a player saw the first as a fault: whether the server of 2009 told them is not known.
    /// The mark of Reckoning names halo_buf.troy, which this client has not: it draws a green ball in its place.
    /// </summary>
    private static readonly HashSet<string> ForgottenLooks = new(StringComparer.OrdinalIgnoreCase) { "WildCards", "MegaAdhesive", "ReckoningTarget" };

    public bool ClientHasEffect(string name)
    {
        var path = "DATA/Particles/" + Path.GetFileNameWithoutExtension(name);
        return _names.Contains(path + ".troybin") || _names.Contains(path + ".troy") || _names.Contains(path + ".prtbin") || _names.Contains(path + ".prt");
    }

    /// <summary>The number of a name on the network: ELF hash of its lower case letters.</summary>
    public static uint Hash(string name)
    {
        uint hash = 0;
        foreach (var c in name.ToLowerInvariant())
        {
            hash = (hash << 4) + (byte)c;
            var high = hash & 0xF0000000;
            hash ^= high >> 24 ^ high;
        }
        return hash;
    }

    private Script? Script(string name, string path)
    {
        if (_scripts.TryGetValue(path, out var script)) return script;
        script = OwnScripts.Find(name);
        if (script is null && _live.TryGetValue(path + ".luaobj", out var file))
        {
            try
            {
                if (ScriptReader.Read(name, file) is not { } read) throw new InvalidDataException("empty");
                UseBetaNumbers(read, path + ".inibin");
                Changes.AddRange(BetaTexts.Apply(read, ScriptOf));
                script = read;
            }
            catch (Exception error) { Log.Write("spells", $"{name}: script not read, {error.GetType().Name} {error.Message}"); }
        }
        return _scripts[path] = script;
    }

    private void UseBetaNumbers(Script script, string path)
    {
        if (!_live.TryGetValue(path, out var liveFile) || liveFile.Length < 12 || liveFile[0] != 1 || !_names.Contains(path)) return;
        CharacterData live = new(liveFile), beta = new(_data.Read(Pack, path));

        const string coefficient = "SpellData*Coefficient";
        float liveRatio = live.Number(coefficient), betaRatio = beta.Number(coefficient);
        var levels = new List<(float[] Live, float[] Beta)>();
        for (var effect = 1; effect <= 4; effect++)
        {
            float[] Read(CharacterData data) => [.. Enumerable.Range(1, Spell.MaxLevel).Select(i => data.Number($"SpellData*Effect{effect}Level{i}Amount"))];
            var (before, after) = (Read(live), Read(beta));
            if (before[0] != 0 && after[0] != 0 && before[1] != before[0] && !before.SequenceEqual(after)) levels.Add((before, after));
        }
        if (liveRatio == betaRatio && levels.Count == 0) return;
        foreach (var blocks in script.Events.Values) Visit(blocks);

        void Visit(List<Block> blocks)
        {
            foreach (var block in blocks)
            {
                foreach (var (key, value) in block.Params.ToArray())
                    if (key == "SpellDamageRatio" && liveRatio != betaRatio && betaRatio is > 0 and < 1 && value is float ratio && ratio == liveRatio)
                        Change(block, key, betaRatio);
                    else if (value is object?[] list && list.Length >= 3 && list.All(v => v is float))
                        foreach (var (before, after) in levels)
                        {
                            var known = list.Take(Math.Min(list.Length, before.Count(v => v != 0))).ToArray();
                            if (known.Length < 3 || !Enumerable.Range(0, known.Length).All(i => (float)known[i]! == before[i])) continue;
                            Change(block, key, after.Take(list.Length).Select(v => (object?)v).ToArray());
                            break;
                        }
                Visit(block.Inner);
            }
        }

        void Change(Block block, string key, object value)
        {
            Changes.Add($"{script.Name} {block.Kind} {key}: {Show(block.Params[key])} in September 2009, {Show(value)} in the beta");
            block.Params[key] = value;
        }
    }

    public static string Show(object? value) => value switch
    {
        object?[] list => string.Join('/', list.Select(Show)),
        float number => number.ToString(CultureInfo.InvariantCulture),
        ScriptName name => name.Text,
        _ => value?.ToString() ?? "nothing",
    };
}
