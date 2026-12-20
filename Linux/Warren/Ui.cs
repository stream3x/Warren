using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Warren.App;

/// <summary>A flat button: background with rounded corners, a light hover, dimmed when disabled.</summary>
public sealed class FlatButton : Button
{
    protected override Type StyleKeyOverride => typeof(FlatButton);
    bool keyboardFocus;

    public FlatButton(double radius)
    {
        CornerRadius = new CornerRadius(radius);
        // A border that's always there, so hover and focus change its color without moving the content.
        BorderThickness = new Thickness(1.5);
        BorderBrush = Brushes.Transparent;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        FocusAdorner = null;
        Template = new FuncControlTemplate<FlatButton>((b, scope) =>
        {
            var content = new ContentPresenter
            {
                Name = "PART_ContentPresenter",
                [!ContentPresenter.ContentProperty] = b[!ContentProperty],
                [!ContentPresenter.BackgroundProperty] = b[!BackgroundProperty],
                [!ContentPresenter.PaddingProperty] = b[!PaddingProperty],
                [!ContentPresenter.CornerRadiusProperty] = b[!CornerRadiusProperty],
                [!ContentPresenter.BorderBrushProperty] = b[!BorderBrushProperty],
                [!ContentPresenter.BorderThicknessProperty] = b[!BorderThicknessProperty],
                [!ContentPresenter.HorizontalContentAlignmentProperty] = b[!HorizontalContentAlignmentProperty],
                [!ContentPresenter.VerticalContentAlignmentProperty] = b[!VerticalContentAlignmentProperty],
            };
            scope.Register("PART_ContentPresenter", content);
            return content;
        });
    }

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        keyboardFocus = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
        Look();
    }

    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        keyboardFocus = false;
        Look();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty || change.Property == IsPressedProperty || change.Property == IsEffectivelyEnabledProperty) Look();
    }

    void Look()
    {
        Opacity = !IsEffectivelyEnabled ? 0.4 : IsPressed ? 0.7 : IsPointerOver ? 0.85 : 1;
        BorderBrush = keyboardFocus ? Skin.Accent : IsPointerOver && IsEffectivelyEnabled ? Skin.Separator : Brushes.Transparent;
    }
}

/// <summary>Small builders for the views, which are made in code.</summary>
public static class Ui
{
    public static readonly FontFamily MonoFont = new("JetBrains Mono, Cascadia Mono, DejaVu Sans Mono, Liberation Mono, Noto Sans Mono, monospace");
    /// <summary>The app's font, bundled, with the system's own for scripts it doesn't cover.</summary>
    public static readonly FontFamily TextFont = new("fonts:Inter#Inter");
    public static readonly Cursor Hand = new(StandardCursorType.Hand);

    static Bitmap? appIcon;
    public static Bitmap AppIcon => appIcon ??= new Bitmap(AssetLoader.Open(new Uri("avares://Warren/Assets/Warren-256.png")));

    public static FlowDirection Direction => L.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public static IconView Icon(string data, IBrush? brush = null, double size = 16) => new(data, brush ?? Skin.SecondaryText, size);

    public static TextBlock Text(string text, double size = 13, IBrush? brush = null, FontWeight? weight = null,
                                 bool wrap = false, bool trimming = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = brush ?? Skin.Text,
        FontWeight = weight ?? FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = trimming ? TextTrimming.CharacterEllipsis : TextTrimming.None,
    };

    /// <summary>Digits that keep their width, so sizes don't jiggle as they change.</summary>
    public static TextBlock Number(string text, double size = 13, IBrush? brush = null, FontWeight? weight = null)
    {
        var t = Text(text, size, brush, weight);
        t.FontFeatures = [FontFeature.Parse("tnum")];
        return t;
    }

    /// <summary>A path or other text that must read left to right inside Hebrew or Arabic.</summary>
    public static TextBlock PathText(string path, double size = 12, IBrush? brush = null)
    {
        var t = Text(path, size, brush ?? Skin.SecondaryText, trimming: true);
        t.FlowDirection = FlowDirection.LeftToRight;
        return t.Tip(path);
    }

    public static T Tip<T>(this T control, string? text) where T : Control
    {
        ToolTip.SetTip(control, string.IsNullOrEmpty(text) ? null : text);
        return control;
    }

    public static T Margin<T>(this T control, double left, double top = 0, double right = 0, double bottom = 0) where T : Control
    {
        control.Margin = new Thickness(left, top, right, bottom);
        return control;
    }

    public static T Docked<T>(this T control, Dock dock) where T : Control
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    public static T At<T>(this T control, int column = 0, int row = 0) where T : Control
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        return control;
    }

    public static StackPanel Row(double spacing, params Control[] children) => Stack(Orientation.Horizontal, spacing, children);
    public static StackPanel Column(double spacing, params Control[] children) => Stack(Orientation.Vertical, spacing, children);

    static StackPanel Stack(Orientation orientation, double spacing, Control[] children)
    {
        var p = new StackPanel { Orientation = orientation, Spacing = spacing };
        if (orientation == Orientation.Horizontal) p.VerticalAlignment = VerticalAlignment.Center;
        p.Children.AddRange(children);
        return p;
    }

    /// <summary>The last child fills what the docked ones leave.</summary>
    public static DockPanel Dock(params Control[] children)
    {
        var p = new DockPanel();
        p.Children.AddRange(children);
        return p;
    }

    /// <summary>A rounded box in the card color, used for panels and suggestion cards.</summary>
    public static Border Card(Control child, double padding = 12) => new()
    {
        Child = child,
        Padding = new Thickness(padding),
        Background = Skin.Card,
        BorderBrush = Skin.Separator,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
    };

    /// <summary>A standard button.</summary>
    public static Button Button(object content, Action onClick, string? tooltip = null, bool small = false)
    {
        var b = new Button
        {
            Content = content, CornerRadius = new CornerRadius(6), FontSize = small ? 12 : 13, VerticalAlignment = VerticalAlignment.Center,
            Padding = small ? new Thickness(8, 3, 8, 4) : new Thickness(12, 5, 12, 6),
        };
        b.Click += (_, _) => onClick();
        return b.Tip(tooltip);
    }

    /// <summary>A main action button: filled with the theme's accent, or dimmed once its job is done.</summary>
    public static FlatButton AccentButton(object label, Action onClick, string? tooltip = null, bool dimmed = false, bool large = false)
    {
        var b = new FlatButton(large ? 8 : 6)
        {
            Content = label is string s ? Text(s, large ? 14 : 12.5, dimmed ? Skin.Text : Skin.OnAccent, FontWeight.Medium) : label,
            Background = dimmed ? Skin.Brush(Skin.Current.Text, 0.18) : Skin.Accent,
            Padding = large ? new Thickness(14, 7) : new Thickness(10, 4),
            Cursor = Hand,
        };
        b.Click += (_, _) => onClick();
        return b.Tip(tooltip);
    }

    /// <summary>A text-only button, like a link.</summary>
    public static FlatButton Link(object content, Action onClick, string? tooltip = null)
    {
        var b = new FlatButton(4)
        {
            Content = content is string s ? Text(s, 12.5, Skin.Accent, FontWeight.Medium) : content,
            Background = Brushes.Transparent,
            Padding = new Thickness(2, 1),
            Cursor = Hand,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        b.Click += (_, _) => onClick();
        return b.Tip(tooltip);
    }

    /// <summary>A small square button with an icon, for toolbars.</summary>
    public static FlatButton IconButton(string icon, Action onClick, string tooltip, double size = 18)
    {
        var b = new FlatButton(6)
        {
            Content = Icon(icon, Skin.Text, size), Background = Brushes.Transparent, Width = 32, Height = 30, Padding = default, Cursor = Hand,
        };
        b.Click += (_, _) => onClick();
        return b.Named(tooltip).Tip(tooltip);
    }

    /// <summary>What a screen reader says for a control with no text of its own.</summary>
    public static T Named<T>(this T control, string name) where T : Control
    {
        AutomationProperties.SetName(control, name);
        return control;
    }

    /// <summary>A row of choices, one of them on.</summary>
    public static Border Segments(IEnumerable<(string Id, object Content, string Title)> options, string current, Action<string> pick, string tooltip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (id, content, title) in options)
        {
            var b = new FlatButton(5)
            {
                Content = content, Background = id == current ? Skin.Accent : Brushes.Transparent,
                Padding = content is IconView ? new Thickness(8, 3) : new Thickness(9, 2), MinHeight = 24,
            };
            b.Click += (_, _) => pick(id);
            row.Children.Add(b.Named(title).Tip(content is IconView ? title : null));
        }
        return new Border
        {
            Child = row, CornerRadius = new CornerRadius(7), BorderBrush = Skin.Separator, BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        }.Tip(tooltip);
    }

    /// <summary>"Safe", "Review" or "Managed" in a tinted capsule.</summary>
    public static Border SafetyBadge(Safety safety) => new Border
    {
        Child = Text(safety.Title(), 11.5, Skin.SafetyBrush(safety), FontWeight.Medium),
        Background = Skin.Brush(safety.Rgb(), 0.18),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(7, 1),
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
    }.Tip(safety.Explanation());

    /// <summary>A thin bar showing a share of a whole.</summary>
    public static Grid ShareBar(double fraction, IBrush fill, double height = 3, double minimum = 3)
    {
        var radius = new CornerRadius(height / 2);
        var grid = new Grid { Height = height };
        grid.Children.Add(new Border { Background = Skin.Brush(Skin.Current.Text, 0.07), CornerRadius = radius });
        if (fraction > 0)
        {
            fraction = Math.Min(1, fraction);
            var columns = new Grid { ColumnDefinitions = [new ColumnDefinition(fraction, GridUnitType.Star), new ColumnDefinition(1 - fraction, GridUnitType.Star)] };
            columns.ColumnDefinitions[0].MinWidth = minimum;
            columns.Children.Add(new Border { Background = fill, CornerRadius = radius });
            grid.Children.Add(columns);
        }
        return grid;
    }

    public static Border HLine() => new() { Height = 1, Background = Skin.Separator };

    public static ProgressBar Busy(double width) => new()
    {
        IsIndeterminate = true, MinWidth = 0, Width = width, MinHeight = 4, Height = 4, Foreground = Skin.Accent, VerticalAlignment = VerticalAlignment.Center,
    };

    public static MenuItem MenuItem(string header, Action onClick, KeyGesture? gesture = null, bool enabled = true, bool? on = null)
    {
        var item = new MenuItem { Header = header, InputGesture = gesture, IsEnabled = enabled };
        if (on is { } value)
        {
            item.ToggleType = MenuItemToggleType.Radio;
            item.IsChecked = value;
        }
        item.Click += (_, _) => onClick();
        return item;
    }

    /// <summary>A disclosure: a chevron and a label that fold <paramref name="content"/> in and out.</summary>
    public static StackPanel Disclosure(string closedLabel, string openLabel, Control content, bool expanded,
                                        IBrush? brush = null, Action<bool>? onToggle = null)
    {
        brush ??= Skin.SecondaryText;
        var chevron = Icon(expanded ? Icons.ChevronDown : Icons.ChevronRight, brush, 11);
        var label = Text(expanded ? openLabel : closedLabel, 12.5, brush);
        content.IsVisible = expanded;
        var header = Link(Row(5, chevron, label), () =>
        {
            bool open = content.IsVisible = !content.IsVisible;
            chevron.Data = open ? Icons.ChevronDown : Icons.ChevronRight;
            label.Text = open ? openLabel : closedLabel;
            onToggle?.Invoke(open);
        });
        return Column(0, header, content);
    }

    public static string ShortDate(DateTime d) => d.ToLocalTime().ToString("d", L.Culture);
    public static string DateTime(DateTime d) => d.ToLocalTime().ToString("g", L.Culture);
    public static string Time(DateTime d) => d.ToLocalTime().ToString("t", L.Culture);
}
