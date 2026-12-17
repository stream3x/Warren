using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Warren.App;

/// <summary>The left column: Everything, the Find lists, the groups by size, and what wasn't scanned.</summary>
public sealed class SidebarView : Border, IModelView
{
    readonly AppModel model;
    readonly StackPanel stack = new() { Margin = new Thickness(8, 8, 8, 12) };
    readonly List<(SidebarItem Item, Border Row)> rows = new();
    bool updating;

    public SidebarView(AppModel model)
    {
        this.model = model;
        Background = Theme.Sidebar;
        Child = new ScrollViewer
        {
            Content = stack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        Focusable = true;
        KeyboardNavigation.SetDirectionalNavigation(stack, KeyboardNavigationMode.Cycle);
        PreviewKeyDown += OnKey;
    }

    public void Update(ModelChange change)
    {
        if ((change & (ModelChange.Tree | ModelChange.Sidebar | ModelChange.List)) == 0) return;
        if (updating) return;
        updating = true;
        try { Rebuild(); } finally { updating = false; }
    }

    void Rebuild()
    {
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

        if (model.Unreadable.Count > 0 || !model.IsElevated)
        {
            bool any = false;
            if (model.Unreadable.Count > 0 || (model.Root is not null && model.UnaccountedBytes > 0))
            {
                Section(L.T("Not scanned"));
                any = true;
            }
            if (model.Unreadable.Count > 0)
                AddRow(SidebarItem.Blocked, L.T("%lld folders blocked", model.Unreadable.Count), Ui.GLock, Theme.Yellow,
                       null, null, L.T("Show which folders the scan couldn't read, and why"));
            if (model.Root is not null && model.UnaccountedBytes > 0)
                AddRow(SidebarItem.NotVisible, L.T("%@ not visible to scan", Bytes.Format(model.UnaccountedBytes)), Ui.GEye,
                       Theme.SecondaryText, null, null, L.T("Show why some used space isn't in the scan"));
            _ = any;
        }
    }

    void Section(string title)
    {
        var t = Ui.Text(title, 11.5, Theme.SecondaryText, FontWeights.SemiBold);
        t.Margin = new Thickness(10, stack.Children.Count == 0 ? 4 : 14, 0, 4);
        stack.Children.Add(t);
    }

    void Add(SidebarItem item)
    {
        bool scanned = model.Root is not null;
        long total = model.Totals.GetValueOrDefault(item);
        bool unreadable = item == SidebarItem.ForGroup(CleanupGroup.OtherUsers) && model.OtherAccountsUnreadable;
        string? value = unreadable ? L.T("not readable") : total > 0 ? Bytes.Format(total) : null;
        // Share of everything scanned; Everything itself needs no bar.
        double? share = scanned && item != SidebarItem.All
            ? (double)total / Math.Max(1, model.Totals.GetValueOrDefault(SidebarItem.All)) : null;
        string tooltip = unreadable ? L.T("Other accounts' folders are private, so their size can't be measured. Restart as administrator to include them.")
            : item == SidebarItem.Worktrees ? L.T("Linked git worktrees. After moving one to the Recycle Bin, run git worktree prune in its project.")
            : item.Title;
        var row = AddRow(item, item.Title, GlyphFor(item), IconBrush(item), value, share, tooltip);
        if (scanned && total == 0 && !unreadable) row.Opacity = 0.45;
    }

    Border AddRow(SidebarItem item, string title, string glyph, Brush color, string? value, double? share, string tooltip)
    {
        bool selected = model.SidebarSelection == item && !model.IsSearching;
        var icon = Ui.Icon(glyph, color, 14);
        icon.Width = 20;
        var label = Ui.Text(title, 13.5, Theme.Text, trimming: true);
        label.Margin = new Thickness(8, 0, 4, 0);
        var line = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        line.Children.Add(icon);
        if (value is not null)
        {
            var v = Ui.Number(value, 11.5, Theme.SecondaryText);
            DockPanel.SetDock(v, Dock.Right);
            line.Children.Add(v);
        }
        line.Children.Add(label);

        var content = new StackPanel();
        content.Children.Add(line);
        if (share is { } s)
        {
            var bar = Ui.ShareBar(s, color is SolidColorBrush b ? Theme.Brush(b.Color, 0.85) : color);
            bar.Margin = new Thickness(28, 3, 0, 0);
            content.Children.Add(bar);
        }

        var row = new Border
        {
            Child = content,
            Padding = new Thickness(8, share is null ? 5 : 4, 10, share is null ? 5 : 4),
            CornerRadius = new CornerRadius(6),
            Background = selected ? Theme.Brush(Theme.Current.Text, 0.12) : Brushes.Transparent,
            ToolTip = tooltip,
            Cursor = Cursors.Hand,
            Focusable = true,
            FocusVisualStyle = null,
        };
        Ui.AutomationName(row, value is null ? title : $"{title}, {value}");
        row.MouseEnter += (_, _) => { if (!selected) row.Background = Theme.Brush(Theme.Current.Text, 0.06); };
        row.MouseLeave += (_, _) => { if (!selected) row.Background = Brushes.Transparent; };
        row.MouseLeftButtonUp += (_, _) => Pick(item);
        row.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { Pick(item); e.Handled = true; } };
        row.GotKeyboardFocus += (_, _) => row.BorderBrush = Theme.Accent;
        row.LostKeyboardFocus += (_, _) => row.BorderBrush = null;
        row.BorderThickness = new Thickness(1);
        stack.Children.Add(row);
        rows.Add((item, row));
        return row;
    }

    void Pick(SidebarItem item)
    {
        if (model.IsSearching) model.SearchQuery = "";
        model.SidebarSelection = item;
        var row = rows.FirstOrDefault(r => r.Item == item).Row;
        row?.Focus();
    }

    /// <summary>Up and down move through the rows, like a list.</summary>
    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || Keyboard.Modifiers != ModifierKeys.None) return;
        int index = rows.FindIndex(r => r.Item == model.SidebarSelection);
        int next = Math.Clamp(index + (e.Key == Key.Down ? 1 : -1), 0, rows.Count - 1);
        if (next != index && rows.Count > 0) Pick(rows[next].Item);
        e.Handled = true;
    }

    static string GlyphFor(SidebarItem item) => item.Kind switch
    {
        SidebarItem.Kinds.All => Ui.GDrive,
        SidebarItem.Kinds.LargeFiles => Ui.GPage,
        SidebarItem.Kinds.OldFiles => Ui.GHistory,
        SidebarItem.Kinds.Worktrees => Ui.GCode,
        SidebarItem.Kinds.Group => Ui.Glyph(item.Group!.Value),
        SidebarItem.Kinds.Blocked => Ui.GLock,
        SidebarItem.Kinds.NotVisible => Ui.GEye,
        _ => Ui.GLightbulb,
    };

    static Brush IconBrush(SidebarItem item) => item.Kind switch
    {
        SidebarItem.Kinds.All => Theme.Text,
        SidebarItem.Kinds.LargeFiles => Theme.Orange,
        SidebarItem.Kinds.OldFiles => Theme.NeutralIcon,
        SidebarItem.Kinds.Worktrees => Theme.Purple,
        SidebarItem.Kinds.Group => Theme.GroupBrush(item.Group!.Value),
        SidebarItem.Kinds.Blocked => Theme.Yellow,
        SidebarItem.Kinds.NotVisible => Theme.SecondaryText,
        _ => Theme.Teal,
    };
}
