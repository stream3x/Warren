using System.Text.Json;
using System.Text.Json.Nodes;

namespace Warren;

/// <summary>The app's name, version and website, as shown in About and used by the update check.</summary>
public static class AppInfo
{
    public const string Name = "DutyDesk Warren";
    public const string Website = "https://dutydesk.pro/";
    /// <summary>Where the update check reads the newest Windows version. Served by the dutydesk.pro website.</summary>
    public const string UpdateFeed = "https://dutydesk.pro/downloads/warren/latest-windows.json";

    /// <summary>e.g. "0.4.0", from the app's assembly. "dev" in tests.</summary>
    public static string Version { get; set; } = "dev";
    public static int Build { get; set; }

    /// <summary>Keeps a file path left to right inside right-to-left text (Hebrew, Arabic).</summary>
    public static string IsolatedLeftToRight(this string text) => "⁦" + text + "⁩";
}

/// <summary>
/// Settings, kept as JSON in %APPDATA%\DutyDesk\Warren\settings.json. Each value reads the file's
/// copy in memory and writes the file at once when changed.
/// </summary>
public static class Settings
{
    public static string Folder { get; set; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DutyDesk", "Warren");

    static JsonObject? values;
    static readonly object gate = new();

    /// <summary>Raised on the thread that changed a setting.</summary>
    public static event Action<string>? Changed;

    static string FilePath => System.IO.Path.Combine(Folder, "settings.json");

    static JsonObject Values
    {
        get
        {
            if (values is not null) return values;
            try { values = JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject; }
            catch (Exception) { }
            return values ??= new JsonObject();
        }
    }

    /// <summary>Forgets the cached copy (tests switch folders).</summary>
    public static void Reload()
    {
        lock (gate) values = null;
    }

    public static T Get<T>(string key, T fallback)
    {
        lock (gate)
        {
            try { return Values[key] is { } node ? node.Deserialize<T>() ?? fallback : fallback; }
            catch (Exception) { return fallback; }
        }
    }

    public static void Set<T>(string key, T value)
    {
        lock (gate)
        {
            Values[key] = value is null ? null : JsonSerializer.SerializeToNode(value);
            Save();
        }
        Changed?.Invoke(key);
    }

    public static void Remove(string key)
    {
        lock (gate)
        {
            Values.Remove(key);
            Save();
        }
        Changed?.Invoke(key);
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, Values.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception) { /* settings are a convenience; never fail an action over them */ }
    }

    // Keys, in one place so views and the model agree.
    public const string ScanOnLaunchKey = "scanOnLaunch";
    public const string LargeFileSizeKey = "largeFileSize";
    public const string UnusedMonthsKey = "unusedMonths";
    public const string ThemeKey = "theme";
    public const string OpenLastScanKey = "openLastScan";
    public const string KeptScansKey = "keptScans";
    public const string CheckForUpdatesKey = "checkForUpdates";
    public const string LastUpdateCheckKey = "lastUpdateCheck";
    public const string HiddenSuggestionsKey = "hiddenSuggestions";
    public const string DetailLayoutKey = "detailLayout";
    public const string ColorModeKey = "treemapColorMode";
    public const string ShowsManagedKey = "showsManagedSuggestions";
    public const string LanguageKey = "language";
    public const string WindowKey = "window";

    public static bool ScanOnLaunch { get => Get(ScanOnLaunchKey, false); set => Set(ScanOnLaunchKey, value); }
    public static long LargeFileSize { get => Get(LargeFileSizeKey, 500_000_000L); set => Set(LargeFileSizeKey, value); }
    public static int UnusedMonths { get => Get(UnusedMonthsKey, 12); set => Set(UnusedMonthsKey, value); }
    public static string Theme { get => Get(ThemeKey, "warren"); set => Set(ThemeKey, value); }
    public static bool OpenLastScan { get => Get(OpenLastScanKey, true); set => Set(OpenLastScanKey, value); }
    public static int KeptScans { get => Get(KeptScansKey, 10); set => Set(KeptScansKey, value); }
    public static bool CheckForUpdates { get => Get(CheckForUpdatesKey, true); set => Set(CheckForUpdatesKey, value); }
    public static DateTime? LastUpdateCheck { get => Get<DateTime?>(LastUpdateCheckKey, null); set => Set(LastUpdateCheckKey, value); }
    public static string DetailLayout { get => Get(DetailLayoutKey, "both"); set => Set(DetailLayoutKey, value); }
    public static string ColorMode { get => Get(ColorModeKey, "folders"); set => Set(ColorModeKey, value); }
    public static bool ShowsManagedSuggestions { get => Get(ShowsManagedKey, true); set => Set(ShowsManagedKey, value); }
    /// <summary>Warren's own language; null follows Windows.</summary>
    public static string? Language { get => Get<string?>(LanguageKey, null); set { if (value is null) Remove(LanguageKey); else Set(LanguageKey, value); } }
}
