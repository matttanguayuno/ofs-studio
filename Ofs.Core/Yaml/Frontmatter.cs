namespace Ofs.Core.Yaml;

/// <summary>A Markdown file split into its YAML frontmatter and raw body (SPEC.md §3).</summary>
public sealed record FrontmatterDocument(
    bool HasFrontmatter,
    string Yaml,
    string Body,
    int YamlLineOffset,
    int BodyStartLine,
    int BodyStartIndex,
    string? Error)
{
    public static FrontmatterDocument Split(string text)
    {
        // Callers pass LF-normalized text.
        var firstEnd = text.IndexOf('\n');
        var firstLine = firstEnd < 0 ? text : text[..firstEnd];
        if (firstLine.TrimEnd() != "---")
        {
            return new(false, "", text, 0, 1, 0, "The file must begin with an opening '---' frontmatter fence.");
        }

        var pos = firstEnd + 1;
        var line = 2;
        while (pos <= text.Length && firstEnd >= 0)
        {
            var end = text.IndexOf('\n', pos);
            var current = end < 0 ? text[pos..] : text[pos..end];
            if (current.TrimEnd() == "---")
            {
                var yaml = text[(firstEnd + 1)..pos];
                var bodyStart = end < 0 ? text.Length : end + 1;
                return new(true, yaml, text[bodyStart..], 1, line + 1, bodyStart, null);
            }

            if (end < 0) break;
            pos = end + 1;
            line++;
        }

        return new(false, firstEnd < 0 ? "" : text[(firstEnd + 1)..], "", 1, line, text.Length,
            "The frontmatter block has no closing '---' fence.");
    }
}
