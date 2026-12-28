namespace Amberline.Beta2009;

/// <summary>Groups of values the client keeps for a unit (packet 164). Their meaning depends on the kind of unit, see StatIndex.</summary>
internal enum StatGroup : byte { Owner = 1, Local1 = 2, Local2 = 4, Map = 8, OnVisible = 16 }

/// <summary>Values of a unit as the client knows them. Remembers which ones changed since they were last sent.</summary>
internal sealed class Replicated
{
    private readonly SortedDictionary<(StatGroup Group, int Index), (uint Value, bool Changed)> _values = [];

    public void Show(StatGroup group, int index, float value) => Show(group, index, BitConverter.SingleToUInt32Bits(value));

    public void Show(StatGroup group, int index, uint value)
    {
        if (_values.TryGetValue((group, index), out var old) && old.Value == value) return;
        _values[(group, index)] = (value, true);
    }

    public bool HasChanges(bool owner) => _values.Any(v => v.Value.Changed && (v.Key.Group == StatGroup.Owner) == owner);

    public void MarkSent()
    {
        foreach (var (key, value) in _values.Where(v => v.Value.Changed).ToArray()) _values[key] = (value.Value, false);
    }

    /// <summary>
    /// Writes one unit into packet 164: the groups present, the unit, then for each group a mask and its values. False when there is nothing to say.
    /// </summary>
    public bool Write(Packet packet, uint unit, bool owner, bool everything)
    {
        var groups = _values.Where(v => (v.Key.Group == StatGroup.Owner) == owner && (everything || v.Value.Changed)).GroupBy(v => v.Key.Group).ToArray();
        if (groups.Length == 0) return false;
        packet.U8(groups.Sum(g => (int)g.Key)).U32(unit);
        foreach (var group in groups)
        {
            packet.U32(group.Aggregate(0u, (mask, v) => mask | 1u << v.Key.Index));
            foreach (var value in group) packet.U32(value.Value.Value);
        }
        return true;
    }
}
