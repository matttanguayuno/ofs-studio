using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Validation;

/// <summary>
/// Converts the YAML representation model to JSON for schema validation, resolving plain scalars with the YAML 1.2
/// core schema and recording where each JSON Pointer came from.
/// </summary>
public static partial class YamlJson
{
    public sealed class SourceMap
    {
        public Dictionary<string, YamlNode> Values { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, YamlNode> Keys { get; } = new(StringComparer.Ordinal);

        /// <summary>The closest node for a pointer, walking up to ancestors when needed.</summary>
        public YamlNode? Find(string pointer, bool preferKey = false)
        {
            for (var p = pointer; ; p = p[..p.LastIndexOf('/')])
            {
                if (preferKey && Keys.TryGetValue(p, out var k)) return k;
                if (Values.TryGetValue(p, out var v)) return v;
                if (p.Length == 0) return null;
            }
        }
    }

    public static JsonNode? Convert(YamlNode node, SourceMap map, string pointer = "")
    {
        map.Values[pointer] = node;
        switch (node)
        {
            case YamlMappingNode m:
            {
                var obj = new JsonObject();
                foreach (var kv in m.Children)
                {
                    var key = kv.Key is YamlScalarNode ks ? ks.Value ?? "" : kv.Key.ToString();
                    var childPtr = pointer + "/" + Escape(key);
                    map.Keys[childPtr] = kv.Key;
                    obj[key] = Convert(kv.Value, map, childPtr);
                }

                return obj;
            }

            case YamlSequenceNode s:
            {
                var arr = new JsonArray();
                var i = 0;
                foreach (var item in s.Children) arr.Add(Convert(item, map, $"{pointer}/{i++}"));
                return arr;
            }

            case YamlScalarNode sc:
                return Scalar(sc);

            default:
                return null;
        }
    }

    private static string Escape(string key) => key.Replace("~", "~0").Replace("/", "~1");

    private static JsonNode? Scalar(YamlScalarNode s)
    {
        var value = s.Value ?? "";
        var tag = s.Tag.IsEmpty ? null : s.Tag.Value;
        if (tag is "tag:yaml.org,2002:str" or "!!str" || s.Style != ScalarStyle.Plain) return JsonValue.Create(value);

        switch (value)
        {
            case "" or "~" or "null" or "Null" or "NULL": return null;
            case "true" or "True" or "TRUE": return JsonValue.Create(true);
            case "false" or "False" or "FALSE": return JsonValue.Create(false);
            case ".inf" or ".Inf" or ".INF" or "+.inf" or "+.Inf" or "+.INF": return JsonValue.Create(double.MaxValue);
            case "-.inf" or "-.Inf" or "-.INF": return JsonValue.Create(double.MinValue);
        }

        if (IntRegex().IsMatch(value) && long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l))
            return JsonValue.Create(l);
        if (value.StartsWith("0x", StringComparison.Ordinal) && long.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
            return JsonValue.Create(hex);
        if (FloatRegex().IsMatch(value) && decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
            return JsonValue.Create(d);
        return JsonValue.Create(value);
    }

    [GeneratedRegex(@"^[-+]?[0-9]+$")]
    private static partial Regex IntRegex();

    [GeneratedRegex(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?$")]
    private static partial Regex FloatRegex();
}
