using RtmpSharp.IO;
using RtmpSharp.IO.AMF3;

namespace Amberline.Beta2009;

/// <summary>AMF objects as the 2009 lobby client registers them (class aliases read from LolClient.swf 0.25.09).</summary>
internal static class Wire
{
    public const string Root = "com.riotgames.platform.";

    public static AsObject Obj(string alias, params (string Name, object? Value)[] fields)
    {
        var value = new AsObject(alias.Length == 0 ? "" : Root + alias);
        foreach (var (name, field) in fields) value[name] = field;
        return value;
    }

    public static ArrayCollection List(IEnumerable<object?> values)
    {
        var list = new ArrayCollection();
        foreach (var value in values) list.Add(value);
        return list;
    }

    public static ArrayCollection List(params object?[] values) => List((IEnumerable<object?>)values);

    public static object? Get(object? source, string name) =>
        source is IDictionary<string, object> map && map.TryGetValue(name, out var value) ? value : null;

    public static int Int(object? value) => value is null ? 0 : Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
}
