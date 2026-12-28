using System.Globalization;

namespace Amberline.Beta2009;

/// <summary>
/// Our own scripts, for the champions that never came out: no script of September 2009 covers them. They do what the texts of the closed beta 1 say, with the
/// numbers of its files. They are in old-champions.txt, one block on a line, those inside another one further to the right:
/// <code>
/// script Name                  the script of the spell or the buff, or CharScriptName for a champion
///   Setting=value
///   on Event
///     Kind Key=value ...
/// </code>
/// A value is a number, yes or no, a name, "a text", or [a b c] for one value per level.
/// </summary>
internal static class OwnScripts
{
    private sealed record Line(int Depth, string Text);

    private static readonly Dictionary<string, List<Line>> Sources = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Marks our blocks and scripts: a helper of theirs leaves when its Duration is over, where those of September 2009 end it themselves.</summary>
    public const string Ours = "Ours";

    /// <summary>What the blocks take when the line does not say it.</summary>
    private static readonly Dictionary<string, string> Usual = new()
    {
        ["ApplyDamage"] = "AttackerVar=Attacker TargetVar=Target DamageType=MAGIC_DAMAGE SourceDamageType=DAMAGESOURCE_SPELL PercentOfAttack=1",
        ["SpellBuffAdd"] = "TargetVar=Target AttackerVar=Attacker BuffAddType=BUFF_REPLACE_EXISTING BuffType=BUFF_CombatEnchancer MaxStack=1 NumberStacks=1",
        ["SpellBuffRemove"] = "TargetVar=Owner AttackerVar=Owner",
        ["IfHasBuff"] = "OwnerVar=Owner AttackerVar=Owner",
        ["IfNotHasBuff"] = "OwnerVar=Owner AttackerVar=Owner",
        ["IncHealth"] = "TargetVar=Owner",
        ["IncMana"] = "TargetVar=Owner",
        ["IncStat"] = "TargetVar=Owner",
        ["ForEachUnitInTargetArea"] = "AttackerVar=Attacker IteratorVar=Unit Flags=\"AffectEnemies AffectNeutral AffectMinions AffectHeroes\"",
        ["ExecutePeriodically"] = "TrackTimeVar=LastTime TrackTimeVarTable=InstanceVars",
        ["SpellEffectCreate"] = "BindObjectVar=Target TargetObjectVar=Target",
        ["GetSlotSpellInfo"] = "DestVar=Level SpellSlotValue=0 SpellbookType=SPELLBOOK_CHAMPION SlotType=SpellSlots OwnerVar=Owner Function=GetSlotSpellLevel",
        ["SetSlotSpellCooldownTime"] = "SpellSlotValue=0 SpellbookType=SPELLBOOK_CHAMPION SlotType=SpellSlots OwnerVar=Owner",
        ["SpawnMinion"] = "Team=TEAM_CASTER DestVar=Other",
        ["ForEachUnitWithBuff"] = "IteratorVar=Unit",
    };

    static OwnScripts()
    {
        using var reader = new StreamReader(typeof(OwnScripts).Assembly.GetManifestResourceStream("old-champions.txt")!);
        List<Line>? lines = null;
        while (reader.ReadLine() is { } raw)
        {
            var text = raw.Trim();
            if (text.Length == 0 || text[0] == '#') continue;
            if (text.StartsWith("script ", StringComparison.Ordinal))
            {
                lines = [];
                foreach (var name in text[7..].Split(' ')) Sources[name] = lines;
            }
            else lines!.Add(new(raw.Length - raw.TrimStart().Length, text));
        }
    }

    public static IEnumerable<string> Names => Sources.Keys;

    /// <summary>Our script of that name, or null.</summary>
    public static Script? Find(string name)
    {
        if (!Sources.TryGetValue(name, out var lines)) return null;
        var script = new Script(name);
        script.Values[Ours] = true;
        List<Block>? blocks = null;
        var open = new Stack<(int Depth, List<Block> Inner)>();
        foreach (var (depth, text) in lines)
        {
            if (text.StartsWith("on ", StringComparison.Ordinal))
            {
                script.Events[text[3..]] = blocks = [];
                open.Clear();
                open.Push((depth, blocks));
                continue;
            }
            var words = Words(text);
            if (blocks is null) { foreach (var word in words) Put(script.Values, word); continue; }
            while (open.Peek().Depth >= depth) open.Pop();
            var block = new Block(words[0], new() { [Ours] = true }, []);
            foreach (var word in Words(Usual.GetValueOrDefault(words[0], ""))) Put(block.Params, word);
            foreach (var word in words.Skip(1)) Put(block.Params, word);
            open.Peek().Inner.Add(block);
            open.Push((depth, block.Inner));
        }
        return script;
    }

    /// <summary>Splits at the spaces that are not inside "a text" or [a list].</summary>
    private static List<string> Words(string text)
    {
        var words = new List<string>();
        var (start, inside) = (0, false);
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] is '"' or '[' or ']') inside = !inside;
            if (i < text.Length && (inside || text[i] != ' ')) continue;
            if (i > start) words.Add(text[start..i]);
            start = i + 1;
        }
        return words;
    }

    private static void Put(Dictionary<string, object?> into, string word)
    {
        var (key, value) = word.IndexOf('=') is > 0 and var at ? (word[..at], word[(at + 1)..]) : throw new InvalidDataException($"old-champions.txt: {word}");
        into[key] = value[0] switch
        {
            '"' => value.Trim('"'),
            '[' => value.Trim('[', ']').Split(' ').Select(v => (object?)float.Parse(v, CultureInfo.InvariantCulture)).ToArray(),
            _ when float.TryParse(value, CultureInfo.InvariantCulture, out var number) => number,
            _ => value switch
            {
                "yes" => true, "no" => false,
                _ when IsName(key, value) => new ScriptName(value),
                _ => value,
            },
        };
    }

    /// <summary>Whether the scripts of 2009 write this as one of the names of the engine, such as MO_ADD, and not as a text.</summary>
    private static bool IsName(string key, string value) => key is "Stat" or "Status" or "Function" or "Info" || value.Split('_')[0] is "MO" or "CO" or "TEAM" or "BUFF" or "HIT" or "DAMAGESOURCE"
        || value.EndsWith("_DAMAGE", StringComparison.Ordinal) || value is "SpellSlots" or "ExtraSlots" || value.StartsWith("SPELLBOOK_", StringComparison.Ordinal) || value.StartsWith("ChannelingStop", StringComparison.Ordinal);
}
