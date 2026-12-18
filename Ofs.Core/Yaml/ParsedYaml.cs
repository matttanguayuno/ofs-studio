using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Yaml;

/// <summary>
/// A YAML document parsed with source positions. For Markdown files the YAML is the frontmatter block, and the
/// offsets translate positions back to the containing file.
/// </summary>
public sealed class ParsedYaml
{
    private readonly Dictionary<long, long> _flowEnds;

    private ParsedYaml(string text, YamlNode? root, Diagnostic? error, int lineOffset, Dictionary<long, long> flowEnds)
    {
        Text = text;
        Root = root;
        Error = error;
        LineOffset = lineOffset;
        _flowEnds = flowEnds;
    }

    public string Text { get; }

    public YamlNode? Root { get; }

    public YamlMappingNode? RootMap => Root as YamlMappingNode;

    public Diagnostic? Error { get; }

    /// <summary>Number of lines in the containing file before the YAML text starts.</summary>
    public int LineOffset { get; }

    public int LineOf(YamlNode node) => (int)node.Start.Line + LineOffset;

    public int ColumnOf(YamlNode node) => (int)node.Start.Column;

    /// <summary>
    /// Index (in <see cref="Text"/>) just past the last character belonging to <paramref name="node"/>, including
    /// nested content of block collections and the closing bracket of flow collections.
    /// </summary>
    public int EndIndexOf(YamlNode node)
    {
        switch (node)
        {
            case YamlMappingNode m when m.Style == MappingStyle.Flow || m.Children.Count == 0:
                return _flowEnds.TryGetValue(m.Start.Index, out var fe) ? (int)fe : (int)m.End.Index;
            case YamlMappingNode m:
                return EndIndexOf(m.Children.Last().Value);
            case YamlSequenceNode s when s.Style == SequenceStyle.Flow || s.Children.Count == 0:
                return _flowEnds.TryGetValue(s.Start.Index, out var se) ? (int)se : (int)s.End.Index;
            case YamlSequenceNode s:
                return EndIndexOf(s.Children.Last());
            default:
                return (int)node.End.Index;
        }
    }

    public static ParsedYaml Parse(string text, string? filePath, int lineOffset = 0)
    {
        var flowEnds = new Dictionary<long, long>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return new ParsedYaml(text, new YamlMappingNode(), null, lineOffset, flowEnds);
        }

        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(text));
            if (stream.Documents.Count > 1)
            {
                return new ParsedYaml(text, stream.Documents[0].RootNode, new Diagnostic(Severity.Error, "yaml-multi-doc",
                    "A Factory YAML file must contain a single document.", filePath, lineOffset + 1, 1, "yaml"), lineOffset, flowEnds);
            }

            var root = stream.Documents.Count == 0 ? new YamlMappingNode() : stream.Documents[0].RootNode;
            CollectFlowEnds(text, flowEnds);
            return new ParsedYaml(text, root, null, lineOffset, flowEnds);
        }
        catch (YamlException ex)
        {
            var msg = ex.InnerException is YamlException inner && !string.IsNullOrEmpty(inner.Message) ? inner.Message : ex.Message;
            msg = CleanMessage(msg);
            return new ParsedYaml(text, null, new Diagnostic(Severity.Error, "yaml-syntax", msg, filePath,
                (int)ex.Start.Line + lineOffset, (int)ex.Start.Column, "yaml"), lineOffset, flowEnds);
        }
    }

    private static string CleanMessage(string msg)
    {
        // YamlDotNet prefixes messages with "(Line: x, Col: y, Idx: z) - (Line...): ".
        var idx = msg.LastIndexOf("): ", StringComparison.Ordinal);
        return idx >= 0 && msg.StartsWith('(') ? msg[(idx + 3)..] : msg;
    }

    private static void CollectFlowEnds(string text, Dictionary<long, long> ends)
    {
        var parser = new Parser(new StringReader(text));
        var stack = new Stack<long>();
        while (parser.MoveNext())
        {
            switch (parser.Current)
            {
                case MappingStart ms:
                    stack.Push(ms.Start.Index);
                    break;
                case SequenceStart ss:
                    stack.Push(ss.Start.Index);
                    break;
                case MappingEnd or SequenceEnd:
                    // For flow collections the end event sits on the closing bracket; include it.
                    var at = parser.Current!.Start.Index;
                    ends[stack.Pop()] = at < text.Length && text[(int)at] is ']' or '}' ? at + 1 : parser.Current.End.Index;
                    break;
            }
        }
    }
}
