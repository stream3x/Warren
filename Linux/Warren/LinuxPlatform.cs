using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;

namespace Warren.App;

/// <summary>Warren's link to the desktop: the file manager, the browser, a terminal.</summary>
public sealed class LinuxPlatform : PortablePlatform
{
    public override void Reveal(string path) => _ = RevealAsync(path);

    /// <summary>Asks the file manager to select the item; opens its folder when the file manager can't.</summary>
    static async Task RevealAsync(string path)
    {
        // dbus-send splits lists at commas, so a comma in a name has to be escaped too (EscapeDataString does).
        var uri = "file://" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
        if (await Run("dbus-send", "--session", "--print-reply", "--reply-timeout=5000", "--dest=org.freedesktop.FileManager1",
                      "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1.ShowItems", $"array:string:{uri}", "string:")) return;
        Open(Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? "/");
    }

    static async Task<bool> Run(string program, params string[] arguments)
    {
        try
        {
            var info = new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = Process.Start(info)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            await Task.WhenAll(output, errors);
            return process.ExitCode == 0;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Opens a web page or a folder in the person's own app for it.</summary>
    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo("xdg-open", [target]))?.Dispose(); } catch (Exception) { }
    }

    public static async void CopyText(Control from, string text)
    {
        try { if (TopLevel.GetTopLevel(from)?.Clipboard is { } c) await c.SetTextAsync(text); }
        catch (Exception) { /* the clipboard is busy; nothing to do */ }
    }

    /// <summary>
    /// Opens a terminal window that runs <paramref name="command"/>. The task ends when the command
    /// does. Null when no terminal app was found.
    /// </summary>
    public static Task? RunInTerminal(string command)
    {
        foreach (var (name, arguments) in TerminalCommand.Terminals)
        {
            if (TerminalCommand.FindProgram(name) is not { } program) continue;
            var marker = CommandMarker.Create();
            try
            {
                Process.Start(new ProcessStartInfo(program, [.. arguments, "bash", TerminalCommand.WriteScript(command, marker)])
                {
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                })?.Dispose();
            }
            catch (Exception) { CommandMarker.Delete(marker); throw; }
            return CommandMarker.WaitAsync(marker);
        }
        return null;
    }

    /// <summary>Starts Warren again (after a language change) and closes this copy.</summary>
    public static void Relaunch()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!))?.Dispose();
            (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        }
        catch (Exception) { }
    }
}
