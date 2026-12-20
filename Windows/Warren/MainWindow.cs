using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Warren.App;

/// <summary>A part of the window that redraws itself when the model changes.</summary>
public interface IModelView
{
    void Update(ModelChange change);
}

/// <summary>Which of the map and the list the main area shows.</summary>
public static class DetailLayout
{
    public static readonly string[] All = ["map", "both", "list"];

    public static string Title(string id) => id switch
    {
        "map" => L.T("Map Only"),
        "list" => L.T("List Only"),
        _ => L.T("Map and List"),
    };

    // Little pictures: four tiles, tiles over lines, lines.
    public static string Icon(string id) => id switch
    {
        "map" => "M1,1 H7 V7 H1 Z M9,1 H15 V7 H9 Z M1,9 H7 V15 H1 Z M9,9 H15 V15 H9 Z",
        "list" => "M1,3 H15 M1,8 H15 M1,13 H15",
        _ => "M1,1 H15 V8 H1 Z M1,11 H15 M1,14 H15",
    };
}

public sealed class MainWindow : Window
{
    readonly AppModel model;
    readonly UpdateChecker updates;
    readonly List<IModelView> views = new();

    SidebarView sidebar = null!;
    DiskHeaderView header = null!;
    TreemapView treemap = null!;
    ItemListView list = null!;
    SuggestionsView suggestions = null!;
    BlockedFoldersView blocked = null!;
    SelectionTray tray = null!;
    WelcomeView welcome = null!;
    readonly ContentControl detailHost = new() { Focusable = false };
    ColumnDefinition suggestionsColumn = null!, suggestionsSplitterColumn = null!;
    GridSplitter suggestionsSplitter = null!;
    Border suggestionsPane = null!;
    TextBlock subtitle = null!;
    TextBox searchBox = null!;
    StackPanel layoutPicker = null!;
    Button scanButton = null!, backButton = null!, forwardButton = null!, upButton = null!, suggestionsButton = null!;
    double suggestionsWidth = 300;
    object? shownPicker;
    string shownMode = "";

    public MainWindow(AppModel model, UpdateChecker updates, WindowsPlatform platform)
    {
        this.model = model;
        this.updates = updates;
        Title = AppInfo.Name;
        MinWidth = 1000;
        MinHeight = 680;
        Width = 1320;
        Height = 840;
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/Warren-256.png"));
        FlowDirection = L.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        RestorePlacement();

        model.Changed += OnModelChanged;
        model.ItemMissing += ShowMissing;
        model.Revealed += node =>
        {
            // "Show in List" from the map needs a list to show it in.
            if (Settings.DetailLayout == "map") Settings.DetailLayout = "both";
            list.Reveal(node);
        };
        updates.Changed += () => Dispatcher.BeginInvoke(() => Update(ModelChange.Status));
        updates.Announce = release => Dispatcher.BeginInvoke(() => AnnounceUpdate(release));
        updates.Tell = (title, message) => Dispatcher.BeginInvoke(() => Dialogs.Tell(this, title, message));
        Settings.Changed += OnSettingChanged;
        SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

        Build();
        platform.OwnerWindow = () => new System.Windows.Interop.WindowInteropHelper(this).Handle;
        PreviewKeyDown += OnKey;
        Activated += (_, _) =>
        {
            model.RefreshPermissions();
            // The person may have emptied the trash or cleaned up in another app.
            model.RefreshAfterReturning();
        };
        Closing += (_, _) => SavePlacement();
        Closed += (_, _) => SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
        Loaded += (_, _) =>
        {
            // Settings › General: show the last saved scan, and scan again if asked to.
            model.OpenLatestSavedScan();
            updates.CheckIfDue();
            if (Settings.ScanOnLaunch && !model.IsScanning) model.StartScan();
        };
    }

    // MARK: - Building

    /// <summary>Builds the window's contents; done again when the theme changes.</summary>
    void Build()
    {
        views.Clear();
        Background = Theme.Background;
        Foreground = Theme.Text;

        sidebar = new SidebarView(model);
        header = new DiskHeaderView(model);
        treemap = new TreemapView(model);
        list = new ItemListView(model, this);
        suggestions = new SuggestionsView(model, this);
        blocked = new BlockedFoldersView(model);
        tray = new SelectionTray(model, this);
        welcome = new WelcomeView(model);
        views.AddRange([sidebar, header, treemap, list, suggestions, blocked, tray, welcome]);

        var root = new DockPanel();
        var menu = BuildMenu();
        DockPanel.SetDock(menu, Dock.Top);
        root.Children.Add(menu);
        var toolbar = BuildToolbar();
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SidebarWidth()), MinWidth = 220, MaxWidth = 380 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 420 });
        suggestionsSplitterColumn = new ColumnDefinition { Width = GridLength.Auto };
        suggestionsColumn = new ColumnDefinition { Width = new GridLength(suggestionsWidth), MinWidth = 0, MaxWidth = 420 };
        grid.ColumnDefinitions.Add(suggestionsSplitterColumn);
        grid.ColumnDefinitions.Add(suggestionsColumn);

        Grid.SetColumn(sidebar, 0);
        grid.Children.Add(sidebar);
        var leftSplitter = Splitter();
        Grid.SetColumn(leftSplitter, 1);
        grid.Children.Add(leftSplitter);

        var detail = new DockPanel { Background = Theme.Background };
        header.Margin = new Thickness(16, 12, 16, 12);
        DockPanel.SetDock(header, Dock.Top);
        detail.Children.Add(header);
        var line = Ui.HLine();
        DockPanel.SetDock(line, Dock.Top);
        detail.Children.Add(line);
        DockPanel.SetDock(tray, Dock.Bottom);
        detail.Children.Add(tray);
        detailHost.Content = null;
        if (detailHost.Parent is Panel old) old.Children.Remove(detailHost);
        detail.Children.Add(detailHost);
        Grid.SetColumn(detail, 2);
        grid.Children.Add(detail);

        suggestionsSplitter = Splitter();
        Grid.SetColumn(suggestionsSplitter, 3);
        grid.Children.Add(suggestionsSplitter);
        suggestionsPane = new Border { Background = Theme.Panel, Child = suggestions };
        Grid.SetColumn(suggestionsPane, 4);
        grid.Children.Add(suggestionsPane);
        suggestionsSplitter.DragCompleted += (_, _) =>
        {
            if (suggestionsColumn.ActualWidth > 0) suggestionsWidth = Math.Max(260, suggestionsColumn.ActualWidth);
        };

        root.Children.Add(grid);
        Content = root;
        shownMode = "";
        shownPicker = null;
        Update(ModelChange.All);
    }

    static GridSplitter Splitter() => new()
    {
        Width = 5,
        Background = Theme.Separator,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        ResizeBehavior = GridResizeBehavior.PreviousAndNext,
        Focusable = false,
        Margin = new Thickness(-2, 0, -2, 0),
        BorderThickness = new Thickness(2, 0, 2, 0),
        BorderBrush = Brushes.Transparent,
    };

    /// <summary>Wide enough for the longest sidebar label in the app's language.</summary>
    static double SidebarWidth()
    {
        var titles = new[] { SidebarItem.All, SidebarItem.LargeFiles, SidebarItem.OldFiles, SidebarItem.Worktrees }
            .Select(i => i.Title).Concat(GroupInfo.All.Select(g => g.Title()));
        var typeface = new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        double widest = titles.Max(t => new FormattedText(t, L.Culture, FlowDirection.LeftToRight, typeface, 13.5, Brushes.Black, 1).Width);
        return Math.Min(330, Math.Max(250, Math.Ceiling(widest) + 140));
    }

    Border BuildToolbar()
    {
        backButton = Ui.IconButton(Ui.GBack, model.GoBack, L.T("Back (Alt+Left)"));
        forwardButton = Ui.IconButton(Ui.GForward, model.GoForward, L.T("Forward (Alt+Right)"));
        upButton = Ui.IconButton(Ui.GUp, model.ZoomOut, L.T("Enclosing folder (Alt+Up)"));
        if (L.IsRightToLeft)
        {
            // Arrows point the way text reads.
            ((TextBlock)backButton.Content).Text = Ui.GForward;
            ((TextBlock)forwardButton.Content).Text = Ui.GBack;
        }

        subtitle = Ui.Text("", 12.5, Theme.SecondaryText, trimming: true);
        subtitle.Margin = new Thickness(12, 0, 12, 0);

        searchBox = new TextBox { Width = 240, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(26, 4, 6, 4) };
        Ui.AutomationName(searchBox, L.T("Search the whole disk"));
        var placeholder = Ui.Text(L.T("Search the whole disk"), 12.5, Theme.TertiaryText);
        placeholder.IsHitTestVisible = false;
        placeholder.Margin = new Thickness(30, 0, 0, 0);
        var glass = Ui.Icon(Ui.GSearch, Theme.SecondaryText, 12);
        glass.IsHitTestVisible = false;
        glass.HorizontalAlignment = HorizontalAlignment.Left;
        glass.Margin = new Thickness(10, 0, 0, 0);
        searchBox.TextChanged += (_, _) =>
        {
            placeholder.Visibility = searchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            model.SearchQuery = searchBox.Text;
        };
        searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { searchBox.Text = ""; e.Handled = true; }
        };
        var search = new Grid { VerticalAlignment = VerticalAlignment.Center };
        search.Children.Add(searchBox);
        search.Children.Add(placeholder);
        search.Children.Add(glass);

        layoutPicker = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0) };
        var layoutBorder = new Border
        {
            Child = layoutPicker, CornerRadius = new CornerRadius(7), BorderBrush = Theme.Separator,
            BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
            ToolTip = L.T("Show the map, the list, or both (Ctrl+1, Ctrl+2, Ctrl+3)"),
        };

        suggestionsButton = Ui.IconButton(Ui.GLightbulb, () => model.ShowsSuggestions = !model.ShowsSuggestions, "");
        suggestionsButton.Margin = new Thickness(8, 0, 0, 0);

        scanButton = new Button { Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 5, 12, 6) };
        scanButton.Click += (_, _) => { if (model.IsScanning) model.StopScan(); else model.StartScan(); };

        var left = Ui.Row(2, backButton, forwardButton, upButton);
        var right = Ui.Row(0, search, layoutBorder, suggestionsButton, scanButton);
        var bar = new DockPanel { LastChildFill = true, Margin = new Thickness(8, 6, 10, 6) };
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(left);
        bar.Children.Add(right);
        bar.Children.Add(subtitle);
        return new Border { Background = Theme.Toolbar, Child = bar, BorderBrush = Theme.Separator, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    void UpdateLayoutPicker()
    {
        layoutPicker.Children.Clear();
        foreach (var id in DetailLayout.All)
        {
            bool on = Settings.DetailLayout == id;
            var b = new Button
            {
                Content = Ui.Shape(DetailLayout.Icon(id), on ? Theme.OnAccent : Theme.Text),
                Template = Ui.FlatTemplate(6),
                Background = on ? Theme.Accent : Brushes.Transparent,
                Width = 34, Height = 26, Padding = new Thickness(0),
                ToolTip = DetailLayout.Title(id),
                IsEnabled = model.Root is not null,
            };
            Ui.AutomationName(b, DetailLayout.Title(id));
            b.Click += (_, _) => Settings.DetailLayout = id;
            layoutPicker.Children.Add(b);
        }
    }

    // MARK: - Menu

    Menu BuildMenu()
    {
        var menu = new Menu { Background = Theme.Toolbar, Padding = new Thickness(4, 2, 4, 0) };

        var file = new MenuItem { Header = L.T("_File") };
        file.SubmenuOpened += (_, e) =>
        {
            if (e.OriginalSource != file) return;
            file.Items.Clear();
            file.Items.Add(Ui.MenuItem(L.T("Scan Disk"), model.StartScan, "Ctrl+R", !model.IsScanning));
            file.Items.Add(Ui.MenuItem(L.T("Stop Scan"), model.StopScan, "Esc", model.IsScanning));
            var saved = new MenuItem { Header = L.T("Saved Scans"), IsEnabled = !model.IsScanning };
            if (model.SavedScans.Count == 0)
                saved.Items.Add(new MenuItem { Header = L.T("No saved scans yet"), IsEnabled = false });
            foreach (var entry in model.SavedScans)
            {
                var item = Ui.MenuItem(L.T("%@ — %@", Ui.DateTime(entry.Summary.Date), Bytes.Format(entry.Summary.Size)),
                                       () => model.OpenSavedScan(entry));
                item.IsCheckable = false;
                item.IsChecked = string.Equals(model.CurrentScanPath, entry.Path, StringComparison.OrdinalIgnoreCase);
                saved.Items.Add(item);
            }
            if (model.SavedScans.Count > 0)
            {
                saved.Items.Add(new Separator());
                saved.Items.Add(Ui.MenuItem(L.T("Delete Saved Scans…"), ConfirmDeleteScans));
            }
            file.Items.Add(saved);
            file.Items.Add(new Separator());
            file.Items.Add(Ui.MenuItem(L.T("Settings…"), () => ShowSettings(), "Ctrl+,"));
            if (!model.IsElevated)
                file.Items.Add(Ui.MenuItem(L.T("Restart as Administrator"), RestartAsAdministrator));
            file.Items.Add(new Separator());
            file.Items.Add(Ui.MenuItem(L.T("Exit"), Close, "Alt+F4"));
        };
        file.Items.Add(new MenuItem());

        var edit = new MenuItem { Header = L.T("_Edit") };
        edit.SubmenuOpened += (_, e) =>
        {
            if (e.OriginalSource != edit) return;
            edit.Items.Clear();
            edit.Items.Add(Ui.MenuItem(L.T("Search Disk…"), FocusSearch, "Ctrl+F"));
            edit.Items.Add(Ui.MenuItem(L.T("Clear Selection"), model.ClearSelection, null, model.EffectiveSelection.Count > 0));
        };
        edit.Items.Add(new MenuItem());

        var view = new MenuItem { Header = L.T("_View") };
        view.SubmenuOpened += (_, e) =>
        {
            if (e.OriginalSource != view) return;
            view.Items.Clear();
            view.Items.Add(Ui.MenuItem(model.ShowsSuggestions ? L.T("Hide Suggestions") : L.T("Show Suggestions"),
                                       () => model.ShowsSuggestions = !model.ShowsSuggestions, "Ctrl+Alt+S"));
            view.Items.Add(new Separator());
            for (int i = 0; i < DetailLayout.All.Length; i++)
            {
                var id = DetailLayout.All[i];
                var item = Ui.MenuItem(DetailLayout.Title(id), () => Settings.DetailLayout = id, $"Ctrl+{i + 1}");
                item.IsChecked = Settings.DetailLayout == id;
                view.Items.Add(item);
            }
            view.Items.Add(new Separator());
            var colors = new MenuItem { Header = L.T("Color Map By") };
            for (int i = 0; i < TreemapView.ColorModes.Length; i++)
            {
                var id = TreemapView.ColorModes[i];
                var item = Ui.MenuItem(TreemapView.ColorModeTitle(id), () => Settings.ColorMode = id, $"Ctrl+Alt+{i + 1}");
                item.IsChecked = Settings.ColorMode == id;
                colors.Items.Add(item);
            }
            view.Items.Add(colors);
        };
        view.Items.Add(new MenuItem());

        var go = new MenuItem { Header = L.T("_Go") };
        go.SubmenuOpened += (_, e) =>
        {
            if (e.OriginalSource != go) return;
            go.Items.Clear();
            go.Items.Add(Ui.MenuItem(L.T("Back"), model.GoBack, "Alt+Left", model.CanGoBack));
            go.Items.Add(Ui.MenuItem(L.T("Forward"), model.GoForward, "Alt+Right", model.CanGoForward));
            go.Items.Add(Ui.MenuItem(L.T("Enclosing Folder"), model.ZoomOut, "Alt+Up", model.CanGoUp));
            go.Items.Add(new Separator());
            go.Items.Add(Ui.MenuItem(L.T("Top of Disk"), model.GoToTop, "Ctrl+Shift+Up",
                                     model.Root is not null && !ReferenceEquals(model.Focus, model.Root)));
        };
        go.Items.Add(new MenuItem());

        var help = new MenuItem { Header = L.T("_Help") };
        help.Items.Add(Ui.MenuItem(L.T("Check for Updates…"), () => _ = updates.CheckAsync(announcingResult: true)));
        help.Items.Add(Ui.MenuItem("dutydesk.pro", () => WindowsPlatform.Open(AppInfo.Website)));
        help.Items.Add(new Separator());
        help.Items.Add(Ui.MenuItem(L.T("About %@", AppInfo.Name), () => ShowSettings(SettingsWindow.AboutTab)));

        menu.Items.Add(file);
        menu.Items.Add(edit);
        menu.Items.Add(view);
        menu.Items.Add(go);
        menu.Items.Add(help);
        return menu;
    }

    // MARK: - Keyboard

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        bool typing = Keyboard.FocusedElement is TextBox;

        if (mods == ModifierKeys.Control && key == Key.R) { model.StartScan(); e.Handled = true; }
        else if (mods == ModifierKeys.Control && key == Key.F) { FocusSearch(); e.Handled = true; }
        else if (mods == ModifierKeys.Control && key == Key.OemComma) { ShowSettings(); e.Handled = true; }
        else if (key == Key.Escape && model.IsScanning && !typing) { model.StopScan(); e.Handled = true; }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Alt) && key == Key.S)
        { model.ShowsSuggestions = !model.ShowsSuggestions; e.Handled = true; }
        else if (mods == ModifierKeys.Control && key is Key.D1 or Key.D2 or Key.D3 && model.Root is not null)
        { Settings.DetailLayout = DetailLayout.All[key - Key.D1]; e.Handled = true; }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Alt) && key is Key.D1 or Key.D2 or Key.D3)
        { Settings.ColorMode = TreemapView.ColorModes[key - Key.D1]; e.Handled = true; }
        else if (mods == ModifierKeys.Alt && key == Key.Left && !typing) { model.GoBack(); e.Handled = true; }
        else if (mods == ModifierKeys.Alt && key == Key.Right && !typing) { model.GoForward(); e.Handled = true; }
        else if (mods == ModifierKeys.Alt && key == Key.Up) { model.ZoomOut(); e.Handled = true; }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Up) { model.GoToTop(); e.Handled = true; }
        else if (mods == ModifierKeys.None && key == Key.BrowserBack) { model.GoBack(); e.Handled = true; }
        else if (mods == ModifierKeys.None && key == Key.BrowserForward) { model.GoForward(); e.Handled = true; }
    }

    void FocusSearch()
    {
        searchBox.Focus();
        searchBox.SelectAll();
    }

    // MARK: - Updating

    void OnModelChanged(ModelChange change)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => OnModelChanged(change)); return; }
        Update(change);
    }

    void Update(ModelChange change)
    {
        UpdateDetail();
        foreach (var v in views) v.Update(change);

        backButton.IsEnabled = model.CanGoBack;
        forwardButton.IsEnabled = model.CanGoForward;
        upButton.IsEnabled = model.CanGoUp;
        subtitle.Text = SubtitleText();
        scanButton.Content = Ui.Row(6,
            Ui.Icon(model.IsScanning ? Ui.GStop : Ui.GRefresh, Theme.Text, 12),
            Ui.Text(model.IsScanning ? L.T("Stop") : model.Root is null ? L.T("Scan") : L.T("Rescan"), 13));
        scanButton.ToolTip = model.IsScanning ? L.T("Stop scanning") : RescanHelp();
        suggestionsButton.ToolTip = model.ShowsSuggestions ? L.T("Hide Suggestions (Ctrl+Alt+S)") : L.T("Show Suggestions (Ctrl+Alt+S)");
        ((TextBlock)suggestionsButton.Content).Foreground = model.ShowsSuggestions ? Theme.Text : Theme.SecondaryText;
        suggestionsButton.Background = model.ShowsSuggestions ? Theme.Brush(Theme.Current.Text, 0.10) : Brushes.Transparent;
        if (!Equals(shownPicker, (Settings.DetailLayout, model.Root is not null)))
        {
            // Rebuilt only when it changes, so a click isn't lost to a button replaced mid-press.
            shownPicker = (Settings.DetailLayout, model.Root is not null);
            UpdateLayoutPicker();
        }

        bool shows = model.ShowsSuggestions;
        suggestionsPane.Visibility = shows ? Visibility.Visible : Visibility.Collapsed;
        suggestionsSplitter.Visibility = suggestionsPane.Visibility;
        suggestionsColumn.MinWidth = shows ? 260 : 0;
        suggestionsColumn.Width = shows ? new GridLength(suggestionsWidth) : new GridLength(0);
        if (!searchBox.IsKeyboardFocused && searchBox.Text != model.SearchQuery) searchBox.Text = model.SearchQuery;
    }

    /// <summary>Shows the welcome screen, the map, the list or the blocked folders, as the state asks.</summary>
    void UpdateDetail()
    {
        string mode;
        if (model.Root is null && model.IsOpeningScan) mode = "opening";
        else if (model.Root is null) mode = "welcome";
        else if (model.IsSearching) mode = "list"; // search results are a list, whatever the layout
        else if (model.SidebarSelection == SidebarItem.Blocked || model.SidebarSelection == SidebarItem.NotVisible) mode = "blocked";
        else mode = Settings.DetailLayout;
        if (mode == shownMode) return;
        shownMode = mode;

        Detach(treemap);
        Detach(list);
        detailHost.Content = mode switch
        {
            "opening" => new TextBlock
            {
                Text = L.T("Opening the last scan…"), Foreground = Theme.SecondaryText, FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
            "welcome" => welcome,
            "blocked" => blocked,
            "map" => treemap,
            "list" => list,
            _ => BothLayout(),
        };
    }

    Grid BothLayout()
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.3, GridUnitType.Star), MinHeight = 260 });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 180 });
        Grid.SetRow(treemap, 0);
        grid.Children.Add(treemap);
        var splitter = new GridSplitter
        {
            Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Theme.Separator,
            ResizeDirection = GridResizeDirection.Rows, Focusable = false,
            BorderBrush = Theme.Background, BorderThickness = new Thickness(0, 2, 0, 2),
        };
        Grid.SetRow(splitter, 1);
        grid.Children.Add(splitter);
        Grid.SetRow(list, 2);
        grid.Children.Add(list);
        return grid;
    }

    static void Detach(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel p: p.Children.Remove(element); break;
            case ContentControl c: c.Content = null; break;
            case Decorator d: d.Child = null; break;
        }
    }

    /// <summary>Live progress while scanning, otherwise when the scan ran and what it found.</summary>
    string SubtitleText()
    {
        if (model.IsScanning)
            return L.T("Scanning… %lld files · %@", model.Progress.Files, Bytes.Format(model.Progress.Bytes));
        if (model.Root is not { } root || model.ScannedAt is not { } at) return L.T("Not scanned yet");
        var time = at.Date == DateTime.Today ? Ui.Time(at) : Ui.DateTime(at);
        return L.T("Scanned %@ · %@ in %lld files", time, Bytes.Format(root.Size), root.FileCount);
    }

    string RescanHelp() => model.ScannedAt is { } at
        ? L.T("Scan again: last scan was %@ (Ctrl+R)", Ui.DateTime(at))
        : L.T("Scan the system drive (Ctrl+R)");

    // MARK: - Settings and theme

    void OnSettingChanged(string key)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => OnSettingChanged(key)); return; }
        switch (key)
        {
            case Settings.ThemeKey:
                ApplyTheme();
                break;
            case Settings.DetailLayoutKey:
                Update(ModelChange.Status);
                break;
            case Settings.ColorModeKey:
                Update(ModelChange.Focus);
                break;
            case Settings.LargeFileSizeKey or Settings.UnusedMonthsKey:
                model.SettingsChanged();
                break;
            case Settings.ShowsManagedKey:
                Update(ModelChange.Suggestions);
                break;
        }
    }

    void OnSystemPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color && Settings.Theme == "system")
            Dispatcher.BeginInvoke(ApplyTheme);
    }

    void ApplyTheme()
    {
        var before = Theme.Current;
        Theme.Apply(Application.Current);
        if (Theme.Current == before) return;
        Build();
        // Settings is open when the theme was picked there: show it again in the new colors.
        if (settingsWindow is { } open)
        {
            settingsWindow = null;
            open.Close();
            ShowSettings(1);
        }
    }

    SettingsWindow? settingsWindow;

    public void ShowSettings(int tab = 0)
    {
        if (settingsWindow is not null)
        {
            settingsWindow.SelectTab(tab);
            settingsWindow.Activate();
            return;
        }
        var created = new SettingsWindow(model, updates, this, tab) { Owner = this };
        created.Closed += (_, _) => { if (settingsWindow == created) settingsWindow = null; };
        settingsWindow = created;
        settingsWindow.Show();
    }

    // MARK: - Dialogs

    public void ConfirmDeleteScans()
    {
        int answer = Dialogs.Ask(this, L.T("Delete all saved scans?"),
            L.T("This removes Warren's saved copies of earlier scans. Nothing on your disk is touched."),
            new Dialogs.Choice(L.T("Cancel"), IsCancel: true),
            new Dialogs.Choice(L.T("Delete Saved Scans"), IsDefault: true, IsDestructive: true));
        if (answer == 1) model.DeleteAllSavedScans();
    }

    void ShowMissing(string name)
    {
        int answer = Dialogs.Ask(this, L.T("This file or folder was not found"),
            L.T("“%@” was moved or deleted since the scan. Rescan your system to see what's there now.", name),
            new Dialogs.Choice(L.T("OK"), IsCancel: true),
            new Dialogs.Choice(L.T("Rescan"), IsDefault: true));
        if (answer == 1) model.StartScan();
    }

    void AnnounceUpdate(ReleaseInfo release)
    {
        var notes = string.IsNullOrWhiteSpace(release.Notes) ? "" : "\n\n" + release.Notes;
        int answer = Dialogs.Ask(this, L.T("A new version of %@ is available", AppInfo.Name),
            L.T("You have version %@.", AppInfo.Version) + notes,
            new Dialogs.Choice(L.T("Later"), IsCancel: true),
            new Dialogs.Choice(L.T("Get Version %@", release.Version), IsDefault: true));
        if (answer == 1) WindowsPlatform.Open(release.Url);
    }

    public void RestartAsAdministrator()
    {
        SavePlacement();
        if (!WindowsPlatform.RestartAsAdministrator())
            Dialogs.Tell(this, L.T("Warren is still running as you"),
                         L.T("Windows didn't start Warren as administrator, so some folders stay hidden from the scan."));
    }

    // MARK: - Window placement

    internal sealed record Placement(double Left, double Top, double Width, double Height, bool Maximized);

    void RestorePlacement()
    {
        var p = Settings.Get<Placement?>(Settings.WindowKey, null);
        if (p is null || p.Width < MinWidth || p.Height < MinHeight) { WindowStartupLocation = WindowStartupLocation.CenterScreen; return; }
        // Only where some of the window is still on a screen.
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                              SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!screen.IntersectsWith(new Rect(p.Left, p.Top, p.Width, p.Height))) { WindowStartupLocation = WindowStartupLocation.CenterScreen; return; }
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = p.Left; Top = p.Top; Width = p.Width; Height = p.Height;
        if (p.Maximized) WindowState = WindowState.Maximized;
    }

    void SavePlacement()
    {
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (r.IsEmpty) return;
        Settings.Set(Settings.WindowKey, new Placement(r.Left, r.Top, r.Width, r.Height, WindowState == WindowState.Maximized));
    }
}
