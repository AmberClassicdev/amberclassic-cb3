namespace Amberline.Beta2009;

/// <summary>
/// The constant effects that items have beside their plain values. The client only shows them as text (its tooltips,
/// DATA/Menu/fontconfig_en_US.txt); the numbers are those of that text.
/// </summary>
internal static class ItemPassives
{
    /// <summary>Marked UNIQUE: the same item twice counts once. Different items add up.</summary>
    private static readonly Dictionary<int, (string Stat, float Amount)> Unique = new()
    {
        [3024] = ("PercentCooldownMod", -.20f), // Glacial Shroud
        [3031] = ("FlatCritDamageMod", .5f), // Infinity Edge: 250 % instead of 200 %
        [3035] = ("PercentArmorPenetrationMod", .40f), // Last Whisper
        [3065] = ("PercentCooldownMod", -.12f), // Spirit Visage
        [3089] = ("PercentMagicDamageMod", .25f), // Zhonya's Ring
        [3101] = ("PercentCooldownMod", -.10f), // Stinger
        [3108] = ("PercentCooldownMod", -.10f), // Fiendish Codex
        [3110] = ("PercentCooldownMod", -.25f), // Frozen Heart
        [3115] = ("PercentCooldownMod", -.15f), // Nashor's Tooth: its plain line, the passive text is a copy of Frozen Heart's
    };

    /// <summary>Gold every ten seconds, for each such item.</summary>
    private static readonly Dictionary<int, float> GoldPerTenSeconds = new()
    {
        [1055] = 1, // Doran's Blade
        [3093] = 5, // Avarice Blade
        [3096] = 5, // Philosopher's Stone
        [3098] = 5, // Kage's Lucky Pick
    };

    public static (string Stat, float Amount)? Of(int item) => Unique.TryGetValue(item, out var passive) ? passive : null;

    public static float Income(int item) => GoldPerTenSeconds.GetValueOrDefault(item);
}
