using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Warren.App;

/// <summary>Drive totals, the usage bar, the saved-scan banner and scan progress.</summary>
public sealed class DiskHeaderView : StackPanel, IModelView
{
    readonly AppModel model;

    public DiskHeaderView(AppModel model)
    {
        this.model = model;
    }

    TextBlock? progressCounts, progressPath;
    object? shownState;

    public void Update(ModelChange change)
    {
        if ((change & (ModelChange.Tree | ModelChange.Status | ModelChange.SavedScans)) == 0) return;
        // Progress ticks only change two lines of text: update them in place, so the bar keeps moving.
        var state = (model.Volume, model.IsShowingSavedScan, model.IsScanning, model.ScannedAt, Theme.Current);
        if (Equals(state, shownState) && progressCounts is not null && progressPath is not null)
        {
            progressCounts.Text = L.T("%lld files · %@", model.Progress.Files, Bytes.Format(model.Progress.Bytes));
            progressPath.Text = model.Progress.CurrentPath;
            return;
        }
        shownState = state;
        progressCounts = progressPath = null;
        Children.Clear();

        if (model.Volume is { } volume)
        {
            var stats = Ui.Row(20,
                Stat(L.T("Disk"), Bytes.Format(volume.Total)),
                Stat(L.T("Used"), Bytes.Format(volume.Used)),
                Stat(L.T("Free"), Bytes.Format(volume.Available)));
            Children.Add(stats);
            double fraction = volume.Total > 0 ? Math.Min(1, (double)volume.Used / volume.Total) : 0;
            var bar = Ui.ShareBar(fraction, fraction > 0.9 ? Theme.Danger : Theme.Accent, height: 8, minimum: 0);
            bar.Margin = new Thickness(0, 10, 0, 0);
            Children.Add(bar);
        }

        if (model.IsShowingSavedScan && !model.IsScanning && model.ScannedAt is { } at)
        {
            var text = Ui.Text(L.T("Showing a saved scan from %@. Files may have changed since.", Ui.DateTime(at)), 12.5, Theme.Text, wrap: true);
            var rescan = Ui.Button(L.T("Rescan"), model.StartScan, small: true);
            var icon = Ui.Icon(Ui.GHistory, Theme.Accent, 13);
            var line = new DockPanel();
            DockPanel.SetDock(icon, Dock.Left);
            DockPanel.SetDock(rescan, Dock.Right);
            icon.Margin = new Thickness(0, 0, 8, 0);
            rescan.Margin = new Thickness(8, 0, 0, 0);
            line.Children.Add(icon);
            line.Children.Add(rescan);
            line.Children.Add(text);
            Children.Add(new Border
            {
                Child = line, Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(10, 6, 8, 6),
                Background = Theme.Brush(Theme.Current.Accent, 0.12), CornerRadius = new CornerRadius(8),
            });
        }

        if (model.IsScanning)
        {
            var progress = new ProgressBar { IsIndeterminate = true, Width = 60, Height = 4, VerticalAlignment = VerticalAlignment.Center };
            var counts = Ui.Number(L.T("%lld files · %@", model.Progress.Files, Bytes.Format(model.Progress.Bytes)), 12.5);
            var path = Ui.PathText(model.Progress.CurrentPath, 12.5);
            var line = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(progress, Dock.Left);
            DockPanel.SetDock(counts, Dock.Left);
            counts.Margin = new Thickness(10, 0, 10, 0);
            line.Children.Add(progress);
            line.Children.Add(counts);
            line.Children.Add(path);
            Children.Add(line);
            progressCounts = counts;
            progressPath = path;
        }
    }

    static StackPanel Stat(string label, string value)
    {
        var p = new StackPanel();
        p.Children.Add(Ui.Text(label, 11.5, Theme.SecondaryText));
        p.Children.Add(Ui.Number(value, 17, Theme.Text, FontWeights.SemiBold));
        return p;
    }
}

/// <summary>Shown before the first scan.</summary>
public sealed class WelcomeView : ScrollViewer, IModelView
{
    readonly AppModel model;
    object? shownState;

    public WelcomeView(AppModel model)
    {
        this.model = model;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Focusable = false;
    }

    public void Update(ModelChange change)
    {
        var state = (model.IsScanning, model.IsElevated);
        if (Content is not null && Equals(state, shownState)) return;
        shownState = state;
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
        stack.Children.Add(new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/Warren-256.png")),
            Width = 128, Height = 128, Margin = new Thickness(0, 0, 0, 20),
        });
        var title = Ui.Text(L.T("See what's using your disk"), 26, Theme.Text, FontWeights.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(title);
        var intro = Ui.Text(L.T("Warren scans the whole system drive, groups what it finds, and tells you what's safe to remove."),
                            14, Theme.SecondaryText, wrap: true);
        intro.TextAlignment = TextAlignment.Center;
        intro.MaxWidth = 440;
        intro.Margin = new Thickness(0, 12, 0, 20);
        intro.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(intro);
        if (!model.IsElevated)
        {
            var card = AdministratorCard(model);
            card.MaxWidth = 500;
            card.Margin = new Thickness(0, 0, 0, 20);
            stack.Children.Add(card);
        }
        var scan = Ui.AccentButton(L.T("Scan Disk"), model.StartScan, large: true);
        scan.HorizontalAlignment = HorizontalAlignment.Center;
        scan.IsEnabled = !model.IsScanning;
        stack.Children.Add(scan);
        var grid = new Grid { MinHeight = 400 };
        grid.Children.Add(stack);
        Content = grid;
    }

    /// <summary>The Windows counterpart of the Mac's Full Disk Access card.</summary>
    public static Border AdministratorCard(AppModel model)
    {
        var title = Ui.Row(8, Ui.Icon(Ui.GShield, Theme.Yellow, 15),
                           Ui.Text(L.T("Warren isn't running as administrator"), 14, Theme.Yellow, FontWeights.SemiBold));
        var text = Ui.Text(L.T("Without it, Windows hides other accounts' folders and some system folders, so the scan will miss some space. Warren only reads sizes; it never uploads anything."),
                           12.5, Theme.SecondaryText, wrap: true);
        text.Margin = new Thickness(0, 8, 0, 10);
        var button = Ui.Button(L.T("Restart as Administrator"), () =>
        {
            if (Application.Current.MainWindow is MainWindow w) w.RestartAsAdministrator();
        });
        button.HorizontalAlignment = HorizontalAlignment.Left;
        return Ui.Card(Ui.Column(0, title, text, button));
    }
}
