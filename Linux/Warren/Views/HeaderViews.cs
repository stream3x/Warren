using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Warren.App;

/// <summary>Disk totals, the usage bar, the saved-scan banner and scan progress.</summary>
public sealed class DiskHeaderView(AppModel model) : StackPanel, IModelView
{
    TextBlock? progressCounts, progressPath;
    object? shownState;

    public void Update(ModelChange change)
    {
        if ((change & (ModelChange.Tree | ModelChange.Status | ModelChange.SavedScans)) == 0) return;
        var counts = L.T("%lld files · %@", model.Progress.Files, Bytes.Format(model.Progress.Bytes));
        // Progress ticks only change two lines of text: update them in place, so the bar keeps moving.
        var state = (model.Volume, model.IsShowingSavedScan, model.IsScanning, model.ScannedAt, Skin.Current);
        if (Equals(state, shownState))
        {
            if (progressCounts is not null) progressCounts.Text = counts;
            if (progressPath is not null) progressPath.Text = model.Progress.CurrentPath;
            return;
        }
        shownState = state;
        progressCounts = progressPath = null;
        Children.Clear();

        if (model.Volume is { } volume)
        {
            Children.Add(Ui.Row(20,
                Stat(L.T("Disk"), Bytes.Format(volume.Total)),
                Stat(L.T("Used"), Bytes.Format(volume.Used)),
                Stat(L.T("Free"), Bytes.Format(volume.Available))));
            double fraction = volume.Used + volume.Available > 0 ? (double)volume.Used / (volume.Used + volume.Available) : 0;
            Children.Add(Ui.ShareBar(fraction, fraction > 0.9 ? Skin.Danger : Skin.Accent, height: 8, minimum: 0).Margin(0, 10));
        }

        if (model is { IsShowingSavedScan: true, IsScanning: false, ScannedAt: { } at })
        {
            Children.Add(new Border
            {
                Child = Ui.Dock(Ui.Icon(Icons.Clock, Skin.Accent, 16).Margin(0, 0, 8).Docked(Dock.Left),
                    Ui.Button(L.T("Rescan"), model.StartScan, small: true).Margin(8).Docked(Dock.Right),
                    Ui.Text(L.T("Showing a saved scan from %@. Files may have changed since.", Ui.DateTime(at)), 12.5, Skin.Text, wrap: true)),
                Padding = new Thickness(10, 6, 8, 6),
                Background = Skin.Brush(Skin.Current.Accent, 0.12), CornerRadius = new CornerRadius(8),
            }.Margin(0, 10));
        }

        if (model.IsScanning)
        {
            progressCounts = Ui.Number(counts, 12.5);
            progressPath = Ui.Text(model.Progress.CurrentPath, 12.5, Skin.SecondaryText, trimming: true);
            progressPath.FlowDirection = FlowDirection.LeftToRight;
            Children.Add(Ui.Dock(Ui.Busy(60).Docked(Dock.Left), progressCounts.Margin(10, 0, 10).Docked(Dock.Left), progressPath).Margin(0, 10));
        }
    }

    static StackPanel Stat(string label, string value) =>
        Ui.Column(0, Ui.Text(label, 11.5, Skin.SecondaryText), Ui.Number(value, 17, Skin.Text, FontWeight.SemiBold));
}

/// <summary>Shown before the first scan.</summary>
public sealed class WelcomeView(AppModel model, MainWindow window) : ScrollViewer, IModelView
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);
    object? shownState;

    public void Update(ModelChange change)
    {
        var state = (model.IsScanning, model.IsElevated);
        if (Content is not null && Equals(state, shownState)) return;
        shownState = state;

        var title = Ui.Text(L.T("See what's using your disk"), 26, Skin.Text, FontWeight.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var intro = Ui.Text(L.T("Warren scans the whole system drive, groups what it finds, and tells you what's safe to remove."),
                            14, Skin.SecondaryText, wrap: true).Margin(0, 12, 0, 20);
        intro.TextAlignment = TextAlignment.Center;
        intro.MaxWidth = 440;
        var scan = Ui.AccentButton(L.T("Scan Disk"), model.StartScan, large: true);
        scan.HorizontalAlignment = HorizontalAlignment.Center;
        scan.IsEnabled = !model.IsScanning;

        var stack = Ui.Column(0, new Image { Source = Ui.AppIcon, Width = 128, Height = 128 }.Margin(0, 0, 0, 20), title, intro);
        stack.HorizontalAlignment = HorizontalAlignment.Center;
        stack.VerticalAlignment = VerticalAlignment.Center;
        stack.Margin = new Thickness(24);
        if (!model.IsElevated) stack.Children.Add(ProtectedFoldersCard());
        stack.Children.Add(scan);
        Content = stack;
    }

    /// <summary>The Linux counterpart of the Mac's Full Disk Access card.</summary>
    Border ProtectedFoldersCard()
    {
        var include = Ui.Button(L.T("Include Protected Folders…"), window.IncludeProtectedFolders);
        include.IsEnabled = !model.IsScanning;
        var card = Ui.Card(Ui.Column(0,
            Ui.Row(8, Ui.Icon(Icons.Shield, Skin.Yellow, 18), Ui.Text(L.T("Some folders are protected"), 14, Skin.Yellow, FontWeight.SemiBold)),
            Ui.Text(L.T("Other accounts' folders and some system folders are hidden from Warren, so the scan will miss some space. With an administrator's permission it can read their sizes too. It never changes anything in them, and never uploads anything."),
                    12.5, Skin.SecondaryText, wrap: true).Margin(0, 8, 0, 10),
            include)).Margin(0, 0, 0, 20);
        card.MaxWidth = 500;
        return card;
    }
}
