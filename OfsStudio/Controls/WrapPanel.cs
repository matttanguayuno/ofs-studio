using Windows.Foundation;

namespace OfsStudio.Controls;

/// <summary>Lays its children out left to right and starts a new row when the next one does not fit.</summary>
public sealed partial class WrapPanel : Panel
{
    public double HorizontalSpacing { get; set; } = 8;

    public double VerticalSpacing { get; set; } = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        double x = 0, y = 0, row = 0, widest = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            var size = child.DesiredSize;
            if (size.Width <= 0 && size.Height <= 0) continue;
            if (x > 0 && x + size.Width > availableSize.Width)
            {
                y += row + VerticalSpacing;
                x = row = 0;
            }

            x += size.Width + HorizontalSpacing;
            row = Math.Max(row, size.Height);
            widest = Math.Max(widest, x - HorizontalSpacing);
        }

        return new Size(double.IsInfinity(availableSize.Width) ? widest : Math.Min(widest, availableSize.Width), y + row);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Break into rows first, so each child can be centered in its row's height.
        var rows = new List<List<UIElement>> { new() };
        double x = 0;
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            if (size.Width <= 0 && size.Height <= 0)
            {
                child.Arrange(new Rect(0, 0, 0, 0));
                continue;
            }

            if (x > 0 && x + size.Width > finalSize.Width)
            {
                rows.Add([]);
                x = 0;
            }

            rows[^1].Add(child);
            x += size.Width + HorizontalSpacing;
        }

        double y = 0;
        foreach (var row in rows.Where(r => r.Count > 0))
        {
            var height = row.Max(c => c.DesiredSize.Height);
            x = 0;
            foreach (var child in row)
            {
                var size = child.DesiredSize;
                child.Arrange(new Rect(x, y + (height - size.Height) / 2, Math.Min(size.Width, finalSize.Width), size.Height));
                x += size.Width + HorizontalSpacing;
            }

            y += height + VerticalSpacing;
        }

        return finalSize;
    }
}
