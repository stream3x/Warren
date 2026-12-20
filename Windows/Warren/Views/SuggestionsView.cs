using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Warren.App;

/// <summary>The right-side panel: cleanup ideas built from the last scan, grouped by how safe they are.</summary>
public sealed class SuggestionsView : ContentControl, IModelView
{
    const int PeekCount = 5;

    readonly AppModel model;
    readonly MainWindow window;
    readonly HashSet<string> openContents = new();
    bool showsHidden;
    bool wasScanning;
    double scrollOffset;

    public SuggestionsView(AppModel model, MainWindow window)
    {
        this.model = model;
        this.window = window;
        Focusable = false;
    }

    public void Update(ModelChange change)
    {
        // Progress during a scan changes nothing here; only the start and end of one do.
        bool scanningChanged = model.IsScanning != wasScanning;
        wasScanning = model.IsScanning;
        if ((change & (ModelChange.Tree | ModelChange.Suggestions | ModelChange.Selection | ModelChange.Sidebar)) == 0 && !scanningChanged) return;
        if (Content is ScrollViewer old) scrollOffset = old.VerticalOffset;

        if (model.Root is null)
        {
            Content = Placeholder(model.IsScanning ? L.T("Suggestions appear when the scan finishes.") : L.T("Scan your disk to see suggestions."));
            return;
        }
        if (model.Suggestions.Count == 0)
        {
            Content = Placeholder(L.T("Nothing worth cleaning right now."));
            return;
        }

        var stack = new StackPanel { Margin = new Thickness(14, 12, 14, 16) };
        stack.Children.Add(Ui.Text(L.T("Suggestions"), 13, Theme.SecondaryText, FontWeights.SemiBold));
        stack.Children.Add(Summary());
        foreach (var safety in SafetyInfo.All) Section(stack, safety);
        HiddenFooter(stack);

        var scroll = new ScrollViewer
        {
            Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
        };
        Content = scroll;
        var offset = scrollOffset;
        scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(offset);
    }

    static UIElement Placeholder(string text)
    {
        var t = Ui.Text(text, 13, Theme.SecondaryText, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        var p = Ui.Column(10, Ui.Icon(Ui.GLightbulb, Theme.SecondaryText, 28), t);
        p.HorizontalAlignment = HorizontalAlignment.Center;
        p.VerticalAlignment = VerticalAlignment.Center;
        p.Margin = new Thickness(20);
        return p;
    }

    // MARK: - Summary

    UIElement Summary()
    {
        var visible = model.VisibleSuggestions.ToList();
        long safe = Suggestion.CombinedSize(visible.Where(s => s.Safety == Safety.Safe));
        // Everything the Safe suggestions shown would remove.
        var items = visible.Where(s => s.Safety == Safety.Safe && s.IsSelectable).SelectMany(s => s.Items).ToList();
        bool all = model.AreAllSelected(items);
        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 4) };
        panel.Children.Add(Ui.Number(Bytes.Format(safe), 28, Theme.Text, FontWeights.Bold));
        panel.Children.Add(Ui.Text(L.T("can be freed safely"), 13, Theme.SecondaryText));
        if (items.Count > 0)
        {
            var b = Ui.AccentButton(all ? L.T("Deselect all safe") : L.T("Select all safe"), () => model.ToggleSelection(items), dimmed: all, large: true);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(b);
        }
        if (model.SelectionSize > 0)
        {
            var selected = Ui.Row(6, Ui.Icon(Ui.GCompleted, Theme.Text, 13), Ui.Text(L.T("%@ selected", Bytes.Format(model.SelectionSize)), 12.5));
            selected.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(selected);
        }
        return panel;
    }

    // MARK: - Sections

    void Section(StackPanel stack, Safety safety)
    {
        var cards = model.VisibleSuggestions.Where(s => s.Safety == safety).ToList();
        if (cards.Count == 0) return;
        bool folded = safety == Safety.Managed && !Settings.ShowsManagedSuggestions;

        string title = safety switch
        {
            Safety.Safe => L.T("Safe to remove"),
            Safety.Review => L.T("Check first"),
            _ => L.T("Handled by other tools"),
        };
        string meaning = safety switch
        {
            Safety.Safe => L.T("Apps and tools recreate these when needed."),
            Safety.Review => L.T("Your own files and app data. Look before removing."),
            _ => L.T("Warren shows how to clean these up instead of removing them."),
        };

        var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = Theme.SafetyBrush(safety), VerticalAlignment = VerticalAlignment.Center };
        var heading = Ui.Text(title.ToUpper(L.Culture), 11.5, Theme.Text, FontWeights.SemiBold);
        heading.Margin = new Thickness(6, 0, 0, 0);
        var total = Ui.Number(Bytes.Format(Suggestion.CombinedSize(cards)), 11.5, Theme.SecondaryText);
        total.Margin = new Thickness(6, 0, 0, 0);
        var head = new DockPanel { Margin = new Thickness(0, 16, 0, 0), Background = Brushes.Transparent };
        var left = Ui.Row(0, dot, heading, total);
        DockPanel.SetDock(left, Dock.Left);
        head.Children.Add(left);
        if (safety == Safety.Managed)
        {
            var chevron = Ui.Icon(Ui.GChevronRight, Theme.SecondaryText, 10);
            chevron.RenderTransformOrigin = new Point(0.5, 0.5);
            chevron.RenderTransform = new RotateTransform(folded ? 0 : 90);
            var toggle = Ui.Link(chevron, () => Settings.ShowsManagedSuggestions = !Settings.ShowsManagedSuggestions,
                                 folded ? L.T("Show these suggestions") : L.T("Fold these suggestions away"));
            toggle.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(toggle);
            head.Cursor = Cursors.Hand;
            head.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is not Button) Settings.ShowsManagedSuggestions = !Settings.ShowsManagedSuggestions; };
        }
        stack.Children.Add(head);
        if (!folded)
        {
            var m = Ui.Text(meaning, 11.5, Theme.SecondaryText, wrap: true);
            m.Margin = new Thickness(0, 2, 0, 0);
            stack.Children.Add(m);
            foreach (var s in cards)
            {
                var card = Card(s);
                card.Margin = new Thickness(0, 8, 0, 0);
                stack.Children.Add(card);
            }
        }
    }

    void HiddenFooter(StackPanel stack)
    {
        var hidden = model.HiddenSuggestions.ToList();
        if (hidden.Count == 0) return;
        var list = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var s in hidden)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var restore = Ui.Button(L.T("Restore"), () => model.RestoreSuggestion(s.Id), small: true);
            restore.Margin = new Thickness(8, 0, 0, 0);
            var size = Ui.Number(Bytes.Format(s.Size), 12.5, Theme.SecondaryText);
            size.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(restore, Dock.Right);
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(restore);
            row.Children.Add(size);
            row.Children.Add(Ui.Text(s.Title, 12.5, Theme.SecondaryText, trimming: true));
            list.Children.Add(row);
        }
        var label = L.T("Hidden suggestions (%lld)", hidden.Count);
        var d = Ui.Disclosure(label, label, list, showsHidden, Theme.SecondaryText, open => showsHidden = open);
        d.Margin = new Thickness(0, 16, 0, 0);
        stack.Children.Add(d);
    }

    // MARK: - Cards

    Border Card(Suggestion s)
    {
        bool shown = model.SidebarSelection == SidebarItem.ForSuggestion(s.Id);
        var body = new StackPanel();

        var title = new DockPanel();
        var size = Ui.Number(Bytes.Format(s.Size), 13, Theme.Text, FontWeights.SemiBold);
        size.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(size, Dock.Right);
        title.Children.Add(size);
        var icon = Ui.Icon(Ui.Glyph(s.Symbol), s.Group is { } g ? Theme.GroupBrush(g) : Theme.SafetyBrush(s.Safety), 14);
        icon.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(icon, Dock.Left);
        title.Children.Add(icon);
        title.Children.Add(Ui.Text(s.Title, 13.5, Theme.Text, FontWeights.SemiBold, wrap: true));
        body.Children.Add(title);

        var detail = Ui.Text(s.Detail, 12.5, Theme.SecondaryText, wrap: true);
        detail.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(detail);

        if (s.HowTo is { } howTo)
        {
            var instructions = new InstructionsView(howTo, window, model.CurrentFreeSpace, before => model.Rescan(s, before));
            instructions.Margin = new Thickness(0, 8, 0, 0);
            body.Children.Add(instructions);
        }

        // The biggest items, one line each, behind a "What's inside" disclosure.
        var items = s.Items.OrderByDescending(n => n.Size).ToList();
        if (items.Count > 0)
        {
            var peek = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (var node in items.Take(PeekCount)) peek.Children.Add(PeekRow(node));
            if (items.Count > PeekCount)
                peek.Children.Add(Ui.Link(Ui.Text(L.T("and %lld more…", items.Count - PeekCount), 11.5, Theme.SecondaryText),
                                          () => Show(s), L.T("Show them all in the list")));
            var d = Ui.Disclosure(L.T("What's inside"), L.T("What's inside"), peek, openContents.Contains(s.Id), Theme.Accent,
                                  open => { if (open) openContents.Add(s.Id); else openContents.Remove(s.Id); });
            d.Margin = new Thickness(0, 8, 0, 0);
            body.Children.Add(d);
        }

        var actions = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        actions.Children.Add(Ui.Text(L.T("%lld items", s.Items.Count), 11.5, Theme.SecondaryText));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var more = Ui.IconButton(Ui.GMore, () => { }, L.T("More options"), 13);
        more.Width = 28; more.Height = 26;
        more.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = more };
            menu.Items.Add(Ui.MenuItem(L.T("Hide This Suggestion"), () => model.HideSuggestion(s.Id)));
            menu.IsOpen = true;
        };
        buttons.Children.Add(more);
        if (!s.IsSelectable)
        {
            var rescan = Ui.Button(L.T("Rescan"), () => model.Rescan(s), small: true);
            rescan.IsEnabled = !model.IsScanning && !model.IsRescanning(s);
            rescan.Margin = new Thickness(6, 0, 0, 0);
            buttons.Children.Add(rescan);
        }
        var showButton = Ui.Button(L.T("Show"), () => Show(s), L.T("Show these items in the map and list"), small: true);
        showButton.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(showButton);
        if (s.IsSelectable)
        {
            bool all = model.AreAllSelected(s.Items);
            var select = Ui.AccentButton(all ? L.T("Deselect") : L.T("Select"), () => model.ToggleSelection(s.Items),
                                         all ? L.T("Remove these from the selection") : L.T("Add these to the selection"), dimmed: all);
            select.Margin = new Thickness(6, 0, 0, 0);
            buttons.Children.Add(select);
        }
        DockPanel.SetDock(buttons, Dock.Right);
        actions.Children.Add(buttons);
        body.Children.Add(actions);

        var card = Ui.Card(body);
        // The card being shown in the map and list gets an accent outline.
        if (shown) { card.BorderBrush = Theme.Accent; card.BorderThickness = new Thickness(2); card.Padding = new Thickness(11); }
        card.Cursor = Cursors.Hand;
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
            Show(s);
        };
        card.ContextMenu = new ContextMenu();
        card.ContextMenu.Items.Add(Ui.MenuItem(L.T("Show in Map and List"), () => Show(s)));
        card.ContextMenu.Items.Add(Ui.MenuItem(L.T("Hide This Suggestion"), () => model.HideSuggestion(s.Id)));
        return card;
    }

    static bool IsInsideButton(DependencyObject? d)
    {
        for (; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is System.Windows.Controls.Primitives.ButtonBase or TextBox) return true;
        return false;
    }

    /// <summary>One item inside a suggestion: its name and size, with where it is in the tooltip.</summary>
    UIElement PeekRow(ScanNode node)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), ToolTip = node.Path, Background = Brushes.Transparent };
        var icon = Ui.Icon(node.IsDirectory ? Ui.GFolder : Ui.GDocument, Theme.SecondaryText, 11);
        icon.Width = 16;
        DockPanel.SetDock(icon, Dock.Left);
        var size = Ui.Number(Bytes.Format(node.Size), 11.5, Theme.SecondaryText);
        size.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(size, Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(size);
        var name = Ui.Text(node.Name, 11.5, Theme.Text, trimming: true);
        name.Margin = new Thickness(4, 0, 0, 0);
        row.Children.Add(name);
        row.ContextMenu = new ContextMenu();
        row.ContextMenu.Items.Add(Ui.MenuItem(L.T("Show in File Explorer"), () => model.Reveal(node)));
        row.ContextMenu.Items.Add(Ui.MenuItem(L.T("Show in List"), () => model.ShowInList(node)));
        return row;
    }

    void Show(Suggestion s)
    {
        if (model.IsSearching) model.SearchQuery = "";
        model.SidebarSelection = SidebarItem.ForSuggestion(s.Id);
    }
}

/// <summary>How to clean up something Warren leaves to its own tools, with the command to copy or run.</summary>
public sealed class InstructionsView : StackPanel
{
    /// <param name="freeSpace">Read just before the command starts.</param>
    /// <param name="finished">Called when the command ends, with the free space from before it.</param>
    public InstructionsView(Suggestion.Instructions howTo, Window owner, Func<long?> freeSpace, Action<long?> finished)
    {
        if (howTo.Command is { } command)
        {
            var code = new TextBox
            {
                Text = command, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                FontFamily = Ui.MonoFont, FontSize = 12.5, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap,
                Padding = new Thickness(0), FlowDirection = FlowDirection.LeftToRight, MinHeight = 0,
            };
            var copyLabel = Ui.Text(L.T("Copy"), 12);
            var copy = new Button { Content = Ui.Row(5, Ui.Icon(Ui.GCopy, Theme.Text, 11), copyLabel), Padding = new Thickness(8, 2, 8, 3), ToolTip = L.T("Copy the command") };
            copy.Click += async (_, _) =>
            {
                WindowsPlatform.CopyText(command);
                copyLabel.Text = L.T("Copied");
                await Task.Delay(1500);
                copyLabel.Text = L.T("Copy");
            };
            var run = Ui.AccentButton(Ui.Row(5, Ui.Icon(Ui.GTerminal, Theme.OnAccent, 11),
                                             Ui.Text(howTo.CommandNeedsAdministrator ? L.T("Run as Administrator") : L.T("Run in PowerShell"), 12, Theme.OnAccent, FontWeights.Medium)),
                () => Run(owner, command, howTo.CommandNeedsAdministrator, freeSpace, finished), L.T("Open PowerShell and run this command"));
            run.Margin = new Thickness(6, 0, 0, 0);
            var buttons = Ui.Row(0, copy, run);
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Margin = new Thickness(0, 8, 0, 0);
            Children.Add(new Border
            {
                Background = Theme.CodeBackground, CornerRadius = new CornerRadius(6), Padding = new Thickness(8),
                Child = Ui.Column(0, code, buttons),
            });
        }
        if (!string.IsNullOrEmpty(howTo.Text))
        {
            var t = Ui.Text(howTo.Text, 11.5, Theme.SecondaryText, wrap: true);
            t.Margin = new Thickness(0, howTo.Command is null ? 0 : 6, 0, 0);
            Children.Add(t);
        }
    }

    static async void Run(Window owner, string command, bool asAdministrator, Func<long?> freeSpace, Action<long?> finished)
    {
        int answer = Dialogs.Ask(owner, L.T("Run this command in PowerShell?"),
            L.T("%@\n\nPowerShell opens and runs it. It removes data, and you'll see its output and answer any question it asks.", command),
            new Dialogs.Choice(L.T("Cancel"), IsCancel: true),
            new Dialogs.Choice(asAdministrator ? L.T("Run as Administrator") : L.T("Run in PowerShell"), IsDefault: true));
        if (answer != 1) return;
        try
        {
            var before = freeSpace();
            await WindowsPlatform.RunInPowerShell(command, asAdministrator);
            finished(before);
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { /* the person said no to Windows' prompt */ }
        catch (Exception e) { Dialogs.Tell(owner, L.T("Couldn't open PowerShell"), e.Message); }
    }
}
