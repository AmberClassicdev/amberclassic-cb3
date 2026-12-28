using System.Buffers.Binary;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>
/// In the sound bank of the beta, three lists of voice lines are marked so that the client always says the first one: Twisted Fate and Ashe when they walk,
/// Master Yi when he attacks. The other lines are there, and later versions play them all. These three lists get the mark of every other champion's.
/// </summary>
internal static class Voices
{
    private static readonly string[] Stuck = ["cardmaster/Move2D", "bowmaster/Move2D", "masteryi/Attack2D"];
    // Which of the ten ways of playing at the start of the bank a list uses.
    private const uint AlwaysTheFirst = 4, AsTheOthers = 0;

    /// <param name="client">A copy made for this server, never the player's own beta.</param>
    /// <returns>How many lists were changed.</returns>
    public static int Free(string client)
    {
        var path = Path.Combine(client, "Game", "DATA", "Sounds", "FMOD", "LoL_Audio_en_US.fev");
        if (!File.Exists(path)) return 0;
        var bank = File.ReadAllBytes(path);
        var changed = Free(bank);
        if (changed == 0) return 0;
        File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllBytes(path + ".part", bank);
        File.Move(path + ".part", path, overwrite: true);
        return changed;
    }

    internal static int Free(byte[] bank)
    {
        var changed = 0;
        foreach (var list in Stuck)
        {
            var name = Encoding.ASCII.GetBytes($"/Dialogue-Champions/{list}\0");
            if (bank.AsSpan().IndexOf(name) is not (>= 0 and var at) || at + name.Length + 4 > bank.Length) continue;
            var mark = bank.AsSpan(at + name.Length, 4);
            if (BinaryPrimitives.ReadUInt32LittleEndian(mark) != AlwaysTheFirst) continue;
            BinaryPrimitives.WriteUInt32LittleEndian(mark, AsTheOthers);
            changed++;
        }
        return changed;
    }
}
