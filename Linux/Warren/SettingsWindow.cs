using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Warren.App;

/// <summary>Settings (File › Settings…, Ctrl+,): General, Appearance, Language and About.</summary>
public sealed class SettingsWindow : Window
{
    protected override Type StyleKeyOverride => typeof(Window);
    public const int AboutTab = 3;

    readonly AppModel model;
    readonly UpdateChecker updates;
    readonly MainWindow main;
    TabControl tabs = new();

    public SettingsWindow(AppModel model, UpdateChecker updates, MainWindow main)
    {
        this.model = model;
        this.updates = updates;
        this.main = main;
        Title = L.T("Settings");
        Icon = main.Icon;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FlowDirection = Ui.Direction;
        Build();

        model.Changed += OnModelChanged;
        updates.Changed += OnUpdatesChanged;
        Closed += (_, _) =>
        {
            model.Changed -= OnModelChanged;
            updates.Changed -= OnUpdatesChanged;
        };
        // Without focus inside the window, Esc and Tab would go nowhere.
        Opened += (_, _) => (tabs.SelectedItem as TabItem)?.Focus();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    /// <summary>Done again when the theme changes, on the same tab.</summary>
    public void Build()
    {
        int tab = tabs.SelectedIndex;
        Background = Skin.Panel;
        Foreground = Skin.Text;
        TabItem Tab(string title, Control content) => new() { Header = title, Content = content, FontSize = 15, MinHeight = 36 };
        tabs = new TabControl
        {
            Margin = new Thickness(12),
            Items = { Tab(L.T("General"), General()), Tab(L.T("Appearance"), Appearance()), Tab(L.T("Language"), LanguageTab()), Tab(L.T("About"), About()) },
            SelectedIndex = Math.Max(0, tab),
        };
        Content = tabs;
    }

    public void SelectTab(int tab) => tabs.SelectedIndex = Math.Clamp(tab, 0, 3);

    void OnModelChanged(ModelChange change)
    {
        if ((change & (ModelChange.SavedScans | ModelChange.Suggestions)) != 0)
            Dispatcher.UIThread.Post(() => ((TabItem)tabs.Items[0]!).Content = General());
    }

    void OnUpdatesChanged() => Dispatcher.UIThread.Post(() => ((TabItem)tabs.Items[AboutTab]!).Content = About());

    // MARK: - Building blocks

    static Border Section(params Control[] rows)
    {
        var stack = new StackPanel();
        foreach (var row in rows)
        {
            if (stack.Children.Count > 0) stack.Children.Add(Ui.HLine().Margin(0, 8, 0, 8));
            stack.Children.Add(row);
        }
        return Ui.Card(stack).Margin(0, 12);
    }

    static TextBlock Footer(string text) => Ui.Text(text, 11.5, Skin.SecondaryText, wrap: true).Margin(4, 6, 4);

    static DockPanel Labeled(string label, Control control) =>
        Ui.Dock(control.Docked(Dock.Right), Ui.Text(label, 13, Skin.Text, wrap: true).Margin(0, 0, 8));

    static CheckBox Toggle(string label, bool value, Action<bool> set)
    {
        var c = new CheckBox { Content = Ui.Text(label, 13, wrap: true), IsChecked = value };
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }

    static ComboBox Picker<T>(IEnumerable<(string Label, T Value)> options, T current, Action<T> set)
    {
        var all = options.ToList();
        var box = new ComboBox
        {
            MinWidth = 160, FontSize = 13, ItemsSource = all.Select(o => o.Label).ToList(),
            SelectedIndex = all.FindIndex(o => EqualityComparer<T>.Default.Equals(o.Value, current)),
        };
        // By position, so a null value ("Same as the System") is a choice too.
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) set(all[box.SelectedIndex].Value); };
        return box;
    }

    static StackPanel Page(params Control[] parts) => Ui.Column(0, parts).Margin(4, 0, 4, 12);

    // MARK: - General

    StackPanel General()
    {
        var deleteAll = Ui.Button(L.T("Delete All…"), main.ConfirmDeleteScans);
        deleteAll.IsEnabled = model.SavedScans.Count > 0;
        var showAll = Ui.Button(L.T("Show All Again"), model.RestoreAllSuggestions);
        showAll.IsEnabled = model.HiddenSuggestionIds.Count > 0;
        long[] sizes = [100_000_000, 500_000_000, 1_000_000_000, 5_000_000_000];
        return Page(
            Section(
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
                Labeled(L.T("Saved scans"), deleteAll)),
            Footer(L.T("Saved scans open from File › Saved Scans. Each is a few megabytes.")),
            Section(
                Labeled(L.T("Large files are at least"), Picker(sizes.Select(s => (Bytes.Format(s), s)), Settings.LargeFileSize, v => Settings.LargeFileSize = v)),
                Labeled(L.T("Files count as unused after"), Picker(
                    [(L.T("6 months"), 6), (L.T("1 year"), 12), (L.T("2 years"), 24)], Settings.UnusedMonths, v => Settings.UnusedMonths = v))),
            Footer(L.T("Used by Large files, Unused, and the matching suggestion.")),
            Section(Labeled(L.T("Hidden suggestions"), showAll)),
            Footer(model.HiddenSuggestionIds.Count == 0
                ? L.T("You haven't hidden any suggestions.")
                : L.T("%lld suggestions hidden.", model.HiddenSuggestionIds.Count)));
    }

    // MARK: - Appearance

    static StackPanel Appearance()
    {
        var options = new StackPanel();
        foreach (var id in Skin.ThemeIds)
        {
            var radio = new RadioButton
            {
                GroupName = "theme", IsChecked = Settings.Theme == id, Content = Ui.Row(10, Swatch(id), Ui.Text(Skin.ThemeTitle(id), 13)),
            };
            radio.Click += (_, _) => Settings.Theme = id;
            options.Children.Add(radio);
        }
        return Page(Section(Ui.Text(L.T("Theme"), 13), options),
                    Footer(L.T("Match System uses Light when the system is in light mode and Warren when it's in dark mode.")));
    }

    /// <summary>A small preview of a theme's colors.</summary>
    static Border Swatch(string id)
    {
        static Panel One(Palette p, double width) => new()
        {
            Width = width, Height = 18, Background = Skin.Brush(p.Background),
            Children =
            {
                new Border { Width = 10, Height = 2, Background = Skin.Brush(p.Text, 0.8), Margin = new Thickness(3, 4),
                             HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top },
                new Ellipse { Width = 7, Height = 7, Fill = Skin.Brush(p.Accent), Margin = new Thickness(3),
                              HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom },
            },
        };
        var row = id == "system" ? Ui.Row(0, One(Palette.Light, 14), One(Palette.Warren, 14)) : Ui.Row(0, One(Skin.PaletteFor(id, false), 28));
        return new Border { Child = row, CornerRadius = new CornerRadius(4), ClipToBounds = true, BorderBrush = Skin.Separator, BorderThickness = new Thickness(1) };
    }

    // MARK: - Language

    static StackPanel LanguageTab()
    {
        var options = new List<(string, string?)> { (L.T("Same as the System"), null) };
        options.AddRange(L.Languages.OrderBy(L.NativeName, StringComparer.CurrentCulture).Select(c => (L.NativeName(c), (string?)c)));
        var footer = new ContentControl();
        void Refresh()
        {
            // Different when the saved choice would start Warren in another language than this launch.
            var target = Settings.Language ?? L.Match(System.Globalization.CultureInfo.CurrentUICulture);
            footer.Content = target == L.Language
                ? Footer(L.T("You can also change the language in your system's settings."))
                : Ui.Dock(Ui.AccentButton(L.T("Restart Warren"), LinuxPlatform.Relaunch).Docked(Dock.Right),
                          Ui.Text(L.T("Warren uses the new language after it restarts."), 12, Skin.SecondaryText, wrap: true)).Margin(4, 8, 4);
        }
        Refresh();
        return Page(Section(Labeled(L.T("Language"), Picker(options, Settings.Language, v => { Settings.Language = v; Refresh(); }))), footer);
    }

    // MARK: - About

    /// <summary>What the app is, its version, the website and the update check.</summary>
    StackPanel About()
    {
        var icon = new Image { Source = Ui.AppIcon, Width = 72, Height = 72, VerticalAlignment = VerticalAlignment.Top }.Margin(0, 0, 16).Docked(Dock.Left);
        var info = Ui.Column(0,
            Ui.Text(AppInfo.Name, 20, Skin.Text, FontWeight.SemiBold),
            new SelectableTextBlock { Text = L.T("Version %@ (%lld)", AppInfo.Version, AppInfo.Build), Foreground = Skin.SecondaryText, FontSize = 13 },
            Ui.Text(L.T("See what's using your disk and what's safe to remove. DutyDesk Warren scans the whole startup disk, groups what it finds, labels each item Safe, Review or Managed, and only ever moves things to the Trash after you confirm."),
                    12.5, Skin.Text, wrap: true).Margin(0, 8, 0, 6),
            Ui.Link(Ui.Row(5, Ui.Icon(Icons.Globe, Skin.Accent, 15), Ui.Text("dutydesk.pro", 12.5, Skin.Accent)), () => LinuxPlatform.Open(AppInfo.Website)));

        var check = Ui.Button(L.T("Check Now"), () => _ = updates.CheckAsync());
        check.IsEnabled = updates.State != UpdateChecker.Status.Checking;
        var copyright = Ui.Text("© DutyDesk", 11.5, Skin.SecondaryText).Margin(0, 14);
        copyright.HorizontalAlignment = HorizontalAlignment.Center;
        return Page(Ui.Dock(icon, info).Margin(4, 8, 4),
            Section(Toggle(L.T("Check for updates automatically"), Settings.CheckForUpdates, v => Settings.CheckForUpdates = v),
                    Ui.Dock(check.Docked(Dock.Right), UpdateStatus())),
            copyright);
    }

    Control UpdateStatus() => updates.State switch
    {
        UpdateChecker.Status.Checking => Ui.Row(6, Ui.Busy(40), Ui.Text(L.T("Checking…"), 12.5)),
        UpdateChecker.Status.UpToDate => Ui.Row(6, Ui.Icon(Icons.Completed, Skin.Teal), Ui.Text(L.T("You have the latest version."), 12.5, Skin.Teal)),
        UpdateChecker.Status.Available when updates.Release is { } r =>
            Ui.Row(8, Ui.Text(L.T("Version %@ is available.", r.Version), 12.5), Ui.Link(L.T("Get It"), () => LinuxPlatform.Open(r.Url))),
        UpdateChecker.Status.Failed => Ui.Dock(Ui.Icon(Icons.Warning, Skin.Orange).Margin(0, 0, 6).Docked(Dock.Left),
            Ui.Text(L.T("Couldn't reach dutydesk.pro. Try again later."), 12.5, Skin.Orange, wrap: true)),
        _ => Ui.Text(updates.LastChecked is { } last ? L.T("Last checked %@", Ui.DateTime(last)) : L.T("Not checked yet"), 12.5, Skin.SecondaryText),
    };
}
