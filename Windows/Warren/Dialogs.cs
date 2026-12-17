using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Warren.App;

/// <summary>Questions and messages in the app's own colors, instead of the plain system message box.</summary>
public static class Dialogs
{
    public sealed record Choice(string Label, bool IsDefault = false, bool IsCancel = false, bool IsDestructive = false);

    /// <summary>Shows a message with buttons; returns the index of the one picked, or the cancel button's when closed.</summary>
    public static int Ask(Window? owner, string title, string message, params Choice[] choices)
    {
        var window = new Window
        {
            Title = AppInfo.Name,
            Owner = owner,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = owner is null,
            Background = Theme.Panel,
            FlowDirection = L.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            MaxWidth = 560,
        };
        int picked = Array.FindIndex(choices, c => c.IsCancel);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        for (int i = 0; i < choices.Length; i++)
        {
            int index = i;
            var c = choices[i];
            Button b = c.IsDefault
                ? Ui.AccentButton(c.Label, () => { }, large: true)
                : new Button { Content = c.Label, Padding = new Thickness(14, 6, 14, 7) };
            if (c.IsDestructive && c.IsDefault)
            {
                b.Background = Theme.Danger;
                ((TextBlock)b.Content).Foreground = Brushes.White;
            }
            b.IsDefault = c.IsDefault;
            b.IsCancel = c.IsCancel;
            b.MinWidth = 90;
            b.Margin = new Thickness(8, 0, 0, 0);
            b.Click += (_, _) => { picked = index; window.Close(); };
            buttons.Children.Add(b);
        }

        var body = new StackPanel { Margin = new Thickness(24, 20, 24, 20), MaxWidth = 500 };
        body.Children.Add(Ui.Text(title, 16, Theme.Text, FontWeights.SemiBold, wrap: true));
        if (!string.IsNullOrEmpty(message))
        {
            var text = Ui.Text(message, 13, Theme.SecondaryText, wrap: true);
            text.Margin = new Thickness(0, 10, 0, 0);
            body.Children.Add(text);
        }
        body.Children.Add(buttons);
        window.Content = body;
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
        window.ShowDialog();
        return picked;
    }

    public static void Tell(Window? owner, string title, string message) =>
        Ask(owner, title, message, new Choice(L.T("OK"), IsDefault: true, IsCancel: true));
}
