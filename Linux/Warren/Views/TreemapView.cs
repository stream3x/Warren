using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Warren.App;

/// <summary>The map: breadcrumb and color picker on top, the tiles, and a footer about what's under the pointer.</summary>
public sealed class TreemapView : DockPanel, IModelView
{
    public static readonly string[] ColorModes = ["folders", "groups", "safety"];

    public static string ColorModeTitle(string id) => id switch
    {
        "groups" => L.T("Groups"),
        "safety" => L.T("Safety"),
        _ => L.T("Folders"),
    };

    readonly AppModel model;
    readonly BreadcrumbView breadcrumb;
    readonly ContentControl colorPicker = new();
    readonly Panel surface = new() { ClipToBounds = true, Background = Brushes.Transparent };
    readonly TileLayer tiles;
    readonly OverlayLayer overlay;
    readonly Panel stage = new() { RenderTransformOrigin = RelativePoint.TopLeft };
    readonly ContentControl footer = new() { MinHeight = 20, VerticalContentAlignment = VerticalAlignment.Center };

    List<TreemapTile> layout = new();
    ScanNode? hovered;
    ScanNode? previousFocus;
    Size lastSize;

    public TreemapView(AppModel model)
    {
        this.model = model;
        Margin = new Thickness(16, 12, 16, 6);
        breadcrumb = new BreadcrumbView(model);
        Children.Add(Ui.Dock(colorPicker.Docked(Dock.Right), breadcrumb).Margin(0, 0, 0, 8).Docked(Dock.Top));
        Children.Add(footer.Margin(0, 6).Docked(Dock.Bottom));

        tiles = new TileLayer(this);
        overlay = new OverlayLayer(this);
        stage.Children.AddRange([tiles, overlay]);
        surface.Children.Add(stage);
        // The map is a picture, not text: in right-to-left languages it must not be mirrored.
        surface.FlowDirection = FlowDirection.LeftToRight;
        Children.Add(surface);

        surface.SizeChanged += (_, e) => { lastSize = e.NewSize; Relayout(); };
        surface.PointerMoved += (_, e) => SetHovered(TileAt(e.GetPosition(surface))?.Node);
        surface.PointerExited += (_, _) => SetHovered(null);
        surface.Tapped += (_, e) => { if (TileAt(e.GetPosition(surface)) is { } tile) HandleClick(tile, e.KeyModifiers); };
        surface.ContextRequested += (_, e) =>
        {
            if (!e.TryGetPosition(surface, out var p) || TileAt(p) is not { } tile) return;
            e.Handled = true;
            ShowMenu(tile.Node);
        };
        surface.Focusable = true;
        surface.FocusAdorner = null;
        surface.Cursor = Ui.Hand;
        surface.Named(L.T("Map of the disk"));
    }

    public void Update(ModelChange change)
    {
        UpdateColorPicker();
        if ((change & (ModelChange.Focus | ModelChange.List | ModelChange.Tree | ModelChange.Sidebar)) != 0)
        {
            breadcrumb.Update();
            var newFocus = model.Focus;
            var old = previousFocus;
            Relayout();
            // Only clicks on the map zoom. Keyboard and menu navigation jumps straight to the new folder.
            if (!ReferenceEquals(old, newFocus) && model.AnimatesNextZoom) AnimateZoom(old, newFocus);
            model.AnimatesNextZoom = false;
            previousFocus = newFocus;
            if (!ReferenceEquals(old, newFocus)) SetHovered(null);
        }
        if ((change & ModelChange.Selection) != 0) overlay.InvalidateVisual();
        UpdateFooter();
    }

    string? shownColorMode;

    void UpdateColorPicker()
    {
        // Rebuilt only when the choice changes, so a click isn't lost to a button replaced mid-press.
        if (shownColorMode == Settings.ColorMode) return;
        shownColorMode = Settings.ColorMode;
        colorPicker.Content = Ui.Segments(ColorModes.Select(id => (id,
                (object)Ui.Text(ColorModeTitle(id), 12, Settings.ColorMode == id ? Skin.OnAccent : Skin.Text), ColorModeTitle(id))),
            Settings.ColorMode, id => Settings.ColorMode = id, L.T("Color the map by folder, by group, or by how safe it is to remove"));
    }

    // MARK: - Layout

    /// <summary>The tiles for a given focus: a picked group's or suggestion's items at the top level, otherwise the focused folder.</summary>
    List<TreemapTile> LayoutFor(ScanNode? focus, Size size)
    {
        var bounds = new RectD(0, 0, size.Width, size.Height);
        bool scoped = model.HighlightedGroup is not null || model.ShownSuggestion is not null;
        if (scoped && (focus is null || ReferenceEquals(focus, model.Root)))
            return TreemapLayout.Tiles(model.ListItems, bounds);
        return TreemapLayout.Tiles(focus, bounds);
    }

    void Relayout()
    {
        layout = lastSize.Width > 0 && lastSize.Height > 0 ? LayoutFor(model.Focus, lastSize) : new();
        tiles.InvalidateVisual();
        overlay.InvalidateVisual();
    }

    TreemapTile? TileAt(Point p) => layout.LastOrDefault(t => t.Rect.Contains(p.X, p.Y));

    void SetHovered(ScanNode? node)
    {
        if (ReferenceEquals(node, hovered)) return;
        hovered = node;
        overlay.InvalidateVisual();
        UpdateFooter();
    }

    // MARK: - Interaction

    /// <summary>Click a folder to zoom into it. Ctrl-click anything to add it to the selection.</summary>
    void HandleClick(TreemapTile tile, KeyModifiers keys)
    {
        surface.Focus();
        if (keys.HasFlag(KeyModifiers.Control))
        {
            model.SetSelected(tile.Node, !model.IsSelected(tile.Node));
        }
        else if (tile.Node.IsDirectory && tile.Node.Children.Count > 0)
        {
            model.AnimatesNextZoom = true;
            model.ZoomInto(tile.Node);
        }
        else
        {
            model.AnimatesNextZoom = true;
            model.ZoomInto(tile.Top);
        }
    }

    void ShowMenu(ScanNode node)
    {
        var menu = new ContextMenu();
        if (node.IsDirectory && node.Children.Count > 0)
            menu.Items.Add(Ui.MenuItem(L.T("Zoom In"), () => { model.AnimatesNextZoom = true; model.ZoomInto(node); }));
        menu.Items.Add(Ui.MenuItem(L.T("Show in List"), () => model.ShowInList(node)));
        menu.Items.Add(Ui.MenuItem(L.T("Show in File Manager"), () => model.Reveal(node)));
        menu.Items.Add(Ui.MenuItem(L.T("Copy Path"), () => LinuxPlatform.CopyText(this, node.Path)));
        if (model.CanSelect(node))
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(model.IsSelected(node) ? L.T("Deselect") : L.T("Select for Removal"),
                                       () => model.SetSelected(node, !model.IsSelected(node))));
        }
        menu.Open(surface);
    }

    /// <summary>Zooming in grows the clicked tile to fill the map; zooming out shrinks the old view back into its tile.</summary>
    void AnimateZoom(ScanNode? oldNode, ScanNode? newNode)
    {
        if (lastSize.Width <= 0 || oldNode is null || newNode is null) return;
        RectD? rect = null;
        bool inward = false;
        if (newNode.HasAncestor(oldNode))
        {
            // In: where the new focus (or the tile holding it) sat in the old map.
            var path = new List<ScanNode> { newNode };
            path.AddRange(newNode.Ancestors);
            var tile = LayoutFor(oldNode, lastSize).FirstOrDefault(t => path.Any(p => ReferenceEquals(p, t.Node)));
            if (tile is not null) { rect = tile.Rect; inward = true; }
        }
        else if (oldNode.HasAncestor(newNode))
        {
            // Out: where the old focus sits in the new map.
            var path = new List<ScanNode> { oldNode };
            path.AddRange(oldNode.Ancestors);
            var tile = layout.FirstOrDefault(t => path.Any(p => ReferenceEquals(p, t.Node)));
            if (tile is not null) rect = tile.Rect;
        }
        if (rect is not { } r || r.Width <= 0 || r.Height <= 0) return;

        double sx, sy, ox, oy;
        if (inward)
        {
            // New map starts squeezed into the clicked tile.
            sx = r.Width / lastSize.Width; sy = r.Height / lastSize.Height; ox = r.X; oy = r.Y;
        }
        else
        {
            // New map starts blown up so the old focus's tile fills the view.
            sx = lastSize.Width / r.Width; sy = lastSize.Height / r.Height; ox = -r.X * sx; oy = -r.Y * sy;
        }
        // A strong ease-out starts moving at once; going back out is quicker than going in.
        double duration = inward ? 260 : 200;
        int run = ++zoomRun;
        var clock = Stopwatch.StartNew();
        void Frame(TimeSpan _)
        {
            if (run != zoomRun) return; // a newer zoom took over
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / duration);
            double left = t >= 1 ? 0 : Math.Pow(2, -10 * t); // how much of the way is still to go
            stage.RenderTransform = left == 0 ? null : new MatrixTransform(new Matrix(
                1 + (sx - 1) * left, 0, 0, 1 + (sy - 1) * left, ox * left, oy * left));
            stage.Opacity = 1 - 0.6 * left;
            if (left > 0) TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Frame);
        }
        Frame(default);
    }
    int zoomRun;

    // MARK: - Footer

    void UpdateFooter()
    {
        if (hovered is { } node)
        {
            var path = Ui.PathText(node.Path, 12.5, Skin.Text);
            path.HorizontalAlignment = HorizontalAlignment.Left;
            footer.Content = Ui.Dock(
                Ui.Row(8, Ui.Number(Bytes.Format(node.Size), 12.5), Ui.SafetyBadge(node.Safety), Ui.Text(node.Group.Title(), 12.5, Skin.SecondaryText))
                    .Margin(8).Docked(Dock.Right), path);
        }
        else if (Settings.ColorMode != "folders")
        {
            footer.Content = Legend();
        }
        else
        {
            footer.Content = Ui.Text(L.T("Click a folder to zoom in · Right-click for more · Ctrl-click to select"), 12.5, Skin.SecondaryText, trimming: true);
        }
    }

    /// <summary>What the colors mean, for what's on the map now, biggest first.</summary>
    StackPanel Legend()
    {
        var entries = new List<(string, RGB)>();
        if (Settings.ColorMode == "safety")
        {
            entries.AddRange(SafetyInfo.All.Select(s => (s.Title(), s.Rgb())));
        }
        else
        {
            var area = new Dictionary<CleanupGroup, double>();
            foreach (var t in layout)
            {
                if (!(t.Depth == 2 || t.Node.Children.Count == 0 || !t.Node.IsDirectory)) continue;
                var g = model.Makeup(t.Node).Group;
                area[g] = area.GetValueOrDefault(g) + t.Rect.Width * t.Rect.Height;
            }
            entries.AddRange(area.OrderByDescending(p => p.Value).Select(p => (p.Key.Title(), p.Key.MapRgb())));
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, ClipToBounds = true };
        foreach (var (name, rgb) in entries)
        {
            var swatch = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = Skin.Brush(rgb) };
            var item = Ui.Row(5, swatch, Ui.Text(name, 11.5, Skin.SecondaryText));
            item.Margin = new Thickness(0, 0, 14, 0);
            row.Children.Add(item);
        }
        return row;
    }

    // MARK: - Drawing

    RGB ColorFor(ScanNode node) => Settings.ColorMode switch
    {
        "groups" => model.Makeup(node).Group.MapRgb(),
        "safety" => model.Makeup(node).Safety.Rgb(),
        _ => TreemapPalette.Rgb(node),
    };

    static readonly Typeface Regular = new(Ui.TextFont);
    static readonly Typeface Medium = new(Ui.TextFont, weight: FontWeight.SemiBold);

    /// <summary>Draws the tiles and their labels. Redrawn when the layout changes, not on hover.</summary>
    sealed class TileLayer(TreemapView owner) : Control
    {
        public override void Render(DrawingContext dc)
        {
            var model = owner.model;
            var highlight = model.HighlightedGroup;
            foreach (var tile in owner.layout)
            {
                var r = tile.Rect.Inset(1, 1);
                if (r.Width <= 0 || r.Height <= 0) continue;
                bool dimmed = highlight is { } h && tile.Node.Group != h;
                var rgb = owner.ColorFor(tile.Node);
                bool isHeader = tile.Depth == 1 && tile.Node.IsDirectory && tile.Node.Children.Count > 0;
                Color color = rgb.Color;
                if (tile.Node.IsAggregate) color = rgb.WithOpacity(0.55);
                if (dimmed) color = Skin.Current.Text.WithOpacity(0.06);
                if (isHeader) color = Color.FromArgb((byte)(color.A * (dimmed ? 1 : 0.35)), color.R, color.G, color.B);
                var rect = new Rect(r.X, r.Y, r.Width, r.Height);
                dc.DrawRectangle(Skin.Brush(color), null, rect, 3, 3);

                var textRgb = dimmed ? (RGB?)null : isHeader ? Skin.Current.Text : TreemapPalette.LabelColor(rgb);
                IBrush textBrush = textRgb is { } tr ? Skin.Brush(tr) : Skin.SecondaryText;
                double width = r.Width - 8;
                string size = Bytes.Format(tile.Node.Size);

                if (tile.Depth == 1)
                {
                    if (r.Height <= 18) continue;
                    // Header: the folder (and any folders seen through), with its size if it fits.
                    var names = new List<string> { tile.Node.Name };
                    names.AddRange(tile.Through.Select(n => n.Name));
                    var full = string.Join(" › ", names);
                    var first = tile.Node.Name;
                    var candidates = new List<string> { $"{full}  {size}", full };
                    if (names.Count > 2) candidates.AddRange([$"{first} › … › {names[^1]}  {size}", $"{first} › … › {names[^1]}"]);
                    if (names.Count > 1) candidates.AddRange([$"{first} › …  {size}", $"{first} › …"]);
                    candidates.AddRange([$"{first}  {size}", first]);
                    if (Fitting(candidates, width, Medium, 11, isHeader ? Skin.Text : textBrush) is { } label)
                        dc.DrawText(label, new Point(r.X + 4, r.Y + 1));
                    // A leaf at the top level (a big file): size under the name.
                    if (!isHeader && r.Height > 34 && Fitting([size], width, Regular, 10, Faded(textBrush)) is { } sizeLabel)
                        dc.DrawText(sizeLabel, new Point(r.X + 4, r.Y + 16));
                }
                else if (r.Height > 16)
                {
                    // Inside a folder: the name, and the size underneath when there's room for both.
                    if (Fitting([tile.Node.Name], width, Medium, 10, textBrush) is not { } name) continue;
                    dc.DrawText(name, new Point(r.X + 4, r.Y + 2));
                    if (r.Height > 32 && Fitting([size], width, Regular, 10, Faded(textBrush)) is { } sizeLabel)
                        dc.DrawText(sizeLabel, new Point(r.X + 4, r.Y + 16));
                }
            }
        }

        static IBrush Faded(IBrush b) => b is ISolidColorBrush s ? Skin.Brush(s.Color, 0.8) : b;

        /// <summary>The first candidate that fits the width, or null: a label is shown whole or not at all.</summary>
        static FormattedText? Fitting(IEnumerable<string> candidates, double width, Typeface face, double size, IBrush brush)
        {
            if (width <= 8) return null;
            foreach (var c in candidates)
            {
                var text = new FormattedText(c, L.Culture, FlowDirection.LeftToRight, face, size + 1.5, brush);
                if (text.Width <= width) return text;
            }
            return null;
        }
    }

    /// <summary>Outlines for the tile under the pointer and the selected tiles.</summary>
    sealed class OverlayLayer(TreemapView owner) : Control
    {
        public override void Render(DrawingContext dc)
        {
            var model = owner.model;
            var selectedPen = new Pen(Skin.Text, 3);
            var hoverPen = new Pen(Skin.Brush(Skin.Current.Text, 0.85), 1.5);
            foreach (var tile in owner.layout)
            {
                bool selected = model.IsSelected(tile.Node);
                bool hovered = ReferenceEquals(owner.hovered, tile.Node);
                if (!selected && !hovered) continue;
                var r = tile.Rect.Inset(1, 1);
                if (r.Width <= 0 || r.Height <= 0) continue;
                var rect = new Rect(r.X, r.Y, r.Width, r.Height);
                rect = rect.Deflate(0.75);
                if (rect.Width <= 0 || rect.Height <= 0) continue;
                dc.DrawRectangle(null, selected ? selectedPen : hoverPen, rect, 3, 3);
            }
        }
    }
}

/// <summary>The path to the map's folder, shortened to fit: the whole path, then the start and the last folders, then just the last.</summary>
public sealed class BreadcrumbView : DockPanel
{
    readonly AppModel model;
    readonly FlatButton back;
    readonly Panel trailHost = new() { ClipToBounds = true };

    public BreadcrumbView(AppModel model)
    {
        this.model = model;
        back = Ui.IconButton(Icons.Back, () =>
        {
            model.AnimatesNextZoom = true;
            model.ZoomOut();
        }, L.T("Enclosing Folder"), 14);
        back.Width = 26;
        back.Height = 24;
        Children.Add(back.Docked(Dock.Left));
        Children.Add(trailHost);
        trailHost.SizeChanged += (_, e) => { if (e.WidthChanged) Fill(); };
    }

    public void Update()
    {
        back.IsEnabled = model.Focus?.Parent is not null;
        Fill();
    }

    void Fill()
    {
        trailHost.Children.Clear();
        if (model.MapScope is { } scope)
        {
            trailHost.Children.Add(Ui.Row(8, Ui.Text(scope.Title, 13), Ui.Number(Bytes.Format(scope.Size), 13, Skin.SecondaryText)));
            return;
        }
        var crumbs = model.Breadcrumb;
        if (crumbs.Count == 0) return;
        var options = new List<List<ScanNode?>> { crumbs.Cast<ScanNode?>().ToList() };
        if (crumbs.Count > 3) options.Add([crumbs[0], null, crumbs[^2], crumbs[^1]]);
        if (crumbs.Count > 2) options.Add([crumbs[0], null, crumbs[^1]]);
        options.Add([crumbs[^1]]);
        foreach (var option in options)
        {
            // Measured while it's in the window, so fonts and styles are the real ones.
            var trail = Trail(option);
            trailHost.Children.Add(trail);
            trail.Measure(Size.Infinity);
            if (trail.DesiredSize.Width <= trailHost.Bounds.Width || option == options[^1]) return;
            trailHost.Children.Clear();
        }
    }

    /// <summary>Breadcrumb buttons; null stands for folders left out ("…").</summary>
    StackPanel Trail(List<ScanNode?> nodes)
    {
        var row = Ui.Row(4);
        for (int i = 0; i < nodes.Count; i++)
        {
            if (i > 0) row.Children.Add(Ui.Icon(Icons.ChevronRight, Skin.TertiaryText, 10));
            row.Children.Add(nodes[i] is not { } node ? Ui.Text("…", 13, Skin.SecondaryText)
                : Ui.Link(Ui.Text(node.Name, 13, i == nodes.Count - 1 ? Skin.Text : Skin.SecondaryText), () =>
                {
                    model.AnimatesNextZoom = true;
                    model.Focus = node;
                }));
        }
        return row;
    }
}
