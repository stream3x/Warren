using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Warren.App;

/// <summary>Settings (File › Settings…, Ctrl+,): General, Appearance, Language and About.</summary>
public sealed class SettingsWindow : Window
{
    public const int AboutTab = 3;

    readonly AppModel model;
    readonly UpdateChecker updates;
    readonly MainWindow main;
    readonly TabControl tabs = new() { Margin = new Thickness(12) };

    public SettingsWindow(AppModel model, UpdateChecker updates, MainWindow main, int tab)
    {
        this.model = model;
        this.updates = updates;
        this.main = main;
        Title = L.T("Settings");
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Theme.Panel;
        FlowDirection = L.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        ShowInTaskbar = false;

        tabs.Items.Add(new TabItem { Header = L.T("General"), Content = General() });
        tabs.Items.Add(new TabItem { Header = L.T("Appearance"), Content = Appearance() });
        tabs.Items.Add(new TabItem { Header = L.T("Language"), Content = LanguageTab() });
        tabs.Items.Add(new TabItem { Header = L.T("About"), Content = About() });
        SelectTab(tab);
        Content = tabs;

        model.Changed += OnModelChanged;
        updates.Changed += OnUpdatesChanged;
        Closed += (_, _) =>
        {
            model.Changed -= OnModelChanged;
            updates.Changed -= OnUpdatesChanged;
        };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
    }

    public void SelectTab(int tab) => tabs.SelectedIndex = Math.Clamp(tab, 0, 3);

    void OnModelChanged(ModelChange change)
    {
        if ((change & (ModelChange.SavedScans | ModelChange.Suggestions)) != 0)
            Dispatcher.BeginInvoke(() => ((TabItem)tabs.Items[0]).Content = General());
    }

    void OnUpdatesChanged() => Dispatcher.BeginInvoke(() => ((TabItem)tabs.Items[3]).Content = About());

    // MARK: - Building blocks

    static Border Section(params UIElement[] rows)
    {
        var stack = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) stack.Children.Add(new Border { Height = 1, Background = Theme.Separator, Margin = new Thickness(0, 8, 0, 8) });
            stack.Children.Add(rows[i]);
        }
        var card = Ui.Card(stack);
        card.Margin = new Thickness(0, 12, 0, 0);
        return card;
    }

    static TextBlock Footer(string text)
    {
        var t = Ui.Text(text, 11.5, Theme.SecondaryText, wrap: true);
        t.Margin = new Thickness(4, 6, 4, 0);
        return t;
    }

    static DockPanel Labeled(string label, UIElement control)
    {
        var row = new DockPanel();
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        row.Children.Add(Ui.Text(label, 13, Theme.Text, wrap: true));
        return row;
    }

    static CheckBox Toggle(string label, bool value, Action<bool> set)
    {
        var c = new CheckBox { Content = Ui.Text(label, 13), IsChecked = value };
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }

    static ComboBox Picker<T>(IEnumerable<(string Label, T Value)> options, T current, Action<T> set)
    {
        var box = new ComboBox { MinWidth = 160 };
        var values = new List<T>();
        foreach (var (label, value) in options)
        {
            box.Items.Add(new ComboBoxItem { Content = label });
            values.Add(value);
            if (EqualityComparer<T>.Default.Equals(value, current)) box.SelectedIndex = values.Count - 1;
        }
        // By position, so a null value ("Same as Windows") is a choice too.
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) set(values[box.SelectedIndex]); };
        return box;
    }

    // MARK: - General

    UIElement General()
    {
        var stack = new StackPanel { Margin = new Thickness(4, 0, 4, 12) };
        var deleteAll = Ui.Button(L.T("Delete All…"), main.ConfirmDeleteScans);
        deleteAll.IsEnabled = model.SavedScans.Count > 0;
        stack.Children.Add(Section(
            Toggle(L.T("Show the last scan when Warren opens"), Settings.OpenLastScan, v => Settings.OpenLastScan = v),
            Toggle(L.T("Scan the disk when Warren opens"), Settings.ScanOnLaunch, v => Settings.ScanOnLaunch = v),
            Labeled(L.T("Keep saved scans"), Picker(
                [(L.T("Don't save"), 0), (L.T("Last 5"), 5), (L.T("Last 10"), 10), (L.T("Last 20"), 20)],
                Settings.KeptScans, v =>
                {
                    Settings.KeptScans = v;
                    ScanStore.Prune(v);
                    model.RefreshSavedScans();
                })),
            Labeled(L.T("Saved scans"), deleteAll)));
        stack.Children.Add(Footer(L.T("Saved scans open from File › Saved Scans. Each is a few megabytes.")));

        long[] sizes = [100_000_000, 500_000_000, 1_000_000_000, 5_000_000_000];
        stack.Children.Add(Section(
            Labeled(L.T("Large files are at least"), Picker(sizes.Select(s => (Bytes.Format(s), s)), Settings.LargeFileSize, v => Settings.LargeFileSize = v)),
            Labeled(L.T("Files count as unused after"), Picker(
                [(L.T("6 months"), 6), (L.T("1 year"), 12), (L.T("2 years"), 24)], Settings.UnusedMonths, v => Settings.UnusedMonths = v))));
        stack.Children.Add(Footer(L.T("Used by Large files, Unused, and the matching suggestion.")));

        var showAll = Ui.Button(L.T("Show All Again"), model.RestoreAllSuggestions);
        showAll.IsEnabled = model.HiddenSuggestionIds.Count > 0;
        stack.Children.Add(Section(Labeled(L.T("Hidden suggestions"), showAll)));
        stack.Children.Add(Footer(model.HiddenSuggestionIds.Count == 0
            ? L.T("You haven't hidden any suggestions.")
            : L.T("%lld suggestions hidden.", model.HiddenSuggestionIds.Count)));
        return stack;
    }

    // MARK: - Appearance

    UIElement Appearance()
    {
        var stack = new StackPanel { Margin = new Thickness(4, 0, 4, 12) };
        var options = new StackPanel();
        foreach (var id in Theme.ThemeIds)
        {
            var radio = new RadioButton
            {
                GroupName = "theme",
                IsChecked = Settings.Theme == id,
                Content = Ui.Row(10, Swatch(id), Ui.Text(Theme.ThemeTitle(id), 13)),
                Margin = new Thickness(0, 4, 0, 4),
            };
            radio.Checked += (_, _) => Settings.Theme = id;
            options.Children.Add(radio);
        }
        stack.Children.Add(Section(Labeled(L.T("Theme"), new Border()), options));
        stack.Children.Add(Footer(L.T("Match System uses Light when Windows is in light mode and Warren when it's in dark mode.")));
        return stack;
    }

    /// <summary>A small preview of a theme's colors.</summary>
    static UIElement Swatch(string id)
    {
        UIElement One(Palette p, double width)
        {
            var g = new Grid { Width = width, Height = 18, Background = Theme.Brush(p.Background) };
            g.Children.Add(new Border { Width = 10, Height = 2, Background = Theme.Brush(p.Text, 0.8), CornerRadius = new CornerRadius(1),
                                        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4) });
            g.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = Theme.Brush(p.Accent),
                                        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(3) });
            return g;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (id == "system") { row.Children.Add(One(Palette.Light, 14)); row.Children.Add(One(Palette.Warren, 14)); }
        else row.Children.Add(One(Theme.PaletteFor(id, false), 28));
        return new Border { Child = row, CornerRadius = new CornerRadius(4), ClipToBounds = true, BorderBrush = Theme.Separator, BorderThickness = new Thickness(1) };
    }

    // MARK: - Language

    UIElement LanguageTab()
    {
        var stack = new StackPanel { Margin = new Thickness(4, 0, 4, 12) };
        var running = L.Language;
        var options = new List<(string, string?)> { (L.T("Same as Windows"), null) };
        options.AddRange(L.Languages.OrderBy(L.NativeName, StringComparer.CurrentCulture).Select(c => (L.NativeName(c), (string?)c)));
        var footer = new ContentControl { Focusable = false };
        void Refresh()
        {
            // True when the saved choice would start Warren in a different language than this launch.
            var target = Settings.Language ?? L.Match(System.Globalization.CultureInfo.CurrentUICulture);
            if (target != running)
            {
                var restart = Ui.AccentButton(L.T("Restart Warren"), WindowsPlatform.Relaunch);
                var line = new DockPanel { Margin = new Thickness(4, 8, 4, 0) };
                DockPanel.SetDock(restart, Dock.Right);
                line.Children.Add(restart);
                line.Children.Add(Ui.Text(L.T("Warren uses the new language after it restarts."), 12, Theme.SecondaryText, wrap: true));
                footer.Content = line;
            }
            else footer.Content = Footer(L.T("You can also change Windows' display language in Settings › Time & language."));
        }
        stack.Children.Add(Section(Labeled(L.T("Language"), Picker(options, Settings.Language, v => { Settings.Language = v; Refresh(); }))));
        stack.Children.Add(footer);
        Refresh();
        return stack;
    }

    // MARK: - About

    /// <summary>What the app is, its version, the website and the update check.</summary>
    UIElement About()
    {
        var stack = new StackPanel { Margin = new Thickness(8, 8, 8, 12) };
        var icon = new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/Warren-256.png")),
            Width = 72, Height = 72, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 16, 0),
        };
        var info = new StackPanel();
        info.Children.Add(Ui.Text(AppInfo.Name, 20, Theme.Text, FontWeights.SemiBold));
        var version = new TextBox
        {
            Text = L.T("Version %@ (%lld)", AppInfo.Version, AppInfo.Build), IsReadOnly = true, BorderThickness = new Thickness(0),
            Background = Brushes.Transparent, Foreground = Theme.SecondaryText, Padding = new Thickness(0), MinHeight = 0,
        };
        info.Children.Add(version);
        var intro = Ui.Text(Intro, 12.5, Theme.Text, wrap: true);
        intro.Margin = new Thickness(0, 8, 0, 6);
        info.Children.Add(intro);
        info.Children.Add(Ui.Link(Ui.Row(5, Ui.Icon(Ui.GGlobe, Theme.Accent, 12), Ui.Text("dutydesk.pro", 12.5, Theme.Accent)),
                                  () => WindowsPlatform.Open(AppInfo.Website)));
        var top = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        top.Children.Add(icon);
        top.Children.Add(info);
        stack.Children.Add(top);

        var check = Ui.Button(L.T("Check Now"), () => _ = updates.CheckAsync());
        check.IsEnabled = updates.State != UpdateChecker.Status.Checking;
        var statusRow = new DockPanel();
        DockPanel.SetDock(check, Dock.Right);
        statusRow.Children.Add(check);
        statusRow.Children.Add(UpdateStatus());
        stack.Children.Add(Section(
            Toggle(L.T("Check for updates automatically"), Settings.CheckForUpdates, v => Settings.CheckForUpdates = v),
            statusRow));

        var copyright = Ui.Text("© DutyDesk", 11.5, Theme.SecondaryText);
        copyright.HorizontalAlignment = HorizontalAlignment.Center;
        copyright.Margin = new Thickness(0, 14, 0, 0);
        stack.Children.Add(copyright);
        return stack;
    }

    UIElement UpdateStatus() => updates.State switch
    {
        UpdateChecker.Status.Checking => Ui.Row(6, new ProgressBar { IsIndeterminate = true, Width = 40, Height = 4 }, Ui.Text(L.T("Checking…"), 12.5)),
        UpdateChecker.Status.UpToDate => Ui.Row(6, Ui.Icon(Ui.GCompleted, Theme.Teal, 13), Ui.Text(L.T("You have the latest version."), 12.5, Theme.Teal)),
        UpdateChecker.Status.Available when updates.Release is { } r =>
            Ui.Row(8, Ui.Text(L.T("Version %@ is available.", r.Version), 12.5), Ui.Link(L.T("Get It"), () => WindowsPlatform.Open(r.Url))),
        UpdateChecker.Status.Failed => Ui.Row(6, Ui.Icon(Ui.GWarning, Theme.Orange, 13),
            Ui.Text(L.T("Couldn't reach dutydesk.pro. Try again later."), 12.5, Theme.Orange, wrap: true)),
        _ => Ui.Text(updates.LastChecked is { } last ? L.T("Last checked %@", Ui.DateTime(last)) : L.T("Not checked yet"), 12.5, Theme.SecondaryText),
    };

    public static string Intro => L.T("See what's using your disk and what's safe to remove. DutyDesk Warren scans the whole system drive, groups what it finds, labels each item Safe, Review or Managed, and only ever moves things to the Recycle Bin after you confirm.");
}
