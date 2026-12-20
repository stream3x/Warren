using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace Warren.Tests;

/// <summary>A test that uses real Linux calls; skipped elsewhere.</summary>
sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute(bool needsRoot = false)
    {
        if (!OperatingSystem.IsLinux()) Skip = "Needs Linux";
        else if (needsRoot && Environment.UserName != "root") Skip = "Needs root";
    }
}

static class Setup
{
    static readonly object gate = new();
    static bool done;

    /// <summary>Settings and saved scans in a temporary folder, English text.</summary>
    public static void Once()
    {
        lock (gate)
        {
            if (done) return;
            done = true;
            Settings.Folder = Path.Combine(Path.GetTempPath(), "warren-tests-" + Guid.NewGuid().ToString("N"));
            ScanStore.Folder = Path.Combine(Settings.Folder, "Scans");
            Settings.Reload();
            L.Load("en");
        }
    }

    public static string TempFolder() => Directory.CreateTempSubdirectory("warren-").FullName;

    public static ScanNode Folder(string path, CleanupGroup group = CleanupGroup.Other, Safety safety = Safety.Review, params ScanNode[] children)
    {
        var n = new ScanNode(path == "/" ? "/" : Path.GetFileName(path), path, true, new(group, safety)) { Size = children.Sum(c => c.Size), FileCount = 1 };
        foreach (var c in children) { c.Parent = n; n.Children.Add(c); }
        return n;
    }

    public static ScanNode File(string path, long size, CleanupGroup group = CleanupGroup.Other, Safety safety = Safety.Review) =>
        new(Path.GetFileName(path), path, false, new(group, safety)) { Size = size, FileCount = 1, LastAccess = DateTime.UtcNow };
}

public class ClassifierTests
{
    readonly Classifier classifier = new("alex");

    Classification At(string path, Classification? inherited = null, params string[] siblings) =>
        classifier.Classify(path, Path.GetFileName(path), true, siblings, inherited ?? Classification.Unclassified);

    [Theory]
    [InlineData("/home/alex/Downloads", CleanupGroup.Downloads, Safety.Review)]
    [InlineData("/home/alex/.cache", CleanupGroup.AppCaches, Safety.Safe)]
    [InlineData("/home/alex/.cache/pip", CleanupGroup.DeveloperCaches, Safety.Safe)]
    [InlineData("/home/alex/.cache/huggingface", CleanupGroup.DeveloperCaches, Safety.Review)]
    [InlineData("/home/alex/.var/app/org.gimp.GIMP/cache", CleanupGroup.AppCaches, Safety.Safe)]
    [InlineData("/home/alex/.local/share/Trash", CleanupGroup.Trash, Safety.Managed)]
    [InlineData("/home/alex/.local/share/containers", CleanupGroup.Docker, Safety.Managed)]
    [InlineData("/usr", CleanupGroup.System, Safety.Managed)]
    [InlineData("/opt", CleanupGroup.Applications, Safety.Managed)]
    [InlineData("/var/lib/docker", CleanupGroup.Docker, Safety.Managed)]
    [InlineData("/home/sam", CleanupGroup.OtherUsers, Safety.Review)]
    [InlineData("/home/linuxbrew", CleanupGroup.Applications, Safety.Managed)]
    [InlineData("/root", CleanupGroup.System, Safety.Managed)]
    [InlineData("/srv", CleanupGroup.Other, Safety.Review)]
    public void Rules(string path, CleanupGroup group, Safety safety) =>
        Assert.Equal((group, safety), (At(path).Group, At(path).Safety));

    [Fact]
    public void AStarIsOneFolderOnly()
    {
        var appData = new Classification(CleanupGroup.AppData, Safety.Review);
        Assert.Equal(CleanupGroup.AppData, At("/home/alex/.var/app/org.gimp.GIMP/data/cache", appData).Group);
    }

    [Fact]
    public void NamesAreCaseSensitive() => Assert.Equal(CleanupGroup.Other, At("/home/alex/downloads").Group);

    [Fact]
    public void HomeInsideASystemFolderIsStillYours()
    {
        var root = new Classifier("root", "/root");
        var home = root.Classify("/root", "root", true, [], new(CleanupGroup.System, Safety.Managed));
        Assert.Equal(CleanupGroup.Other, home.Group);
        Assert.Equal(CleanupGroup.AppCaches, root.Classify("/root/.cache", ".cache", true, [], home).Group);
    }

    [Fact]
    public void CachesAreFoundInsideAppDataButNotInsideManagedApps()
    {
        Assert.Equal(Safety.Safe, At("/home/alex/.config/Slack/Cache", new(CleanupGroup.AppData, Safety.Review)).Safety);
        Assert.Equal(Safety.Managed, At("/home/alex/.local/share/Steam/Cache", new(CleanupGroup.AppData, Safety.Managed)).Safety);
    }

    [Fact]
    public void BuildOutputNeedsItsProjectFile()
    {
        Assert.Equal(CleanupGroup.BuildOutput, At("/home/alex/app/node_modules", null, "package.json").Group);
        Assert.Equal(CleanupGroup.Other, At("/home/alex/app/target", null, "notes.txt").Group);
        Assert.Equal(CleanupGroup.BuildOutput, At("/home/alex/app/bin", null, "App.csproj").Group);
    }

    /// <summary>
    /// npm, editor extensions and apps come with a package.json beside their node_modules and
    /// dist, just like a project, but nothing can build them again.
    /// </summary>
    [Theory]
    [InlineData("/home/alex/.nvm/versions/node/v22.1.0/lib/node_modules/npm/node_modules")]
    [InlineData("/home/alex/actions-runner/externals/node20/lib/node_modules/npm/node_modules")]
    [InlineData("/home/alex/tools/node/lib/node_modules/corepack/dist")]
    [InlineData("/home/alex/.vscode/extensions/some.extension-1.0/node_modules")]
    [InlineData("/home/alex/.vscode/extensions/some.extension-1.0/dist")]
    [InlineData("/home/alex/.bun/install/global/node_modules")]
    [InlineData("/home/alex/VSCode-linux-x64/resources/app/node_modules")]
    public void InstalledToolsAreNotBuildOutput(string path)
    {
        var cls = At(path, null, "package.json");
        Assert.Equal((CleanupGroup.Other, Safety.Review), (cls.Group, cls.Safety));
    }

    [Theory]
    [InlineData("/home/alex/app/.claude/worktrees/fix/node_modules")]
    [InlineData("/home/alex/actions-runner/_work/app/app/node_modules")]
    [InlineData("/srv/app/dist")]
    public void ProjectsInUnusualPlacesAreStillBuildOutput(string path) =>
        Assert.Equal(Safety.Safe, At(path, null, "package.json").Safety);

    [Fact]
    public void CachesInsideInstalledToolsAreStillSafe() =>
        Assert.Equal(Safety.Safe, At("/home/alex/.pyenv/versions/3.14/lib/__pycache__").Safety);

    [Fact]
    public void FoldersNamedInAnotherLanguage()
    {
        var folders = Classifier.ParseUserFolders(
            ["# comment", "XDG_DOWNLOAD_DIR=\"$HOME/Загрузки\"", "XDG_MUSIC_DIR=\"$HOME/\"", "XDG_VIDEOS_DIR=\"/home/alex/Media/Видео\""], "/home/alex");
        var c = new Classifier("alex", "/home/alex", folders);
        Assert.Equal(CleanupGroup.Downloads, c.Classify("/home/alex/Загрузки", "Загрузки", true, [], Classification.Unclassified).Group);
        Assert.Equal(CleanupGroup.Media, c.Classify("/home/alex/Media/Видео", "Видео", true, [], Classification.Unclassified).Group);
        Assert.False(folders.ContainsKey("MUSIC")); // turned off: it would make all of home Music
    }
}

public class MountTests
{
    static string[] Points(Mounts m) => m.Included.Select(i => i.Point).ToArray();

    [Fact]
    public void ScansTheDisksAndSkipsTheRest()
    {
        var m = new Mounts([
            "22 1 8:2 / / rw,relatime shared:1 - ext4 /dev/sda2 rw",
            "23 22 0:21 / /proc rw shared:12 - proc proc rw",
            "24 22 0:22 / /run rw - tmpfs tmpfs rw",
            "25 22 8:1 / /boot/efi rw - vfat /dev/sda1 rw",
            "26 22 8:3 / /home rw,relatime shared:2 master:3 - ext4 /dev/sda3 rw",
            "27 22 8:17 / /media/alex/USB\\040STICK rw - ext4 /dev/sdb1 rw",
            "28 22 7:1 / /snap/core/1 ro - squashfs /dev/loop1 ro",
            "29 22 0:50 / /home/alex/nas rw - nfs4 server:/share rw",
            "30 22 8:2 /srv/data /export rw - ext4 /dev/sda2 rw"]);
        Assert.Equal(["/", "/home", "/boot/efi"], Points(m));
        Assert.True(m.IsSkipped("/proc"));
        Assert.True(m.IsSkipped("/home/alex/nas"));
        Assert.True(m.IsSkipped("/export")); // a bind mount: counted at /srv/data
        Assert.True(m.IsSkipped("/media/alex/USB STICK"));
        Assert.Equal("/home", m.PointOf("/home/alex/file"));
        Assert.Equal("/", m.PointOf("/homework"));
    }

    [Fact]
    public void BtrfsSubvolumesAreEachCountedOnce()
    {
        var m = new Mounts([
            "1 0 0:30 /root / rw - btrfs /dev/nvme0n1p3 rw,subvol=/root",
            "2 1 0:30 /home /home rw - btrfs /dev/nvme0n1p3 rw,subvol=/home",
            "3 1 0:30 / /.btrfs-top rw - btrfs /dev/nvme0n1p3 rw",
            "4 1 0:30 /root/var /var rw - btrfs /dev/nvme0n1p3 rw",
            "5 1 0:30 /home/alex/code /work rw - btrfs /dev/nvme0n1p3 rw"]);
        Assert.Equal(["/", "/var", "/home"], Points(m));
    }
}

public class FileSystemTests : IDisposable
{
    readonly string folder = Setup.TempFolder();
    public FileSystemTests() => Setup.Once();
    public void Dispose() => Process.Start("rm", ["-rf", folder])!.WaitForExit();

    string Write(string name, int size)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Enumerable.Repeat((byte)7, size).ToArray());
        return path;
    }

    static void Run(string program, params string[] args)
    {
        using var p = Process.Start(program, args)!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    [LinuxFact]
    public async Task ScanCountsHardLinksOnceAndDisksSpaceNotLength()
    {
        Write("a/big", 2_000_000);
        Run("ln", $"{folder}/a/big", $"{folder}/a/again");
        Run("ln", "-s", "/usr", $"{folder}/a/link");
        Run("truncate", "-s", "5G", $"{folder}/a/sparse");
        Write("odd\\name/with space/ü", 1_500_000);
        var (root, unreadable) = await new Scanner(_ => { }).ScanAsync(folder, default);
        Assert.Empty(unreadable);
        Assert.InRange(root.Size, 3_500_000, 3_700_000);
        var paths = new List<string>();
        root.Walk(n => { if (!n.IsDirectory && !n.IsAggregate) paths.Add(n.Path); return true; });
        Assert.All(paths, p => Assert.True(File.Exists(p), p)); // a backslash in a name doesn't break the path
        Assert.Equal(2, paths.Count);
    }

    [LinuxFact]
    public void TrashedItemsCanBeRestored()
    {
        var trash = Path.Combine(folder, "Trash");
        var mounts = Mounts.Current();
        var first = Write("x/naïve file%.txt", 10);
        Assert.Equal(RecycleOutcome.Moved, Trash.Move(first, trash, mounts));
        var second = Write("x/naïve file%.txt", 20);
        Assert.Equal(RecycleOutcome.Moved, Trash.Move(second, trash, mounts));
        Assert.Equal(10, new FileInfo(trash + "/files/naïve file%.txt").Length);
        Assert.Equal(20, new FileInfo(trash + "/files/naïve file%.txt.2").Length);
        var record = File.ReadAllLines(trash + "/info/naïve file%.txt.trashinfo");
        Assert.Equal("[Trash Info]", record[0]);
        Assert.Equal(first, Uri.UnescapeDataString(record[1]["Path=".Length..]));
        Assert.DoesNotContain(" ", record[1]);
        Assert.Matches(@"^DeletionDate=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d$", record[2]);

        var name = new string('я', 127); // 254 bytes: no room for .trashinfo
        Assert.Equal(RecycleOutcome.Moved, Trash.Move(Write("x/" + name, 5), trash, mounts));
        Assert.Equal(3, Directory.GetFiles(trash + "/files").Length);
        Assert.Equal(3, Directory.GetFiles(trash + "/info").Length);
    }

    [LinuxFact]
    public void ASymbolicLinkIsMovedNotItsTarget()
    {
        var target = Write("keep/me", 10);
        Run("ln", "-s", $"{folder}/keep", $"{folder}/link");
        Assert.Equal(RecycleOutcome.Moved, Trash.Move(folder + "/link", folder + "/Trash", Mounts.Current()));
        Assert.True(File.Exists(target));
        Assert.True(File.Exists(folder + "/Trash/files/link/me"));
    }

    [LinuxFact]
    public void TheTrashAndWhatHoldsItStayPut()
    {
        var trash = Path.Combine(folder, "Trash");
        var inside = Write("Trash/files/old", 10);
        foreach (var path in new[] { trash, inside, folder, "/", "relative" })
            Assert.Equal(RecycleOutcome.Failed, Trash.Move(path, trash, Mounts.Current()));
        Assert.True(File.Exists(inside));
    }

    [LinuxFact]
    public void AnotherDiskUsesItsOwnTrash()
    {
        // /dev/shm is a separate file system in every Linux, containers included.
        var path = $"/dev/shm/warren-{Guid.NewGuid():N}";
        File.WriteAllText(path, "x");
        var mine = $"/dev/shm/.Trash-{Libc.geteuid()}";
        Assert.Equal(RecycleOutcome.Moved, Trash.Move(path, folder + "/Trash", Mounts.Current()));
        Assert.True(File.Exists($"{mine}/files/{Path.GetFileName(path)}"));
        Assert.Contains($"Path={Path.GetFileName(path)}\n", File.ReadAllText($"{mine}/info/{Path.GetFileName(path)}.trashinfo"));
        Directory.Delete(mine, recursive: true);
    }

    [LinuxFact]
    public void ALockedItemStaysAndLeavesNoRecord()
    {
        if (Libc.geteuid() == 0) return; // root can move anything
        var trash = Path.Combine(folder, "Trash");
        var path = Write("locked/file", 10);
        Run("chmod", "555", folder + "/locked");
        Assert.Equal(RecycleOutcome.NeedsAdministrator, Trash.Move(path, trash, Mounts.Current()));
        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(trash + "/info"));
        Assert.Null(new LinuxDirectoryLister(Mounts.Current()).List("/root"));
        Assert.False(TerminalCommand.OwnershipWouldHelp(path));
        Run("chmod", "755", folder + "/locked");
        Assert.True(TerminalCommand.OwnershipWouldHelp(path));
    }

    [LinuxFact]
    public void MissingMeansGoneNotPrivate()
    {
        var platform = new PortablePlatform();
        Run("ln", "-s", "/nowhere", folder + "/broken");
        Assert.False(platform.IsMissing(folder + "/broken"));
        Assert.True(platform.IsMissing(folder + "/gone"));
        Assert.False(platform.IsMissing("/root/secret/../.."));
    }

    [Fact]
    public async Task HelperAnswersLikeTheRealThing()
    {
        Write("sub/file", 5000);
        using var question = new AnonymousPipeServerStream(PipeDirection.Out);
        using var answer = new AnonymousPipeServerStream(PipeDirection.In);
        var helperIn = new AnonymousPipeClientStream(PipeDirection.In, question.ClientSafePipeHandle);
        var helperOut = new AnonymousPipeClientStream(PipeDirection.Out, answer.ClientSafePipeHandle);
        IDirectoryLister real = DirectoryListers.Default;
        var serving = Task.Run(() => { var r = AdminLister.Serve(helperIn, helperOut, real); helperOut.Dispose(); return r; });
        answer.ReadExactly(new byte[8]);
        var lister = new AdminLister(null, answer, question);
        Assert.Equal(real.List(folder), lister.List(folder));
        Assert.Equal(real.List(folder + "/sub"), lister.List(folder + "/sub"));
        Assert.Null(lister.List(folder + "/nothing"));
        Assert.Null(lister.List("not/absolute"));
        Assert.True(lister.IsRunning);
        lister.Dispose();
        question.Dispose();
        Assert.Equal(0, await serving);
        Assert.False(lister.IsRunning);
    }
}

public class ModelTests
{
    public ModelTests() => Setup.Once();
    const long MB = 1_000_000;

    [Fact]
    public void SuggestionsUseTheSystemsOwnCommands()
    {
        var root = Setup.Folder("/", children: [
            Setup.Folder("/var", CleanupGroup.System, Safety.Managed,
                Setup.Folder("/var/cache", CleanupGroup.System, Safety.Managed,
                    Setup.Folder("/var/cache/apt", CleanupGroup.System, Safety.Managed,
                        Setup.Folder("/var/cache/apt/archives", CleanupGroup.System, Safety.Managed, Setup.File("/var/cache/apt/archives/a.deb", 400 * MB, CleanupGroup.System, Safety.Managed)))),
                Setup.Folder("/var/log", CleanupGroup.System, Safety.Managed,
                    Setup.Folder("/var/log/journal", CleanupGroup.System, Safety.Managed, Setup.File("/var/log/journal/j", 210 * MB, CleanupGroup.System, Safety.Managed)))),
            Setup.Folder("/home", children: Setup.Folder("/home/alex", children: [
                Setup.Folder("/home/alex/.local/share/containers", CleanupGroup.Docker, Safety.Managed, Setup.File("/home/alex/.local/share/containers/layer", 900 * MB, CleanupGroup.Docker, Safety.Managed)),
                Setup.Folder("/home/alex/.local/share/Trash", CleanupGroup.Trash, Safety.Managed, Setup.File("/home/alex/.local/share/Trash/x", 80 * MB, CleanupGroup.Trash, Safety.Managed)),
                Setup.File("/home/alex/tool.AppImage", 100 * MB), Setup.File("/home/alex/distro.iso", 100 * MB)])),
        ]);
        var all = Suggestion.Make(root, _ => true, DateTime.UtcNow, "/home/alex", 500 * MB, 12);
        Assert.Contains(all, s => s.HowTo?.Command == "sudo apt-get clean" && s.Size == 400 * MB);
        Assert.Contains(all, s => s.HowTo?.Command == "podman system prune -a");
        Assert.Contains(all, s => s.HowTo?.Command == "gio trash --empty");
        Assert.DoesNotContain(all, s => s.Id == "journal"); // trimming it to 200 MB would free almost nothing
        Assert.Equal("distro.iso", Assert.Single(all.Single(s => s.Id == "installers").Items).Name);
    }

    [Fact]
    public void BlockedFoldersSayWhatHelps()
    {
        Assert.Equal(BlockedReason.NeedsAdministrator, BlockedFolders.Reason("/root", "alex", false));
        Assert.Equal(BlockedReason.System, BlockedFolders.Reason("/root", "alex", true));
        Assert.Equal(BlockedReason.OtherAccounts, BlockedFolders.Reason("/home/sam", "alex", true));
        Assert.Equal(BlockedReason.ProtectedInHome, BlockedFolders.Reason("/home/alex/.doc", "alex", true));
    }

    [LinuxFact]
    public void QuotesCannotBreakOut()
    {
        var nasty = "a'b $(touch /tmp/pwned) \"c\" `d`\\";
        var psi = new ProcessStartInfo("bash", ["-c", "printf %s " + TerminalCommand.Quoted(nasty)]) { RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        Assert.Equal(nasty, p.StandardOutput.ReadToEnd());
        Assert.Contains("-- '/home/alex/it'\\''s'", TerminalCommand.TakeOwnership(["/home/alex/it's"]));
    }

    [LinuxFact]
    public void ScriptRunsReportsAndRemovesItself()
    {
        foreach (var (command, expected) in new[] { ("echo hello", "Done."), ("(exit 3)", "status 3") })
        {
            var marker = CommandMarker.Create();
            var script = TerminalCommand.WriteScript(command, marker);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(script));
            var psi = new ProcessStartInfo("bash", [script]) { RedirectStandardOutput = true };
            psi.Environment["SHELL"] = "/bin/true";
            using var p = Process.Start(psi)!;
            Assert.Contains(expected, p.StandardOutput.ReadToEnd());
            Assert.False(File.Exists(script));
            Assert.False(File.Exists(marker));
        }
    }
}

public class RescanTests
{
    [LinuxFact]
    public void MarkerGoesWhenTheCommandIsInterruptedOrTheWindowClosed()
    {
        foreach (var signal in new[] { "INT", "HUP", "TERM" })
        {
            var marker = CommandMarker.Create();
            var script = TerminalCommand.WriteScript($"kill -{signal} $$", marker);
            using var p = Process.Start(new ProcessStartInfo("bash", [script]) { RedirectStandardOutput = true, RedirectStandardInput = true })!;
            p.StandardInput.Close();
            p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            Assert.False(File.Exists(marker), signal);
        }
    }

    [Fact]
    public void NamesThatDifferOnlyInCaseAreDifferentFolders()
    {
        var cls = Classification.Unclassified;
        var root = new ScanNode("/", "/", true, cls);
        var upper = new ScanNode("Cache", "/Cache", true, cls);
        var lower = new ScanNode("cache", "/cache", true, cls);
        root.Attach(upper);
        root.Attach(lower);
        Assert.Same(lower, TreeQueries.At("/cache", root));
        lower.RemoveFromParent();
        Assert.Null(TreeQueries.At("/cache", root));
    }

    [LinuxFact]
    public void EmptyingTheTrashIsNoticedOnReturn()
    {
        var home = Path.Combine(Path.GetTempPath(), "warren-home-" + Guid.NewGuid().ToString("N"), "home", "alex");
        var files = home + "/.local/share/Trash/files";
        Directory.CreateDirectory(files);
        File.WriteAllBytes(files + "/big", Enumerable.Repeat((byte)1, 60_000_000).ToArray());
        var posted = new System.Collections.Concurrent.BlockingCollection<Action>();
        void Next() { Assert.True(posted.TryTake(out var a, TimeSpan.FromSeconds(20))); a!(); }
        var model = new AppModel(new PortablePlatform(), posted.Add, new Classifier("alex", home), home);
        model.StartScan();
        while (model.IsScanning) Next();
        Assert.Contains(model.Suggestions, s => s.Id == "trash");

        model.RefreshAfterReturning();
        Assert.False(model.IsRescanningAnything, "nothing changed");
        File.Delete(files + "/big");
        model.RefreshAfterReturning();
        Assert.True(model.IsRescanningAnything);
        while (model.IsRescanningAnything) Next();
        Assert.DoesNotContain(model.Suggestions, s => s.Id == "trash");
        Directory.Delete(Path.GetFullPath(home + "/../.."), true);
    }
}

public class LocalizationTests
{
    [Fact]
    public void SharedSentencesSayTrashInEveryLanguage()
    {
        try
        {
            L.Load("en");
            Assert.Equal("Trash", CleanupGroup.Trash.Title());
            Assert.Equal("Moved 1 item to the Trash.", L.T("Moved %lld items to the Recycle Bin.", 1));
            using var stream = typeof(L).Assembly.GetManifestResourceStream("linux/aliases.json")!;
            var aliases = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
            foreach (var language in L.Languages)
            {
                L.Load(language);
                foreach (var key in aliases.Keys) Assert.True(L.Has(key), $"{language}: {key}");
            }
        }
        finally { L.Load("en"); }
    }
}
