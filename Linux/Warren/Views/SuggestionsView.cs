using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Warren.App;

/// <summary>The right-side panel: cleanup ideas built from the last scan, grouped by how safe they are.</summary>
public sealed class SuggestionsView(AppModel model, MainWindow window) : ContentControl, IModelView
{
    protected override Type StyleKeyOverride => typeof(ContentControl);
    const int PeekCount = 5;

    readonly HashSet<string> openContents = new();
    bool showsHidden;
    bool wasScanning;

    public void Update(ModelChange change)
    {
        // Progress during a scan changes nothing here; only the start and end of one do.
        bool scanningChanged = model.IsScanning != wasScanning;
        wasScanning = model.IsScanning;
        if ((change & (ModelChange.Tree | ModelChange.Suggestions | ModelChange.Selection | ModelChange.Sidebar)) == 0 && !scanningChanged) return;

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

        var stack = Ui.Column(0, Ui.Text(L.T("Suggestions"), 13, Skin.SecondaryText, FontWeight.SemiBold), Summary()).Margin(14, 12, 14, 16);
        foreach (var safety in SafetyInfo.All) Section(stack, safety);
        HiddenFooter(stack);

        // The same scroll view every time, so the panel stays where it was.
        if (Content is ScrollViewer scroll) scroll.Content = stack;
        else Content = new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    static StackPanel Placeholder(string text)
    {
        var t = Ui.Text(text, 13, Skin.SecondaryText, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        var p = Ui.Column(10, Ui.Icon(Icons.Bulb, Skin.SecondaryText, 34), t);
        p.VerticalAlignment = VerticalAlignment.Center;
        p.Margin = new Thickness(20);
        return p;
    }

    // MARK: - Summary

    StackPanel Summary()
    {
        var visible = model.VisibleSuggestions.Where(s => s.Safety == Safety.Safe).ToList();
        // Everything the Safe suggestions shown would remove.
        var items = visible.Where(s => s.IsSelectable).SelectMany(s => s.Items).ToList();
        bool all = model.AreAllSelected(items);
        var panel = Ui.Column(0, Ui.Number(Bytes.Format(Suggestion.CombinedSize(visible)), 28, Skin.Text, FontWeight.Bold),
                              Ui.Text(L.T("can be freed safely"), 13, Skin.SecondaryText)).Margin(0, 10, 0, 4);
        if (items.Count > 0)
        {
            var b = Ui.AccentButton(all ? L.T("Deselect all safe") : L.T("Select all safe"), () => model.ToggleSelection(items), dimmed: all, large: true).Margin(0, 10);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            panel.Children.Add(b);
        }
        if (model.SelectionSize > 0)
            panel.Children.Add(Ui.Row(6, Ui.Icon(Icons.Completed, Skin.Text), Ui.Text(L.T("%@ selected", Bytes.Format(model.SelectionSize)), 12.5)).Margin(0, 10));
        return panel;
    }

    // MARK: - Sections

    void Section(StackPanel stack, Safety safety)
    {
        var cards = model.VisibleSuggestions.Where(s => s.Safety == safety).ToList();
        if (cards.Count == 0) return;
        bool folded = safety == Safety.Managed && !Settings.ShowsManagedSuggestions;
        var (title, meaning) = safety switch
        {
            Safety.Safe => (L.T("Safe to remove"), L.T("Apps and tools recreate these when needed.")),
            Safety.Review => (L.T("Check first"), L.T("Your own files and app data. Look before removing.")),
            _ => (L.T("Handled by other tools"), L.T("Warren shows how to clean these up instead of removing them.")),
        };

        var dot = new Ellipse { Width = 7, Height = 7, Fill = Skin.SafetyBrush(safety), VerticalAlignment = VerticalAlignment.Center };
        Control head = Ui.Row(6, dot, Ui.Text(title.ToUpper(L.Culture), 11.5, Skin.Text, FontWeight.SemiBold),
                              Ui.Number(Bytes.Format(Suggestion.CombinedSize(cards)), 11.5, Skin.SecondaryText));
        if (safety == Safety.Managed)
        {
            ((StackPanel)head).Children.Add(Ui.Icon(folded ? Icons.ChevronRight : Icons.ChevronDown, Skin.SecondaryText, 12));
            head = Ui.Link(head, () => Settings.ShowsManagedSuggestions = !Settings.ShowsManagedSuggestions,
                           folded ? L.T("Show these suggestions") : L.T("Fold these suggestions away"));
            ((Button)head).Padding = default;
        }
        stack.Children.Add(head.Margin(0, 16));
        if (folded) return;
        stack.Children.Add(Ui.Text(meaning, 11.5, Skin.SecondaryText, wrap: true).Margin(0, 2));
        foreach (var s in cards) stack.Children.Add(Card(s).Margin(0, 8));
    }

    void HiddenFooter(StackPanel stack)
    {
        var hidden = model.HiddenSuggestions.ToList();
        if (hidden.Count == 0) return;
        var list = new StackPanel().Margin(0, 6);
        foreach (var s in hidden)
            list.Children.Add(Ui.Dock(
                Ui.Button(L.T("Restore"), () => model.RestoreSuggestion(s.Id), small: true).Margin(8).Docked(Dock.Right),
                Ui.Number(Bytes.Format(s.Size), 12.5, Skin.SecondaryText).Margin(8).Docked(Dock.Right),
                Ui.Text(s.Title, 12.5, Skin.SecondaryText, trimming: true).Tip(s.Title)).Margin(0, 3, 0, 3));
        var label = L.T("Hidden suggestions (%lld)", hidden.Count);
        stack.Children.Add(Ui.Disclosure(label, label, list, showsHidden, Skin.SecondaryText, open => showsHidden = open).Margin(0, 16));
    }

    // MARK: - Cards

    Border Card(Suggestion s)
    {
        var icon = Ui.Icon(Icons.Named(s.Symbol), s.Group is { } g ? Skin.GroupBrush(g) : Skin.SafetyBrush(s.Safety), 18);
        var body = Ui.Column(0,
            Ui.Dock(Ui.Number(Bytes.Format(s.Size), 13, Skin.Text, FontWeight.SemiBold).Margin(8).Docked(Dock.Right),
                    icon.Margin(0, 0, 8).Docked(Dock.Left),
                    Ui.Text(s.Title, 13.5, Skin.Text, FontWeight.SemiBold, wrap: true)),
            Ui.Text(s.Detail, 12.5, Skin.SecondaryText, wrap: true).Margin(0, 6));
        if (s.HowTo is { } howTo) body.Children.Add(Instructions(s, howTo).Margin(0, 8));

        // The biggest items, one line each, behind a "What's inside" disclosure.
        var items = s.Items.OrderByDescending(n => n.Size).ToList();
        var peek = new StackPanel().Margin(0, 4);
        foreach (var node in items.Take(PeekCount)) peek.Children.Add(PeekRow(node));
        if (items.Count > PeekCount)
            peek.Children.Add(Ui.Link(Ui.Text(L.T("and %lld more…", items.Count - PeekCount), 11.5, Skin.SecondaryText),
                                      () => Show(s), L.T("Show them all in the list")));
        body.Children.Add(Ui.Disclosure(L.T("What's inside"), L.T("What's inside"), peek, openContents.Contains(s.Id), Skin.Accent,
                                        open => { if (open) openContents.Add(s.Id); else openContents.Remove(s.Id); }).Margin(0, 8));

        var buttons = Ui.Row(6).Docked(Dock.Right);
        FlatButton more = null!;
        more = Ui.IconButton(Icons.More, () => new ContextMenu
        {
            Items = { Ui.MenuItem(L.T("Hide This Suggestion"), () => model.HideSuggestion(s.Id)) },
        }.Open(more), L.T("More options"), 16);
        more.Width = 28;
        more.Height = 26;
        buttons.Children.Add(more);
        if (!s.IsSelectable)
        {
            var rescan = Ui.Button(L.T("Rescan"), () => model.Rescan(s), small: true);
            rescan.IsEnabled = !model.IsScanning && !model.IsRescanning(s);
            buttons.Children.Add(rescan);
        }
        buttons.Children.Add(Ui.Button(L.T("Show"), () => Show(s), L.T("Show these items in the map and list"), small: true));
        if (s.IsSelectable)
        {
            bool all = model.AreAllSelected(s.Items);
            buttons.Children.Add(Ui.AccentButton(all ? L.T("Deselect") : L.T("Select"), () => model.ToggleSelection(s.Items),
                                                 all ? L.T("Remove these from the selection") : L.T("Add these to the selection"), dimmed: all));
        }
        var count = Ui.Text(L.T("%lld items", s.Items.Count), 11.5, Skin.SecondaryText, trimming: true);
        body.Children.Add(Ui.Dock(buttons, count).Margin(0, 10));

        var card = Ui.Card(body);
        // The card being shown in the map and list gets an accent outline.
        if (model.SidebarSelection == SidebarItem.ForSuggestion(s.Id))
        {
            card.BorderBrush = Skin.Accent;
            card.BorderThickness = new Thickness(2);
            card.Padding = new Thickness(11);
        }
        card.Cursor = Ui.Hand;
        card.Tapped += (_, e) =>
        {
            if ((e.Source as Visual)?.GetSelfAndVisualAncestors().TakeWhile(v => v != card).Any(v => v is Button or SelectableTextBlock) == true) return;
            Show(s);
        };
        card.ContextMenu = new ContextMenu
        {
            Items =
            {
                Ui.MenuItem(L.T("Show in Map and List"), () => Show(s)),
                Ui.MenuItem(L.T("Hide This Suggestion"), () => model.HideSuggestion(s.Id)),
            },
        };
        return card;
    }

    /// <summary>One item inside a suggestion: its name and size, with where it is in the tooltip.</summary>
    DockPanel PeekRow(ScanNode node)
    {
        var row = Ui.Dock(Ui.Icon(node.IsDirectory ? Icons.Folder : Icons.Document, Skin.SecondaryText, 14).Docked(Dock.Left),
            Ui.Number(Bytes.Format(node.Size), 11.5, Skin.SecondaryText).Margin(6).Docked(Dock.Right),
            Ui.Text(node.Name, 11.5, Skin.Text, trimming: true).Margin(6)).Margin(0, 2, 0, 2).Tip(node.Path);
        row.Background = Brushes.Transparent;
        row.ContextMenu = new ContextMenu
        {
            Items =
            {
                Ui.MenuItem(L.T("Show in File Manager"), () => model.Reveal(node)),
                Ui.MenuItem(L.T("Show in List"), () => model.ShowInList(node)),
            },
        };
        return row;
    }

    void Show(Suggestion s)
    {
        if (model.IsSearching) model.SearchQuery = "";
        model.SidebarSelection = SidebarItem.ForSuggestion(s.Id);
    }

    // MARK: - Instructions

    /// <summary>How to clean up something Warren leaves to its own tools, with the command to copy or run.</summary>
    StackPanel Instructions(Suggestion s, Suggestion.Instructions howTo)
    {
        var panel = Ui.Column(6);
        if (howTo.Command is { } command)
        {
            var code = new SelectableTextBlock
            {
                Text = command, FontFamily = Ui.MonoFont, FontSize = 12.5, Foreground = Skin.Text,
                TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.LeftToRight,
            };
            var copied = Ui.Text(L.T("Copy"), 12);
            var copy = Ui.Button(Ui.Row(5, Ui.Icon(Icons.Copy, Skin.Text, 14), copied), () =>
            {
                LinuxPlatform.CopyText(code, command);
                copied.Text = L.T("Copied");
                DispatcherTimer.RunOnce(() => copied.Text = L.T("Copy"), TimeSpan.FromSeconds(1.5));
            }, L.T("Copy the command"), small: true);
            var run = Ui.AccentButton(Ui.Row(5, Ui.Icon(Icons.Terminal, Skin.OnAccent, 14), Ui.Text(L.T("Run in Terminal"), 12, Skin.OnAccent, FontWeight.Medium)),
                () => _ = Dialogs.RunCommand(window, command,
                    L.T("%@\n\nTerminal opens and runs it. It removes data, and you'll see its output and answer any question it asks.", command),
                    model.CurrentFreeSpace, before => model.Rescan(s, before)),
                L.T("Open Terminal and run this command"));
            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { copy.Margin(0, 8, 6), run.Margin(0, 8) } };
            panel.Children.Add(new Border
            {
                Background = Skin.CodeBackground, CornerRadius = new CornerRadius(6), Padding = new Thickness(8), Child = Ui.Column(0, code, buttons),
            });
        }
        if (howTo.Text.Length > 0) panel.Children.Add(Ui.Text(howTo.Text, 11.5, Skin.SecondaryText, wrap: true));
        return panel;
    }
}
