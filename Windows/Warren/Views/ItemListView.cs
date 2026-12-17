using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace Warren.App;

/// <summary>One row of the list. Its checkbox reads and writes the model's selection.</summary>
public sealed class NodeRow(ScanNode node, AppModel model) : INotifyPropertyChanged
{
    public ScanNode Node { get; } = node;
    public string Name => Node.Name;
    public string Location => Node.Path;
    public string Glyph => Node.IsDirectory ? Ui.GFolder : Ui.GDocument;
    public string GroupTitle => Node.Group.Title();
    public string Subline => $"{Node.Group.Title()} · {Node.Path.IsolatedLeftToRight()}";
    public string SafetyTitle => Node.Safety.Title();
    public string SafetyHelp => Node.Safety.Explanation();
    public Brush SafetyBrush => Theme.SafetyBrush(Node.Safety);
    public Brush SafetyBackground => Theme.Brush(Node.Safety.Rgb(), 0.18);
    public long Size => Node.Size;
    public string SizeText => Bytes.Format(Node.Size);
    public DateTime LastOpened => Node.LastAccessForSorting;
    public string LastOpenedText => Node.LastAccess is { } d ? Ui.ShortDate(d) : "–";
    public string LastOpenedHelp => Node.IsDirectory ? L.T("When anything in this folder was last opened") : L.T("When this file was last opened");
    public bool CanSelect => model.CanSelect(Node);
    public string CheckHelp => CanSelect ? L.T("Select to remove") : Node.Group.ManagedHint() ?? L.T("Can't be removed from here");

    public bool IsChecked
    {
        get => model.IsSelected(Node);
        set { if (value != model.IsSelected(Node)) model.SetSelected(Node, value); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
}

/// <summary>The list under (or instead of) the map: what's in the folder, group, search or suggestion shown.</summary>
public sealed class ItemListView : DockPanel, IModelView
{
    /// <summary>Items under this size are folded away unless the person asks to see them.</summary>
    public const long SmallItemSize = 1_000_000;
    /// <summary>Below this width the full set of columns doesn't fit, so Location and Group move under the name.</summary>
    const double CompactWidth = 820;

    readonly AppModel model;
    readonly MainWindow window;
    readonly DataGrid grid;
    readonly CheckBox selectAll;
    readonly TextBox filterBox;
    readonly ContentControl searchBanner = new() { Focusable = false };
    readonly ContentControl smallBar = new() { Focusable = false };
    readonly TextBlock emptyText;
    readonly DataGridColumn nameColumn, locationColumn, groupColumn, dateColumn;
    List<NodeRow> rows = new();
    List<ScanNode>? shownItems;
    bool showsSmall;
    bool compact;
    string sortKey = "size";
    bool sortDescending = true;
    bool updatingSelectAll;

    public ItemListView(AppModel model, MainWindow window)
    {
        this.model = model;
        this.window = window;

        SetDock(searchBanner, Dock.Top);
        Children.Add(searchBanner);

        // Controls: select all shown, and a filter.
        selectAll = new CheckBox { VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("Select every removable item in this list") };
        selectAll.Click += (_, _) =>
        {
            if (updatingSelectAll) return;
            var removable = rows.Where(r => r.CanSelect).Select(r => r.Node).ToList();
            model.SetSelected(removable, selectAll.IsChecked == true);
        };
        filterBox = new TextBox { Width = 240, Padding = new Thickness(24, 3, 6, 3), VerticalContentAlignment = VerticalAlignment.Center };
        Ui.AutomationName(filterBox, L.T("Filter by name or path"));
        var placeholder = Ui.Text(L.T("Filter by name or path"), 12.5, Theme.TertiaryText);
        placeholder.IsHitTestVisible = false;
        placeholder.Margin = new Thickness(28, 0, 0, 0);
        var glass = Ui.Icon(Ui.GFilter, Theme.SecondaryText, 11);
        glass.IsHitTestVisible = false;
        glass.HorizontalAlignment = HorizontalAlignment.Left;
        glass.Margin = new Thickness(8, 0, 0, 0);
        filterBox.TextChanged += (_, _) =>
        {
            placeholder.Visibility = filterBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Refill();
        };
        filterBox.KeyDown += (_, e) => { if (e.Key == Key.Escape && filterBox.Text.Length > 0) { filterBox.Text = ""; e.Handled = true; } };
        var filter = new Grid();
        filter.Children.Add(filterBox);
        filter.Children.Add(placeholder);
        filter.Children.Add(glass);
        var controls = new DockPanel { Margin = new Thickness(12, 6, 12, 6) };
        SetDock(filter, Dock.Right);
        controls.Children.Add(filter);
        controls.Children.Add(selectAll);
        SetDock(controls, Dock.Top);
        Children.Add(controls);

        SetDock(smallBar, Dock.Bottom);
        Children.Add(smallBar);

        grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            CanUserReorderColumns = false,
            CanUserResizeRows = false,
            IsReadOnly = true,
            SelectionMode = DataGridSelectionMode.Extended,
            SelectionUnit = DataGridSelectionUnit.FullRow,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.None,
            Background = Theme.Background,
            RowBackground = Brushes.Transparent,
            AlternatingRowBackground = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            EnableRowVirtualization = true,
            EnableColumnVirtualization = false,
            RowHeight = double.NaN,
            MinRowHeight = 28,
        };
        VirtualizingPanel.SetVirtualizationMode(grid, VirtualizationMode.Recycling);
        VirtualizingPanel.SetIsVirtualizingWhenGrouping(grid, true);
        ScrollViewer.SetCanContentScroll(grid, true);

        grid.Columns.Add(new DataGridTemplateColumn
        {
            Width = new DataGridLength(36), CanUserSort = false, CanUserResize = false,
            CellTemplate = Template("""
                <CheckBox IsChecked="{Binding IsChecked, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}"
                          IsEnabled="{Binding CanSelect, Mode=OneTime}" ToolTip="{Binding CheckHelp, Mode=OneTime}" ToolTipService.ShowOnDisabled="True"
                          HorizontalAlignment="Center" VerticalAlignment="Center" MinWidth="0" Padding="0" Focusable="False"/>
                """),
        });
        nameColumn = new DataGridTemplateColumn
        {
            Header = L.T("Name"), SortMemberPath = "name", Width = new DataGridLength(1.2, DataGridLengthUnitType.Star), MinWidth = 120,
            CellTemplate = Template("""
                <StackPanel VerticalAlignment="Center" ToolTip="{Binding Location, Mode=OneTime}">
                  <StackPanel Orientation="Horizontal">
                    <TextBlock Text="{Binding Glyph, Mode=OneTime}" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="13"
                               Opacity="0.7" VerticalAlignment="Center" Margin="0,0,8,0"/>
                    <TextBlock Text="{Binding Name, Mode=OneTime}" TextTrimming="CharacterEllipsis" VerticalAlignment="Center"/>
                  </StackPanel>
                </StackPanel>
                """),
        };
        grid.Columns.Add(nameColumn);
        locationColumn = new DataGridTemplateColumn
        {
            Header = L.T("Location"), SortMemberPath = "location", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 100,
            CellTemplate = Template("""
                <TextBlock Text="{Binding Location, Mode=OneTime}" ToolTip="{Binding Location, Mode=OneTime}" FlowDirection="LeftToRight"
                           TextTrimming="CharacterEllipsis" Opacity="0.62" VerticalAlignment="Center"/>
                """),
        };
        grid.Columns.Add(locationColumn);
        groupColumn = new DataGridTemplateColumn
        {
            Header = L.T("Group"), SortMemberPath = "group", Width = new DataGridLength(130), MinWidth = 80,
            CellTemplate = Template("""<TextBlock Text="{Binding GroupTitle, Mode=OneTime}" TextTrimming="CharacterEllipsis" VerticalAlignment="Center"/>"""),
        };
        grid.Columns.Add(groupColumn);
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = L.T("Safety"), SortMemberPath = "safety", Width = new DataGridLength(ColumnWidth(L.T("Safety"), 92)),
            CellTemplate = Template("""
                <Border Background="{Binding SafetyBackground, Mode=OneTime}" CornerRadius="8" Padding="6,0,6,1"
                        HorizontalAlignment="Left" VerticalAlignment="Center" ToolTip="{Binding SafetyHelp, Mode=OneTime}">
                  <TextBlock Text="{Binding SafetyTitle, Mode=OneTime}" Foreground="{Binding SafetyBrush, Mode=OneTime}" FontSize="11.5" FontWeight="Medium"/>
                </Border>
                """),
        });
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = L.T("Size"), SortMemberPath = "size", Width = new DataGridLength(ColumnWidth(L.T("Size"), 96)),
            CellTemplate = Template("""
                <TextBlock Text="{Binding SizeText, Mode=OneTime}" HorizontalAlignment="Right" VerticalAlignment="Center"
                           Typography.NumeralAlignment="Tabular" Margin="0,0,6,0"/>
                """),
        });
        dateColumn = new DataGridTemplateColumn
        {
            Header = L.T("Last opened"), SortMemberPath = "date", Width = new DataGridLength(ColumnWidth(L.T("Last opened"), 112)),
            CellTemplate = Template("""
                <TextBlock Text="{Binding LastOpenedText, Mode=OneTime}" ToolTip="{Binding LastOpenedHelp, Mode=OneTime}"
                           Opacity="0.62" VerticalAlignment="Center"/>
                """),
        };
        grid.Columns.Add(dateColumn);

        grid.Sorting += OnSorting;
        grid.PreviewKeyDown += OnGridKey;
        grid.MouseDoubleClick += (_, e) =>
        {
            if (RowAt(e.OriginalSource) is { } row) Open(row.Node);
        };
        grid.ContextMenuOpening += OnContextMenu;
        grid.ContextMenu = new ContextMenu();
        grid.SizeChanged += (_, e) => SetCompact(e.NewSize.Width < CompactWidth);

        emptyText = Ui.Text("", 14, Theme.SecondaryText, wrap: true);
        emptyText.HorizontalAlignment = HorizontalAlignment.Center;
        emptyText.VerticalAlignment = VerticalAlignment.Center;
        emptyText.TextAlignment = TextAlignment.Center;
        emptyText.IsHitTestVisible = false;
        var host = new Grid();
        host.Children.Add(grid);
        host.Children.Add(emptyText);
        Children.Add(host);

        FullNameTemplate = ((DataGridTemplateColumn)nameColumn).CellTemplate;
    }

    /// <summary>Wide enough for the column's header in the language in use, and never below <paramref name="minimum"/>.</summary>
    static double ColumnWidth(string title, double minimum)
    {
        var face = new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var text = new FormattedText(title, L.Culture, FlowDirection.LeftToRight, face, 13, Brushes.Black, 1);
        // Room for the sort arrow and the header's padding.
        return Math.Max(minimum, Math.Ceiling(text.Width) + 40);
    }

    static DataTemplate Template(string body)
    {
        var xaml = $"""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                          xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">{body}</DataTemplate>
            """;
        return (DataTemplate)XamlReader.Parse(xaml);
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
        var query = filterBox.Text.Trim();
        var matching = query.Length == 0 ? items : items.Where(n =>
            n.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            n.Path.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        var small = matching.Where(n => n.Size < SmallItemSize).ToList();
        var kept = showsSmall ? matching : matching.Where(n => n.Size >= SmallItemSize).ToList();
        rows = Sorted(kept).Select(n => new NodeRow(n, model)).ToList();
        grid.ItemsSource = rows;
        foreach (var c in grid.Columns)
            c.SortDirection = c.SortMemberPath == sortKey
                ? (sortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending) : null;

        // Folded small items.
        if (small.Count > 0)
        {
            string text = showsSmall
                ? L.T("Showing %lld items under 1 MB", small.Count)
                : small.Sum(n => n.Size) < 1_000
                    ? L.T("%lld empty or tiny items hidden", small.Count)
                    : L.T("%lld items under 1 MB hidden (%@ in all)", small.Count, Bytes.Format(small.Sum(n => n.Size)));
            var toggle = Ui.Link(showsSmall ? L.T("Hide") : L.T("Show"), () => { showsSmall = !showsSmall; Refill(); });
            smallBar.Content = new Border
            {
                Background = Theme.Panel, Padding = new Thickness(12, 4, 12, 5),
                Child = Ui.Row(6, Ui.Icon(Ui.GFilter, Theme.SecondaryText, 10), Ui.Text(text, 11.5, Theme.SecondaryText), toggle),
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
        var compare = StringComparer.Create(L.Culture, ignoreCase: true);
        IOrderedEnumerable<ScanNode> sorted = sortKey switch
        {
            "name" => sortDescending ? items.OrderByDescending(n => n.Name, compare) : items.OrderBy(n => n.Name, compare),
            "location" => sortDescending ? items.OrderByDescending(n => n.Path, compare) : items.OrderBy(n => n.Path, compare),
            "group" => sortDescending ? items.OrderByDescending(n => n.Group.Title(), compare) : items.OrderBy(n => n.Group.Title(), compare),
            "safety" => sortDescending ? items.OrderByDescending(n => n.Safety.SortRank()) : items.OrderBy(n => n.Safety.SortRank()),
            "date" => sortDescending ? items.OrderByDescending(n => n.LastAccessForSorting) : items.OrderBy(n => n.LastAccessForSorting),
            _ => sortDescending ? items.OrderByDescending(n => n.Size) : items.OrderBy(n => n.Size),
        };
        return sorted.ThenByDescending(n => n.Size);
    }

    void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        var key = e.Column.SortMemberPath;
        if (key == sortKey) sortDescending = !sortDescending;
        else
        {
            sortKey = key;
            // Sizes and dates start biggest and newest; names start at A.
            sortDescending = key is "size" or "date";
        }
        Refill();
    }

    void UpdateSelectAll()
    {
        var removable = rows.Where(r => r.CanSelect).ToList();
        int selected = removable.Count(r => r.IsChecked);
        updatingSelectAll = true;
        selectAll.IsChecked = removable.Count > 0 && selected == removable.Count;
        selectAll.IsEnabled = removable.Count > 0;
        selectAll.Content = Ui.Text(selected > 0 ? L.T("%lld of %lld selected", selected, removable.Count) : L.T("Select all shown"),
                                    12.5, Theme.SecondaryText);
        updatingSelectAll = false;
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
        var clear = Ui.Link(L.T("Clear Search"), () => model.SearchQuery = "");
        var line = new DockPanel();
        var icon = Ui.Icon(Ui.GSearch, Theme.Accent, 12);
        icon.Margin = new Thickness(0, 0, 8, 0);
        SetDock(icon, Dock.Left);
        SetDock(clear, Dock.Right);
        line.Children.Add(icon);
        line.Children.Add(clear);
        line.Children.Add(Ui.Text(text, 12.5, Theme.Text, trimming: true));
        searchBanner.Content = new Border { Background = Theme.Brush(Theme.Current.Accent, 0.12), Padding = new Thickness(12, 6, 12, 6), Child = line };
    }

    void SetCompact(bool value)
    {
        if (value == compact) return;
        compact = value;
        var hidden = value ? Visibility.Collapsed : Visibility.Visible;
        locationColumn.Visibility = hidden;
        groupColumn.Visibility = hidden;
        dateColumn.Visibility = hidden;
        // Location and Group go under the name instead.
        ((DataGridTemplateColumn)nameColumn).CellTemplate = value ? CompactNameTemplate ??= CompactName() : FullNameTemplate;
    }

    readonly DataTemplate? FullNameTemplate;
    DataTemplate? CompactNameTemplate;

    static DataTemplate CompactName() => Template("""
        <StackPanel VerticalAlignment="Center" ToolTip="{Binding Location, Mode=OneTime}" Margin="0,3,0,3">
          <StackPanel Orientation="Horizontal">
            <TextBlock Text="{Binding Glyph, Mode=OneTime}" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="13"
                       Opacity="0.7" VerticalAlignment="Center" Margin="0,0,8,0"/>
            <TextBlock Text="{Binding Name, Mode=OneTime}" TextTrimming="CharacterEllipsis" VerticalAlignment="Center"/>
          </StackPanel>
          <TextBlock Text="{Binding Subline, Mode=OneTime}" FontSize="11.5" Opacity="0.6" Margin="21,1,0,0" TextTrimming="CharacterEllipsis"/>
        </StackPanel>
        """);

    // MARK: - Actions

    static NodeRow? RowAt(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
        {
            if (d is DataGridRow r) return r.Item as NodeRow;
            if (d is System.Windows.Controls.Primitives.DataGridColumnHeader) return null;
        }
        return null;
    }

    List<NodeRow> Highlighted => grid.SelectedItems.OfType<NodeRow>().ToList();

    /// <summary>A folder opens in the map; a file shows in File Explorer.</summary>
    void Open(ScanNode node)
    {
        if (node.IsDirectory && node.Children.Count > 0) model.ZoomInto(node);
        else model.Reveal(node);
    }

    /// <summary>Space ticks the highlighted rows, or unticks them if they are all ticked already; Enter opens.</summary>
    void OnGridKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None)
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

    void OnContextMenu(object sender, ContextMenuEventArgs e)
    {
        var menu = grid.ContextMenu!;
        menu.Items.Clear();
        var clicked = RowAt(e.OriginalSource);
        if (clicked is null) { e.Handled = true; return; }
        if (!grid.SelectedItems.Contains(clicked)) grid.SelectedItem = clicked;
        var node = clicked.Node;
        menu.Items.Add(Ui.MenuItem(L.T("Show in File Explorer"), () => model.Reveal(node)));
        if (node.IsDirectory && node.Children.Count > 0)
            menu.Items.Add(Ui.MenuItem(L.T("Show in Map"), () => model.ZoomInto(node)));
        menu.Items.Add(Ui.MenuItem(L.T("Copy Path"), () => WindowsPlatform.CopyText(node.Path)));
        var removable = Highlighted.Where(r => r.CanSelect).Select(r => r.Node).ToList();
        if (removable.Count > 0)
        {
            bool all = removable.All(model.IsSelected);
            menu.Items.Add(Ui.MenuItem(all ? L.T("Deselect") : L.T("Select"), () => model.SetSelected(removable, !all)));
        }
        if (node.Safety == Safety.Managed && node.Group.ManagedHint() is { } hint)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, MaxWidth = 320 }, IsEnabled = false });
        }
    }

    /// <summary>"Show in List" from the map: select the item, even if it was filtered out or small.</summary>
    public void Reveal(ScanNode node)
    {
        Dispatcher.BeginInvoke(() =>
        {
            bool refill = false;
            if (filterBox.Text.Length > 0) { filterBox.Text = ""; refill = true; }
            if (node.Size < SmallItemSize && !showsSmall) { showsSmall = true; refill = true; }
            if (refill || !ReferenceEquals(shownItems, model.ListItems)) { shownItems = model.ListItems; Refill(); }
            var row = rows.FirstOrDefault(r => ReferenceEquals(r.Node, node));
            if (row is null) return;
            grid.SelectedItem = row;
            grid.ScrollIntoView(row);
            grid.Focus();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }
}
