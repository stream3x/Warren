using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Warren.App;

/// <summary>The folders the scan couldn't read, grouped by why, with what (if anything) to do about each.</summary>
public sealed class BlockedFoldersView : ScrollViewer, IModelView
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);
    readonly AppModel model;
    readonly MainWindow window;

    public BlockedFoldersView(AppModel model, MainWindow window)
    {
        this.model = model;
        this.window = window;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
    }

    public void Update(ModelChange change)
    {
        if ((change & (ModelChange.Tree | ModelChange.Sidebar)) == 0) return;
        var stack = new StackPanel { Margin = new Thickness(16) };
        if (model.UnaccountedBytes > 0) stack.Children.Add(NotVisibleCard());
        if (model.Unreadable.Count > 0)
        {
            stack.Children.Add(Ui.Text(L.T("%lld folders couldn't be read", model.Unreadable.Count), 20, Skin.Text, FontWeight.SemiBold, wrap: true).Margin(0, 16, 0, 4));
            stack.Children.Add(Ui.Text(L.T("The system didn't let Warren look inside them, so their size isn't in any total."), 13, Skin.SecondaryText, wrap: true));
            if (model.Unreadable.Count >= Scanner.MaxUnreadableListed)
                stack.Children.Add(Ui.Text(L.T("Only the first %lld are listed.", Scanner.MaxUnreadableListed), 11.5, Skin.SecondaryText));
            foreach (var section in model.BlockedSections) stack.Children.Add(SectionCard(section).Margin(0, 16));
        }
        Content = stack;
    }

    /// <summary>Why the system reports more used space than the scan found.</summary>
    Border NotVisibleCard()
    {
        var body = Ui.Column(0, Ui.Dock(
            Ui.Number(Bytes.Format(model.UnaccountedBytes), 16, Skin.Text, FontWeight.SemiBold).Docked(Dock.Right),
            Ui.Row(8, Ui.Icon(Icons.Eye, Skin.SecondaryText, 18), Ui.Text(L.T("Not visible to scan"), 14, Skin.Text, FontWeight.SemiBold))));
        if (model is { Volume: { } volume, Root: { } root })
            body.Children.Add(Ui.Text(L.T("The system reports %@ in use; the scan found %@. The difference is space Warren can't see as files:",
                                          Bytes.Format(volume.Used), Bytes.Format(root.Size)), 12.5, Skin.SecondaryText, wrap: true).Margin(0, 8, 0, 4));
        body.Children.Add(Bullet(L.T("Snapshots, such as those made by Timeshift or Snapper.")));
        body.Children.Add(Bullet(L.T("The file system's own records.")));
        body.Children.Add(Bullet(L.T("Deleted files that a running app still has open.")));
        if (model.Unreadable.Count > 0) body.Children.Add(Bullet(L.T("The folders Warren couldn't read, listed below.")));
        body.Children.Add(Ui.Text(L.T("None of it can be cleaned from Warren. Remove old snapshots in the app that made them."), 11.5, Skin.SecondaryText, wrap: true).Margin(0, 8));
        return Ui.Card(body);
    }

    static DockPanel Bullet(string text)
    {
        var dot = Ui.Text("•", 12.5, Skin.SecondaryText).Margin(0, 0, 6).Docked(Dock.Left);
        dot.VerticalAlignment = VerticalAlignment.Top;
        return Ui.Dock(dot, Ui.Text(text, 12.5, Skin.Text, wrap: true)).Margin(0, 2, 0, 2);
    }

    Border SectionCard(BlockedSection section)
    {
        var (icon, color) = section.Reason switch
        {
            BlockedReason.NeedsAdministrator => (Icons.Shield, Skin.Yellow),
            BlockedReason.ProtectedInHome => (Icons.Lock, Skin.NeutralIcon),
            BlockedReason.OtherAccounts => (Icons.People, Skin.Blue),
            _ => (Icons.Chip, Skin.Purple),
        };
        var body = Ui.Column(0,
            Ui.Dock(Ui.Number(L.T("%lld folders", section.Paths.Count), 12.5, Skin.SecondaryText).Docked(Dock.Right),
                    Ui.Row(8, Ui.Icon(icon, color, 18), Ui.Text(section.Reason.Title(), 14, Skin.Text, FontWeight.SemiBold))),
            Ui.Text(section.Reason.Explanation(), 12.5, Skin.SecondaryText, wrap: true).Margin(0, 6));
        if (section.Reason == BlockedReason.NeedsAdministrator)
        {
            var include = Ui.AccentButton(L.T("Include Protected Folders…"), window.IncludeProtectedFolders).Margin(0, 10);
            include.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(include);
        }
        // Short lists start open; long ones stay folded until asked for. Rows are made only when shown.
        var paths = new StackPanel().Margin(0, 4);
        void Fill() { if (paths.Children.Count == 0) paths.Children.AddRange(section.Paths.Select(PathRow)); }
        bool expanded = section.Paths.Count <= 20;
        if (expanded) Fill();
        body.Children.Add(Ui.Disclosure(L.T("Show folders"), L.T("Hide folders"), paths, expanded, Skin.Text, open => { if (open) Fill(); }).Margin(0, 10));
        return Ui.Card(body);
    }

    static Control PathRow(string path)
    {
        var t = Ui.PathText(path, 12);
        t.FontFamily = Ui.MonoFont;
        t.Margin = new Thickness(0, 2);
        t.HorizontalAlignment = HorizontalAlignment.Left;
        t.Background = Brushes.Transparent;
        t.ContextMenu = new ContextMenu
        {
            Items =
            {
                Ui.MenuItem(L.T("Show in File Manager"), () => new LinuxPlatform().Reveal(path)),
                Ui.MenuItem(L.T("Copy Path"), () => LinuxPlatform.CopyText(t, path)),
            },
        };
        return t;
    }
}

/// <summary>The bar at the bottom: what's selected and Move to Trash, or how the last move went.</summary>
public sealed class SelectionTray : Border, IModelView
{
    readonly AppModel model;
    readonly Window owner;

    public SelectionTray(AppModel model, Window owner)
    {
        this.model = model;
        this.owner = owner;
        Background = Skin.Panel;
        BorderBrush = Skin.Separator;
        BorderThickness = new Thickness(0, 1, 0, 0);
    }

    public void Update(ModelChange change)
    {
        if ((change & (ModelChange.Selection | ModelChange.Status | ModelChange.Tree)) == 0) return;
        var items = model.EffectiveSelection;
        IsVisible = items.Count > 0 || model.StatusMessage is not null;
        if (!IsVisible) { Child = null; return; }

        var buttons = Ui.Row(8).Margin(8).Docked(Dock.Right);
        var row = Ui.Dock(buttons).Margin(16, 10, 16, 10);
        if (items.Count == 0 && model.StatusMessage is { } message)
        {
            var mine = model.LockedItems.Where(n => TerminalCommand.OwnershipWouldHelp(n.Path)).Select(n => n.Path).ToList();
            if (mine.Count > 0) buttons.Children.Add(Ui.Button(L.T("Make Them Yours…"), () => TakeOwnership(mine)));
            buttons.Children.Add(Ui.Button(L.T("Dismiss"), () => model.StatusMessage = null));
            bool trouble = model.LockedItems.Count > 0;
            row.Children.Add(Ui.Icon(trouble ? Icons.Warning : Icons.Completed, trouble ? Skin.Yellow : Skin.SecondaryText, 18).Margin(0, 0, 8).Docked(Dock.Left));
            row.Children.Add(Ui.Text(message, 12.5, Skin.SecondaryText, wrap: true));
        }
        else
        {
            buttons.Children.Add(Ui.Button(L.T("Clear"), model.ClearSelection));
            var move = Ui.AccentButton(Ui.Text(L.T("Move to Trash…"), 13, Brushes.White, FontWeight.SemiBold), () =>
            {
                // Say so before asking, if something selected is already gone.
                if (model.SelectionStillExists()) Confirm(model.EffectiveSelection);
            });
            move.Background = Skin.Danger;
            buttons.Children.Add(move);
            row.Children.Add(Ui.Row(10, Ui.Text(L.T("%lld selected", items.Count), 14, Skin.Text, FontWeight.SemiBold),
                                    Ui.Number(Bytes.Format(model.SelectionSize), 13, Skin.SecondaryText)));
        }
        Child = row;
    }

    async void Confirm(List<ScanNode> items)
    {
        var lines = items.Take(8).Select(n => $"• {n.Name} — {Bytes.Format(n.Size)} ({n.Safety.Title()})").ToList();
        if (items.Count > 8) lines.Add(L.T("…and %lld more", items.Count - 8));
        var review = items.Count(n => n.Safety == Safety.Review);
        if (review > 0)
        {
            lines.Add("");
            lines.Add(L.T("%lld items are marked Review and may be your own data.", review));
        }
        lines.Add(L.T("You can restore anything from the Trash until you empty it."));
        int answer = await Dialogs.Ask(owner, L.T("Move %lld items (%@) to the Trash?", items.Count, Bytes.Format(items.Sum(n => n.Size))),
            string.Join("\n", lines),
            new Dialogs.Choice(L.T("Cancel"), IsCancel: true),
            new Dialogs.Choice(L.T("Move to Trash"), IsDefault: true, IsDestructive: true));
        if (answer == 1) model.MoveSelectionToRecycleBin();
    }

    /// <summary>For items another account owns (often root, left by a container) inside the person's own folders.</summary>
    void TakeOwnership(List<string> paths)
    {
        var command = TerminalCommand.TakeOwnership(paths);
        _ = Dialogs.RunCommand(owner, command,
            L.T("%@\n\nTerminal opens and asks for your password. This makes the items yours, so you can then move them to the Trash.", command),
            model.CurrentFreeSpace, _ => model.Rescan(paths));
    }
}
