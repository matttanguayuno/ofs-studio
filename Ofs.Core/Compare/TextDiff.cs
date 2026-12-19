namespace Ofs.Core.Compare;

public enum DiffLineKind
{
    Same,
    Added,
    Removed,

    /// <summary>Stands for unchanged lines left out between hunks.</summary>
    Skipped,
}

/// <param name="OldLine">1-based line in the old text, 0 when the line is only in the new text.</param>
/// <param name="NewLine">1-based line in the new text, 0 when the line is only in the old text.</param>
public sealed record DiffLine(DiffLineKind Kind, int OldLine, int NewLine, string Text);

/// <summary>Line diff (longest common subsequence) with unchanged runs folded to a few lines of context.</summary>
public static class TextDiff
{
    private const long MaxCells = 4_000_000;

    public static IReadOnlyList<DiffLine> Lines(string? before, string? after, int context = 3)
    {
        var a = Split(before);
        var b = Split(after);
        var all = Full(a, b);
        return context < 0 ? all : Fold(all, context);
    }

    private static string[] Split(string? text) =>
        string.IsNullOrEmpty(text) ? [] : text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');

    private static List<DiffLine> Full(string[] a, string[] b)
    {
        var result = new List<DiffLine>();
        var start = 0;
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        var endA = a.Length;
        var endB = b.Length;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1])
        {
            endA--;
            endB--;
        }

        for (var i = 0; i < start; i++) result.Add(new DiffLine(DiffLineKind.Same, i + 1, i + 1, a[i]));

        var n = endA - start;
        var m = endB - start;
        if ((long)n * m > MaxCells)
        {
            // Too large to align line by line: show the middle as replaced.
            for (var i = start; i < endA; i++) result.Add(new DiffLine(DiffLineKind.Removed, i + 1, 0, a[i]));
            for (var j = start; j < endB; j++) result.Add(new DiffLine(DiffLineKind.Added, 0, j + 1, b[j]));
        }
        else
        {
            // lcs[i, j] = length of the longest common subsequence of a[start+i..endA) and b[start+j..endB).
            var lcs = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
            {
                for (var j = m - 1; j >= 0; j--)
                {
                    lcs[i, j] = a[start + i] == b[start + j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
                }
            }

            int x = 0, y = 0;
            while (x < n || y < m)
            {
                if (x < n && y < m && a[start + x] == b[start + y])
                {
                    result.Add(new DiffLine(DiffLineKind.Same, start + x + 1, start + y + 1, a[start + x]));
                    x++;
                    y++;
                }
                else if (y < m && (x == n || lcs[x, y + 1] >= lcs[x + 1, y]))
                {
                    result.Add(new DiffLine(DiffLineKind.Added, 0, start + y + 1, b[start + y]));
                    y++;
                }
                else
                {
                    result.Add(new DiffLine(DiffLineKind.Removed, start + x + 1, 0, a[start + x]));
                    x++;
                }
            }

            // Removed lines read better before the lines that replace them.
            Reorder(result);
        }

        for (int i = endA, j = endB; i < a.Length; i++, j++) result.Add(new DiffLine(DiffLineKind.Same, i + 1, j + 1, a[i]));
        return result;
    }

    private static void Reorder(List<DiffLine> lines)
    {
        var i = 0;
        while (i < lines.Count)
        {
            if (lines[i].Kind == DiffLineKind.Same)
            {
                i++;
                continue;
            }

            var j = i;
            while (j < lines.Count && lines[j].Kind != DiffLineKind.Same) j++;
            var block = lines.GetRange(i, j - i);
            var ordered = block.Where(l => l.Kind == DiffLineKind.Removed).Concat(block.Where(l => l.Kind == DiffLineKind.Added)).ToList();
            for (var k = 0; k < ordered.Count; k++) lines[i + k] = ordered[k];
            i = j;
        }
    }

    private static List<DiffLine> Fold(List<DiffLine> all, int context)
    {
        var keep = new bool[all.Count];
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i].Kind == DiffLineKind.Same) continue;
            for (var k = Math.Max(0, i - context); k <= Math.Min(all.Count - 1, i + context); k++) keep[k] = true;
        }

        var result = new List<DiffLine>();
        var skipped = 0;
        for (var i = 0; i < all.Count; i++)
        {
            if (keep[i])
            {
                if (skipped > 0) result.Add(new DiffLine(DiffLineKind.Skipped, 0, 0, skipped == 1 ? "1 unchanged line" : $"{skipped} unchanged lines"));
                skipped = 0;
                result.Add(all[i]);
            }
            else
            {
                skipped++;
            }
        }

        if (skipped > 0 && result.Count > 0) result.Add(new DiffLine(DiffLineKind.Skipped, 0, 0, skipped == 1 ? "1 unchanged line" : $"{skipped} unchanged lines"));
        return result;
    }

    /// <summary>
    /// For two long texts that differ in a few words: only the words that differ, with a few on each side, so the
    /// change stands out. Texts that are mostly different are returned whole.
    /// </summary>
    public static (string Before, string After) Excerpt(string before, string after, int context = 4)
    {
        var a = before.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var b = after.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var prefix = 0;
        while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix]) prefix++;
        var suffix = 0;
        while (suffix < a.Length - prefix && suffix < b.Length - prefix && a[a.Length - 1 - suffix] == b[b.Length - 1 - suffix]) suffix++;
        if (prefix + suffix < context * 2) return (before, after);

        string Cut(string[] words)
        {
            var from = Math.Max(0, prefix - context);
            var to = Math.Min(words.Length, words.Length - suffix + context);
            return (from > 0 ? "… " : "") + string.Join(" ", words[from..to]) + (to < words.Length ? " …" : "");
        }

        return (Cut(a), Cut(b));
    }
}
