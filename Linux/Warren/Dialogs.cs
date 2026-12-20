using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Warren.App;

/// <summary>Questions and messages in the app's own colors.</summary>
public static class Dialogs
{
    public sealed record Choice(string Label, bool IsDefault = false, bool IsCancel = false, bool IsDestructive = false);

    /// <summary>Shows a message with buttons; returns the index of the one picked, or the cancel button's when closed.</summary>
    public static async Task<int> Ask(Window owner, string title, string message, params Choice[] choices)
    {
        var window = new Window
        {
            Title = AppInfo.Name, Icon = owner.Icon,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false, ShowInTaskbar = false,
            Background = Skin.Panel, Foreground = Skin.Text,
            FlowDirection = Ui.Direction,
            MaxWidth = 560,
        };
        int picked = Array.FindIndex(choices, c => c.IsCancel);

        var buttons = Ui.Row(8).Margin(0, 18);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        for (int i = 0; i < choices.Length; i++)
        {
            int index = i;
            var c = choices[i];
            void Pick() { picked = index; window.Close(); }
            Button b = c.IsDefault ? Ui.AccentButton(c.Label, Pick, large: true) : Ui.Button(c.Label, Pick);
            if (c is { IsDestructive: true, IsDefault: true })
            {
                b.Background = Skin.Danger;
                ((TextBlock)b.Content!).Foreground = Brushes.White;
            }
            if (!c.IsDefault) b.Padding = new Thickness(14, 8);
            b.HorizontalContentAlignment = HorizontalAlignment.Center;
            b.IsDefault = c.IsDefault;
            b.IsCancel = c.IsCancel;
            b.MinWidth = 90;
            buttons.Children.Add(b);
        }

        var body = Ui.Column(0, Ui.Text(title, 16, Skin.Text, FontWeight.SemiBold, wrap: true)).Margin(24, 20, 24, 20);
        body.MaxWidth = 500;
        if (!string.IsNullOrEmpty(message)) body.Children.Add(Ui.Text(message, 13, Skin.SecondaryText, wrap: true).Margin(0, 10));
        body.Children.Add(buttons);
        window.Content = body;
        // Without focus inside the window, Enter and Esc would go nowhere.
        window.Opened += (_, _) =>
        {
            window.Activate(); // some window managers leave the main window in front
            buttons.Children.OfType<Button>().FirstOrDefault(b => b.IsDefault)?.Focus();
        };
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
        await window.ShowDialog(owner);
        return picked;
    }

    public static Task Tell(Window owner, string title, string message) =>
        Ask(owner, title, message, new Choice(L.T("OK"), IsDefault: true, IsCancel: true));

    /// <summary>Shows a command, and runs it in a terminal window if the person agrees.</summary>
    public static async Task RunCommand(Window owner, string command, string explanation, Func<long?> freeSpace, Action<long?> finished)
    {
        int answer = await Ask(owner, L.T("Run this command in Terminal?"), explanation,
            new Choice(L.T("Cancel"), IsCancel: true), new Choice(L.T("Run in Terminal"), IsDefault: true));
        if (answer != 1) return;
        try
        {
            var before = freeSpace();
            if (LinuxPlatform.RunInTerminal(command) is { } running)
            {
                await running;
                finished(before);
            }
            else await Tell(owner, L.T("Couldn't open Terminal"), L.T("Terminal couldn't be found on this computer."));
        }
        catch (Exception e) { await Tell(owner, L.T("Couldn't open Terminal"), e.Message); }
    }
}
