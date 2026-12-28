using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>Reads what the server needs from the player's own Game folder: HeroPak_client.zip and Map1.zip, and Map2.zip for the winter map.</summary>
internal sealed class ClientData(string gameFolder, string? oldChampions = null)
{
    private readonly string? _oldChampions = oldChampions ?? OldChampions.PackPath;

    // The archives list tens of thousands of files, and reading that list takes long enough to stop a running game for a moment: each stays open once used.
    private readonly Dictionary<string, Dictionary<string, ZipArchiveEntry>> _archives = [];

    private Dictionary<string, ZipArchiveEntry> Archive(string archive)
    {
        if (_archives.TryGetValue(archive, out var entries)) return entries;
        entries = new(StringComparer.OrdinalIgnoreCase);
        var zip = new ZipArchive(new FileStream(Path.Combine(gameFolder, archive), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        foreach (var entry in zip.Entries) entries.TryAdd(entry.FullName.Replace('\\', '/'), entry);
        // On a player's computer they are in the archive of the game already, maybe from an earlier version of ours: ours counts, as in the client, which the launcher updates.
        if (archive == "HeroPak_client.zip" && _oldChampions is not null && File.Exists(_oldChampions))
            foreach (var entry in new ZipArchive(new FileStream(_oldChampions, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)).Entries.Where(e => e.FullName.StartsWith("DATA/", StringComparison.Ordinal))) entries[entry.FullName] = entry;
        return _archives[archive] = entries;
    }

    public byte[] Read(string archive, string name)
    {
        lock (_archives) // several games share this
        {
            var entry = Archive(archive).GetValueOrDefault(name) ?? throw new FileNotFoundException($"{name} is not in {archive}");
            using var stream = entry.Open();
            var data = new MemoryStream();
            stream.CopyTo(data);
            return data.ToArray();
        }
    }

    /// <summary>The maps that this folder has: 1, and 2 when the winter map is there.</summary>
    public int[] Maps => File.Exists(Path.Combine(gameFolder, "Map2.zip")) ? [1, 2] : [1];

    /// <summary>The spells and their scripts, read once for all the games of this server.</summary>
    public SpellLibrary Library { get { lock (_gate) return field ??= new SpellLibrary(this, SpellLibrary.ScriptArchive); } }
    /// <summary>The items, for all the games of this server too.</summary>
    public ItemCatalog Items { get { lock (_gate) return field ??= new ItemCatalog(this); } }
    private readonly Lock _gate = new();

    /// <summary>Reads beforehand what games will ask for, so that no game stops to read a file.</summary>
    public void WarmSoon() => new Thread(() =>
    {
        try { Warm(); GameServer.Rehearse(this); }
        catch (Exception error) { Log.Write("server", $"the files of the game could not be read beforehand: {error}"); }
        KeepTidy();
    }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "warm up" }.Start();

    /// <summary>
    /// Clears the memory in small portions. Left to itself .NET waits for some 200 MB, and then stops every game for a tenth of a second or more;
    /// this way it takes a few milliseconds, too short to be felt. The size that starts it cannot be set in the program's own settings.
    /// </summary>
    private static void KeepTidy()
    {
        const long portion = 8 << 20;
        GC.Collect(); // what was read stays for good: it need not be looked at again each time
        GC.Collect();
        var last = GC.GetTotalAllocatedBytes();
        for (var times = 1; ; Thread.Sleep(200))
        {
            if (GC.GetTotalAllocatedBytes() is var now && now - last < portion) continue;
            last = now;
            GC.Collect(times++ % 16 == 0 ? 1 : 0);
        }
    }

    public void Warm()
    {
        var began = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var name in Names("HeroPak_client.zip"))
            if (name.Split('/') is ["DATA", "Characters", var character, var file] && file.Equals(character + ".inibin", StringComparison.OrdinalIgnoreCase))
            {
                // As the champion writes the names of its spells: the bots know them so, and the files are not always spelt the same.
                for (var i = 1; i <= 4; i++) if (Character(character).Text($"Data*Spell{i}") is { Length: > 0 } spell) Library.Find(spell);
                MissileSpeed(character);
            }
        Library.Warm();
        foreach (var map in Maps) Names($"Map{map}.zip");
        _ = Items;
        Log.Write("server", $"the files of the game are read, {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s");
    }

    /// <summary>A text file beside the archives, or null when it is not there.</summary>
    public string? LooseText(string name) => Path.Combine(gameFolder, name) is var path && File.Exists(path) ? File.ReadAllText(path, Encoding.Latin1) : null;

    /// <summary>Every file of an archive, with forward slashes.</summary>
    public string[] Names(string archive)
    {
        lock (_archives) return [.. Archive(archive).Keys];
    }

    /// <summary>Whether the client that plays from these files has this character.</summary>
    public bool HasCharacter(string name) => Has("HeroPak_client.zip", $"DATA/Characters/{name}/{name}.inibin");

    private bool Has(string archive, string name) { lock (_archives) return Archive(archive).ContainsKey(name); }

    private readonly Dictionary<string, CharacterData> _files = [];
    private readonly Dictionary<string, bool> _attacks = [];

    public CharacterData Table(string archive, string name)
    {
        lock (_files)
        {
            if (!_files.TryGetValue(name, out var file)) _files[name] = file = new CharacterData(Read(archive, name));
            return file;
        }
    }

    /// <summary>All the tables of a folder, by file name. Reads the archive once.</summary>
    public IReadOnlyList<(string Name, CharacterData Table)> Tables(string archive, string folder)
    {
        return [.. Names(archive).Where(n => n.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && n.EndsWith(".inibin", StringComparison.OrdinalIgnoreCase))
            .Select(n => (Path.GetFileNameWithoutExtension(n), new CharacterData(Read(archive, n))))];
    }

    public CharacterData Character(string name) => Table("HeroPak_client.zip", $"DATA/Characters/{name}/{name}.inibin");

    /// <summary>The picture of a spell ("Annie_Disintegrate.dds"), or null.</summary>
    public string? SpellIcon(string spell) => Table("HeroPak_client.zip", $"DATA/Spells/{spell}.inibin").Text("SpellData*InventoryIcon");

    /// <summary>Speed of the basic attack's missile, zero when the attack is a blow.</summary>
    public float MissileSpeed(string character)
    {
        // Helpers of spells, such as a trap, have no attack.
        var name = $"DATA/Spells/{character}BasicAttack.inibin";
        bool exists;
        lock (_attacks) // several games share this
            if (!_attacks.TryGetValue(name, out exists)) _attacks[name] = exists = Has("HeroPak_client.zip", name);
        if (!exists) return 0;
        var attack = Table("HeroPak_client.zip", name);
        return attack.Number("SpellData*CastType") == 1 ? attack.Number("SpellData*MissileSpeed") : 0;
    }

    /// <summary>The part of its range in which a champion begins to strike somebody who runs away. Without a value of its own, that of the client: CharacterDataArray::Add, 0x6ffbfb.</summary>
    public float ChasingRange(string character) =>
        Character(character) is var values && values.Number("Data*ChasingAttackRangePercent", 0) is > 0 and var own ? own : values.Number("Data*AttackRange") < 275 ? .4f : .8f;

    /// <summary>Middle of an object of the map scene, such as a turret or a spawn point.</summary>
    public Vector2 SceneObject(int map, string name)
    {
        var data = Read($"Map{map}.zip", $"LEVELS/Map{map}/Scene/{name}.SCB");
        float At(int offset) => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(offset));
        // r3d2Mesh header: magic 8, version 4, name 128, counts 12, then the bounding box as lowest corner and size. The client puts a building
        // in the middle of it (obj_Building::Load, 0x711c90).
        return new(At(152) + At(164) / 2, At(160) + At(172) / 2);
    }
}

/// <summary>A 2009 character or spell file: a table of (hash of "section*name", offset) and texts.</summary>
internal sealed class CharacterData
{
    /// <summary>For units without a file, such as an inhibitor.</summary>
    public static CharacterData None { get; } = new([1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);

    private readonly Dictionary<uint, string> _values = [];

    public CharacterData(byte[] file)
    {
        if (file[0] != 1) throw new InvalidDataException($"character file version {file[0]}, expected 1");
        var count = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        for (var i = 0; i < count; i++)
        {
            var row = file.AsSpan(12 + 8 * i);
            var text = file.AsSpan(12 + 8 * count + BinaryPrimitives.ReadInt32LittleEndian(row[4..]));
            _values[BinaryPrimitives.ReadUInt32LittleEndian(row)] = Encoding.Latin1.GetString(text[..text.IndexOf((byte)0)]);
        }
    }

    public string? Text(string key) => _values.GetValueOrDefault(Hash(key));

    public float Number(string key, float fallback = 0) =>
        float.TryParse(Text(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private static uint Hash(string key) => key.ToLowerInvariant().Aggregate(0u, (hash, c) => hash * 65599 + c);
}
