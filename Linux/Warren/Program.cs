using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace Warren.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // The copy that reads protected folders for the scan: no window, answers on its pipe, quits with Warren.
        if (args is [AdminLister.Argument])
            return AdminLister.Serve(Console.OpenStandardInput(), Console.OpenStandardOutput(), DirectoryListers.Default);

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        AppInfo.Version = version is null ? "dev" : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        AppInfo.Build = version?.Revision ?? 0;
        L.Load(Settings.Language);

        return AppBuilder.Configure<WarrenApp>().UsePlatformDetect().WithInterFont()
            // Matches the .desktop file, so the dock shows Warren's icon.
            .With(new X11PlatformOptions { WmClass = "dutydesk-warren" })
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnMainWindowClose);
    }
}

public sealed class WarrenApp : Application
{
    public override void Initialize()
    {
        Name = AppInfo.Name;
        Styles.Add(new FluentTheme());
        Skin.Apply(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var model = new AppModel(new LinuxPlatform(), action => Dispatcher.UIThread.Post(action));
            var window = new MainWindow(model, new UpdateChecker());
            desktop.MainWindow = window;
            desktop.Exit += (_, _) => DirectoryListers.Admin?.Dispose();
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                // Say what went wrong instead of vanishing; the window stays usable.
                if (!window.IsVisible) return;
                e.Handled = true;
                _ = Dialogs.Tell(window, L.T("Something went wrong"), e.Exception.Message);
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
