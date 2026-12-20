using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Warren.App;

/// <summary>The left column: Everything, the Find lists, the groups by size, and what wasn't scanned.</summary>
public sealed class SidebarView : Border, IModelView
{
    readonly AppModel model;
    readonly StackPanel stack = new StackPanel().Margin(8, 8, 8, 12);
    readonly List<(SidebarItem Item, Border Row)> rows = new();

    public SidebarView(AppModel model)
    {
        this.model = model;
        Background = Skin.Sidebar;
        Child = new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    public void Update(ModelChange change)
    {
        if ((change & (ModelChange.Tree | ModelChange.Sidebar | ModelChange.List)) == 0) return;
        bool hadFocus = rows.Any(r => r.Row.IsFocused);
        stack.Children.Clear();
        rows.Clear();

        Section(L.T("Overview"));
        Add(SidebarItem.All);
        Section(L.T("Find"));
        Add(SidebarItem.LargeFiles);
        Add(SidebarItem.OldFiles);
        Add(SidebarItem.Worktrees);
        Section(L.T("Groups"));
        foreach (var g in model.SortedGroups) Add(SidebarItem.ForGroup(g));

        bool hidden = model.Root is not null && model.UnaccountedBytes > 0;
        if (model.Unreadable.Count > 0 || hidden) Section(L.T("Not scanned"));
        if (model.Unreadable.Count > 0)
            AddRow(SidebarItem.Blocked, L.T("%lld folders blocked", model.Unreadable.Count), Icons.Lock, Skin.Yellow,
                   null, null, L.T("Show which folders the scan couldn't read, and why"));
        if (hidden)
            AddRow(SidebarItem.NotVisible, L.T("%@ not visible to scan", Bytes.Format(model.UnaccountedBytes)), Icons.Eye,
                   Skin.SecondaryText, null, null, L.T("Show why some used space isn't in the scan"));
        if (hadFocus) FocusSelected();
    }

    void Section(string title) =>
        stack.Children.Add(Ui.Text(title, 11.5, Skin.SecondaryText, FontWeight.SemiBold).Margin(10, stack.Children.Count == 0 ? 4 : 14, 0, 4));

    void Add(SidebarItem item)
    {
        bool scanned = model.Root is not null;
        long total = model.Totals.GetValueOrDefault(item);
        bool unreadable = item == SidebarItem.ForGroup(CleanupGroup.OtherUsers) && model.OtherAccountsUnreadable;
        string? value = unreadable ? L.T("not readable") : total > 0 ? Bytes.Format(total) : null;
        // Share of everything scanned; Everything itself needs no bar.
        double? share = scanned && item != SidebarItem.All
            ? (double)total / Math.Max(1, model.Totals.GetValueOrDefault(SidebarItem.All)) : null;
        string tooltip = unreadable ? L.T("Other accounts' folders are private, so their size can't be measured.")
            : item == SidebarItem.Worktrees ? L.T("Linked git worktrees. After moving one to the Trash, run git worktree prune in its project.")
            : item.Title;
        var row = AddRow(item, item.Title, IconFor(item), IconBrush(item), value, share, tooltip);
        if (scanned && total == 0 && !unreadable) row.Opacity = 0.45;
    }

    Border AddRow(SidebarItem item, string title, string icon, IBrush color, string? value, double? share, string tooltip)
    {
        bool selected = model.SidebarSelection == item && !model.IsSearching;
        var line = Ui.Dock(Ui.Icon(icon, color, 18).Docked(Dock.Left));
        if (value is not null) line.Children.Add(Ui.Number(value, 11.5, Skin.SecondaryText).Docked(Dock.Right));
        line.Children.Add(Ui.Text(title, 13.5, Skin.Text, trimming: true).Margin(10, 0, 4));

        var content = Ui.Column(0, line);
        if (share is { } s)
            content.Children.Add(Ui.ShareBar(s, color is ISolidColorBrush b ? Skin.Brush(b.Color, 0.85) : color).Margin(28, 4));

        var row = new Border
        {
            Child = content,
            Padding = new Thickness(8, share is null ? 5 : 4, 10, share is null ? 5 : 4),
            CornerRadius = new CornerRadius(6),
            Background = selected ? Skin.Brush(Skin.Current.Text, 0.12) : Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Cursor = Ui.Hand,
            Focusable = true,
            FocusAdorner = null,
        }.Tip(tooltip).Named(value is null ? title : $"{title}, {value}");
        row.PointerEntered += (_, _) => { if (!selected) row.Background = Skin.Brush(Skin.Current.Text, 0.06); };
        row.PointerExited += (_, _) => { if (!selected) row.Background = Brushes.Transparent; };
        row.Tapped += (_, _) => Pick(item);
        row.GotFocus += (_, e) => { if (e.NavigationMethod != NavigationMethod.Pointer) row.BorderBrush = Skin.Accent; };
        row.LostFocus += (_, _) => row.BorderBrush = Brushes.Transparent;
        stack.Children.Add(row);
        rows.Add((item, row));
        return row;
    }

    void Pick(SidebarItem item)
    {
        if (model.IsSearching) model.SearchQuery = "";
        model.SidebarSelection = item;
        FocusSelected();
    }

    void FocusSelected() => rows.FirstOrDefault(r => r.Item == model.SidebarSelection).Row?.Focus(NavigationMethod.Pointer);

    /// <summary>Up and down move through the rows, like a list.</summary>
    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key is Key.Enter or Key.Space)
        {
            if (rows.FirstOrDefault(r => r.Row.IsFocused).Item is { } focused) { Pick(focused); e.Handled = true; }
        }
        else if (e.Key is Key.Up or Key.Down && rows.Count > 0)
        {
            int index = rows.FindIndex(r => r.Item == model.SidebarSelection);
            int next = Math.Clamp(index + (e.Key == Key.Down ? 1 : -1), 0, rows.Count - 1);
            if (next != index) Pick(rows[next].Item);
            e.Handled = true;
        }
    }

    static string IconFor(SidebarItem item) => item.Kind switch
    {
        SidebarItem.Kinds.All => Icons.Drive,
        SidebarItem.Kinds.LargeFiles => Icons.LargeFile,
        SidebarItem.Kinds.OldFiles => Icons.Clock,
        SidebarItem.Kinds.Worktrees => Icons.Branch,
        SidebarItem.Kinds.Group => Icons.For(item.Group!.Value),
        _ => Icons.Bulb,
    };

    static IBrush IconBrush(SidebarItem item) => item.Kind switch
    {
        SidebarItem.Kinds.All => Skin.Text,
        SidebarItem.Kinds.LargeFiles => Skin.Orange,
        SidebarItem.Kinds.OldFiles => Skin.NeutralIcon,
        SidebarItem.Kinds.Worktrees => Skin.Purple,
        SidebarItem.Kinds.Group => Skin.GroupBrush(item.Group!.Value),
        _ => Skin.Teal,
    };
}
