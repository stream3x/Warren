namespace Warren;

/// <summary>The app's name, version and website, as shown in About and used by the update check.</summary>
public static class AppInfo
{
    public const string Name = "DutyDesk Warren";
    public const string Website = "https://dutydesk.pro/";
    /// <summary>Where the update check reads the newest Linux version. Served by the dutydesk.pro website.</summary>
    public const string UpdateFeed = "https://dutydesk.pro/downloads/warren/latest-linux.json";
    /// <summary>How the update check introduces itself to the website.</summary>
    public const string UserAgent = "DutyDesk-Warren-Linux";

    /// <summary>e.g. "0.4.1", from the app's assembly. "dev" in tests.</summary>
    public static string Version { get; set; } = "dev";
    public static int Build { get; set; }

    /// <summary>Keeps a file path left to right inside right-to-left text (Hebrew, Arabic).</summary>
    public static string IsolatedLeftToRight(this string text) => "\u2066" + text + "\u2069";
}
