using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Warren.App;

/// <summary>One row of the list. Its checkbox reads and writes the model's selection.</summary>
public sealed class NodeRow(ScanNode node, AppModel model) : INotifyPropertyChanged
{
    public ScanNode Node => node;
    public bool CanSelect => model.CanSelect(node);

    public bool IsChecked
    {
        get => model.IsSelected(node);
        set { if (value != model.IsSelected(node)) model.SetSelected(node, value); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => $"{node.Name}, {Bytes.Format(node.Size)}, {node.Safety.Title()}";
}

/// <summary>The list under (or instead of) the map: what's in the folder, group, search or suggestion shown.</summary>
public sealed class ItemListView : DockPanel, IModelView
{
    /// <summary>Items under this size are folded away unless the person asks to see them.</summary>
    public const long SmallItemSize = 1_000_000;
    /// <summary>Below this width the full set of columns doesn't fit, so Location and Group move under the name.</summary>
    const double CompactWidth = 820;

    readonly AppModel model;
    readonly ListBox list;
    readonly Grid header = new() { Height = 28 };
    readonly CheckBox selectAll;
    readonly TextBox filterBox;
    readonly ContentControl searchBanner = new();
    readonly ContentControl smallBar = new();
    readonly TextBlock emptyText;
    readonly double safetyWidth, sizeWidth, dateWidth;
    List<NodeRow> rows = new();
    List<ScanNode>? shownItems;
    bool showsSmall, compact = true;
    string sortKey = "size";
    bool sortDescending = true;

    public ItemListView(AppModel model)
    {
        this.model = model;
        safetyWidth = Math.Max(Math.Max(ColumnWidth(L.T("Safety"), 92), SafetyInfo.All.Max(s => ColumnWidth(s.Title(), 0))), 0);
        sizeWidth = ColumnWidth(L.T("Size"), 96);
        dateWidth = ColumnWidth(L.T("Last opened"), 112);

        // Controls: select all shown, and a filter.
        selectAll = new CheckBox { MinHeight = 0 }.Tip(L.T("Select every removable item in this list"));
        selectAll.Click += (_, _) =>
            model.SetSelected(rows.Where(r => r.CanSelect).Select(r => r.Node).ToList(), selectAll.IsChecked == true);
        filterBox = MainWindow.Field(L.T("Filter by name or path"), Icons.Filter);
        filterBox.TextChanged += (_, _) => Refill();

        emptyText = Ui.Text("", 14, Skin.SecondaryText, wrap: true);
        emptyText.HorizontalAlignment = HorizontalAlignment.Center;
        emptyText.TextAlignment = TextAlignment.Center;
        emptyText.IsHitTestVisible = false;

        list = new ListBox
        {
            SelectionMode = SelectionMode.Multiple, Background = Brushes.Transparent, BorderThickness = default, Padding = default,
            ItemTemplate = new FuncDataTemplate<NodeRow>((row, _) => row is null ? null : RowView(row)),
            Styles =
            {
                new Style(x => x.OfType<ListBoxItem>())
                {
                    Setters = { new Setter(PaddingProperty2, default(Thickness)), new Setter(MinHeightProperty, 28.0) },
                },
            },
        };
        list.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        list.DoubleTapped += (_, e) =>
        {
            if (RowAt(e.Source) is { } row && (e.Source as Visual)?.FindAncestorOfType<CheckBox>(includeSelf: true) is null) Open(row.Node);
        };
        list.ContextRequested += OnContextMenu;
        SizeChanged += (_, e) => SetCompact(e.NewSize.Width < CompactWidth);

        Children.Add(searchBanner.Docked(Dock.Top));
        Children.Add(Ui.Dock(filterBox.Docked(Dock.Right), selectAll).Margin(12, 6, 12, 6).Docked(Dock.Top));
        Children.Add(new Border { Child = header, BorderBrush = Skin.Separator, BorderThickness = new Thickness(0, 1, 0, 1), Background = Skin.Panel }.Docked(Dock.Top));
        Children.Add(smallBar.Docked(Dock.Bottom));
        Children.Add(new Panel { Children = { list, emptyText } });
    }

    static readonly StyledProperty<Thickness> PaddingProperty2 = Avalonia.Controls.Primitives.TemplatedControl.PaddingProperty;

    /// <summary>Wide enough for the text in the language in use, and never below <paramref name="minimum"/>.</summary>
    static double ColumnWidth(string title, double minimum) => Math.Max(minimum, Math.Ceiling(
        new FormattedText(title, L.Culture, FlowDirection.LeftToRight, new Typeface(Ui.TextFont, weight: FontWeight.SemiBold), 13, Brushes.Black).Width) + 34);

    // MARK: - Columns

    ColumnDefinitions Columns()
    {
        static ColumnDefinition Fixed(double w) => new(w, GridUnitType.Pixel);
        static ColumnDefinition Share(double w) => new(w, GridUnitType.Star);
        // The last one keeps text clear of the scroll bar.
        return compact
            ? [Fixed(40), Share(1), Fixed(safetyWidth), Fixed(sizeWidth), Fixed(16)]
            : [Fixed(40), Share(1.2), Share(1), Fixed(150), Fixed(safetyWidth), Fixed(sizeWidth), Fixed(dateWidth), Fixed(16)];
    }

    void BuildHeader()
    {
        header.ColumnDefinitions = Columns();
        header.Children.Clear();
        (string Key, string Title)[] columns = compact
            ? [("name", L.T("Name")), ("safety", L.T("Safety")), ("size", L.T("Size"))]
            : [("name", L.T("Name")), ("location", L.T("Location")), ("group", L.T("Group")), ("safety", L.T("Safety")), ("size", L.T("Size")), ("date", L.T("Last opened"))];
        for (int i = 0; i < columns.Length; i++)
        {
            var (key, title) = columns[i];
            var label = Ui.Row(4, Ui.Text(title, 12, Skin.SecondaryText, FontWeight.SemiBold));
            if (key == sortKey) label.Children.Add(Ui.Icon(sortDescending ? Icons.ChevronDown : Icons.ChevronUp, Skin.SecondaryText, 10));
            var b = Ui.Link(label, () => Sort(key));
            b.Focusable = true;
            if (key == "size") b.HorizontalAlignment = HorizontalAlignment.Right;
            if (key == "date") b.Margin = new Thickness(12, 0, 0, 0);
            header.Children.Add(b.At(column: i + 1));
        }
    }

    Grid RowView(NodeRow row)
    {
        var node = row.Node;
        var check = new CheckBox { MinWidth = 0, MinHeight = 0, Padding = default, Focusable = false, IsEnabled = row.CanSelect, HorizontalAlignment = HorizontalAlignment.Center, Opacity = row.CanSelect ? 1 : 0.3 };
        check.Bind(CheckBox.IsCheckedProperty, new Binding(nameof(NodeRow.IsChecked)) { Source = row, Mode = BindingMode.TwoWay });
        var checkCell = new Border { Child = check, Background = Brushes.Transparent }
            .Tip(row.CanSelect ? L.T("Select to remove") : node.Group.ManagedHint() ?? L.T("Can't be removed from here"));

        var grid = new Grid { ColumnDefinitions = Columns(), Background = Brushes.Transparent, MinHeight = 28 };
        grid.Children.Add(checkCell);
        var icon = Ui.Icon(node.IsDirectory ? Icons.Folder : Icons.Document, Skin.SecondaryText).Docked(Dock.Left);
        var name = Ui.Text(node.Name, 13, trimming: true);
        if (compact)
        {
            // Location and Group go under the name instead.
            var sub = Ui.Text($"{node.Group.Title()} · {node.Path.IsolatedLeftToRight()}", 11.5, Skin.SecondaryText, trimming: true);
            grid.Children.Add(Ui.Dock(icon, Ui.Column(1, name, sub).Margin(8, 3, 8, 4)).At(column: 1).Tip(node.Path));
        }
        else
        {
            grid.Children.Add(Ui.Dock(icon, name.Margin(8, 0, 8)).At(column: 1).Tip(node.Path));
            var location = Ui.PathText(node.Path, 12.5).Margin(0, 0, 8);
            if (L.IsRightToLeft) location.TextAlignment = TextAlignment.Right;
            grid.Children.Add(location.At(column: 2));
            grid.Children.Add(Ui.Text(node.Group.Title(), 12.5, trimming: true).Margin(0, 0, 8).At(column: 3));
            var opened = Ui.Number(node.LastAccess is { } d ? Ui.ShortDate(d) : "–", 12.5, Skin.SecondaryText);
            grid.Children.Add(opened.Margin(14).At(column: 6)
                .Tip(node.IsDirectory ? L.T("When anything in this folder was last opened") : L.T("When this file was last opened")));
        }
        int next = compact ? 2 : 4;
        grid.Children.Add(Ui.SafetyBadge(node.Safety).At(column: next));
        var size = Ui.Number(Bytes.Format(node.Size), 13);
        size.HorizontalAlignment = HorizontalAlignment.Right;
        grid.Children.Add(size.At(column: next + 1));
        return grid;
    }

    void SetCompact(bool value)
    {
        if (value == compact && header.Children.Count > 0) return;
        compact = value;
        // New rows for the new columns.
        rows = rows.Select(r => new NodeRow(r.Node, model)).ToList();
        list.ItemsSource = rows;
        BuildHeader();
    }

    // MARK: - Updating

    public void Update(ModelChange change)
    {
        if (!ReferenceEquals(shownItems, model.ListItems))
        {
            shownItems = model.ListItems;
            Refill();
        }
        else if ((change & ModelChange.Selection) != 0)
        {
            foreach (var r in rows) r.Refresh();
            UpdateSelectAll();
        }
        if ((change & (ModelChange.List | ModelChange.Tree | ModelChange.Status)) != 0) UpdateSearchBanner();
    }

    /// <summary>The rows the list shows: filtered by name or path, small items folded away, then sorted.</summary>
    void Refill()
    {
        var items = model.ListItems;
        var query = (filterBox.Text ?? "").Trim();
        var matching = query.Length == 0 ? items : items.Where(n =>
            n.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            n.Path.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        var small = matching.Where(n => n.Size < SmallItemSize).ToList();
        var kept = showsSmall ? matching : matching.Where(n => n.Size >= SmallItemSize);
        rows = Sorted(kept).Select(n => new NodeRow(n, model)).ToList();
        list.ItemsSource = rows;
        BuildHeader();

        // Folded small items.
        if (small.Count > 0)
        {
            string text = showsSmall
                ? L.T("Showing %lld items under 1 MB", small.Count)
                : small.Sum(n => n.Size) < 1_000
                    ? L.T("%lld empty or tiny items hidden", small.Count)
                    : L.T("%lld items under 1 MB hidden (%@ in all)", small.Count, Bytes.Format(small.Sum(n => n.Size)));
            smallBar.Content = new Border
            {
                Background = Skin.Panel, Padding = new Thickness(12, 3),
                Child = Ui.Row(6, Ui.Icon(Icons.Filter, Skin.SecondaryText, 13), Ui.Text(text, 11.5, Skin.SecondaryText),
                               Ui.Link(showsSmall ? L.T("Hide") : L.T("Show"), () => { showsSmall = !showsSmall; Refill(); })),
            };
        }
        else smallBar.Content = null;

        // Nothing to show.
        emptyText.Text = model.Root is null || rows.Count > 0 ? ""
            : query.Length > 0 ? L.T("No results for “%@”", query)
            : items.Count == 0 ? L.T("Nothing here. No items in this group.") : "";
        UpdateSelectAll();
    }

    IEnumerable<ScanNode> Sorted(IEnumerable<ScanNode> items)
    {
        var text = StringComparer.Create(L.Culture, ignoreCase: true);
        IOrderedEnumerable<ScanNode> By<T>(Func<ScanNode, T> key, IComparer<T>? comparer = null) =>
            sortDescending ? items.OrderByDescending(key, comparer) : items.OrderBy(key, comparer);
        return (sortKey switch
        {
            "name" => By(n => n.Name, text),
            "location" => By(n => n.Path, text),
            "group" => By(n => n.Group.Title(), text),
            "safety" => By(n => n.Safety.SortRank()),
            "date" => By(n => n.LastAccessForSorting),
            _ => By(n => n.Size),
        }).ThenByDescending(n => n.Size);
    }

    void Sort(string key)
    {
        // Sizes and dates start biggest and newest; names start at A.
        sortDescending = key == sortKey ? !sortDescending : key is "size" or "date";
        sortKey = key;
        Refill();
    }

    void UpdateSelectAll()
    {
        var removable = rows.Where(r => r.CanSelect).ToList();
        int selected = removable.Count(r => r.IsChecked);
        selectAll.IsChecked = removable.Count > 0 && selected == removable.Count;
        selectAll.IsEnabled = removable.Count > 0;
        selectAll.Content = Ui.Text(selected > 0 ? L.T("%lld of %lld selected", selected, removable.Count) : L.T("Select all shown"), 12.5, Skin.SecondaryText).Margin(0, 0, 6);
    }

    /// <summary>Says the list is showing search results from the whole scan, with a way out.</summary>
    void UpdateSearchBanner()
    {
        if (!model.IsSearching) { searchBanner.Content = null; return; }
        int count = model.ListItems.Count;
        var q = model.SearchQuery.Trim();
        string text = count == 0 ? L.T("Nothing named “%@” in the scan", q)
            : count >= AppModel.MaxSearchResults ? L.T("Largest %lld results for “%@” across the whole scan", count, q)
            : L.T("%lld results for “%@” across the whole scan", count, q);
        searchBanner.Content = new Border
        {
            Background = Skin.Brush(Skin.Current.Accent, 0.12), Padding = new Thickness(12, 5),
            Child = Ui.Dock(Ui.Icon(Icons.Search, Skin.Accent).Margin(0, 0, 8).Docked(Dock.Left),
                            Ui.Link(L.T("Clear Search"), () => model.SearchQuery = "").Docked(Dock.Right),
                            Ui.Text(text, 12.5, Skin.Text, trimming: true)),
        };
    }

    // MARK: - Actions

    static NodeRow? RowAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as NodeRow;

    List<NodeRow> Highlighted => list.SelectedItems?.OfType<NodeRow>().ToList() ?? [];

    /// <summary>A folder opens in the map; a file shows in the file manager.</summary>
    void Open(ScanNode node)
    {
        if (node.IsDirectory && node.Children.Count > 0) model.ZoomInto(node);
        else model.Reveal(node);
    }

    /// <summary>Space ticks the highlighted rows, or unticks them if they are all ticked already; Enter opens.</summary>
    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key == Key.Space)
        {
            var removable = Highlighted.Where(r => r.CanSelect).Select(r => r.Node).ToList();
            if (removable.Count > 0) model.SetSelected(removable, !removable.All(model.IsSelected));
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Highlighted.FirstOrDefault() is { } row)
        {
            Open(row.Node);
            e.Handled = true;
        }
    }

    void OnContextMenu(object? sender, ContextRequestedEventArgs e)
    {
        // From the mouse, the row under it; from the keyboard, the highlighted one.
        if ((RowAt(e.Source) ?? Highlighted.FirstOrDefault()) is not { } clicked) return;
        e.Handled = true;
        if (!Highlighted.Contains(clicked)) list.SelectedItem = clicked;
        var node = clicked.Node;
        var menu = new ContextMenu();
        menu.Items.Add(Ui.MenuItem(L.T("Show in File Manager"), () => model.Reveal(node)));
        if (node.IsDirectory && node.Children.Count > 0)
            menu.Items.Add(Ui.MenuItem(L.T("Show in Map"), () => model.ZoomInto(node)));
        menu.Items.Add(Ui.MenuItem(L.T("Copy Path"), () => LinuxPlatform.CopyText(this, node.Path)));
        var removable = Highlighted.Where(r => r.CanSelect).Select(r => r.Node).ToList();
        if (removable.Count > 0)
        {
            bool all = removable.All(model.IsSelected);
            menu.Items.Add(Ui.MenuItem(all ? L.T("Deselect") : L.T("Select"), () => model.SetSelected(removable, !all)));
        }
        if (node.Safety == Safety.Managed && node.Group.ManagedHint() is { } hint)
        {
            menu.Items.Add(new Separator());
            var text = Ui.Text(hint, 12.5, Skin.SecondaryText, wrap: true);
            text.MaxWidth = 320;
            menu.Items.Add(new MenuItem { Header = text, IsEnabled = false });
        }
        menu.Open(list);
    }

    /// <summary>"Show in List" from the map: select the item, even if it was filtered out or small.</summary>
    public void Reveal(ScanNode node) => Dispatcher.UIThread.Post(() =>
    {
        if (node.Size < SmallItemSize) showsSmall = true;
        shownItems = model.ListItems;
        if (string.IsNullOrEmpty(filterBox.Text)) Refill();
        else filterBox.Text = ""; // refills
        Dispatcher.UIThread.Post(() =>
        {
            if (rows.FirstOrDefault(r => ReferenceEquals(r.Node, node)) is not { } row) return;
            list.SelectedItem = row;
            list.ScrollIntoView(row);
            list.ContainerFromItem(row)?.Focus();
        }, DispatcherPriority.Background);
    }, DispatcherPriority.Background);
}
