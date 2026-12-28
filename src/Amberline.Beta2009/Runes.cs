namespace Amberline.Beta2009;

/// <summary>What one rune of the beta gives. Runes are item files, numbered from 5001 on.</summary>
internal sealed record Rune(int Id, string Color, IReadOnlyList<(string Stat, float Now, float PerLevel)> Stats);

/// <summary>The runes of the beta with their own numbers, read from DATA/Items of the client.</summary>
internal sealed class RuneCatalog
{
    /// <summary>Runes that a page holds: nine red, nine yellow, nine blue and three black (DATA/Platform/RuneSlots.xml).</summary>
    public const int Slots = 30;
    private const int First = 5001, Last = 5999;

    // The names in the files, and those that the scripts give to the same values. A name with "PerLevel" at its end is the same value for each level.
    private static readonly (string InFile, string Stat)[] Names =
    [
        ("FlatHPPoolMod", "FlatHPPoolMod"), ("rFlatHPModPerLevel", "FlatHPPoolMod"), ("FlatMPPoolMod", "FlatMPPoolMod"), ("rFlatMPModPerLevel", "FlatMPPoolMod"),
        ("FlatHPRegenMod", "FlatHPRegenMod"), ("rFlatHPRegenModPerLevel", "FlatHPRegenMod"), ("FlatMPRegenMod", "FlatMPRegenMod"), ("rFlatMPRegenModPerLevel", "FlatMPRegenMod"),
        ("FlatArmorMod", "FlatArmorMod"), ("rFlatArmorModPerLevel", "FlatArmorMod"), ("FlatSpellBlockMod", "FlatSpellBlockMod"), ("rFlatSpellBlockModPerLevel", "FlatSpellBlockMod"),
        ("FlatPhysicalDamageMod", "FlatPhysicalDamageMod"), ("rFlatPhysicalDamageModPerLevel", "FlatPhysicalDamageMod"),
        ("FlatMagicDamageMod", "FlatMagicDamageMod"), ("rFlatMagicDamageModPerLevel", "FlatMagicDamageMod"),
        ("PercentAttackSpeedMod", "PercentAttackSpeedMod"), ("rPercentAttackSpeedModPerLevel", "PercentAttackSpeedMod"),
        ("FlatCritChanceMod", "FlatCritChanceMod"), ("rFlatCritChanceModPerLevel", "FlatCritChanceMod"),
        ("FlatCritDamageMod", "FlatCritDamageMod"), ("rFlatCritDamageModPerLevel", "FlatCritDamageMod"),
        ("rFlatDodgeMod", "FlatDodgeMod"), ("rFlatDodgeModPerLevel", "FlatDodgeMod"),
        ("rFlatArmorPenetrationMod", "FlatArmorPenetrationMod"), ("rFlatArmorPenetrationModPerLevel", "FlatArmorPenetrationMod"),
        ("rFlatMagicPenetrationMod", "FlatMagicPenetrationMod"), ("rFlatMagicPenetrationModPerLevel", "FlatMagicPenetrationMod"),
        ("rPercentCooldownMod", "PercentCooldownMod"), ("rPercentCooldownModPerLevel", "PercentCooldownMod"),
        ("PercentMovementSpeedMod", "PercentMovementSpeedMod"), ("PercentEXPBonus", "PercentEXPBonus"),
        ("rPercentTimeDeadMod", "PercentRespawnTimeMod"), ("rFlatGoldPer10Mod", "FlatGoldPer10Mod"),
    ];

    private readonly Dictionary<int, Rune> _runes = [];

    public RuneCatalog(ClientData data)
    {
        foreach (var (name, file) in data.Tables("HeroPak_client.zip", "DATA/Items/"))
        {
            if (!int.TryParse(name, out var id) || id is < First or > Last) continue;
            var stats = Names.Select(n => (n.Stat, Value: file.Number("Data*" + n.InFile), ByLevel: n.InFile.EndsWith("PerLevel", StringComparison.Ordinal))).Where(n => n.Value != 0)
                .Select(n => n.Stat == "PercentRespawnTimeMod" ? n with { Value = -n.Value } : n) // the file says 0.05 for "-5% time dead"
                .Select(n => (n.Stat, n.ByLevel ? 0 : n.Value, n.ByLevel ? n.Value : 0)).ToArray();
            _runes[id] = new(id, file.Text("Data*AvatarItemType") ?? "", stats);
        }
    }

    public IEnumerable<Rune> All => _runes.Values;
    public Rune? Find(int id) => _runes.GetValueOrDefault(id);
}
