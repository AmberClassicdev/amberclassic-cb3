using System.Buffers.Binary;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>A name of the game's script runtime, such as MAGIC_DAMAGE. Compared by its text.</summary>
internal sealed record ScriptName(string Text);

/// <summary>One building block of a script: what to do, its parameters, and the blocks inside it.</summary>
internal sealed record Block(string Kind, Dictionary<string, object?> Params, List<Block> Inner);

/// <summary>A spell or champion script of 2009: plain values, and a list of blocks for each event.</summary>
internal sealed class Script(string name)
{
    public string Name { get; } = name;
    public Dictionary<string, object?> Values { get; } = [];
    public Dictionary<string, List<Block>> Events { get; } = [];

    public bool Is(string value) => Values.GetValueOrDefault(value) is true;
    public float Number(string value) => Values.GetValueOrDefault(value) is float number ? number : 0;
}

/// <summary>
/// Reads the .luaobj scripts of 2009. Those with building blocks are Lua 5.1 bytecode that only fills tables,
/// so a few instructions are enough, and nothing of the file is ever run as a program.
/// </summary>
internal static class ScriptReader
{
    private const string EventSuffix = "BuildingBlocks";

    private sealed record Function(uint[] Code, object?[] Constants);

    /// <summary>The script, or null when the file holds something else than tables.</summary>
    public static Script? Read(string name, byte[] file)
    {
        Dictionary<string, object?> globals;
        try { globals = Run(Load(file)); }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException or InvalidCastException or OverflowException) { return null; }

        var script = new Script(name);
        foreach (var (key, value) in globals)
            if (key.EndsWith(EventSuffix, StringComparison.Ordinal) && value is Dictionary<object, object?> blocks) script.Events[key[..^EventSuffix.Length]] = Blocks(blocks);
            else script.Values[key] = Plain(value);
        return script;
    }

    private static List<Block> Blocks(Dictionary<object, object?> list)
    {
        var result = new List<Block>();
        for (var i = 1; list.TryGetValue((float)i, out var item); i++)
        {
            if (item is not Dictionary<object, object?> block || block.GetValueOrDefault("Function") is not ScriptName kind) continue;
            var parameters = new Dictionary<string, object?>();
            if (block.GetValueOrDefault("Params") is Dictionary<object, object?> given)
                foreach (var (key, value) in given) parameters[key.ToString()!] = Plain(value);
            result.Add(new(kind.Text.StartsWith("BB", StringComparison.Ordinal) ? kind.Text[2..] : kind.Text, parameters,
                block.GetValueOrDefault("SubBlocks") is Dictionary<object, object?> inner ? Blocks(inner) : []));
        }
        return result;
    }

    /// <summary>A list becomes an array, a table with names a dictionary.</summary>
    private static object? Plain(object? value)
    {
        if (value is not Dictionary<object, object?> table) return value;
        if (table.Count > 0 && table.Keys.All(k => k is float)) return Enumerable.Range(1, (int)table.Keys.Max(k => (float)k)).Select(i => Plain(table.GetValueOrDefault((float)i))).ToArray();
        return table.ToDictionary(p => p.Key.ToString()!, p => Plain(p.Value));
    }

    private static Function Load(byte[] file)
    {
        if (file.Length < 12 || file[0] != 0x1B || file[1] != 'L' || file[4] != 0x51) throw new InvalidDataException("not a Lua 5.1 file");
        int sizeOfNumber = file[10], at = 12;
        return Next();

        int Int() { var value = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at)); at += 4; return value; }
        int Count() { var value = Int(); return value >= 0 && value <= file.Length ? value : throw new InvalidDataException("bad length"); }
        string? Text()
        {
            var length = Count();
            if (length == 0) return null;
            var text = Encoding.Latin1.GetString(file, at, length - 1);
            at += length;
            return text;
        }
        object? Constant()
        {
            switch (file[at++])
            {
                case 0: return null;
                case 1: return file[at++] != 0;
                case 3:
                    var number = sizeOfNumber == 4 ? BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(at)) : (float)BinaryPrimitives.ReadDoubleLittleEndian(file.AsSpan(at));
                    at += sizeOfNumber;
                    return number;
                case 4: return Text();
                default: throw new InvalidDataException("unknown constant");
            }
        }
        Function Next()
        {
            Text(); Int(); Int();
            at += 4;
            var code = new uint[Count()];
            for (var i = 0; i < code.Length; i++) code[i] = (uint)Int();
            var constants = new object?[Count()];
            for (var i = 0; i < constants.Length; i++) constants[i] = Constant();
            for (var i = Count(); i > 0; i--) Next();
            at += 4 * Count();
            for (var i = Count(); i > 0; i--) { Text(); Int(); Int(); }
            for (var i = Count(); i > 0; i--) Text();
            return new(code, constants);
        }
    }

    private static Dictionary<string, object?> Run(Function function)
    {
        var registers = new object?[256];
        var globals = new Dictionary<string, object?>();
        foreach (var instruction in function.Code)
        {
            int a = (int)(instruction >> 6 & 0xFF), c = (int)(instruction >> 14 & 0x1FF), b = (int)(instruction >> 23), wide = (int)(instruction >> 14);
            object? Any(int index) => index >= 256 ? function.Constants[index - 256] : registers[index];
            switch (instruction & 0x3F)
            {
                case 0: registers[a] = registers[b]; break;                                             // move
                case 1: registers[a] = function.Constants[wide]; break;                                 // constant
                case 2: registers[a] = b != 0; break;                                                   // true or false
                case 3: for (var i = a; i <= b; i++) registers[i] = null; break;                        // nil
                case 5: registers[a] = globals.GetValueOrDefault((string)function.Constants[wide]!) ?? new ScriptName((string)function.Constants[wide]!); break;
                case 7: globals[(string)function.Constants[wide]!] = registers[a]; break;
                case 9: ((Dictionary<object, object?>)registers[a]!)[Any(b)!] = Any(c); break;          // table[key] = value
                case 10: registers[a] = new Dictionary<object, object?>(); break;                       // new table
                case 34:                                                                                // fill a list
                    for (var i = 1; i <= b; i++) ((Dictionary<object, object?>)registers[a]!)[(float)((c - 1) * 50 + i)] = registers[a + i];
                    break;
                case 30: return globals;                                                                // return
                default: registers[a] = null; break;
            }
        }
        return globals;
    }
}
