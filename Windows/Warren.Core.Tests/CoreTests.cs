using Warren;

namespace Warren.Tests;

static class Tree
{
    public static ScanNode Folder(string path, long size, Classification? cls = null, params ScanNode[] children)
    {
        var name = path.TrimEnd('\\').Split('\\')[^1];
        var n = new ScanNode(name, path, true, cls ?? Classification.Unclassified) { Size = size, FileCount = 1 };
        foreach (var c in children) { c.Parent = n; n.Children.Add(c); }
        return n;
    }

    public static ScanNode File(string path, long size, Classification? cls = null, DateTime? access = null)
    {
        var name = path.Split('\\')[^1];
        return new ScanNode(name, path, false, cls ?? Classification.Unclassified)
        { Size = size, FileCount = 1, LastAccess = access };
    }

    public static Classification C(CleanupGroup g, Safety s) => new(g, s);
}

/// <summary>Records what the model asked of Windows.</summary>
sealed class FakePlatform : PortablePlatform
{
    public HashSet<string> Missing { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Locked { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Recycled { get; } = new();
    public Dictionary<string, long> Sizes { get; } = new();
    public override bool IsMissing(string path) => Missing.Contains(path);
    public override RecycleOutcome Recycle(string path, long size)
    {
        if (Locked.Contains(path)) return RecycleOutcome.NeedsAdministrator;
        Recycled.Add(path);
        Sizes[path] = size;
        return RecycleOutcome.Moved;
    }
}

public class TestSetup
{
    static readonly object gate = new();
    static bool done;

    /// <summary>Settings and saved scans in a temporary folder, English text.</summary>
    public static void Once()
    {
        lock (gate)
        {
            if (done) return;
            var folder = Path.Combine(Path.GetTempPath(), "warren-tests-" + Guid.NewGuid().ToString("N"));
            Settings.Folder = folder;
            ScanStore.Folder = Path.Combine(folder, "Scans");
            Settings.Reload();
            L.Load("en");
            done = true;
        }
    }
}

public class TreemapLayoutTests
{
    public TreemapLayoutTests() => TestSetup.Once();

    [Fact]
    public void AreasAreProportionalAndInsideBounds()
    {
        var bounds = new RectD(0, 0, 600, 400);
        double[] values = [60, 25, 10, 4, 1];
        var rects = TreemapLayout.Squarify(values, bounds);
        Assert.Equal(values.Length, rects.Length);
        double total = values.Sum();
        for (int i = 0; i < values.Length; i++)
        {
            Assert.Equal(bounds.Width * bounds.Height * values[i] / total, rects[i].Width * rects[i].Height, 0);
            Assert.True(bounds.Inset(-0.5, -0.5).ContainsRect(rects[i]));
        }
    }

    [Fact]
    public void ZeroValuesGetEmptyRects()
    {
        var rects = TreemapLayout.Squarify([10, 0, 5], new RectD(0, 0, 100, 100));
        Assert.Equal(RectD.Zero, rects[1]);
        Assert.True(rects[2].Width > 0);
    }

    [Fact]
    public void FolderThatIsMostlyOneSubfolderShowsItsContents()
    {
        var docs = Tree.Folder(@"C:\Users\alex\Documents", 60);
        var appData = Tree.Folder(@"C:\Users\alex\AppData", 35);
        var alex = Tree.Folder(@"C:\Users\alex", 95, null, docs, appData);
        var pub = Tree.Folder(@"C:\Users\Public", 5, null, Tree.Folder(@"C:\Users\Public\x", 5));
        var users = Tree.Folder(@"C:\Users", 100, null, alex, pub);

        var (items, through) = TreemapLayout.Contents(users);
        Assert.Equal(["alex"], through.Select(n => n.Name));
        Assert.Equal(["Documents", "AppData", "Public"], items.Select(n => n.Name));
        Assert.Equal(users.Size, items.Sum(n => n.Size));
    }

    [Fact]
    public void BalancedFolderIsNotSeenThrough()
    {
        var a = Tree.Folder(@"C:\a", 60, null, Tree.Folder(@"C:\a\a1", 60));
        var b = Tree.Folder(@"C:\b", 40, null, Tree.Folder(@"C:\b\b1", 40));
        var (items, through) = TreemapLayout.Contents(Tree.Folder(@"C:\top", 100, null, a, b));
        Assert.Empty(through);
        Assert.Equal(["a", "b"], items.Select(n => n.Name));
    }
}

public class ClassifierTests
{
    readonly Classifier classifier = new("alex");
    static readonly HashSet<string> None = new();

    public ClassifierTests() => TestSetup.Once();

    Classification Classify(string path, Classification? inherited = null, params string[] siblings)
        => classifier.Classify(path, path.Split('\\')[^1], true, new HashSet<string>(siblings, StringComparer.OrdinalIgnoreCase),
                               inherited ?? Classification.Unclassified);

    [Fact]
    public void HomeRules()
    {
        Assert.Equal((CleanupGroup.AppCaches, Safety.Safe), Pair(Classify(@"C:\Users\alex\AppData\Local\Temp")));
        Assert.Equal((CleanupGroup.Downloads, Safety.Review), Pair(Classify(@"C:\Users\ALEX\downloads")));
        Assert.Equal((CleanupGroup.DeveloperCaches, Safety.Safe), Pair(Classify(@"C:\Users\alex\.nuget\packages")));
        Assert.Equal((CleanupGroup.Sdks, Safety.Managed), Pair(Classify(@"C:\Users\alex\.android\avd")));
        Assert.True(Classify(@"C:\Users\alex\AppData\Local\Temp").IsRuleMatch);
    }

    [Fact]
    public void WslDistributionsAreDockerAndVMs()
    {
        var packages = Classify(@"C:\Users\alex\AppData\Local\Packages");
        Assert.Equal((CleanupGroup.Docker, Safety.Managed),
            Pair(Classify(@"C:\Users\alex\AppData\Local\Packages\CanonicalGroupLimited.Ubuntu_79rhkp1fndgsc", packages)));
        Assert.Equal((CleanupGroup.AppData, Safety.Review),
            Pair(Classify(@"C:\Users\alex\AppData\Local\Packages\Microsoft.Photos_8wekyb3d8bbwe", packages)));
    }

    [Fact]
    public void CacheFoldersInsideAppDataAreSafe()
    {
        var appData = Tree.C(CleanupGroup.AppData, Safety.Review);
        Assert.Equal((CleanupGroup.AppCaches, Safety.Safe),
            Pair(Classify(@"C:\Users\alex\AppData\Roaming\Code\Cache", appData)));
        // A folder named Cache in your own documents is just a folder.
        Assert.Equal((CleanupGroup.Other, Safety.Review), Pair(Classify(@"C:\Users\alex\Documents\Cache")));
    }

    [Fact]
    public void OtherUsersAreSizedNotCleaned()
    {
        var cls = Classify(@"C:\Users\sam");
        Assert.Equal(CleanupGroup.OtherUsers, cls.Group);
        Assert.Equal(CleanupGroup.Other, Classify(@"C:\Users\sam\Downloads").Group);
        Assert.Equal(CleanupGroup.Other, Classify(@"C:\Users\Public").Group);
        Assert.Equal(CleanupGroup.System, Classify(@"C:\Users\Default").Group);
    }

    [Fact]
    public void BuildOutputNeedsProjectMarker()
    {
        Assert.Equal(CleanupGroup.BuildOutput, Classify(@"C:\code\app\node_modules", null, "package.json").Group);
        Assert.Equal(CleanupGroup.Other, Classify(@"C:\code\app\node_modules").Group);
        Assert.Equal(CleanupGroup.BuildOutput, Classify(@"C:\code\app\bin", null, "App.csproj", "bin").Group);
        Assert.Equal(CleanupGroup.Other, Classify(@"C:\tools\bin", null, "README.md").Group);
    }

    /// <summary>
    /// npm, editor extensions and apps come with a package.json beside their node_modules and
    /// dist, just like a project, but nothing can build them again.
    /// </summary>
    [Theory]
    [InlineData(@"C:\tools\nodejs\node_modules\npm\node_modules")]
    [InlineData(@"C:\actions-runner\externals\node20\Node_Modules\npm\node_modules")]
    [InlineData(@"C:\tools\nodejs\node_modules\corepack\dist")]
    [InlineData(@"C:\Users\alex\scoop\apps\yarn\current\node_modules")]
    [InlineData(@"C:\Users\alex\.vscode\extensions\some.extension-1.0\node_modules")]
    [InlineData(@"C:\Users\alex\.vscode\extensions\some.extension-1.0\dist")]
    [InlineData(@"C:\Users\alex\.bun\install\global\node_modules")]
    [InlineData(@"C:\tools\Editor\resources\app\node_modules")]
    public void InstalledToolsAreNotBuildOutput(string path) =>
        Assert.Equal((CleanupGroup.Other, Safety.Review), Pair(Classify(path, null, "package.json")));

    [Theory]
    [InlineData(@"C:\code\app\.claude\worktrees\fix\node_modules")]
    [InlineData(@"C:\actions-runner\_work\app\app\node_modules")]
    [InlineData(@"C:\Users\alex\source\app\dist")]
    public void ProjectsInUnusualPlacesAreStillBuildOutput(string path) =>
        Assert.Equal(Safety.Safe, Classify(path, null, "package.json").Safety);

    [Fact]
    public void CachesInsideInstalledToolsAreStillSafe() =>
        Assert.Equal(Safety.Safe, Classify(@"C:\Users\alex\.pyenv\versions\3.14\Lib\__pycache__").Safety);

    [Fact]
    public void BuildOutputIgnoredInsideCaches()
    {
        var cache = Tree.C(CleanupGroup.DeveloperCaches, Safety.Safe);
        Assert.Equal(CleanupGroup.DeveloperCaches, Classify(@"C:\Users\alex\.cache\x\node_modules", cache, "package.json").Group);
    }

    [Fact]
    public void RootRules()
    {
        Assert.Equal((CleanupGroup.Applications, Safety.Managed), Pair(Classify(@"C:\Program Files")));
        Assert.Equal((CleanupGroup.System, Safety.Managed), Pair(Classify(@"C:\Windows")));
        Assert.Equal((CleanupGroup.Trash, Safety.Safe), Pair(Classify(@"C:\$Recycle.Bin")));
        Assert.Equal((CleanupGroup.AppData, Safety.Managed), Pair(Classify(@"C:\Program Files (x86)\Steam\steamapps")));
        var file = classifier.Classify(@"C:\pagefile.sys", "pagefile.sys", false, None, Classification.Unclassified);
        Assert.Equal((CleanupGroup.System, Safety.Managed), Pair(file));
    }

    static (CleanupGroup, Safety) Pair(Classification c) => (c.Group, c.Safety);
}

public class GroupTests
{
    public GroupTests() => TestSetup.Once();

    [Fact]
    public void NestedGroupsAreCountedOnce()
    {
        var temp = Tree.Folder(@"C:\Users\alex\AppData\Local\Temp", 30, Tree.C(CleanupGroup.AppCaches, Safety.Safe));
        var local = Tree.Folder(@"C:\Users\alex\AppData\Local", 100, Tree.C(CleanupGroup.AppData, Safety.Review), temp);
        var root = Tree.Folder(@"C:\", 100, null, local);
        var totals = TreeQueries.GroupTotals(root);
        Assert.Equal(70, totals[CleanupGroup.AppData]);
        Assert.Equal(30, totals[CleanupGroup.AppCaches]);
        Assert.Equal(root.Size, totals.Values.Sum());
    }

    [Fact]
    public void GroupItemsLeaveOutOtherGroups()
    {
        var appData = Tree.C(CleanupGroup.AppData, Safety.Review);
        var cache = Tree.Folder(@"C:\a\Code\Cache", 40, Tree.C(CleanupGroup.AppCaches, Safety.Safe));
        var state = Tree.Folder(@"C:\a\Code\User", 10, appData);
        var code = Tree.Folder(@"C:\a\Code", 50, appData, cache, state);
        var other = Tree.Folder(@"C:\a\Slack", 20, appData);
        var a = Tree.Folder(@"C:\a", 70, appData, code, other);
        var root = Tree.Folder(@"C:\", 70, null, a);

        var items = TreeQueries.GroupItems(CleanupGroup.AppData, root);
        Assert.Equal(["Slack", "User"], items.Select(n => n.Name));
        Assert.Equal(["Cache"], TreeQueries.GroupItems(CleanupGroup.AppCaches, root).Select(n => n.Name));
    }

    [Fact]
    public void OldFilesAreLargeAndUnopenedForTheChosenPeriod()
    {
        var now = new DateTime(2026, 6, 1);
        var old = Tree.File(@"C:\big.iso", 200_000_000, null, now.AddMonths(-13));
        var recent = Tree.File(@"C:\new.iso", 200_000_000, null, now.AddMonths(-1));
        var small = Tree.File(@"C:\small.bin", 50_000_000, null, now.AddYears(-3));
        var root = Tree.Folder(@"C:\", 450_000_000, null, old, recent, small);
        Assert.Equal(["big.iso"], TreeQueries.OldFiles(root, 12, now).Select(n => n.Name));
        Assert.Empty(TreeQueries.OldFiles(root, 24, now));
    }

    [Fact]
    public void MakeupFollowsMostOfTheBytes()
    {
        var cache = Tree.Folder(@"C:\x\Cache", 80, Tree.C(CleanupGroup.AppCaches, Safety.Safe));
        var x = Tree.Folder(@"C:\x", 100, Tree.C(CleanupGroup.AppData, Safety.Review), cache);
        Assert.Equal((CleanupGroup.AppCaches, Safety.Safe), TreeQueries.Makeup(x));
    }
}

public class SuggestionTests
{
    public SuggestionTests() => TestSetup.Once();

    [Fact]
    public void SafeSuggestionsComeFirstAndSmallOnesAreDropped()
    {
        var dev = Tree.Folder(@"C:\Users\alex\.nuget\packages", 3_000_000_000, Tree.C(CleanupGroup.DeveloperCaches, Safety.Safe),
            Tree.Folder(@"C:\Users\alex\.nuget\packages\newtonsoft.json", 3_000_000_000, Tree.C(CleanupGroup.DeveloperCaches, Safety.Safe)));
        var dl = Tree.Folder(@"C:\Users\alex\Downloads", 9_000_000_000, Tree.C(CleanupGroup.Downloads, Safety.Review),
            Tree.File(@"C:\Users\alex\Downloads\setup.exe", 9_000_000_000, Tree.C(CleanupGroup.Downloads, Safety.Review), DateTime.Now.AddYears(-1)));
        var trash = Tree.Folder(@"C:\$Recycle.Bin", 10_000_000, Tree.C(CleanupGroup.Trash, Safety.Safe),
            Tree.Folder(@"C:\$Recycle.Bin\S-1", 10_000_000, Tree.C(CleanupGroup.Trash, Safety.Safe)));
        var root = Tree.Folder(@"C:\", 12_010_000_000, null, dev, dl, trash);
        var model = new AppModel(new FakePlatform(), a => a(), new Classifier("alex"), @"C:\");

        var suggestions = Suggestion.Make(root, model.CanSelect, DateTime.Now, @"C:\Users\alex", 500_000_000, 12);
        Assert.Equal("developerCaches", suggestions[0].Id);
        Assert.DoesNotContain(suggestions, s => s.Id == "trash");
        Assert.Contains(suggestions, s => s.Id == "downloads");
        Assert.Contains(suggestions, s => s.Id == "installers" && s.Items.Single().Name == "setup.exe");
    }

    [Fact]
    public void HibernationFileGetsAnAdministratorCommand()
    {
        var sys = Tree.C(CleanupGroup.System, Safety.Managed);
        var root = Tree.Folder(@"C:\", 16_000_000_000, null, Tree.File(@"C:\hiberfil.sys", 16_000_000_000, sys));
        var model = new AppModel(new FakePlatform(), a => a(), new Classifier("alex"), @"C:\");
        var card = Suggestion.Make(root, model.CanSelect, DateTime.Now, @"C:\Users\alex", 500_000_000, 12)
            .Single(s => s.Id == "hibernation");
        Assert.Equal("powercfg /hibernate off", card.HowTo!.Command);
        Assert.True(card.HowTo.CommandNeedsAdministrator);
        Assert.False(model.CanSelect(root.Children[0]));
    }

    [Fact]
    public void CombinedSizeCountsNestedItemsOnce()
    {
        var inner = Tree.Folder(@"C:\a\b", 40);
        var outer = Tree.Folder(@"C:\a", 100, null, inner);
        Tree.Folder(@"C:\", 100, null, outer);
        var one = new Suggestion { Id = "1", Title = "", Detail = "", Symbol = "", Safety = Safety.Safe, Items = [outer] };
        var two = new Suggestion { Id = "2", Title = "", Detail = "", Symbol = "", Safety = Safety.Safe, Items = [inner] };
        Assert.Equal(100, Suggestion.CombinedSize([one, two]));
    }
}

public class BlockedFoldersTests
{
    public BlockedFoldersTests() => TestSetup.Once();

    [Fact]
    public void WithoutAdministratorEverythingOutsideYourFolderNeedsIt()
    {
        var sections = BlockedFolders.Sections(
            [@"C:\Windows\CSC", @"C:\Users\sam", @"C:\Users\alex\AppData\Local\Microsoft\Credentials"], "alex", isElevated: false);
        Assert.Equal([BlockedReason.NeedsAdministrator, BlockedReason.ProtectedInHome], sections.Select(s => s.Reason));
        Assert.Equal([@"C:\Users\sam", @"C:\Windows\CSC"], sections[0].Paths);
    }

    [Fact]
    public void AsAdministratorTheRestIsWindowsOrOtherAccounts()
    {
        var sections = BlockedFolders.Sections([@"C:\System Volume Information", @"C:\Users\sam\NTUSER"], "alex", isElevated: true);
        Assert.Equal([BlockedReason.OtherAccounts, BlockedReason.System], sections.Select(s => s.Reason));
    }
}

public class TerminalCommandTests
{
    public TerminalCommandTests() => TestSetup.Once();

    [Fact]
    public void ScriptShowsAndRunsTheCommand()
    {
        var script = TerminalCommand.Script("docker system prune -a");
        Assert.Contains("\r\n  docker system prune -a\r\n", script);
        Assert.Contains("Write-Host '> docker system prune -a'", script);
        Assert.Contains("+ [string]$code +", script);
    }

    [Fact]
    public void QuotesCannotBreakOut()
    {
        Assert.Equal("'it''s'", TerminalCommand.Quoted("it's"));
    }
}

public class RescanTests : IDisposable
{
    readonly string folder;
    readonly AppModel model;
    // Background work posts here; Settle runs it on the test's own thread, like a window would.
    readonly System.Collections.Concurrent.BlockingCollection<Action> posted = new();

    public RescanTests()
    {
        TestSetup.Once();
        folder = Path.Combine(Path.GetTempPath(), "warren-rescan-" + Guid.NewGuid().ToString("N"));
        Write("cache/sub/big", 4_000_000);
        Write("cache/other", 2_000_000);
        Write("keep/file", 3_000_000);
        model = new AppModel(new PortablePlatform(), posted.Add, new Classifier("alex"), folder);
        model.StartScan();
        while (model.IsScanning) Next();
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    void Next()
    {
        Assert.True(posted.TryTake(out var action, TimeSpan.FromSeconds(20)), "nothing happened");
        action!();
    }

    void Settle() { while (model.IsRescanningAnything) Next(); }

    string At(string path) => Path.Combine([folder, .. path.Split('/')]);
    ScanNode? Node(string path) => TreeQueries.At(At(path), model.Root!);

    void Write(string path, int size)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        File.WriteAllBytes(At(path), Enumerable.Repeat((byte)1, size).ToArray());
    }

    void Rescan(params string[] paths)
    {
        model.Rescan(paths.Select(At));
        Assert.True(model.IsRescanningAnything);
        Settle();
    }

    [Fact]
    public void OnlyTheGivenFolderIsScannedAgain()
    {
        var keep = Node("keep");
        long before = model.Root!.Size, sub = Node("cache/sub")!.Size;
        Directory.Delete(At("cache/sub"), true);
        Write("keep/new", 5_000_000);
        Rescan("cache", "cache/sub");
        Assert.Equal(before - sub, model.Root.Size);
        Assert.Equal(model.Root.Size, model.Root.Children.Sum(n => n.Size));
        Assert.Same(keep, Node("keep"));
        Assert.Equal(model.Root.Size, model.Totals[SidebarItem.All]);
    }

    [Fact]
    public void GoneItemsAreTakenOutAndRecreatedOnesComeBack()
    {
        Directory.Delete(At("cache"), true);
        File.Delete(At("keep/file"));
        Rescan("cache", "keep/file");
        Assert.Null(Node("cache"));
        Assert.Null(Node("keep/file"));
        Assert.Equal(0, model.Root!.Size);

        Write("cache/other", 2_000_000);
        Write("keep/file", 1_500_000);
        Rescan("cache", "keep/file");
        Assert.Same(Node("cache"), Node("cache/other")!.Parent);
        Assert.Equal(Node("keep")!.Size, Node("keep/file")!.Size);
    }

    [Fact]
    public void MapAndSelectionFollowTheRescannedFolder()
    {
        var sub = Node("cache/sub")!;
        model.Focus = sub;
        model.SetSelected(sub, true);
        Rescan("cache");
        Assert.NotSame(sub, Node("cache/sub"));
        Assert.Same(Node("cache/sub"), model.Focus);
        Assert.Same(Node("cache/sub"), Assert.Single(model.EffectiveSelection));

        Directory.Delete(At("cache/sub"), true);
        Rescan("cache");
        Assert.Same(Node("cache"), model.Focus);
        Assert.Empty(model.EffectiveSelection);
    }

    [Fact]
    public void ACleanupDuringARescanIsNotMissed()
    {
        model.Rescan([At("cache")]);
        Directory.Delete(At("cache/sub"), true);
        model.Rescan([At("cache/sub")]);
        Settle();
        Assert.Null(Node("cache/sub"));
    }

    [Fact]
    public void SystemCardsOnlyRescanTheirOwnItems()
    {
        var item = Node("keep/file")!;
        var card = new Suggestion { Id = "x", Title = "", Detail = "", Symbol = "", Safety = Safety.Managed, Group = CleanupGroup.System, Items = [item] };
        Assert.Same(item, Assert.Single(model.Places(card)));
    }

    [Fact]
    public void PathsAreFoundOnWindowsDrivesToo()
    {
        var b = Tree.Folder(@"C:\a\b", 10);
        var a = Tree.Folder(@"C:\a", 10, null, b);
        var root = Tree.Folder(@"C:\", 10, null, a);
        Assert.Same(b, TreeQueries.At(@"C:\a\b", root));
        Assert.Same(a, TreeQueries.At(TreeQueries.ParentPath(@"C:\a\b"), root));
        Assert.Same(root, TreeQueries.At(TreeQueries.ParentPath(@"C:\a"), root));
        Assert.Null(TreeQueries.At(@"C:\ab", root));
    }

    [Fact]
    public async Task MarkerEndsTheWait()
    {
        var marker = CommandMarker.Create();
        var wait = CommandMarker.WaitAsync(marker);
        Assert.False(wait.IsCompleted);
        File.Delete(marker);
        await wait.WaitAsync(TimeSpan.FromSeconds(10));

        marker = CommandMarker.Create();
        await CommandMarker.WaitAsync(marker, () => true).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(File.Exists(marker));
        Assert.Contains("finally { Remove-Item -LiteralPath 'C:\\it''s'", TerminalCommand.Script("x", @"C:\it's"));
    }
}

public class LocalizationTests
{
    [Fact]
    public void PluralRules()
    {
        Assert.Equal("one", L.PluralCategory("ru", 21));
        Assert.Equal("few", L.PluralCategory("ru", 3));
        Assert.Equal("many", L.PluralCategory("ru", 12));
        Assert.Equal("one", L.PluralCategory("fr", 0));
        Assert.Equal("two", L.PluralCategory("ar", 2));
        Assert.Equal("many", L.PluralCategory("ar", 11));
        Assert.Equal("other", L.PluralCategory("ja", 1));
    }

    [Fact]
    public void FormatsPositionalArguments()
    {
        Assert.Equal("b a", L.Format("%2$@ %1$@", ["a", "b"]));
        Assert.Equal("5% of x", L.Format("%lld%% of %@", [5, "x"]));
    }

    [Fact]
    public void ReadsTheMacTranslations()
    {
        lock (typeof(L))
        {
            try
            {
                L.Load("ru");
                Assert.Equal("Отмена", L.T("Cancel"));
                Assert.Contains("1", L.T("%lld folders", 1));
                Assert.NotEqual(L.T("%lld folders", 1), L.T("%lld folders", 5).Replace("5", "1"));
                // Windows-only text comes from Localization/ru.json, with its plural forms.
                Assert.Equal("Корзина", L.T("Recycle Bin"));
                Assert.NotEqual(L.T("Moved %lld items to the Recycle Bin.", 1), L.T("Moved %lld items to the Recycle Bin.", 5).Replace("5", "1"));
                L.Load("he");
                Assert.True(L.IsRightToLeft);
            }
            finally { L.Load("en"); }
        }
    }

    [Fact]
    public void EnglishPluralsComeFromTheMacFile()
    {
        TestSetup.Once();
        Assert.Equal("1 folder", L.T("%lld folders", 1));
        Assert.Equal("3 folders", L.T("%lld folders", 3));
    }

    [Fact]
    public void MatchesWindowsCultures()
    {
        Assert.Equal("pt-BR", L.Match(new System.Globalization.CultureInfo("pt-PT")));
        Assert.Equal("zh-Hans", L.Match(new System.Globalization.CultureInfo("zh-CN")));
        Assert.Equal("de", L.Match(new System.Globalization.CultureInfo("de-AT")));
        Assert.Equal("en", L.Match(new System.Globalization.CultureInfo("nl-NL")));
    }
}

public class ScanTests
{
    public ScanTests() => TestSetup.Once();

    [Theory]
    [InlineData(@"C:\Users\alex", "alex", "alex")]
    [InlineData(@"C:\Users\alex.OFFICE", "alex", "alex.OFFICE")]
    [InlineData(@"D:\Users\oldname\", "newname", "oldname")]
    [InlineData(@"C:\Windows\system32\config\systemprofile", "SYSTEM", "SYSTEM")]
    [InlineData("", "alex", "alex")]
    public void UserFolderIsFoundByItsOwnName(string profile, string userName, string expected)
        => Assert.Equal(expected, Classifier.UserFolderName(profile, userName));

    [Fact]
    public void OwnFolderIsNotAnotherAccountWhenNamedDifferently()
    {
        var c = new Classifier(Classifier.UserFolderName(@"C:\Users\alex.OFFICE", "alex"));
        Classification At(string path, string name) => c.Classify(path, name, true, [], Classification.Unclassified);
        Assert.Equal(CleanupGroup.Other, At(@"C:\Users\alex.OFFICE", "alex.OFFICE").Group);
        Assert.Equal(CleanupGroup.Downloads, At(@"C:\Users\alex.OFFICE\Downloads", "Downloads").Group);
        Assert.Equal(CleanupGroup.OtherUsers, At(@"C:\Users\sam", "sam").Group);
    }

    [Fact]
    public async Task ScansAFolderAndFoldsSmallFiles()
    {
        // Not the temp folder: Windows can give its path in short form (C:\Users\ALEXAN~1), which
        // doesn't match the user's folder and so counts as another account's.
        var dir = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "warren-scan-" + Guid.NewGuid())).FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "big.bin"), new byte[2_000_000]);
            File.WriteAllBytes(Path.Combine(dir, "a.txt"), new byte[10]);
            Directory.CreateDirectory(Path.Combine(dir, "proj", "node_modules"));
            File.WriteAllText(Path.Combine(dir, "proj", "package.json"), "{}");
            File.WriteAllBytes(Path.Combine(dir, "proj", "node_modules", "lib.js"), new byte[1_500_000]);

            var scanner = new Scanner(_ => { }, new Classifier(), new PortableDirectoryLister());
            var (root, unreadable) = await scanner.ScanAsync(dir, CancellationToken.None);
            Assert.Empty(unreadable);
            Assert.Equal(4, root.FileCount);
            Assert.Contains(root.Children, n => n.Name == "big.bin");
            Assert.Contains(root.Children, n => n.IsAggregate);
            var nm = root.Children.Single(n => n.Name == "proj").Children.Single(n => n.Name == "node_modules");
            Assert.Equal(CleanupGroup.BuildOutput, nm.Group);
            Assert.Equal(root.Size, root.Children.Sum(n => n.Size));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void WorktreeLinkIsToldApartFromSubmodule()
    {
        var dir = Directory.CreateTempSubdirectory("warren-git").FullName;
        try
        {
            var worktree = Path.Combine(dir, "wt.git");
            var submodule = Path.Combine(dir, "sub.git");
            File.WriteAllText(worktree, "gitdir: C:/code/app/.git/worktrees/feature\n");
            File.WriteAllText(submodule, "gitdir: ../.git/modules/lib\n");
            Assert.True(Scanner.IsWorktreeLink(worktree));
            Assert.False(Scanner.IsWorktreeLink(submodule));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class ScanArchiveTests
{
    public ScanArchiveTests() => TestSetup.Once();

    [Fact]
    public void SavedScanRoundTrips()
    {
        var access = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var file = Tree.File(@"C:\Users\alex\a.iso", 5_000_000, Tree.C(CleanupGroup.Downloads, Safety.Review), access);
        var agg = new ScanNode("Smaller files (3)", @"C:\Users\alex", false, Classification.Unclassified)
        { Size = 300, FileCount = 3, IsAggregate = true };
        var alex = Tree.Folder(@"C:\Users\alex", 5_000_300, null, file, agg);
        alex.IsGitWorktree = true;
        var root = new ScanNode("Windows (C:)", @"C:\", true, Classification.Unclassified) { Size = 5_000_300 };
        var users = Tree.Folder(@"C:\Users", 5_000_300, null, alex);
        users.Parent = root; root.Children.Add(users);

        var archive = new ScanArchive(root, new DateTime(2026, 1, 1), [@"C:\Windows\CSC"]);
        var path = ScanStore.Save(archive);
        var loaded = ScanStore.Load(path).MakeTree()!;

        Assert.Equal("Windows (C:)", loaded.Name);
        var alex2 = loaded.Children[0].Children[0];
        Assert.Equal(@"C:\Users\alex", alex2.Path);
        Assert.True(alex2.IsGitWorktree);
        Assert.Equal(@"C:\Users\alex\a.iso", alex2.Children[0].Path);
        Assert.Equal(access, alex2.Children[0].LastAccess!.Value, TimeSpan.FromSeconds(1));
        Assert.Equal(CleanupGroup.Downloads, alex2.Children[0].Group);
        Assert.True(alex2.Children[1].IsAggregate);
        Assert.Equal(@"C:\Users\alex", alex2.Children[1].Path);
        Assert.Contains(ScanStore.Entries(), e => e.Path == path);
    }

    /// <summary>Scans saved by 0.4.1 and earlier call npm's own files Safe.</summary>
    [Fact]
    public void OldSavedScansLoseTheWrongSafeLabel()
    {
        var build = Tree.C(CleanupGroup.BuildOutput, Safety.Safe);
        var small = new ScanNode("Smaller files (2)", @"C:\tools\node_modules\npm\node_modules", false, build)
        { Size = 5, FileCount = 2, IsAggregate = true };
        var npm = Tree.Folder(@"C:\tools\node_modules\npm\node_modules", 15, build,
            Tree.Folder(@"C:\tools\node_modules\npm\node_modules\semver", 10, build), small);
        var tools = Tree.Folder(@"C:\tools", 15, null, Tree.Folder(@"C:\tools\node_modules", 15, null,
            Tree.Folder(@"C:\tools\node_modules\npm", 15, null, npm)));
        var app = Tree.Folder(@"C:\app", 10, null, Tree.Folder(@"C:\app\node_modules", 10, build,
            Tree.Folder(@"C:\app\node_modules\react", 10, build, Tree.Folder(@"C:\app\node_modules\react\node_modules", 10, build))));
        var root = new ScanNode("Windows (C:)", @"C:\", true, Classification.Unclassified) { Size = 25 };
        foreach (var top in new[] { tools, app }) { top.Parent = root; root.Children.Add(top); }

        var loaded = new ScanArchive(root, DateTime.Now, []).MakeTree()!;

        void Check(ScanNode node)
        {
            bool project = node.Path.StartsWith(@"C:\app\node_modules");
            Assert.Equal(project ? (CleanupGroup.BuildOutput, Safety.Safe) : (CleanupGroup.Other, Safety.Review),
                         (node.Group, node.Safety));
            node.Children.ForEach(Check);
        }
        Check(loaded);
    }

    [Fact]
    public void DamagedArchiveIsRefused()
    {
        var archive = new ScanArchive { Names = ["a", "b"], Parents = [-1] };
        Assert.Null(archive.MakeTree());
    }
}

public class ModelTests
{
    public ModelTests() => TestSetup.Once();

    static (AppModel, FakePlatform, ScanNode) Make(ScanNode root)
    {
        var platform = new FakePlatform();
        var model = new AppModel(platform, a => a(), new Classifier("alex"), @"C:\");
        typeof(AppModel).GetMethod("Show", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(model, [root, new List<string>(), DateTime.Now, null]);
        return (model, platform, root);
    }

    [Fact]
    public void BackAndForwardRememberFolders()
    {
        var b = Tree.Folder(@"C:\a\b", 10, null, Tree.File(@"C:\a\b\f", 10));
        var a = Tree.Folder(@"C:\a", 10, null, b);
        var (model, _, root) = Make(Tree.Folder(@"C:\", 10, null, a));
        model.ZoomInto(a);
        model.ZoomInto(b);
        model.GoBack();
        Assert.Same(a, model.Focus);
        model.GoBack();
        Assert.Same(root, model.Focus);
        model.GoForward();
        Assert.Same(a, model.Focus);
    }

    [Fact]
    public void SearchFindsNamesAnywhereAndSkipsNestedMatches()
    {
        var inner = Tree.Folder(@"C:\p\node_modules\x\node_modules", 5);
        var outer = Tree.Folder(@"C:\p\node_modules", 20, null, Tree.Folder(@"C:\p\node_modules\x", 5, null, inner));
        var (model, _, _) = Make(Tree.Folder(@"C:\", 20, null, Tree.Folder(@"C:\p", 20, null, outer)));
        model.SearchQuery = "NODE_mod";
        Assert.Equal([outer], model.ListItems);
    }

    [Fact]
    public void RecyclingRemovesItemsAndReportsLockedOnes()
    {
        var keep = Tree.File(@"C:\Users\alex\Downloads\keep.zip", 10_000_000, Tree.C(CleanupGroup.Downloads, Safety.Review));
        var go = Tree.File(@"C:\Users\alex\Downloads\go.zip", 20_000_000, Tree.C(CleanupGroup.Downloads, Safety.Review));
        var locked = Tree.File(@"C:\Users\alex\Downloads\locked.zip", 30_000_000, Tree.C(CleanupGroup.Downloads, Safety.Review));
        var dl = Tree.Folder(@"C:\Users\alex\Downloads", 60_000_000, Tree.C(CleanupGroup.Downloads, Safety.Review), locked, go, keep);
        var (model, platform, root) = Make(Tree.Folder(@"C:\", 60_000_000, null, dl));
        platform.Locked.Add(locked.Path);

        model.SetSelected([go, locked], true);
        Assert.Equal(50_000_000, model.SelectionSize);
        model.MoveSelectionToRecycleBin();

        Assert.Equal([go.Path], platform.Recycled);
        Assert.Equal(20_000_000, platform.Sizes[go.Path]);
        Assert.Equal(40_000_000, root.Size);
        Assert.Equal([locked], model.LockedItems);
        Assert.Contains("Recycle Bin", model.StatusMessage);
    }

    [Fact]
    public void ActingOnAGoneItemShowsTheMessageAndChangesNothing()
    {
        var gone = Tree.Folder(@"C:\gone", 10, null, Tree.File(@"C:\gone\f", 10));
        var (model, platform, root) = Make(Tree.Folder(@"C:\", 10, null, gone));
        platform.Missing.Add(gone.Path);
        string? missing = null;
        model.ItemMissing += name => missing = name;
        model.ZoomInto(gone);
        Assert.Equal("gone", missing);
        Assert.Same(root, model.Focus);
    }

    [Fact]
    public void ManagedAndSystemItemsCannotBeSelected()
    {
        var win = Tree.Folder(@"C:\Windows", 10, Tree.C(CleanupGroup.System, Safety.Managed));
        var docker = Tree.Folder(@"C:\Users\alex\AppData\Local\Docker", 10, Tree.C(CleanupGroup.Docker, Safety.Managed));
        var (model, _, root) = Make(Tree.Folder(@"C:\", 20, null, win, docker));
        Assert.False(model.CanSelect(win));
        Assert.False(model.CanSelect(docker));
        Assert.False(model.CanSelect(root));
    }
}

public class UpdateCheckTests
{
    [Fact]
    public void ComparesVersionsPartByPart()
    {
        Assert.True(UpdateChecker.IsNewer(new ReleaseInfo("1.2.10", null, "", null), "1.2.9", 0));
        Assert.False(UpdateChecker.IsNewer(new ReleaseInfo("1.2", null, "", null), "1.2.0", 0));
        Assert.True(UpdateChecker.IsNewer(new ReleaseInfo("1.2", 5, "", null), "1.2", 4));
        Assert.False(UpdateChecker.IsNewer(new ReleaseInfo("9.9", null, "", null), "dev", 0));
    }
}

public class BytesTests
{
    public BytesTests() => TestSetup.Once();

    [Fact]
    public void DecimalUnitsLikeTheMac()
    {
        Assert.Equal("Zero KB", Bytes.Format(0));
        Assert.Equal("12 KB", Bytes.Format(12_000));
        Assert.Equal("1.5 MB", Bytes.Format(1_500_000));
        Assert.Equal("1.23 GB", Bytes.Format(1_234_000_000));
        Assert.Equal("500 MB", Bytes.Format(500_000_000));
    }
}

public class RecycleBinRecordTests
{
    [Fact]
    public void RecordHasWindowsLayout()
    {
        var when = new DateTime(2026, 12, 17, 16, 0, 0, DateTimeKind.Utc);
        var path = @"C:\Users\me\AppData\Local\npm-cache";
        var bytes = RecycleBinRecord.Info(path, 1_234_567, when);
        // 8 version + 8 size + 8 time + 4 length + the path in UTF-16 with its terminating zero.
        Assert.Equal(28 + (path.Length + 1) * 2, bytes.Length);
        Assert.Equal(2L, BitConverter.ToInt64(bytes, 0));
        Assert.Equal(1_234_567L, BitConverter.ToInt64(bytes, 8));
        Assert.Equal(when.ToFileTimeUtc(), BitConverter.ToInt64(bytes, 16));
        Assert.Equal(path.Length + 1, BitConverter.ToInt32(bytes, 24));
        Assert.Equal(0, BitConverter.ToInt16(bytes, bytes.Length - 2));

        var read = RecycleBinRecord.Read(bytes);
        Assert.NotNull(read);
        Assert.Equal(path, read.Value.Path);
        Assert.Equal(1_234_567L, read.Value.Size);
        Assert.Equal(when, read.Value.DeletedUtc);
    }

    [Fact]
    public void LongPathsFit()
    {
        var path = @"C:\dev\app\" + string.Join(@"\", Enumerable.Repeat("node_modules", 40));
        var read = RecycleBinRecord.Read(RecycleBinRecord.Info(path, 1, DateTime.UtcNow));
        Assert.Equal(path, read?.Path);
    }

    [Fact]
    public void BinIsOnTheSameDrive()
    {
        const string sid = "S-1-5-21-1-2-3-1001";
        Assert.Equal(@"C:\$Recycle.Bin\" + sid, RecycleBinRecord.BinFolder(@"C:\Users\me\Downloads\big.iso", sid));
        Assert.Equal(@"D:\$Recycle.Bin\" + sid, RecycleBinRecord.BinFolder(@"D:\Games\old", sid));
        Assert.Null(RecycleBinRecord.BinFolder(@"C:\", sid));
        Assert.Null(RecycleBinRecord.BinFolder(@"\\server\share\folder", sid));
        Assert.Null(RecycleBinRecord.BinFolder(@"C:\$Recycle.Bin\" + sid + @"\$RABC123", sid));
        Assert.Null(RecycleBinRecord.BinFolder(@"c:\$RECYCLE.BIN", sid));
    }

    [Fact]
    public void NamesKeepTheExtension()
    {
        Assert.Equal(".iso", RecycleBinRecord.Extension(@"C:\Users\me\Downloads\big.iso"));
        Assert.Equal(".old", RecycleBinRecord.Extension(@"C:\Windows.old"));
        Assert.Equal("", RecycleBinRecord.Extension(@"C:\Users\me\AppData\Local\Temp\"));
        Assert.Equal("", RecycleBinRecord.Extension(@"C:\Users\me\.gradle"));
        var stem = RecycleBinRecord.Stem(new Random(1));
        Assert.Matches("^[A-Z0-9]{6}$", stem);
    }
}
