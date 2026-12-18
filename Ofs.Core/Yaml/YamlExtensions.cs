using System.Diagnostics.CodeAnalysis;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Yaml;

/// <summary>Lenient accessors over the YAML representation model; invalid shapes read as missing.</summary>
public static class YamlExtensions
{
    public static YamlNode? Get(this YamlNode? node, string key)
    {
        if (node is not YamlMappingNode map) return null;
        foreach (var kv in map.Children)
        {
            if (kv.Key is YamlScalarNode k && k.Value == key) return kv.Value;
        }

        return null;
    }

    public static bool Has(this YamlNode? node, string key) => node.Get(key) is not null;

    public static YamlScalarNode? KeyNode(this YamlNode? node, string key)
    {
        if (node is not YamlMappingNode map) return null;
        foreach (var kv in map.Children)
        {
            if (kv.Key is YamlScalarNode k && k.Value == key) return k;
        }

        return null;
    }

    /// <summary>A scalar's string value; null for missing, non-scalar and YAML null values.</summary>
    public static string? Str(this YamlNode? node, string key) => AsString(node.Get(key));

    public static string? AsString(this YamlNode? node) =>
        node is YamlScalarNode s && !IsNull(s) ? s.Value : null;

    public static bool IsNull(this YamlScalarNode s) =>
        s.Style == ScalarStyle.Plain && s.Value is null or "" or "~" or "null" or "Null" or "NULL";

    public static bool IsExplicitNull(this YamlNode? node) => node is YamlScalarNode s && s.IsNull();

    public static bool? Bool(this YamlNode? node, string key) => node.Get(key) is YamlScalarNode { Style: ScalarStyle.Plain } s
        ? s.Value switch { "true" or "True" or "TRUE" => true, "false" or "False" or "FALSE" => false, _ => null }
        : null;

    public static double? Number(this YamlNode? node, string key) =>
        node.Get(key) is YamlScalarNode s && double.TryParse(s.Value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;

    public static YamlMappingNode? Map(this YamlNode? node, string key) => node.Get(key) as YamlMappingNode;

    public static YamlSequenceNode? Seq(this YamlNode? node, string key) => node.Get(key) as YamlSequenceNode;

    public static IEnumerable<YamlNode> Items(this YamlNode? node, string key) =>
        node.Get(key) is YamlSequenceNode seq ? seq.Children : [];

    /// <summary>String items of a sequence, or a single string treated as a one-item list.</summary>
    public static IReadOnlyList<string> StrList(this YamlNode? node, string key) => node.Get(key) switch
    {
        YamlSequenceNode seq => seq.Children.Select(AsString).Where(s => s is not null).Cast<string>().ToList(),
        YamlScalarNode s when !s.IsNull() => [s.Value!],
        _ => [],
    };

    public static IEnumerable<(string Key, YamlNode Value, YamlScalarNode KeyNode)> Entries(this YamlNode? node)
    {
        if (node is not YamlMappingNode map) yield break;
        foreach (var kv in map.Children)
        {
            if (kv.Key is YamlScalarNode k && k.Value is not null) yield return (k.Value, kv.Value, k);
        }
    }

    public static IEnumerable<(string Key, YamlNode Value, YamlScalarNode KeyNode)> Entries(this YamlNode? node, string key) =>
        node.Get(key).Entries();

    public static bool TryGetMap(this YamlNode? node, string key, [NotNullWhen(true)] out YamlMappingNode? map)
    {
        map = node.Map(key);
        return map is not null;
    }

    /// <summary>A short, single-line rendering of a node for summaries.</summary>
    public static string Summarize(this YamlNode? node, int max = 80)
    {
        var s = node switch
        {
            null => "",
            YamlScalarNode sc when sc.IsNull() => "null",
            YamlScalarNode sc => sc.Value ?? "",
            YamlSequenceNode seq => "[" + string.Join(", ", seq.Children.Select(c => c.Summarize(max))) + "]",
            YamlMappingNode map => "{ " + string.Join(", ", map.Children.Select(kv => $"{kv.Key.Summarize(max)}: {kv.Value.Summarize(max)}")) + " }",
            _ => node.ToString(),
        };
        s = s.ReplaceLineEndings(" ").Trim();
        return s.Length > max ? s[..(max - 1)] + "…" : s;
    }
}
