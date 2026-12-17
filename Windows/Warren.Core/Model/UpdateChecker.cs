using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Warren;

/// <summary>What the website says about the newest version (latest-windows.json).</summary>
public sealed record ReleaseInfo(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("build")] int? Build,
    /// <summary>The page to get the new version from.</summary>
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("notes")] string? Notes);

/// <summary>Checks dutydesk.pro for a newer version: once a day at launch when allowed, or when asked.</summary>
public sealed class UpdateChecker
{
    public enum Status { Idle, Checking, UpToDate, Available, Failed }

    public Status State { get; private set; } = Status.Idle;
    public ReleaseInfo? Release { get; private set; }
    public DateTime? LastChecked { get; private set; } = Settings.LastUpdateCheck;

    /// <summary>Raised on the calling thread after each change of state.</summary>
    public event Action? Changed;

    /// <summary>Shown by the app: a newer version, or (when asked to) that there's nothing new or the check failed.</summary>
    public Action<ReleaseInfo>? Announce { get; set; }
    public Action<string, string>? Tell { get; set; }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>At launch: checks quietly if allowed and the last check was more than a day ago.</summary>
    public void CheckIfDue()
    {
        if (!Settings.CheckForUpdates) return;
        if (LastChecked is { } last && DateTime.UtcNow - last < TimeSpan.FromHours(24)) return;
        _ = CheckAsync(quietly: true);
    }

    /// <summary>
    /// <paramref name="quietly"/>: only speak up when there is a newer version (the launch check).
    /// <paramref name="announcingResult"/>: also say so when there's nothing new or the check failed (the menu item).
    /// </summary>
    public async Task CheckAsync(bool quietly = false, bool announcingResult = false)
    {
        if (State == Status.Checking) return;
        State = Status.Checking;
        Changed?.Invoke();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, AppInfo.UpdateFeed);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("DutyDesk-Warren-Windows", AppInfo.Version));
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            using var response = await Http.SendAsync(request);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException(response.StatusCode.ToString());
            var release = JsonSerializer.Deserialize<ReleaseInfo>(await response.Content.ReadAsStringAsync())
                          ?? throw new JsonException("empty");
            LastChecked = DateTime.UtcNow;
            Settings.LastUpdateCheck = LastChecked;
            if (IsNewer(release, AppInfo.Version, AppInfo.Build))
            {
                Release = release;
                State = Status.Available;
                Changed?.Invoke();
                Announce?.Invoke(release);
            }
            else
            {
                State = Status.UpToDate;
                Changed?.Invoke();
                if (announcingResult)
                    Tell?.Invoke(L.T("You have the latest version"),
                                 L.T("%@ %@ is the newest version.", AppInfo.Name, AppInfo.Version));
            }
        }
        catch (Exception)
        {
            State = quietly ? Status.Idle : Status.Failed;
            Changed?.Invoke();
            if (announcingResult)
                Tell?.Invoke(L.T("Couldn't check for updates"),
                             L.T("dutydesk.pro couldn't be reached. Check your connection and try again."));
        }
    }

    /// <summary>Compares "1.2.10" with "1.2.9" part by part; the build number breaks ties.</summary>
    public static bool IsNewer(ReleaseInfo release, string version, int build)
    {
        if (version == "dev") return false;
        var a = release.Version.Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        var b = version.Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return (release.Build ?? 0) > build;
    }
}
