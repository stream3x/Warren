using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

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

    public static string Icon(string id) => id switch
    {
        "map" => Icons.LayoutMap,
        "list" => Icons.LayoutList,
        _ => Icons.LayoutBoth,
    };
}

public sealed class MainWindow : Window
{
    protected override Type StyleKeyOverride => typeof(Window);

    readonly AppModel model;
    readonly UpdateChecker updates;
    readonly List<IModelView> views = new();

    Menu menu = null!;
    TreemapView treemap = null!;
    ItemListView list = null!;
    BlockedFoldersView blocked = null!;
    WelcomeView welcome = null!;
    Panel detailHost = null!;
    ColumnDefinition suggestionsColumn = null!;
    GridSplitter suggestionsSplitter = null!;
    Border suggestionsPane = null!;
    TextBlock subtitle = null!;
    TextBox searchBox = null!;
    ContentControl layoutPicker = null!;
    Button scanButton = null!, backButton = null!, forwardButton = null!, upButton = null!, suggestionsButton = null!;
    double suggestionsWidth = 300;
    object? shownPicker, shownScanButton;
    string shownMode = "";
    PixelPoint normalPosition;
    Size normalSize;

    public MainWindow(AppModel model, UpdateChecker updates)
    {
        this.model = model;
        this.updates = updates;
        Title = AppInfo.Name;
        MinWidth = 1000;
        MinHeight = 600;
        Width = 1320;
        Height = 840;
        Icon = new WindowIcon(Ui.AppIcon);
        FlowDirection = Ui.Direction;
        RestorePlacement();

        model.Changed += change => OnUi(() => Update(change));
        model.ItemMissing += ShowMissing;
        model.Revealed += node =>
        {
            // "Show in List" from the map needs a list to show it in.
            if (Settings.DetailLayout == "map") Settings.DetailLayout = "both";
            list.Reveal(node);
        };
        updates.Changed += () => OnUi(() => Update(ModelChange.Status));
        updates.Announce = release => OnUi(() => AnnounceUpdate(release));
        updates.Tell = (title, message) => OnUi(() => _ = Dialogs.Tell(this, title, message));
        Settings.Changed += key => OnUi(() => OnSettingChanged(key));
        if (Application.Current!.PlatformSettings is { } desktop)
            desktop.ColorValuesChanged += (_, _) => { if (Settings.Theme == "system") OnUi(ApplyTheme); };

        Build();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        Activated += (_, _) =>
        {
            model.RefreshPermissions();
            // The person may have emptied the trash or cleaned up in another app.
            model.RefreshAfterReturning();
        };
        PositionChanged += (_, _) => NotePlacement();
        Resized += (_, _) => NotePlacement();
        Closing += (_, _) => SavePlacement();
        Opened += (_, _) =>
        {
            // Settings › General: show the last saved scan, and scan again if asked to.
            model.OpenLatestSavedScan();
            updates.CheckIfDue();
            if (Settings.ScanOnLaunch && !model.IsScanning) model.StartScan();
        };
    }

    static void OnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

    // MARK: - Building

    /// <summary>Builds the window's contents; done again when the theme changes.</summary>
    void Build()
    {
        views.Clear();
        Background = Skin.Background;
        Foreground = Skin.Text;

        var sidebar = new SidebarView(model);
        var header = new DiskHeaderView(model);
        treemap = new TreemapView(model);
        list = new ItemListView(model);
        var suggestions = new SuggestionsView(model, this);
        blocked = new BlockedFoldersView(model, this);
        var tray = new SelectionTray(model, this);
        welcome = new WelcomeView(model, this);
        views.AddRange([sidebar, header, treemap, list, suggestions, blocked, tray, welcome]);

        detailHost = new Panel();
        suggestionsPane = new Border { Background = Skin.Panel, Child = suggestions };
        suggestionsSplitter = Splitter();
        suggestionsColumn = new ColumnDefinition(suggestionsWidth, GridUnitType.Pixel) { MaxWidth = 420 };
        var grid = new Grid
        {
            ColumnDefinitions =
            [
                new ColumnDefinition(SidebarWidth(), GridUnitType.Pixel) { MinWidth = 220, MaxWidth = 380 },
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 420 },
                new ColumnDefinition(GridLength.Auto),
                suggestionsColumn,
            ],
            Children =
            {
                sidebar,
                Splitter().At(column: 1),
                Ui.Dock(header.Margin(16, 12, 16, 12).Docked(Dock.Top), Ui.HLine().Docked(Dock.Top), tray.Docked(Dock.Bottom), detailHost).At(column: 2),
                suggestionsSplitter.At(column: 3),
                suggestionsPane.At(column: 4),
            },
        };
        suggestionsSplitter.DragCompleted += (_, _) =>
        {
            if (suggestionsColumn.ActualWidth > 0) suggestionsWidth = Math.Max(260, suggestionsColumn.ActualWidth);
        };

        shownMode = "";
        shownPicker = shownScanButton = null;
        Content = Ui.Dock(BuildMenu().Docked(Dock.Top), BuildToolbar().Docked(Dock.Top), grid);
        Update(ModelChange.All);
    }

    /// <summary>One visible pixel, with a wider strip to grab.</summary>
    static GridSplitter Splitter(bool horizontal = false)
    {
        var s = new GridSplitter
        {
            Background = Skin.Separator, Focusable = false, ZIndex = 1, MinWidth = 0, MinHeight = 0,
            ResizeDirection = horizontal ? GridResizeDirection.Rows : GridResizeDirection.Columns,
        };
        if (horizontal) s.Height = 4; else s.Width = 4;
        return s;
    }

    /// <summary>Wide enough for the longest sidebar label in the app's language.</summary>
    static double SidebarWidth()
    {
        var titles = new[] { SidebarItem.All, SidebarItem.LargeFiles, SidebarItem.OldFiles, SidebarItem.Worktrees }
            .Select(i => i.Title).Concat(GroupInfo.All.Select(g => g.Title()));
        double widest = titles.Max(t => new FormattedText(t, L.Culture, FlowDirection.LeftToRight, new Typeface(Ui.TextFont), 13.5, Brushes.Black).Width);
        return Math.Min(330, Math.Max(250, Math.Ceiling(widest) + 140));
    }

    /// <summary>A text field with an icon and a hint; Esc empties it.</summary>
    public static TextBox Field(string hint, string icon)
    {
        var box = new TextBox
        {
            Width = 240, Watermark = hint, MinHeight = 0, Height = 30, Padding = new Thickness(6, 4), FontSize = 12.5,
            CornerRadius = new CornerRadius(6), VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            InnerLeftContent = Ui.Icon(icon, Skin.SecondaryText, 15).Margin(8),
        }.Named(hint);
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !string.IsNullOrEmpty(box.Text)) { box.Text = ""; e.Handled = true; }
        };
        return box;
    }

    Border BuildToolbar()
    {
        backButton = Ui.IconButton(Icons.Back, model.GoBack, L.T("Back (Alt+Left)"));
        forwardButton = Ui.IconButton(Icons.Forward, model.GoForward, L.T("Forward (Alt+Right)"));
        upButton = Ui.IconButton(Icons.Up, model.ZoomOut, L.T("Enclosing folder (Alt+Up)"));
        subtitle = Ui.Text("", 12.5, Skin.SecondaryText, trimming: true).Margin(12, 0, 12);
        searchBox = Field(L.T("Search the whole disk"), Icons.Search);
        searchBox.TextChanged += (_, _) => model.SearchQuery = searchBox.Text ?? "";
        layoutPicker = new ContentControl();
        suggestionsButton = Ui.IconButton(Icons.Bulb, () => model.ShowsSuggestions = !model.ShowsSuggestions, "");
        scanButton = Ui.Button("", () => { if (model.IsScanning) model.StopScan(); else model.StartScan(); });
        return new Border
        {
            Background = Skin.Toolbar, BorderBrush = Skin.Separator, BorderThickness = new Thickness(0, 0, 0, 1),
            Child = Ui.Dock(Ui.Row(2, backButton, forwardButton, upButton).Docked(Dock.Left),
                            Ui.Row(10, searchBox, layoutPicker, suggestionsButton, scanButton).Docked(Dock.Right), subtitle).Margin(8, 6, 10, 6),
        };
    }

    // MARK: - Menu

    Menu BuildMenu()
    {
        menu = new Menu { Background = Skin.Toolbar, Foreground = Skin.Text, Height = 30 };

        // Filled when opened, so it always shows the state of the moment.
        void Add(string title, Action<ItemCollection> fill)
        {
            var top = new MenuItem { Header = title };
            fill(top.Items);
            top.SubmenuOpened += (_, e) =>
            {
                if (!ReferenceEquals(e.Source, top)) return;
                top.Items.Clear();
                fill(top.Items);
            };
            menu.Items.Add(top);
        }
        static KeyGesture Ctrl(Key key, KeyModifiers more = KeyModifiers.None) => new(key, KeyModifiers.Control | more);
        static KeyGesture Alt(Key key) => new(key, KeyModifiers.Alt);

        Add(L.T("_File"), items =>
        {
            items.Add(Ui.MenuItem(L.T("Scan Disk"), model.StartScan, Ctrl(Key.R), !model.IsScanning));
            items.Add(Ui.MenuItem(L.T("Stop Scan"), model.StopScan, new KeyGesture(Key.Escape), model.IsScanning));
            if (!model.IsElevated)
                items.Add(Ui.MenuItem(L.T("Include Protected Folders…"), IncludeProtectedFolders, enabled: !model.IsScanning));
            var saved = new MenuItem { Header = L.T("Saved Scans"), IsEnabled = !model.IsScanning };
            if (model.SavedScans.Count == 0) saved.Items.Add(new MenuItem { Header = L.T("No saved scans yet"), IsEnabled = false });
            foreach (var entry in model.SavedScans)
                saved.Items.Add(Ui.MenuItem(L.T("%@ — %@", Ui.DateTime(entry.Summary.Date), Bytes.Format(entry.Summary.Size)),
                                            () => model.OpenSavedScan(entry), on: model.CurrentScanPath == entry.Path));
            if (model.SavedScans.Count > 0)
            {
                saved.Items.Add(new Separator());
                saved.Items.Add(Ui.MenuItem(L.T("Delete Saved Scans…"), ConfirmDeleteScans));
            }
            items.Add(saved);
            items.Add(new Separator());
            items.Add(Ui.MenuItem(L.T("Settings…"), () => ShowSettings(), Ctrl(Key.OemComma)));
            items.Add(new Separator());
            items.Add(Ui.MenuItem(L.T("Exit"), Close, Ctrl(Key.Q)));
        });
        Add(L.T("_Edit"), items =>
        {
            items.Add(Ui.MenuItem(L.T("Search Disk…"), FocusSearch, Ctrl(Key.F)));
            items.Add(Ui.MenuItem(L.T("Clear Selection"), model.ClearSelection, null, model.EffectiveSelection.Count > 0));
        });
        Add(L.T("_View"), items =>
        {
            items.Add(Ui.MenuItem(model.ShowsSuggestions ? L.T("Hide Suggestions") : L.T("Show Suggestions"),
                                  () => model.ShowsSuggestions = !model.ShowsSuggestions, Ctrl(Key.S, KeyModifiers.Alt)));
            items.Add(new Separator());
            for (int i = 0; i < DetailLayout.All.Length; i++)
            {
                var id = DetailLayout.All[i];
                items.Add(Ui.MenuItem(DetailLayout.Title(id), () => Settings.DetailLayout = id, Ctrl(Key.D1 + i), on: Settings.DetailLayout == id));
            }
            items.Add(new Separator());
            var colors = new MenuItem { Header = L.T("Color Map By") };
            for (int i = 0; i < TreemapView.ColorModes.Length; i++)
            {
                var id = TreemapView.ColorModes[i];
                colors.Items.Add(Ui.MenuItem(TreemapView.ColorModeTitle(id), () => Settings.ColorMode = id, Ctrl(Key.D1 + i, KeyModifiers.Alt), on: Settings.ColorMode == id));
            }
            items.Add(colors);
        });
        Add(L.T("_Go"), items =>
        {
            items.Add(Ui.MenuItem(L.T("Back"), model.GoBack, Alt(Key.Left), model.CanGoBack));
            items.Add(Ui.MenuItem(L.T("Forward"), model.GoForward, Alt(Key.Right), model.CanGoForward));
            items.Add(Ui.MenuItem(L.T("Enclosing Folder"), model.ZoomOut, Alt(Key.Up), model.CanGoUp));
            items.Add(new Separator());
            items.Add(Ui.MenuItem(L.T("Top of Disk"), model.GoToTop, Ctrl(Key.Up, KeyModifiers.Shift),
                                  model.Root is not null && !ReferenceEquals(model.Focus, model.Root)));
        });
        Add(L.T("_Help"), items =>
        {
            items.Add(Ui.MenuItem(L.T("Check for Updates…"), () => _ = updates.CheckAsync(announcingResult: true)));
            items.Add(Ui.MenuItem("dutydesk.pro", () => LinuxPlatform.Open(AppInfo.Website)));
            items.Add(new Separator());
            items.Add(Ui.MenuItem(L.T("About %@", AppInfo.Name), () => ShowSettings(SettingsWindow.AboutTab)));
        });
        return menu;
    }

    // MARK: - Keyboard

    void OnKey(object? sender, KeyEventArgs e)
    {
        const KeyModifiers ctrl = KeyModifiers.Control, alt = KeyModifiers.Alt, shift = KeyModifiers.Shift;
        bool typing = FocusManager?.GetFocusedElement() is TextBox;
        bool digit = e.Key is Key.D1 or Key.D2 or Key.D3;
        Action? action = (e.KeyModifiers, e.Key) switch
        {
            (ctrl, Key.R) => model.StartScan,
            (ctrl, Key.F) => FocusSearch,
            (ctrl, Key.OemComma) => () => ShowSettings(),
            (ctrl, Key.Q) => Close,
            (ctrl | alt, Key.S) => () => model.ShowsSuggestions = !model.ShowsSuggestions,
            (ctrl, _) when digit && model.Root is not null => () => Settings.DetailLayout = DetailLayout.All[e.Key - Key.D1],
            (ctrl | alt, _) when digit => () => Settings.ColorMode = TreemapView.ColorModes[e.Key - Key.D1],
            (alt, Key.Left) when !typing => model.GoBack,
            (alt, Key.Right) when !typing => model.GoForward,
            (alt, Key.Up) => model.ZoomOut,
            (ctrl | shift, Key.Up) => model.GoToTop,
            (KeyModifiers.None, Key.BrowserBack) => model.GoBack,
            (KeyModifiers.None, Key.BrowserForward) => model.GoForward,
            (KeyModifiers.None, Key.Escape) when model.IsScanning && !typing => model.StopScan,
            _ => null,
        };
        if (action is null) return;
        e.Handled = true;
        usedAlt = e.KeyModifiers.HasFlag(alt);
        action();
    }

    bool usedAlt;

    /// <summary>Alt on its own goes to the menu bar, but not when it was held for a shortcut such as Alt+Left.</summary>
    void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.LeftAlt or Key.RightAlt) || !usedAlt) return;
        usedAlt = false;
        Dispatcher.UIThread.Post(() => menu.Close());
    }

    void FocusSearch()
    {
        searchBox.Focus();
        searchBox.SelectAll();
    }

    // MARK: - Updating

    void Update(ModelChange change)
    {
        UpdateDetail();
        foreach (var v in views) v.Update(change);

        backButton.IsEnabled = model.CanGoBack;
        forwardButton.IsEnabled = model.CanGoForward;
        upButton.IsEnabled = model.CanGoUp;
        subtitle.Text = SubtitleText();

        // Rebuilt only when they change, so a click isn't lost to a button replaced mid-press.
        var scanState = (model.IsScanning, model.Root is null, model.ScannedAt);
        if (!Equals(shownScanButton, scanState))
        {
            shownScanButton = scanState;
            scanButton.Content = Ui.Row(6, Ui.Icon(model.IsScanning ? Icons.Stop : Icons.Refresh, Skin.Text, 15),
                Ui.Text(model.IsScanning ? L.T("Stop") : model.Root is null ? L.T("Scan") : L.T("Rescan"), 13));
            scanButton.Tip(model.IsScanning ? L.T("Stop scanning") : model.ScannedAt is { } at
                ? L.T("Scan again: last scan was %@ (Ctrl+R)", Ui.DateTime(at)) : L.T("Scan the system drive (Ctrl+R)"));
        }
        var picker = (Settings.DetailLayout, model.Root is not null);
        if (!Equals(shownPicker, picker))
        {
            shownPicker = picker;
            layoutPicker.Content = Ui.Segments(DetailLayout.All.Select(id => (id,
                    (object)Ui.Icon(DetailLayout.Icon(id), id == Settings.DetailLayout ? Skin.OnAccent : Skin.Text, 17), DetailLayout.Title(id))),
                Settings.DetailLayout, id => Settings.DetailLayout = id, L.T("Show the map, the list, or both (Ctrl+1, Ctrl+2, Ctrl+3)"));
            layoutPicker.IsEnabled = model.Root is not null;
        }

        bool shows = model.ShowsSuggestions;
        var hint = shows ? L.T("Hide Suggestions (Ctrl+Alt+S)") : L.T("Show Suggestions (Ctrl+Alt+S)");
        suggestionsButton.Named(hint).Tip(hint);
        suggestionsButton.Background = shows ? Skin.Brush(Skin.Current.Text, 0.10) : Brushes.Transparent;
        if (shows != suggestionsPane.IsVisible || suggestionsColumn.MinWidth == 0 && shows)
        {
            suggestionsPane.IsVisible = suggestionsSplitter.IsVisible = shows;
            suggestionsColumn.MinWidth = shows ? 260 : 0;
            suggestionsColumn.Width = new GridLength(shows ? suggestionsWidth : 0);
        }
        if (!searchBox.IsFocused && (searchBox.Text ?? "") != model.SearchQuery) searchBox.Text = model.SearchQuery;
    }

    /// <summary>Shows the welcome screen, the map, the list or the blocked folders, as the state asks.</summary>
    void UpdateDetail()
    {
        string mode = model.Root is null ? model.IsOpeningScan ? "opening" : "welcome"
            : model.IsSearching ? "list" // search results are a list, whatever the layout
            : model.SidebarSelection == SidebarItem.Blocked || model.SidebarSelection == SidebarItem.NotVisible ? "blocked"
            : Settings.DetailLayout;
        if (mode == shownMode) return;
        shownMode = mode;

        foreach (var view in new Control[] { treemap, list }) (view.Parent as Panel)?.Children.Remove(view);
        detailHost.Children.Clear();
        detailHost.Children.Add(mode switch
        {
            "opening" => Opening(),
            "welcome" => welcome,
            "blocked" => blocked,
            "map" => treemap,
            "list" => list,
            _ => new Grid
            {
                RowDefinitions =
                [
                    new RowDefinition(1.3, GridUnitType.Star) { MinHeight = 200 }, new RowDefinition(GridLength.Auto),
                    new RowDefinition(1, GridUnitType.Star) { MinHeight = 160 },
                ],
                Children = { treemap.At(row: 0), Splitter(horizontal: true).At(row: 1), list.At(row: 2) },
            },
        });
    }

    static TextBlock Opening()
    {
        var t = Ui.Text(L.T("Opening the last scan…"), 14, Skin.SecondaryText);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        return t;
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

    // MARK: - Settings and theme

    void OnSettingChanged(string key)
    {
        switch (key)
        {
            case Settings.ThemeKey: ApplyTheme(); break;
            case Settings.DetailLayoutKey: Update(ModelChange.Status); break;
            case Settings.ColorModeKey: Update(ModelChange.Focus); break;
            case Settings.LargeFileSizeKey or Settings.UnusedMonthsKey: model.SettingsChanged(); break;
            case Settings.ShowsManagedKey: Update(ModelChange.Suggestions); break;
        }
    }

    void ApplyTheme()
    {
        var before = Skin.Current;
        Skin.Apply(Application.Current!);
        if (Skin.Current == before) return;
        Build();
        settingsWindow?.Build();
    }

    SettingsWindow? settingsWindow;

    public void ShowSettings(int tab = 0)
    {
        if (settingsWindow is null)
        {
            settingsWindow = new SettingsWindow(model, updates, this);
            settingsWindow.Closed += (_, _) => settingsWindow = null;
            settingsWindow.Show(this);
        }
        settingsWindow.SelectTab(tab);
        settingsWindow.Activate();
    }

    // MARK: - Protected folders

    bool askingForPermission;

    /// <summary>Asks for an administrator's permission to read every folder's size, then scans again.</summary>
    public async void IncludeProtectedFolders()
    {
        if (askingForPermission || model.IsScanning) return;
        askingForPermission = true;
        try
        {
            if (await AdminLister.StartAsync() is { } helper)
            {
                DirectoryListers.Admin?.Dispose();
                DirectoryListers.Admin = helper;
                model.StartScan();
            }
            else
                await Dialogs.Tell(this, L.T("Protected folders stay hidden"),
                                   L.T("Warren didn't get an administrator's permission, so some folders stay hidden from the scan."));
        }
        finally { askingForPermission = false; }
    }

    // MARK: - Dialogs

    public async void ConfirmDeleteScans()
    {
        int answer = await Dialogs.Ask((Window?)settingsWindow ?? this, L.T("Delete all saved scans?"),
            L.T("This removes Warren's saved copies of earlier scans. Nothing on your disk is touched."),
            new Dialogs.Choice(L.T("Cancel"), IsCancel: true),
            new Dialogs.Choice(L.T("Delete Saved Scans"), IsDefault: true, IsDestructive: true));
        if (answer == 1) model.DeleteAllSavedScans();
    }

    async void ShowMissing(string name)
    {
        int answer = await Dialogs.Ask(this, L.T("This file or folder was not found"),
            L.T("“%@” was moved or deleted since the scan. Rescan your system to see what's there now.", name),
            new Dialogs.Choice(L.T("OK"), IsCancel: true),
            new Dialogs.Choice(L.T("Rescan"), IsDefault: true));
        if (answer == 1) model.StartScan();
    }

    async void AnnounceUpdate(ReleaseInfo release)
    {
        var notes = string.IsNullOrWhiteSpace(release.Notes) ? "" : "\n\n" + release.Notes;
        int answer = await Dialogs.Ask(this, L.T("A new version of %@ is available", AppInfo.Name),
            L.T("You have version %@.", AppInfo.Version) + notes,
            new Dialogs.Choice(L.T("Later"), IsCancel: true),
            new Dialogs.Choice(L.T("Get Version %@", release.Version), IsDefault: true));
        if (answer == 1) LinuxPlatform.Open(release.Url);
    }

    // MARK: - Window placement

    internal sealed record Placement(int Left, int Top, double Width, double Height, bool Maximized);

    void RestorePlacement()
    {
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (Settings.Get<Placement?>(Settings.WindowKey, null) is not { } p || p.Width < MinWidth || p.Height < MinHeight) return;
        Width = p.Width;
        Height = p.Height;
        normalSize = new Size(p.Width, p.Height);
        normalPosition = new PixelPoint(p.Left, p.Top);
        // Only where some of the window is still on a screen.
        if (Screens.All.Any(s => s.Bounds.Contains(new PixelPoint(p.Left + 100, p.Top + 40))))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = normalPosition;
        }
        if (p.Maximized) WindowState = WindowState.Maximized;
    }

    void NotePlacement()
    {
        if (WindowState != WindowState.Normal || !IsVisible) return;
        normalPosition = Position;
        normalSize = ClientSize;
    }

    void SavePlacement()
    {
        if (normalSize.Width <= 0) return;
        Settings.Set(Settings.WindowKey, new Placement(normalPosition.X, normalPosition.Y, normalSize.Width, normalSize.Height,
                                                       WindowState == WindowState.Maximized));
    }
}
