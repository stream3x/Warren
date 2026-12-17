namespace Warren;

/// <summary>A rectangle in device-independent pixels. WPF's Rect lives in the UI assembly; the layout doesn't need it.</summary>
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public static readonly RectD Zero = new(0, 0, 0, 0);
    public double MinX => X;
    public double MinY => Y;
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public bool Contains(double px, double py) => px >= X && px < X + Width && py >= Y && py < Y + Height;
    public RectD Inset(double dx, double dy) => new(X + dx, Y + dy, Width - 2 * dx, Height - 2 * dy);
    public bool ContainsRect(RectD r) => r.X >= X && r.Y >= Y && r.MaxX <= MaxX && r.MaxY <= MaxY;
}

/// <summary>One drawn rectangle. <see cref="Top"/> is the child of the focused folder that the tile belongs to.</summary>
public sealed class TreemapTile
{
    public required ScanNode Node { get; init; }
    public required RectD Rect { get; init; }
    public required int Depth { get; init; }
    public required ScanNode Top { get; init; }
    /// <summary>For a level-1 tile: the folders it was seen through to fill it (see <see cref="TreemapLayout.Contents"/>).</summary>
    public List<ScanNode> Through { get; set; } = new();
}

/// <summary>Squarified treemap layout (Bruls, Huizing, van Wijk 2000).</summary>
public static class TreemapLayout
{
    public const double HeaderHeight = 16;
    public const int MaxTilesPerLevel = 400;
    /// <summary>A subfolder holding at least this share of its folder is seen through.</summary>
    public const double SeeThroughShare = 0.9;
    public const int MaxSeeThrough = 3;

    /// <summary>One rectangle per value, in the same order. Values should be sorted largest first.</summary>
    public static RectD[] Squarify(IReadOnlyList<double> values, RectD rect)
    {
        var result = new RectD[values.Count];
        double total = values.Sum(v => Math.Max(0, v));
        if (total <= 0 || rect.Width <= 0 || rect.Height <= 0) return result;

        double scale = rect.Width * rect.Height / total;
        var areas = values.Select(v => Math.Max(0, v) * scale).ToArray();
        var remaining = rect;
        int start = 0;

        while (start < areas.Length)
        {
            if (areas[start] <= 0) { start++; continue; }
            double side = Math.Min(remaining.Width, remaining.Height);
            var row = new List<double> { areas[start] };
            double rowSum = areas[start];
            int end = start + 1;

            while (end < areas.Length && areas[end] > 0)
            {
                double candidateSum = rowSum + areas[end];
                row.Add(areas[end]);
                if (WorstRatio(row, candidateSum, side) <= WorstRatio(row.GetRange(0, row.Count - 1), rowSum, side))
                {
                    rowSum = candidateSum;
                    end++;
                }
                else
                {
                    row.RemoveAt(row.Count - 1);
                    break;
                }
            }

            if (remaining.Width >= remaining.Height)
            {
                // Lay the row out as a column on the left.
                double width = rowSum / remaining.Height;
                double y = remaining.Y;
                for (int i = start; i < end; i++)
                {
                    if (areas[i] <= 0) continue;
                    double height = areas[i] / width;
                    result[i] = new RectD(remaining.X, y, width, height);
                    y += height;
                }
                remaining = new RectD(remaining.X + width, remaining.Y,
                                      Math.Max(0, remaining.Width - width), remaining.Height);
            }
            else
            {
                // Lay the row out across the top.
                double height = rowSum / remaining.Width;
                double x = remaining.X;
                for (int i = start; i < end; i++)
                {
                    if (areas[i] <= 0) continue;
                    double width = areas[i] / height;
                    result[i] = new RectD(x, remaining.Y, width, height);
                    x += width;
                }
                remaining = new RectD(remaining.X, remaining.Y + height,
                                      remaining.Width, Math.Max(0, remaining.Height - height));
            }
            start = end;
        }
        return result;
    }

    /// <summary>The worst aspect ratio in a row; lower is squarer.</summary>
    static double WorstRatio(List<double> row, double sum, double side)
    {
        if (sum <= 0 || side <= 0 || row.Count == 0) return double.PositiveInfinity;
        double largest = row.Max(), smallest = row.Min();
        if (smallest <= 0) return double.PositiveInfinity;
        double side2 = side * side, sum2 = sum * sum;
        return Math.Max(side2 * largest / sum2, sum2 / (side2 * smallest));
    }

    /// <summary>
    /// What to draw inside <paramref name="node"/>: its children, except that a child holding nearly
    /// all the space is replaced by its own children (a few levels at most). So C:\Users, which is
    /// almost all C:\Users\alex, shows what's in alex instead of one blank tile. Areas stay true:
    /// the other children are kept beside the opened one. Largest first.
    /// </summary>
    public static (List<ScanNode> Items, List<ScanNode> Through) Contents(ScanNode node)
    {
        var items = new List<ScanNode>(node.Children);
        var through = new List<ScanNode>();
        while (through.Count < MaxSeeThrough && node.Size > 0 && items.Count > 0)
        {
            var big = items.MaxBy(n => n.Size)!;
            if (!big.IsDirectory || big.Children.Count == 0 || big.Size < SeeThroughShare * node.Size) break;
            items.Remove(big);
            items.AddRange(big.Children);
            through.Add(big);
        }
        items.Sort((a, b) => b.Size.CompareTo(a.Size));
        return (items, through);
    }

    /// <summary>Two levels: the focused folder's children, and inside large ones, their contents.</summary>
    public static List<TreemapTile> Tiles(ScanNode? focus, RectD rect)
        => focus is null ? new() : Tiles(focus.Children, rect);

    /// <summary>Two levels for any list of nodes sorted largest first, such as a group's items.</summary>
    public static List<TreemapTile> Tiles(IReadOnlyList<ScanNode> nodes, RectD rect)
    {
        var tiles = new List<TreemapTile>();
        var children = nodes.Take(MaxTilesPerLevel).ToList();
        var rects = Squarify(children.Select(c => (double)c.Size).ToList(), rect);

        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            var childRect = rects[i];
            if (childRect.Width < 1 || childRect.Height < 1) continue;
            var tile = new TreemapTile { Node = child, Rect = childRect, Depth = 1, Top = child };
            tiles.Add(tile);
            if (!child.IsDirectory || child.Children.Count == 0 || childRect.Width <= 80 || childRect.Height <= 50) continue;
            var (items, through) = Contents(child);
            tile.Through = through;
            var inner = new RectD(childRect.X + 2, childRect.Y + HeaderHeight,
                                  childRect.Width - 4, childRect.Height - HeaderHeight - 2);
            var grandchildren = items.Take(MaxTilesPerLevel).ToList();
            var innerRects = Squarify(grandchildren.Select(g => (double)g.Size).ToList(), inner);
            for (int j = 0; j < grandchildren.Count; j++)
            {
                var r = innerRects[j];
                if (r.Width >= 1 && r.Height >= 1)
                    tiles.Add(new TreemapTile { Node = grandchildren[j], Rect = r, Depth = 2, Top = child });
            }
        }
        return tiles;
    }
}
