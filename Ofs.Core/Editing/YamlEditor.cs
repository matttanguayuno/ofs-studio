using System.Text;
using System.Text.RegularExpressions;
using Ofs.Core.Yaml;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Editing;

/// <summary>
/// Surgical edits on YAML text. Every operation re-parses the text, locates the target node by key path, and
/// splices new text in place, so comments, ordering and formatting elsewhere in the file are preserved.
/// Path segments are mapping keys (<see cref="string"/>) or sequence indexes (<see cref="int"/>).
/// </summary>
public static partial class YamlEditor
{
    public sealed class EditException(string message) : Exception(message);

    private sealed record Located(ParsedYaml Doc, YamlNode Node, YamlMappingNode? ParentMap, YamlScalarNode? Key, YamlSequenceNode? ParentSeq);

    private static ParsedYaml ParseOrThrow(string text)
    {
        var doc = ParsedYaml.Parse(text, null);
        if (doc.Error is not null) throw new EditException($"The YAML must be valid before it can be edited ({doc.Error.Message}, line {doc.Error.Line}).");
        return doc;
    }

    private static Located? Find(ParsedYaml doc, IReadOnlyList<object> path)
    {
        YamlNode? node = doc.Root;
        YamlMappingNode? parentMap = null;
        YamlScalarNode? key = null;
        YamlSequenceNode? parentSeq = null;
        foreach (var seg in path)
        {
            switch (seg)
            {
                case string k when node is YamlMappingNode m:
                    parentMap = m;
                    parentSeq = null;
                    key = node.KeyNode(k);
                    node = key is null ? null : m.Children[key];
                    break;
                case int i when node is YamlSequenceNode s && i >= 0 && i < s.Children.Count:
                    parentSeq = s;
                    parentMap = null;
                    key = null;
                    node = s.Children[i];
                    break;
                default:
                    return null;
            }

            if (node is null) return null;
        }

        return node is null ? null : new Located(doc, node, parentMap, key, parentSeq);
    }

    public static bool Exists(string text, params object[] path) => Find(ParseOrThrow(text), path) is not null;

    /// <summary>Sets a scalar value, adding the key to its parent mapping when missing. Null removes the key.</summary>
    public static string SetScalar(string text, IReadOnlyList<object> path, string? value, IReadOnlyList<string>? insertBefore = null)
    {
        if (value is null) return Remove(text, path, ignoreMissing: true);
        var doc = ParseOrThrow(text);
        var loc = Find(doc, path);
        if (loc is null)
        {
            if (path[^1] is not string key) throw new EditException("Cannot add an item by index.");
            return AddEntry(text, path.Take(path.Count - 1).ToList(), key, value, insertBefore);
        }

        var indent = loc.Key is not null ? (int)loc.Key.Start.Column - 1 : IndentOfLine(text, (int)loc.Node.Start.Index);
        return ReplaceValue(text, loc, FormatScalar(value, indent + 2), isBlock: value.Contains('\n'));
    }

    /// <summary>Replaces any value (scalar or collection) with an emitted YAML value.</summary>
    public static string SetValue(string text, IReadOnlyList<object> path, object value, IReadOnlyList<string>? insertBefore = null)
    {
        if (value is string s) return SetScalar(text, path, s, insertBefore);
        var doc = ParseOrThrow(text);
        var loc = Find(doc, path);
        if (loc is null)
        {
            if (path[^1] is not string key) throw new EditException("Cannot add an item by index.");
            return AddEntry(text, path.Take(path.Count - 1).ToList(), key, value, insertBefore);
        }

        var indent = loc.Key is not null ? (int)loc.Key.Start.Column - 1 : IndentOfLine(text, (int)loc.Node.Start.Index);
        return ReplaceValue(text, loc, "\n" + Emit(value, indent + 2), isBlock: true);
    }

    private static string ReplaceValue(string text, Located loc, string replacement, bool isBlock)
    {
        var node = loc.Node;
        var start = (int)node.Start.Index;
        var end = loc.Doc.EndIndexOf(node);

        // An empty/null value has no extent; replace right after "key:".
        if (node is YamlScalarNode { Value: "" or null } && loc.Key is not null && end <= start)
        {
            start = end = ColonAfter(text, (int)loc.Key.End.Index);
            replacement = " " + replacement.TrimStart(' ');
        }

        var span = text[start..end];
        var trailing = TrailingLineBreaks(node, span);

        if (replacement.StartsWith('\n'))
        {
            // Collections start on the next line: splice right after "key:".
            if (loc.Key is not null) start = ColonAfter(text, (int)loc.Key.End.Index);
        }
        else if (isBlock)
        {
            // Keep a trailing comment on the indicator line rather than inside the block.
            var eol = text.IndexOf('\n', end);
            var rest = eol < 0 ? text[end..] : text[end..eol];
            var hash = rest.IndexOf(" #", StringComparison.Ordinal);
            if (trailing.Length == 0 && hash >= 0 && rest[..hash].Trim().Length == 0)
            {
                var comment = rest[(hash + 1)..];
                var nl = replacement.IndexOf('\n');
                replacement = replacement[..nl] + " " + comment + replacement[nl..];
                end += rest.Length;
            }
        }

        var trailingAfter = trailing.Length > 0 && !replacement.EndsWith('\n') ? trailing : "";
        return text[..start] + replacement + trailingAfter + text[end..];
    }

    private static string TrailingLineBreaks(YamlNode node, string span)
    {
        if (node is not YamlScalarNode { Style: ScalarStyle.Literal or ScalarStyle.Folded }) return "";
        var i = span.Length;
        while (i > 0 && (span[i - 1] == '\n' || span[i - 1] == ' ')) i--;
        return span[i..];
    }

    private static int ColonAfter(string text, int keyEnd)
    {
        var i = keyEnd;
        while (i < text.Length && text[i] != ':') i++;
        return Math.Min(i + 1, text.Length);
    }

    /// <summary>Adds <c>key: value</c> to the mapping at <paramref name="mapPath"/>, creating it when missing.</summary>
    public static string AddEntry(string text, IReadOnlyList<object> mapPath, string key, object value, IReadOnlyList<string>? insertBefore = null)
    {
        var doc = ParseOrThrow(text);
        YamlNode? container = mapPath.Count == 0 ? doc.Root : Find(doc, mapPath)?.Node;

        if (container is null || container is YamlScalarNode { Value: "" or null })
        {
            if (mapPath.Count == 0) throw new EditException("The document has no root mapping.");
            var created = new List<KeyValuePair<string, object>> { new(key, value) };
            return container is null
                ? AddEntry(text, mapPath.Take(mapPath.Count - 1).ToList(), (string)mapPath[^1], created, insertBefore: null)
                : SetValue(text, mapPath, created);
        }

        if (container is not YamlMappingNode map) throw new EditException($"'{string.Join('.', mapPath)}' is not a mapping.");
        if (map.Style == MappingStyle.Flow || map.Children.Count == 0)
        {
            var existing = map.Children.Select(kv => new KeyValuePair<string, object>(((YamlScalarNode)kv.Key).Value!, ToObject(kv.Value))).ToList();
            existing.Add(new(key, value));
            return mapPath.Count == 0 ? Emit(existing, 0) + "\n" : SetValue(text, mapPath, existing);
        }

        var firstKey = (YamlScalarNode)map.Children.First().Key;
        var indent = (int)firstKey.Start.Column - 1;
        var entryText = EmitEntry(key, value, indent);

        // Insert before the first listed sibling that exists, else after the last entry.
        if (insertBefore is not null)
        {
            foreach (var before in insertBefore)
            {
                if (map.KeyNode(before) is { } bk)
                {
                    var lineStart = LineStart(text, (int)bk.Start.Index);
                    return text[..lineStart] + entryText + "\n" + text[lineStart..];
                }
            }
        }

        var last = map.Children.Last();
        var after = LineEndAfter(text, doc.EndIndexOf(last.Value));
        var prefix = after > 0 && text[after - 1] != '\n' ? "\n" : "";
        return text[..after] + prefix + entryText + "\n" + text[after..];
    }

    /// <summary>Appends an item to the sequence at <paramref name="seqPath"/>.</summary>
    public static string AppendItem(string text, IReadOnlyList<object> seqPath, object item)
    {
        var doc = ParseOrThrow(text);
        var loc = Find(doc, seqPath) ?? throw new EditException($"'{string.Join('.', seqPath)}' does not exist.");
        if (loc.Node is not YamlSequenceNode seq) throw new EditException($"'{string.Join('.', seqPath)}' is not a list.");
        if (seq.Style == SequenceStyle.Flow || seq.Children.Count == 0)
        {
            var items = seq.Children.Select(ToObject).Append(item).ToList();
            return SetValue(text, seqPath, items);
        }

        var firstItem = seq.Children[0];
        var dash = text.LastIndexOf('-', (int)firstItem.Start.Index);
        var indent = dash - LineStart(text, dash);
        var after = LineEndAfter(text, doc.EndIndexOf(seq.Children[^1]));
        var prefix = after > 0 && text[after - 1] != '\n' ? "\n" : "";
        return text[..after] + prefix + EmitItem(item, indent) + "\n" + text[after..];
    }

    /// <summary>Removes a mapping entry or sequence item (with its whole line range).</summary>
    public static string Remove(string text, IReadOnlyList<object> path, bool ignoreMissing = false)
    {
        var doc = ParseOrThrow(text);
        var loc = Find(doc, path);
        if (loc is null)
        {
            return ignoreMissing ? text : throw new EditException($"'{string.Join('.', path)}' does not exist.");
        }

        if (loc.ParentMap is { Style: MappingStyle.Flow } || loc.ParentSeq is { Style: SequenceStyle.Flow })
        {
            var parentPath = path.Take(path.Count - 1).ToList();
            object rebuilt = loc.ParentMap is not null
                ? loc.ParentMap.Children.Where(kv => kv.Key != loc.Key).Select(kv => new KeyValuePair<string, object>(((YamlScalarNode)kv.Key).Value!, ToObject(kv.Value))).ToList()
                : loc.ParentSeq!.Children.Where(c => c != loc.Node).Select(ToObject).ToList();
            return SetValue(text, parentPath, rebuilt);
        }

        int from;
        if (loc.Key is not null)
        {
            from = LineStart(text, (int)loc.Key.Start.Index);
        }
        else
        {
            var dash = text.LastIndexOf('-', (int)loc.Node.Start.Index);
            from = LineStart(text, dash);
            // "- " may share its line with a preceding "key:" only in odd styles; keep it simple and line-based.
        }

        var to = LineEndAfter(text, doc.EndIndexOf(loc.Node));
        return text[..from] + text[to..];
    }

    /// <summary>Renames a mapping key in place.</summary>
    public static string RenameKey(string text, IReadOnlyList<object> path, string newKey)
    {
        var doc = ParseOrThrow(text);
        var loc = Find(doc, path) ?? throw new EditException($"'{string.Join('.', path)}' does not exist.");
        if (loc.Key is null) throw new EditException("Only mapping keys can be renamed.");
        if (loc.ParentMap!.KeyNode(newKey) is not null) throw new EditException($"'{newKey}' already exists here.");
        return text[..(int)loc.Key.Start.Index] + FormatKey(newKey) + text[(int)loc.Key.End.Index..];
    }

    private static object ToObject(YamlNode node) => node switch
    {
        YamlScalarNode s => s.Value ?? "",
        YamlSequenceNode seq => seq.Children.Select(ToObject).ToList(),
        YamlMappingNode m => m.Children.Select(kv => new KeyValuePair<string, object>(((YamlScalarNode)kv.Key).Value!, ToObject(kv.Value))).ToList(),
        _ => "",
    };

    private static int LineStart(string text, int index)
    {
        var i = Math.Min(index, text.Length);
        while (i > 0 && text[i - 1] != '\n') i--;
        return i;
    }

    /// <summary>Index after the newline that ends the line containing <paramref name="index"/> (or just before it).</summary>
    private static int LineEndAfter(string text, int index)
    {
        if (index > 0 && index <= text.Length && text[index - 1] == '\n') return index;
        var nl = text.IndexOf('\n', Math.Min(index, text.Length));
        return nl < 0 ? text.Length : nl + 1;
    }

    private static int IndentOfLine(string text, int index)
    {
        var start = LineStart(text, index);
        var i = start;
        while (i < text.Length && text[i] == ' ') i++;
        return i - start;
    }

    // ---- Emitting ------------------------------------------------------------------------------------------

    /// <summary>Emits a block-style value: string, list of objects, or ordered list of key/value pairs.</summary>
    public static string Emit(object value, int indent)
    {
        var pad = new string(' ', indent);
        switch (value)
        {
            case IEnumerable<KeyValuePair<string, object>> map:
                return string.Join("\n", map.Select(kv => EmitEntry(kv.Key, kv.Value, indent)));
            case string s:
                return pad + FormatScalar(s, indent + 2);
            case System.Collections.IEnumerable list:
                return string.Join("\n", list.Cast<object>().Select(i => EmitItem(i, indent)));
            default:
                return pad + FormatScalar(value.ToString() ?? "", indent + 2);
        }
    }

    private static string EmitEntry(string key, object value, int indent)
    {
        var pad = new string(' ', indent);
        return value switch
        {
            string s => $"{pad}{FormatKey(key)}: {FormatScalar(s, indent + 2)}",
            IEnumerable<KeyValuePair<string, object>> m when !m.Any() => $"{pad}{FormatKey(key)}: {{}}",
            System.Collections.ICollection { Count: 0 } => $"{pad}{FormatKey(key)}: []",
            _ => $"{pad}{FormatKey(key)}:\n{Emit(value, indent + 2)}",
        };
    }

    private static string EmitItem(object item, int indent)
    {
        var pad = new string(' ', indent);
        switch (item)
        {
            case IEnumerable<KeyValuePair<string, object>> map:
            {
                // "- first: x" then the remaining keys aligned under "first".
                var body = Emit(map, indent + 2);
                return pad + "- " + body.TrimStart(' ');
            }

            case string s:
                return $"{pad}- {FormatScalar(s, indent + 2)}";
            default:
                return $"{pad}-\n{Emit(item, indent + 2)}";
        }
    }

    private static string FormatKey(string key) => NeedsQuotes(key) ? Quote(key) : key;

    /// <summary>Formats a scalar: literal block for multi-line text, double quotes when plain style would change it.</summary>
    public static string FormatScalar(string value, int blockIndent)
    {
        if (value.Contains('\n'))
        {
            var pad = new string(' ', blockIndent);
            var chomp = value.EndsWith('\n') ? (value.EndsWith("\n\n") ? "+" : "") : "-";
            var body = value.EndsWith('\n') ? value[..^1] : value;
            var lines = body.Split('\n').Select(l => l.Length == 0 ? "" : pad + l);
            var indicator = body.StartsWith(' ') ? blockIndent.ToString() : "";
            return $"|{indicator}{chomp}\n" + string.Join("\n", lines);
        }

        return NeedsQuotes(value) ? Quote(value) : value;
    }

    private static bool NeedsQuotes(string s)
    {
        if (s.Length == 0 || s != s.Trim()) return true;
        if ("-?:,[]{}#&*!|>'\"%@`".Contains(s[0])) return true;
        if (s.Contains(": ", StringComparison.Ordinal) || s.Contains(" #", StringComparison.Ordinal) || s.EndsWith(':')) return true;
        if (s.Any(c => char.IsControl(c))) return true;
        return SpecialPlain().IsMatch(s);
    }

    private static string Quote(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in s)
        {
            sb.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\t' => "\\t",
                '\n' => "\\n",
                _ when char.IsControl(c) => $"\\u{(int)c:x4}",
                _ => c.ToString(),
            });
        }

        return sb.Append('"').ToString();
    }

    [GeneratedRegex(@"^(~|null|Null|NULL|true|True|TRUE|false|False|FALSE|yes|no|on|off|[-+]?[0-9][0-9_]*(\.[0-9]*)?([eE][-+]?[0-9]+)?|0x[0-9a-fA-F]+|0o[0-7]+|[-+]?\.(inf|Inf|INF)|\.(nan|NaN|NAN))$")]
    private static partial Regex SpecialPlain();
}
