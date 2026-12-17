using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Warren.App;

/// <summary>The folders the scan couldn't read, grouped by why, with what (if anything) to do about each.</summary>
public sealed class BlockedFoldersView : ScrollViewer, IModelView
{
    readonly AppModel model;

    public BlockedFoldersView(AppModel model)
    {
        this.model = model;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
    }

    public void Update(ModelChange change)
    {
        if ((change & (ModelChange.Tree | ModelChange.Sidebar)) == 0) return;
        var stack = new StackPanel { Margin = new Thickness(16) };
        if (model.UnaccountedBytes > 0) stack.Children.Add(NotVisibleCard());
        if (model.Unreadable.Count > 0)
        {
            var title = Ui.Text(L.T("%lld folders couldn't be read", model.Unreadable.Count), 20, Theme.Text, FontWeights.SemiBold);
            title.Margin = new Thickness(0, 16, 0, 4);
            stack.Children.Add(title);
            stack.Children.Add(Ui.Text(L.T("Windows didn't let Warren look inside them, so their size isn't in any total."), 13, Theme.SecondaryText, wrap: true));
            if (model.Unreadable.Count >= Scanner.MaxUnreadableListed)
                stack.Children.Add(Ui.Text(L.T("Only the first %lld are listed.", Scanner.MaxUnreadableListed), 11.5, Theme.SecondaryText));
            foreach (var section in model.BlockedSections)
            {
                var card = SectionCard(section);
                card.Margin = new Thickness(0, 16, 0, 0);
                stack.Children.Add(card);
            }
        }
        Content = stack;
    }

    /// <summary>Why Windows reports more used space than the scan found.</summary>
    Border NotVisibleCard()
    {
        var body = new StackPanel();
        var head = new DockPanel();
        var size = Ui.Number(Bytes.Format(model.UnaccountedBytes), 16, Theme.Text, FontWeights.SemiBold);
        DockPanel.SetDock(size, Dock.Right);
        head.Children.Add(size);
        head.Children.Add(Ui.Row(8, Ui.Icon(Ui.GEye, Theme.SecondaryText, 14), Ui.Text(L.T("Not visible to scan"), 14, Theme.Text, FontWeights.SemiBold)));
        body.Children.Add(head);
        if (model.Volume is { } volume && model.Root is { } root)
        {
            var t = Ui.Text(L.T("Windows reports %@ in use; the scan found %@. The difference is space Warren can't see as files:",
                                Bytes.Format(volume.Used), Bytes.Format(root.Size)), 12.5, Theme.SecondaryText, wrap: true);
            t.Margin = new Thickness(0, 8, 0, 4);
            body.Children.Add(t);
        }
        body.Children.Add(Bullet(L.T("Restore points and shadow copies, kept in System Volume Information.")));
        body.Children.Add(Bullet(L.T("The file system's own records, such as NTFS's master file table.")));
        if (model.Unreadable.Count > 0) body.Children.Add(Bullet(L.T("The folders Windows didn't let Warren read, listed below.")));
        var note = Ui.Text(L.T("None of it can be cleaned from Warren. To limit restore points, open System Protection in Windows' settings."), 11.5, Theme.SecondaryText, wrap: true);
        note.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(note);
        return Ui.Card(body);
    }

    static UIElement Bullet(string text)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        var dot = Ui.Text("•", 12.5, Theme.SecondaryText);
        dot.VerticalAlignment = VerticalAlignment.Top;
        dot.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        row.Children.Add(Ui.Text(text, 12.5, Theme.Text, wrap: true));
        return row;
    }

    Border SectionCard(BlockedSection section)
    {
        var body = new StackPanel();
        var head = new DockPanel();
        var count = Ui.Number(L.T("%lld folders", section.Paths.Count), 12.5, Theme.SecondaryText);
        DockPanel.SetDock(count, Dock.Right);
        head.Children.Add(count);
        head.Children.Add(Ui.Row(8, Ui.Icon(Glyph(section.Reason), Color(section.Reason), 14),
                                 Ui.Text(section.Reason.Title(), 14, Theme.Text, FontWeights.SemiBold)));
        body.Children.Add(head);
        var explanation = Ui.Text(section.Reason.Explanation(), 12.5, Theme.SecondaryText, wrap: true);
        explanation.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(explanation);
        if (section.Reason == BlockedReason.NeedsAdministrator)
        {
            var restart = Ui.AccentButton(L.T("Restart as Administrator"), () =>
            {
                if (Application.Current.MainWindow is MainWindow w) w.RestartAsAdministrator();
            });
            restart.HorizontalAlignment = HorizontalAlignment.Left;
            restart.Margin = new Thickness(0, 10, 0, 0);
            body.Children.Add(restart);
        }
        // Short lists start open; long system lists stay folded until asked for. Rows are made only when shown.
        var paths = new ItemsControl { Margin = new Thickness(0, 4, 0, 0) };
        VirtualizingPanel.SetIsVirtualizing(paths, true);
        bool filled = false;
        void Fill()
        {
            if (filled) return;
            filled = true;
            foreach (var p in section.Paths) paths.Items.Add(PathRow(p));
        }
        bool expanded = section.Paths.Count <= 20;
        if (expanded) Fill();
        var disclosure = Ui.Disclosure(L.T("Show folders"), L.T("Hide folders"), paths, expanded, Theme.Text, open => { if (open) Fill(); });
        disclosure.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(disclosure);
        return Ui.Card(body);
    }

    UIElement PathRow(string path)
    {
        var t = new TextBox
        {
            Text = path, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            FontFamily = Ui.MonoFont, FontSize = 12, Foreground = Theme.SecondaryText, Padding = new Thickness(0, 1, 0, 1),
            FlowDirection = FlowDirection.LeftToRight, ToolTip = path, MinHeight = 0,
        };
        t.ContextMenu = new ContextMenu();
        t.ContextMenu.Items.Add(Ui.MenuItem(L.T("Show in File Explorer"), () => new WindowsPlatform().Reveal(path)));
        t.ContextMenu.Items.Add(Ui.MenuItem(L.T("Copy Path"), () => WindowsPlatform.CopyText(path)));
        return t;
    }

    static string Glyph(BlockedReason r) => r switch
    {
        BlockedReason.NeedsAdministrator => Ui.GShield,
        BlockedReason.ProtectedInHome => Ui.GLock,
        BlockedReason.OtherAccounts => Ui.GPeople,
        _ => Ui.GSystem,
    };

    static Brush Color(BlockedReason r) => r switch
    {
        BlockedReason.NeedsAdministrator => Theme.Yellow,
        BlockedReason.ProtectedInHome => Theme.NeutralIcon,
        BlockedReason.OtherAccounts => Theme.Blue,
        _ => Theme.Purple,
    };
}

/// <summary>The bar at the bottom: what's selected and Move to Recycle Bin, or how the last move went.</summary>
public sealed class SelectionTray : Border, IModelView
{
    readonly AppModel model;
    readonly Window owner;

    public SelectionTray(AppModel model, Window owner)
    {
        this.model = model;
        this.owner = owner;
        Background = Theme.Panel;
        BorderBrush = Theme.Separator;
        BorderThickness = new Thickness(0, 1, 0, 0);
    }

    public void Update(ModelChange change)
    {
        if ((change & (ModelChange.Selection | ModelChange.Status | ModelChange.Tree)) == 0) return;
        var items = model.EffectiveSelection;
        bool shown = items.Count > 0 || model.StatusMessage is not null;
        Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown) { Child = null; return; }

        var row = new DockPanel { Margin = new Thickness(16, 10, 16, 10) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);

        if (items.Count == 0 && model.StatusMessage is { } message)
        {
            if (model.LockedItems.Count > 0)
            {
                var admin = Ui.Button(model.IsMovingAsAdministrator ? L.T("Waiting for Windows…") : L.T("Move as Administrator…"),
                                      model.MoveLockedItemsAsAdministrator,
                                      L.T("Windows asks for an administrator's permission, then moves them to the Recycle Bin"));
                admin.IsEnabled = !model.IsMovingAsAdministrator;
                admin.Margin = new Thickness(8, 0, 0, 0);
                buttons.Children.Add(admin);
            }
            var dismiss = Ui.Button(L.T("Dismiss"), () => model.StatusMessage = null);
            dismiss.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(dismiss);
            var icon = Ui.Icon(Ui.GCompleted, Theme.SecondaryText, 14);
            icon.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            row.Children.Add(Ui.Text(message, 12.5, Theme.SecondaryText, wrap: true));
        }
        else
        {
            var clear = Ui.Button(L.T("Clear"), model.ClearSelection);
            clear.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(clear);
            var move = Ui.AccentButton(Ui.Text(L.T("Move to Recycle Bin…"), 13, Brushes.White, FontWeights.SemiBold), () =>
            {
                // Say so before asking, if something selected is already gone.
                if (model.SelectionStillExists()) Confirm(model.EffectiveSelection);
            });
            move.Background = Theme.Danger;
            move.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(move);
            var summary = Ui.Row(10, Ui.Text(L.T("%lld selected", items.Count), 14, Theme.Text, FontWeights.SemiBold),
                                 Ui.Number(Bytes.Format(model.SelectionSize), 13, Theme.SecondaryText));
            row.Children.Add(summary);
        }
        Child = row;
    }

    void Confirm(List<ScanNode> items)
    {
        long size = items.Sum(n => n.Size);
        var review = items.Count(n => n.Safety == Safety.Review);
        var lines = items.Take(8).Select(n => $"• {n.Name} — {Bytes.Format(n.Size)} ({n.Safety.Title()})").ToList();
        if (items.Count > 8) lines.Add(L.T("…and %lld more", items.Count - 8));
        if (review > 0)
        {
            lines.Add("");
            lines.Add(L.T("%lld items are marked Review and may be your own data.", review));
        }
        lines.Add(L.T("You can restore anything from the Recycle Bin until you empty it."));
        int answer = Dialogs.Ask(owner, L.T("Move %lld items (%@) to the Recycle Bin?", items.Count, Bytes.Format(size)),
            string.Join("\n", lines),
            new Dialogs.Choice(L.T("Cancel"), IsCancel: true),
            new Dialogs.Choice(L.T("Move to Recycle Bin"), IsDefault: true, IsDestructive: true));
        if (answer == 1) model.MoveSelectionToRecycleBin();
    }
}
