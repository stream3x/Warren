using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Warren.App;

/// <summary>Small builders for the views, which are made in code.</summary>
public static class Ui
{
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas");

    // Glyphs from Segoe MDL2 Assets / Segoe Fluent Icons.
    public const string GBack = "", GForward = "", GUp = "", GSearch = "", GClose = "",
        GCheck = "", GChevronRight = "", GChevronLeft = "", GChevronDown = "", GMore = "",
        GFolder = "", GDocument = "", GHistory = "", GDelete = "", GDownload = "",
        GVideo = "", GPackage = "", GSettings = "", GPeople = "", GLock = "",
        GEye = "", GLightbulb = "", GRepair = "", GPhone = "", GDrive = "",
        GInfo = "", GGlobe = "", GColor = "", GRefresh = "", GStop = "",
        GCopy = "", GTerminal = "", GWarning = "", GCompleted = "", GSystem = "",
        GLibrary = "", GCode = "", GPage = "", GApps = "", GMonitor = "",
        GMoon = "", GShield = "", GPane = "", GFilter = "", GCpu = "";

    public static string Glyph(CleanupGroup g) => g switch
    {
        CleanupGroup.Applications => GApps,
        CleanupGroup.AppData => GPackage,
        CleanupGroup.AppCaches => GLibrary,
        CleanupGroup.DeveloperCaches => GRepair,
        CleanupGroup.BuildOutput => GSettings,
        CleanupGroup.Sdks => GPhone,
        CleanupGroup.Docker => GMonitor,
        CleanupGroup.Downloads => GDownload,
        CleanupGroup.Media => GVideo,
        CleanupGroup.Trash => GDelete,
        CleanupGroup.OtherUsers => GPeople,
        CleanupGroup.System => GSystem,
        _ => GDocument,
    };

    public static string Glyph(string symbol) => symbol switch
    {
        "hammer" => GRepair,
        "gear" => GSettings,
        "archive" => GLibrary,
        "trash" => GDelete,
        "download" => GDownload,
        "clock" => GHistory,
        "package" => GPackage,
        "phone" => GPhone,
        "cpu" => GCpu,
        "windows" => GSystem,
        "moon" => GMoon,
        "cube" => GMonitor,
        _ => GLightbulb,
    };

    public static TextBlock Icon(string glyph, Brush? brush = null, double size = 14) => new()
    {
        Text = glyph,
        FontFamily = IconFont,
        FontSize = size,
        Foreground = brush ?? Theme.SecondaryText,
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center,
    };

    public static TextBlock Text(string text, double size = 13, Brush? brush = null, FontWeight? weight = null,
                                 bool wrap = false, bool trimming = false)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = brush ?? Theme.Text,
            FontWeight = weight ?? FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (wrap) t.TextWrapping = TextWrapping.Wrap;
        if (trimming) t.TextTrimming = TextTrimming.CharacterEllipsis;
        return t;
    }

    /// <summary>Digits that keep their width, so sizes don't jiggle as they change.</summary>
    public static TextBlock Number(string text, double size = 13, Brush? brush = null, FontWeight? weight = null)
    {
        var t = Text(text, size, brush, weight);
        System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
    }

    /// <summary>A path or other text that must read left to right inside Hebrew or Arabic.</summary>
    public static TextBlock PathText(string path, double size = 12, Brush? brush = null)
    {
        var t = Text(path, size, brush ?? Theme.SecondaryText);
        t.FlowDirection = FlowDirection.LeftToRight;
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        t.ToolTip = path;
        return t;
    }

    public static StackPanel Row(double spacing, params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] is FrameworkElement fe && i > 0) fe.Margin = AddStart(fe.Margin, spacing);
            p.Children.Add(children[i]);
        }
        return p;
    }

    public static StackPanel Column(double spacing, params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Vertical };
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] is FrameworkElement fe && i > 0) fe.Margin = new Thickness(fe.Margin.Left, fe.Margin.Top + spacing, fe.Margin.Right, fe.Margin.Bottom);
            p.Children.Add(children[i]);
        }
        return p;
    }

    static Thickness AddStart(Thickness t, double v) => new(t.Left + v, t.Top, t.Right, t.Bottom);

    /// <summary>A rounded box in the card color, used for panels and suggestion cards.</summary>
    public static Border Card(UIElement child, double padding = 12) => new()
    {
        Child = child,
        Padding = new Thickness(padding),
        Background = Theme.Card,
        BorderBrush = Theme.Separator,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
    };

    /// <summary>A standard button.</summary>
    public static Button Button(string label, Action onClick, string? tooltip = null, bool small = false)
    {
        var b = new Button { Content = label, ToolTip = tooltip };
        if (small) { b.Padding = new Thickness(8, 2, 8, 3); b.FontSize = 12; }
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>A main action button: filled with the theme's accent, or dimmed once its job is done.</summary>
    public static Button AccentButton(object label, Action onClick, string? tooltip = null, bool dimmed = false, bool large = false)
    {
        var content = label is string s
            ? new TextBlock { Text = s, FontWeight = FontWeights.Medium, FontSize = large ? 14 : 12.5, Foreground = dimmed ? Theme.Text : Theme.OnAccent, HorizontalAlignment = HorizontalAlignment.Center }
            : label;
        var b = new Button
        {
            Content = content,
            ToolTip = tooltip,
            Template = FlatTemplate(large ? 8 : 6),
            Background = dimmed ? Theme.Brush(Theme.Current.Text, 0.18) : Theme.Accent,
            Foreground = dimmed ? Theme.Text : Theme.OnAccent,
            Padding = large ? new Thickness(14, 8, 14, 8) : new Thickness(10, 4, 10, 5),
            Cursor = Cursors.Hand,
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>A text-only button, like a link.</summary>
    public static Button Link(object content, Action onClick, string? tooltip = null, Brush? brush = null)
    {
        if (content is string s) content = Text(s, 12.5, brush ?? Theme.Accent);
        var b = new Button
        {
            Content = content,
            ToolTip = tooltip,
            Template = FlatTemplate(4),
            Background = Brushes.Transparent,
            Padding = new Thickness(2, 1, 2, 1),
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>A small square button with an icon, for toolbars.</summary>
    public static Button IconButton(string glyph, Action onClick, string tooltip, double size = 15)
    {
        var b = new Button
        {
            Content = Icon(glyph, Theme.Text, size),
            ToolTip = tooltip,
            Template = FlatTemplate(6, hover: true),
            Background = Brushes.Transparent,
            Width = 32,
            Height = 30,
            Cursor = Cursors.Hand,
        };
        AutomationName(b, tooltip);
        b.Click += (_, _) => onClick();
        return b;
    }

    public static void AutomationName(DependencyObject o, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(o, name);

    /// <summary>A flat button look: background with rounded corners, a light hover, dimmed when disabled.</summary>
    public static ControlTemplate FlatTemplate(double radius, bool hover = true)
    {
        var template = new ControlTemplate(typeof(ButtonBase));
        var border = new FrameworkElementFactory(typeof(Border), "Bd");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        // A border that's always there, so hover and focus change its color without moving the content.
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        border.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var overlay = new FrameworkElementFactory(typeof(Grid));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        overlay.AppendChild(presenter);
        border.AppendChild(overlay);
        template.VisualTree = border;

        if (hover)
        {
            var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            over.Setters.Add(new Setter(UIElement.OpacityProperty, 0.85, "Bd"));
            over.Setters.Add(new Setter(Border.BorderBrushProperty, Theme.Separator, "Bd"));
            template.Triggers.Add(over);
        }
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.7, "Bd"));
        template.Triggers.Add(pressed);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4, "Bd"));
        template.Triggers.Add(disabled);
        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, Theme.Accent, "Bd"));
        template.Triggers.Add(focus);
        return template;
    }

    /// <summary>"Safe", "Review" or "Managed" in a tinted capsule.</summary>
    public static Border SafetyBadge(Safety safety) => new()
    {
        Child = new TextBlock
        {
            Text = safety.Title(),
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            Foreground = Theme.SafetyBrush(safety),
        },
        Background = Theme.Brush(safety.Rgb(), 0.18),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(6, 0, 6, 1),
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
        ToolTip = safety.Explanation(),
    };

    /// <summary>A thin bar showing a share of a whole.</summary>
    public static Grid ShareBar(double fraction, Brush fill, double height = 3, double minimum = 3)
    {
        var grid = new Grid { Height = height };
        grid.Children.Add(new Border { Background = Theme.Brush(Theme.Current.Text, 0.07), CornerRadius = new CornerRadius(height / 2) });
        if (fraction > 0)
        {
            var bar = new Border { Background = fill, CornerRadius = new CornerRadius(height / 2), HorizontalAlignment = HorizontalAlignment.Left };
            grid.SizeChanged += (_, e) => bar.Width = Math.Max(minimum, e.NewSize.Width * Math.Min(1, fraction));
            grid.Children.Add(bar);
        }
        return grid;
    }

    public static Separator Divider() => new() { Background = Theme.Separator, Margin = new Thickness(0) };

    public static Border HLine() => new() { Height = 1, Background = Theme.Separator };

    public static MenuItem MenuItem(string header, Action onClick, string? gesture = null, bool enabled = true)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture, IsEnabled = enabled };
        item.Click += (_, _) => onClick();
        return item;
    }

    /// <summary>A disclosure: a chevron and a label that fold <paramref name="content"/> in and out.</summary>
    public static StackPanel Disclosure(string closedLabel, string openLabel, UIElement content, bool expanded,
                                        Brush? brush = null, Action<bool>? onToggle = null)
    {
        var panel = new StackPanel();
        var chevron = Icon(GChevronRight, brush ?? Theme.SecondaryText, 9);
        var label = Text(expanded ? openLabel : closedLabel, 12.5, brush ?? Theme.SecondaryText);
        var rotate = new RotateTransform(expanded ? 90 : 0);
        chevron.RenderTransform = rotate;
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        var header = Link(Row(5, chevron, label), () => { }, null);
        content.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        header.Click += (_, _) =>
        {
            bool open = content.Visibility != Visibility.Visible;
            content.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            rotate.Angle = open ? 90 : 0;
            label.Text = open ? openLabel : closedLabel;
            onToggle?.Invoke(open);
        };
        panel.Children.Add(header);
        panel.Children.Add(content);
        return panel;
    }

    /// <summary>A tiny vector icon, for the layout picker.</summary>
    public static Path Shape(string data, Brush brush, double size = 14) => new()
    {
        Data = Geometry.Parse(data),
        Stroke = brush,
        StrokeThickness = 1.3,
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static string ShortDate(DateTime d) => d.ToLocalTime().ToString("d", L.Culture);
    public static string DateTime(DateTime d) => d.ToLocalTime().ToString("g", L.Culture);
    public static string Time(DateTime d) => d.ToLocalTime().ToString("t", L.Culture);
}
