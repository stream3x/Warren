namespace Warren;

/// <summary>
/// Decides which group and safety label a folder gets.
/// Rules are plain data so new tools can be added without touching the scanner.
/// A rule is checked when the scanner reaches that exact folder; everything below inherits it
/// unless a deeper rule matches (for example AppData\Local\Temp inside AppData).
/// Paths compare without regard to case, as Windows does.
/// </summary>
public sealed class Classifier
{
    /// <summary>The name of the current user's folder in C:\Users.</summary>
    public string CurrentUser { get; }

    public Classifier(string? currentUser = null)
    {
        CurrentUser = currentUser ?? UserFolderName(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);
    }

    /// <summary>
    /// The user's folder isn't always named after the account: renaming an account leaves its folder
    /// alone, and Windows can add the PC or domain name (C:\Users\alex.OFFICE). Going by the account
    /// name there would take the user's own files for someone else's.
    /// </summary>
    public static string UserFolderName(string profile, string userName)
        => Components(profile) is [var users, var folder] && users.Equals("Users", StringComparison.OrdinalIgnoreCase)
            ? folder : userName;

    static Dictionary<string, (CleanupGroup, Safety)> Rules(params (string, CleanupGroup, Safety)[] rules)
        => rules.ToDictionary(r => r.Item1, r => (r.Item2, r.Item3), StringComparer.OrdinalIgnoreCase);

    /// <summary>Paths relative to the current user's folder (C:\Users\name).</summary>
    public static readonly Dictionary<string, (CleanupGroup, Safety)> HomeRules = Rules(
        ("Downloads", CleanupGroup.Downloads, Safety.Review),
        ("Videos", CleanupGroup.Media, Safety.Review),
        ("Music", CleanupGroup.Media, Safety.Review),
        ("Pictures", CleanupGroup.Media, Safety.Review),

        ("AppData", CleanupGroup.AppData, Safety.Review),
        ("AppData\\Local\\Packages", CleanupGroup.AppData, Safety.Review),
        ("AppData\\Local\\Programs", CleanupGroup.Applications, Safety.Managed),
        ("AppData\\Local\\Microsoft\\WindowsApps", CleanupGroup.Applications, Safety.Managed),

        ("AppData\\Local\\Temp", CleanupGroup.AppCaches, Safety.Safe),
        ("AppData\\Local\\Microsoft\\Windows\\INetCache", CleanupGroup.AppCaches, Safety.Safe),
        ("AppData\\Local\\CrashDumps", CleanupGroup.AppCaches, Safety.Safe),
        ("AppData\\Local\\D3DSCache", CleanupGroup.AppCaches, Safety.Safe),
        ("AppData\\Local\\NVIDIA\\DXCache", CleanupGroup.AppCaches, Safety.Safe),
        ("AppData\\Local\\NVIDIA\\GLCache", CleanupGroup.AppCaches, Safety.Safe),
        ("AppData\\Local\\AMD\\DxCache", CleanupGroup.AppCaches, Safety.Safe),
        ("AppData\\Local\\AMD\\DxcCache", CleanupGroup.AppCaches, Safety.Safe),

        ("AppData\\Local\\npm-cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Roaming\\npm-cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\Yarn\\Cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\pnpm\\store", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\pnpm-cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\pip\\Cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\uv\\cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\NuGet\\v3-cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\NuGet\\plugins-cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\go-build", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\ms-playwright", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\electron\\Cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\electron-builder\\Cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("AppData\\Local\\Microsoft\\Windows\\WER", CleanupGroup.AppCaches, Safety.Safe),
        (".nuget\\packages", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".gradle\\caches", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".gradle\\wrapper\\dists", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".m2\\repository", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cargo\\registry", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".konan", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("go\\pkg\\mod", CleanupGroup.DeveloperCaches, Safety.Safe),

        (".android\\avd", CleanupGroup.Sdks, Safety.Managed),
        ("AppData\\Local\\Android\\Sdk", CleanupGroup.Sdks, Safety.Managed),

        ("AppData\\Local\\Docker", CleanupGroup.Docker, Safety.Managed),
        ("AppData\\Local\\wsl", CleanupGroup.Docker, Safety.Managed),
        ("VirtualBox VMs", CleanupGroup.Docker, Safety.Managed),
        ("AppData\\Local\\Packages\\CanonicalGroupLimited.*", CleanupGroup.Docker, Safety.Managed),
        ("AppData\\Local\\Packages\\TheDebianProject.*", CleanupGroup.Docker, Safety.Managed),
        ("AppData\\Local\\Packages\\*SUSE*", CleanupGroup.Docker, Safety.Managed)
    );

    /// <summary>Paths relative to the drive (C:\), outside the user folders.</summary>
    public static readonly Dictionary<string, (CleanupGroup, Safety)> RootRules = Rules(
        ("Program Files", CleanupGroup.Applications, Safety.Managed),
        ("Program Files (x86)", CleanupGroup.Applications, Safety.Managed),
        ("Program Files (x86)\\Steam\\steamapps", CleanupGroup.AppData, Safety.Managed),
        ("Program Files (x86)\\Android\\android-sdk", CleanupGroup.Sdks, Safety.Managed),
        ("Program Files (x86)\\Windows Kits", CleanupGroup.Sdks, Safety.Managed),
        ("Program Files (x86)\\Microsoft SDKs", CleanupGroup.Sdks, Safety.Managed),
        ("Program Files\\Docker", CleanupGroup.Docker, Safety.Managed),
        ("ProgramData", CleanupGroup.System, Safety.Managed),
        ("ProgramData\\DockerDesktop", CleanupGroup.Docker, Safety.Managed),
        ("ProgramData\\Docker", CleanupGroup.Docker, Safety.Managed),
        ("ProgramData\\Microsoft\\Windows\\Hyper-V", CleanupGroup.Docker, Safety.Managed),
        ("Users\\Public\\Documents\\Hyper-V", CleanupGroup.Docker, Safety.Managed),
        ("Windows", CleanupGroup.System, Safety.Managed),
        ("Windows.old", CleanupGroup.System, Safety.Managed),
        ("$Recycle.Bin", CleanupGroup.Trash, Safety.Safe),
        ("System Volume Information", CleanupGroup.System, Safety.Managed),
        ("Recovery", CleanupGroup.System, Safety.Managed),
        ("$WinREAgent", CleanupGroup.System, Safety.Managed),
        ("$SysReset", CleanupGroup.System, Safety.Managed),
        ("$Windows.~BT", CleanupGroup.System, Safety.Managed),
        ("$Windows.~WS", CleanupGroup.System, Safety.Managed),
        ("$GetCurrent", CleanupGroup.System, Safety.Managed),
        ("Config.Msi", CleanupGroup.System, Safety.Managed),
        ("PerfLogs", CleanupGroup.System, Safety.Managed),
        ("Documents and Settings", CleanupGroup.System, Safety.Managed),
        ("Users\\Default", CleanupGroup.System, Safety.Managed),
        ("Users\\Default User", CleanupGroup.System, Safety.Managed),
        ("Users\\All Users", CleanupGroup.System, Safety.Managed),
        ("Users\\Public", CleanupGroup.Other, Safety.Review)
    );

    /// <summary>Files at the top of the drive that Windows owns.</summary>
    public static readonly Dictionary<string, (CleanupGroup, Safety)> RootFileRules = Rules(
        ("pagefile.sys", CleanupGroup.System, Safety.Managed),
        ("hiberfil.sys", CleanupGroup.System, Safety.Managed),
        ("swapfile.sys", CleanupGroup.System, Safety.Managed),
        ("DumpStack.log", CleanupGroup.System, Safety.Managed),
        ("DumpStack.log.tmp", CleanupGroup.System, Safety.Managed)
    );

    /// <summary>
    /// Cache folders apps keep inside AppData (Chromium, Electron, games). There's no single
    /// cache folder on Windows like the Mac's Library/Caches, so these are found by name.
    /// </summary>
    public static readonly HashSet<string> CacheFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache", "Code Cache", "GPUCache", "ShaderCache", "GrShaderCache", "GraphiteDawnCache",
        "DawnCache", "DawnWebGPUCache", "DawnGraphiteCache", "CachedData", "CachedExtensionVSIXs",
    };

    /// <summary>
    /// Build-output folder names and the project files that must sit next to them.
    /// An empty list means the name alone is enough: those are caches, remade wherever they are.
    /// "*.csproj" matches any file with that extension.
    /// </summary>
    public static readonly Dictionary<string, string[]> BuildDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["node_modules"] = ["package.json"],
        [".next"] = ["package.json"],
        [".nuxt"] = ["package.json"],
        [".angular"] = ["angular.json"],
        [".turbo"] = ["package.json"],
        ["dist"] = ["package.json"],
        ["build"] = ["build.gradle", "build.gradle.kts", "package.json", "CMakeLists.txt"],
        [".gradle"] = ["build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts"],
        ["Pods"] = ["Podfile"],
        [".build"] = ["Package.swift"],
        ["target"] = ["Cargo.toml", "pom.xml"],
        ["__pycache__"] = [],
        [".venv"] = ["pyproject.toml", "requirements.txt", "setup.py"],
        ["bin"] = ["*.csproj", "*.fsproj", "*.vbproj"],
        ["obj"] = ["*.csproj", "*.fsproj", "*.vbproj"],
        [".vs"] = ["*.sln", "*.slnx"],
    };

    static readonly HashSet<string> SpecialUserFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Public", "Default", "Default User", "All Users",
    };

    /// <summary>The path's parts after the drive: C:\Users\alex → [Users, alex].</summary>
    public static string[] Components(string path)
    {
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 && parts[0].EndsWith(':') ? parts[1..] : parts;
    }

    public Classification Classify(string path, string name, bool isDirectory,
                                   ICollection<string> siblings, Classification inherited)
    {
        var components = Components(path);

        if (!isDirectory)
        {
            if (components.Length == 1 && RootFileRules.TryGetValue(components[0], out var fileRule))
                return new(fileRule.Item1, fileRule.Item2, true);
            return inherited;
        }

        var relativeToDrive = string.Join('\\', components);
        if (RootRules.TryGetValue(relativeToDrive, out var rootRule))
            return new(rootRule.Item1, rootRule.Item2, true);

        if (components.Length >= 2 && components[0].Equals("Users", StringComparison.OrdinalIgnoreCase)
            && !SpecialUserFolders.Contains(components[1]))
        {
            var user = components[1];
            if (!user.Equals(CurrentUser, StringComparison.OrdinalIgnoreCase))
            {
                // Other accounts: sized only, never cleaned from here.
                return components.Length == 2
                    ? new(CleanupGroup.OtherUsers, Safety.Review, true)
                    : inherited;
            }
            var relative = string.Join('\\', components[2..]);
            if (relative.Length > 0 && Match(HomeRules, relative) is { } rule)
                return new(rule.Item1, rule.Item2, true);
        }

        // Apps' own cache folders inside AppData.
        if (inherited.Group == CleanupGroup.AppData && CacheFolderNames.Contains(name))
            return new(CleanupGroup.AppCaches, Safety.Safe, true);

        // Project build output, only inside ordinary folders (not inside caches or app data).
        if ((inherited.Group == CleanupGroup.Other || inherited.Group == CleanupGroup.Downloads)
            && BuildDirectories.TryGetValue(name, out var markers)
            && (markers.Length == 0 || markers.Any(m => HasSibling(siblings, m)) && !IsInsideInstalledTool(path)))
        {
            return new(CleanupGroup.BuildOutput, Safety.Safe, true);
        }

        return inherited with { IsRuleMatch = false };
    }

    /// <summary>
    /// Whether a folder is part of a tool or app that was installed, not a project you can build
    /// again. npm, editor extensions and desktop apps come with their own package.json, node_modules
    /// and dist: without those the tool stops working, and no build brings them back.
    /// </summary>
    public bool IsInsideInstalledTool(string path)
    {
        var folders = Components(path).SkipLast(1).ToArray();

        static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

        // Packages inside node_modules were installed. A project's own node_modules is already
        // labelled by the time the scanner goes inside it, so only tools' packages get here.
        if (folders.Any(f => Same(f, "node_modules"))) return true;
        // Electron apps unpacked by hand (Editor\resources\app).
        if (folders.Zip(folders.Skip(1)).Any(p => Same(p.First, "resources") && Same(p.Second, "app"))) return true;
        // Tools keep themselves in hidden folders in your user folder (.vscode, .bun), and Scoop in its own.
        return folders.Length > 2 && Same(folders[0], "Users") && (folders[2].StartsWith('.') || Same(folders[2], "scoop"));
    }

    static bool HasSibling(ICollection<string> siblings, string marker)
    {
        if (!marker.StartsWith("*.")) return siblings.Contains(marker);
        var extension = marker[1..];
        return siblings.Any(s => s.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>An exact rule, or one whose last part has a * wildcard (WSL distributions' folders).</summary>
    static (CleanupGroup, Safety)? Match(Dictionary<string, (CleanupGroup, Safety)> rules, string relative)
    {
        if (rules.TryGetValue(relative, out var exact)) return exact;
        foreach (var (key, value) in rules)
        {
            if (!key.Contains('*')) continue;
            if (Wildcard(key, relative)) return value;
        }
        return null;
    }

    static bool Wildcard(string pattern, string text)
    {
        var parts = pattern.Split('*');
        if (!text.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase)) return false;
        int at = parts[0].Length;
        // A * stands for part of one folder name, never for several folders.
        if (text.IndexOf('\\', at) >= 0) return false;
        for (int i = 1; i < parts.Length; i++)
        {
            if (i == parts.Length - 1)
                return text.Length - at >= parts[i].Length
                    && text.EndsWith(parts[i], StringComparison.OrdinalIgnoreCase)
                    && !text[at..].Contains('\\');
            var found = text.IndexOf(parts[i], at, StringComparison.OrdinalIgnoreCase);
            if (found < 0) return false;
            at = found + parts[i].Length;
        }
        return at == text.Length;
    }
}
