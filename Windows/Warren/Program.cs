using System.Reflection;
using System.Windows;
using System.Windows.Threading;

namespace Warren.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // The copy Warren starts as administrator to move items it couldn't: do that and quit.
        if (args.Length == 2 && args[0] == "--recycle")
            return WindowsPlatform.RunRecycleHelper(args[1]);

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        AppInfo.Version = version is null ? "dev" : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        AppInfo.Build = version?.Revision ?? 0;
        L.Load(Settings.Language);

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        Theme.Apply(app);
        app.DispatcherUnhandledException += (_, e) =>
        {
            // Say what went wrong instead of vanishing; the window stays usable.
            var owner = app.MainWindow is { IsLoaded: true, IsVisible: true } w ? w : null;
            Dialogs.Tell(owner, L.T("Something went wrong"), e.Exception.Message);
            e.Handled = true;
        };

        var platform = new WindowsPlatform();
        var dispatcher = Dispatcher.CurrentDispatcher;
        var model = new AppModel(platform, action => dispatcher.BeginInvoke(action));
        var updates = new UpdateChecker();
        var window = new MainWindow(model, updates, platform);
        app.MainWindow = window;
        return app.Run(window);
    }
}
