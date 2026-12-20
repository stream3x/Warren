namespace Warren;

/// <summary>
/// Decides which group and safety label a folder gets.
/// Rules are plain data so new tools can be added without touching the scanner.
/// A rule is checked when the scanner reaches that exact folder; everything below inherits it
/// unless a deeper rule matches (for example .cache/pip inside .cache).
/// A * stands for exactly one folder name.
/// </summary>
public sealed class Classifier
{
    public string CurrentUser { get; }
    public string Home { get; }
    readonly Rules home, root;

    sealed class Rules
    {
        readonly Dictionary<string, (CleanupGroup, Safety)> exact = new(StringComparer.Ordinal);
        readonly List<(string[] Parts, (CleanupGroup, Safety) Value)> wild = new();

        public Rules(IEnumerable<(string Path, CleanupGroup Group, Safety Safety)> rules)
        {
            foreach (var (path, group, safety) in rules)
                if (path.Contains('*')) wild.Add((path.Split('/'), (group, safety)));
                else exact[path] = (group, safety);
        }

        public Classification? Match(string path)
        {
            if (exact.TryGetValue(path, out var hit)) return new(hit.Item1, hit.Item2, true);
            string[]? parts = null;
            foreach (var (pattern, value) in wild)
            {
                parts ??= path.Split('/');
                if (parts.Length == pattern.Length && pattern.Zip(parts).All(p => p.First == "*" || p.First == p.Second))
                    return new(value.Item1, value.Item2, true);
            }
            return null;
        }
    }

    public Classifier(string? currentUser = null, string? home = null, IReadOnlyDictionary<string, string>? userFolders = null)
    {
        CurrentUser = currentUser ?? Environment.UserName;
        Home = (home ?? (currentUser is null ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : "/home/" + currentUser)).TrimEnd('/');
        this.home = new Rules(HomeRules.Concat(UserFolderRules(userFolders ?? (home is null && currentUser is null ? ReadUserFolders(Home) : null))));
        root = new Rules(RootRules);
    }

    /// <summary>Paths relative to the home folder.</summary>
    public static readonly (string Path, CleanupGroup Group, Safety Safety)[] HomeRules =
    [
        (".local", CleanupGroup.AppData, Safety.Review),
        (".config", CleanupGroup.AppData, Safety.Review),
        (".var", CleanupGroup.AppData, Safety.Review),
        ("snap", CleanupGroup.AppData, Safety.Review),
        (".mozilla", CleanupGroup.AppData, Safety.Review),
        (".thunderbird", CleanupGroup.AppData, Safety.Review),
        (".wine", CleanupGroup.AppData, Safety.Review),
        (".steam", CleanupGroup.AppData, Safety.Managed),
        (".local/share/Steam", CleanupGroup.AppData, Safety.Managed),
        (".var/app/com.valvesoftware.Steam/.local/share/Steam", CleanupGroup.AppData, Safety.Managed),
        (".local/share/flatpak", CleanupGroup.Applications, Safety.Managed),
        (".local/share/JetBrains/Toolbox/apps", CleanupGroup.Applications, Safety.Managed),
        // Managed, so nothing in it can be picked for a second trip to the Trash.
        (".local/share/Trash", CleanupGroup.Trash, Safety.Managed),

        (".cache", CleanupGroup.AppCaches, Safety.Safe),
        (".var/app/*/cache", CleanupGroup.AppCaches, Safety.Safe),
        ("snap/*/common/.cache", CleanupGroup.AppCaches, Safety.Safe),
        (".thumbnails", CleanupGroup.AppCaches, Safety.Safe),

        (".cache/pip", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/uv", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/pypoetry", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/pre-commit", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/yarn", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/pnpm", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/node", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/node-gyp", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/deno", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/go-build", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/golangci-lint", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/bazel", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/bazelisk", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/ccache", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/sccache", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/zig", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/composer", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/coursier", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/Homebrew", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/ms-playwright", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/puppeteer", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/Cypress", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/electron", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/electron-builder", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/JetBrains", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cache/Google", CleanupGroup.DeveloperCaches, Safety.Safe),
        // Models can be downloaded again, but they can be tens of gigabytes and some are your own.
        (".cache/huggingface", CleanupGroup.DeveloperCaches, Safety.Review),
        (".cache/torch", CleanupGroup.DeveloperCaches, Safety.Review),
        (".npm/_cacache", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".npm/_npx", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".yarn/berry/cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".bun/install/cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".local/share/pnpm/store", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".local/share/NuGet", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".nuget/packages", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".gradle/caches", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".gradle/wrapper/dists", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".m2/repository", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".ivy2/cache", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cargo/registry", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".cargo/git", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".konan", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".conda/pkgs", CleanupGroup.DeveloperCaches, Safety.Safe),
        (".ccache", CleanupGroup.DeveloperCaches, Safety.Safe),
        ("go/pkg/mod", CleanupGroup.DeveloperCaches, Safety.Safe),

        (".android/avd", CleanupGroup.Sdks, Safety.Managed),
        ("Android/Sdk", CleanupGroup.Sdks, Safety.Managed),

        (".docker/desktop", CleanupGroup.Docker, Safety.Managed),
        (".local/share/docker", CleanupGroup.Docker, Safety.Managed),
        (".local/share/containers", CleanupGroup.Docker, Safety.Managed),
        (".local/share/libvirt/images", CleanupGroup.Docker, Safety.Managed),
        (".local/share/gnome-boxes/images", CleanupGroup.Docker, Safety.Managed),
        (".var/app/org.gnome.Boxes/data/gnome-boxes/images", CleanupGroup.Docker, Safety.Managed),
        (".vagrant.d/boxes", CleanupGroup.Docker, Safety.Managed),
        (".lima", CleanupGroup.Docker, Safety.Managed),
        (".colima", CleanupGroup.Docker, Safety.Managed),
        ("VirtualBox VMs", CleanupGroup.Docker, Safety.Managed),
    ];

    /// <summary>Paths relative to /, outside the home folders.</summary>
    public static readonly (string Path, CleanupGroup Group, Safety Safety)[] RootRules =
    [
        .. new[] { "bin", "sbin", "lib", "lib32", "lib64", "libx32", "usr", "etc", "boot", "efi", "var", "tmp", "dev", "proc",
                   "sys", "run", "lost+found", "nix", "gnu", "ostree", "sysroot", "timeshift", "root", "cdrom", "home", "home/lost+found" }
            .Select(p => (p, CleanupGroup.System, Safety.Managed)),
        ("swapfile", CleanupGroup.System, Safety.Managed),
        ("swap.img", CleanupGroup.System, Safety.Managed),
        ("swap", CleanupGroup.System, Safety.Managed),

        ("opt", CleanupGroup.Applications, Safety.Managed),
        ("snap", CleanupGroup.Applications, Safety.Managed),
        ("usr/local", CleanupGroup.Applications, Safety.Managed),
        ("var/lib/flatpak", CleanupGroup.Applications, Safety.Managed),
        ("var/lib/snapd", CleanupGroup.Applications, Safety.Managed),
        ("home/linuxbrew", CleanupGroup.Applications, Safety.Managed),

        ("var/lib/docker", CleanupGroup.Docker, Safety.Managed),
        ("var/lib/containerd", CleanupGroup.Docker, Safety.Managed),
        ("var/lib/containers", CleanupGroup.Docker, Safety.Managed),
        ("var/lib/libvirt/images", CleanupGroup.Docker, Safety.Managed),
        ("var/lib/machines", CleanupGroup.Docker, Safety.Managed),
        ("var/lib/lxc", CleanupGroup.Docker, Safety.Managed),
        ("var/lib/lxd", CleanupGroup.Docker, Safety.Managed),
        ("var/lib/incus", CleanupGroup.Docker, Safety.Managed),
        ("var/lib/waydroid", CleanupGroup.Docker, Safety.Managed),
        ("var/snap/lxd", CleanupGroup.Docker, Safety.Managed),
        ("var/snap/docker", CleanupGroup.Docker, Safety.Managed),
    ];

    /// <summary>Cache folders apps keep next to their settings (Chromium and Electron apps), found by name.</summary>
    public static readonly HashSet<string> CacheFolderNames = new(StringComparer.Ordinal)
    {
        "Cache", "Code Cache", "GPUCache", "ShaderCache", "GrShaderCache", "GraphiteDawnCache",
        "DawnCache", "DawnWebGPUCache", "DawnGraphiteCache", "CachedData", "CachedExtensionVSIXs", "cache2",
    };

    /// <summary>
    /// Build-output folder names and the project files that must sit next to them.
    /// An empty list means the name alone is enough: those are caches, remade wherever they are.
    /// "*.csproj" matches any file with that extension.
    /// </summary>
    public static readonly Dictionary<string, string[]> BuildDirectories = new(StringComparer.Ordinal)
    {
        ["node_modules"] = ["package.json"],
        [".next"] = ["package.json"],
        [".nuxt"] = ["package.json"],
        [".angular"] = ["angular.json"],
        [".turbo"] = ["package.json"],
        ["dist"] = ["package.json"],
        ["build"] = ["build.gradle", "build.gradle.kts", "package.json", "CMakeLists.txt", "meson.build"],
        ["builddir"] = ["meson.build"],
        [".gradle"] = ["build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts"],
        [".build"] = ["Package.swift"],
        ["target"] = ["Cargo.toml", "pom.xml"],
        ["__pycache__"] = [],
        [".venv"] = ["pyproject.toml", "requirements.txt", "setup.py"],
        ["venv"] = ["pyproject.toml", "requirements.txt", "setup.py"],
        [".tox"] = ["tox.ini", "pyproject.toml"],
        ["bin"] = ["*.csproj", "*.fsproj", "*.vbproj"],
        ["obj"] = ["*.csproj", "*.fsproj", "*.vbproj"],
    };

    // MARK: - Downloads, Videos, Music and Pictures

    /// <summary>
    /// These folders are named in the desktop's language ("Загрузки", "Téléchargements"), and
    /// ~/.config/user-dirs.dirs says what they're called.
    /// </summary>
    static IEnumerable<(string, CleanupGroup, Safety)> UserFolderRules(IReadOnlyDictionary<string, string>? folders)
    {
        foreach (var (key, name, group) in new[]
                 {
                     ("DOWNLOAD", "Downloads", CleanupGroup.Downloads), ("VIDEOS", "Videos", CleanupGroup.Media),
                     ("MUSIC", "Music", CleanupGroup.Media), ("PICTURES", "Pictures", CleanupGroup.Media),
                 })
            yield return (folders?.GetValueOrDefault(key) ?? name, group, Safety.Review);
    }

    static Dictionary<string, string> ReadUserFolders(string home)
    {
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { } x && x.StartsWith('/') ? x : home + "/.config";
        try { return ParseUserFolders(File.ReadLines(config + "/user-dirs.dirs"), home); }
        catch (Exception) { return new(); }
    }

    /// <summary>Lines like XDG_DOWNLOAD_DIR="$HOME/Downloads", as paths relative to home. A folder turned off points at home itself.</summary>
    internal static Dictionary<string, string> ParseUserFolders(IEnumerable<string> lines, string home)
    {
        var result = new Dictionary<string, string>();
        foreach (var line in lines)
        {
            var m = System.Text.RegularExpressions.Regex.Match(line, "^\\s*XDG_(\\w+)_DIR=\"(.*)\"\\s*$");
            if (!m.Success) continue;
            var path = m.Groups[2].Value.Replace("$HOME", home).TrimEnd('/');
            if (path.StartsWith(home + "/")) result[m.Groups[1].Value] = path[(home.Length + 1)..];
        }
        return result;
    }

    // MARK: - Classifying

    /// <summary>The path's parts: /home/alex → [home, alex].</summary>
    public static string[] Components(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    public Classification Classify(string path, string name, bool isDirectory,
                                   ICollection<string> siblings, Classification inherited)
    {
        // Files get a rule only at the top of the disk (swap files).
        if (!isDirectory) return root.Match(path.TrimStart('/')) ?? inherited;

        if (path.StartsWith(Home + "/", StringComparison.Ordinal))
        {
            if (home.Match(path[(Home.Length + 1)..]) is { } rule) return rule;
        }
        else if (path == Home)
        {
            // Also when home is somewhere unusual, such as /root.
            return Classification.Unclassified;
        }
        else
        {
            if (root.Match(path.TrimStart('/')) is { } rule) return rule;
            // Other accounts: sized only, never cleaned from here.
            if (path.StartsWith("/home/", StringComparison.Ordinal) && path.IndexOf('/', 6) < 0 && !Home.StartsWith(path + "/"))
                return new(CleanupGroup.OtherUsers, Safety.Review, true);
        }

        if (inherited.Group == CleanupGroup.AppData && inherited.Safety == Safety.Review && CacheFolderNames.Contains(name))
            return new(CleanupGroup.AppCaches, Safety.Safe, true);

        // Project build output, only inside ordinary folders (not inside caches or app data).
        if (inherited.Group is CleanupGroup.Other or CleanupGroup.Downloads
            && BuildDirectories.TryGetValue(name, out var markers)
            && (markers.Length == 0 || markers.Any(m => HasSibling(siblings, m)) && !IsInsideInstalledTool(path)))
            return new(CleanupGroup.BuildOutput, Safety.Safe, true);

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

        // Packages inside node_modules were installed. A project's own node_modules is already
        // labelled by the time the scanner goes inside it, so only tools' packages get here.
        if (folders.Contains("node_modules")) return true;
        // Electron apps unpacked by hand (VSCode-linux-x64/resources/app).
        if (folders.Zip(folders.Skip(1)).Any(p => p is ("resources", "app"))) return true;
        // Tools keep themselves in hidden folders in your home (.nvm, .vscode, .bun).
        return path.StartsWith(Home + "/.", StringComparison.Ordinal) && path.IndexOf('/', Home.Length + 2) > 0;
    }

    static bool HasSibling(ICollection<string> siblings, string marker) => marker.StartsWith("*.")
        ? siblings.Any(s => s.EndsWith(marker[1..], StringComparison.Ordinal)) : siblings.Contains(marker);
}
