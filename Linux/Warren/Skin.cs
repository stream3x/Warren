using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Styling;

namespace Warren.App;

/// <summary>An sRGB color with its components kept, so it can be mixed and its brightness checked.</summary>
public readonly record struct RGB(double R, double G, double B)
{
    public static RGB Hex(uint hex) => new(((hex >> 16) & 0xFF) / 255.0, ((hex >> 8) & 0xFF) / 255.0, (hex & 0xFF) / 255.0);

    public Color Color => Color.FromRgb((byte)Math.Round(R * 255), (byte)Math.Round(G * 255), (byte)Math.Round(B * 255));
    public Color WithOpacity(double a) => Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), Color.R, Color.G, Color.B);

    /// <summary>Moves <paramref name="amount"/> (0…1) of the way toward <paramref name="other"/>.</summary>
    public RGB Mixed(RGB other, double amount) =>
        new(R + (other.R - R) * amount, G + (other.G - G) * amount, B + (other.B - B) * amount);

    /// <summary>Relative luminance (WCAG).</summary>
    public double Luminance
    {
        get
        {
            static double Channel(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            return 0.2126 * Channel(R) + 0.7152 * Channel(G) + 0.0722 * Channel(B);
        }
    }
}

/// <summary>One theme's colors.</summary>
public sealed record Palette(string Id, bool IsDark, RGB Sidebar, RGB Background, RGB Panel, RGB Card,
                             RGB Toolbar, RGB CodeBackground, RGB Text, RGB Accent, RGB OnAccent)
{
    /// <summary>Navy and cream from the app icon.</summary>
    public static readonly Palette Warren = new("warren", true,
        Sidebar: Skin.NavyRGB.Mixed(RGB.Hex(0x000000), 0.25),
        Background: Skin.NavyRGB,
        Panel: Skin.NavyRGB.Mixed(Skin.CreamRGB, 0.05),
        Card: Skin.NavyRGB.Mixed(Skin.CreamRGB, 0.09),
        Toolbar: Skin.NavyRGB,
        CodeBackground: Skin.NavyRGB.Mixed(RGB.Hex(0x000000), 0.35),
        Text: Skin.CreamRGB, Accent: Skin.CreamRGB, OnAccent: Skin.NavyRGB);

    /// <summary>Neutral graphite, like most dark desktops, with the icon's accent colors.</summary>
    public static readonly Palette Midnight = new("midnight", true,
        Sidebar: RGB.Hex(0x161618), Background: RGB.Hex(0x1E1E20), Panel: RGB.Hex(0x242427),
        Card: RGB.Hex(0x2D2D31), Toolbar: RGB.Hex(0x1E1E20), CodeBackground: RGB.Hex(0x111113),
        Text: RGB.Hex(0xF2F2F5), Accent: RGB.Hex(0xF2F2F5), OnAccent: RGB.Hex(0x1E1E20));

    /// <summary>Cream from the icon with navy text, for daytime.</summary>
    public static readonly Palette Light = new("light", false,
        Sidebar: RGB.Hex(0xF2E6D2), Background: RGB.Hex(0xFFF9F0), Panel: RGB.Hex(0xFBF1E2),
        Card: RGB.Hex(0xFFFFFF), Toolbar: RGB.Hex(0xF2E6D2), CodeBackground: RGB.Hex(0xF2E6D2),
        Text: Skin.NavyRGB, Accent: Skin.NavyRGB, OnAccent: Skin.CreamRGB);
}

/// <summary>Warren's palette, taken from the app icon.</summary>
public static class Skin
{
    public static readonly RGB NavyRGB = RGB.Hex(0x16223B);
    public static readonly RGB CreamRGB = RGB.Hex(0xFFF4E2);
    public static readonly RGB TealRGB = RGB.Hex(0x10C2A8);
    public static readonly RGB CoralRGB = RGB.Hex(0xFF5A3C);
    public static readonly RGB YellowRGB = RGB.Hex(0xFFC531);
    public static readonly RGB BlueRGB = RGB.Hex(0x4D9DFF);
    public static readonly RGB PurpleRGB = RGB.Hex(0xA67CFF);
    public static readonly RGB OrangeRGB = RGB.Hex(0xDE7B21);
    public static readonly RGB TanRGB = RGB.Hex(0xE8D9BF);

    /// <summary>The palette in use, set from the theme picked in Settings.</summary>
    public static Palette Current { get; private set; } = Palette.Warren;

    static readonly Dictionary<(Color, double), ImmutableSolidColorBrush> cache = new();

    public static ImmutableSolidColorBrush Brush(Color c, double opacity = 1)
    {
        if (cache.TryGetValue((c, opacity), out var b)) return b;
        b = new ImmutableSolidColorBrush(Color.FromArgb((byte)Math.Round(c.A * opacity), c.R, c.G, c.B));
        return cache[(c, opacity)] = b;
    }

    public static ImmutableSolidColorBrush Brush(RGB c, double opacity = 1) => Brush(c.Color, opacity);

    public static IBrush Sidebar => Brush(Current.Sidebar);
    public static IBrush Background => Brush(Current.Background);
    public static IBrush Panel => Brush(Current.Panel);
    public static IBrush Card => Brush(Current.Card);
    public static IBrush Toolbar => Brush(Current.Toolbar);
    public static IBrush CodeBackground => Brush(Current.CodeBackground);
    public static IBrush Separator => Brush(Current.Text, 0.10);
    public static IBrush Text => Brush(Current.Text);
    public static IBrush SecondaryText => Brush(Current.Text, 0.62);
    public static IBrush TertiaryText => Brush(Current.Text, 0.38);
    /// <summary>Links and the main buttons: the theme's own text tone, so the map's colors are the only bright color in the window.</summary>
    public static IBrush Accent => Brush(Current.Accent);
    public static IBrush OnAccent => Brush(Current.OnAccent);
    public static IBrush Danger => Brush(CoralRGB);
    public static IBrush Teal => Brush(TealRGB);
    public static IBrush Yellow => Brush(YellowRGB);
    public static IBrush Blue => Brush(BlueRGB);
    public static IBrush Purple => Brush(PurpleRGB);
    public static IBrush Orange => Brush(OrangeRGB);
    public static IBrush Coral => Brush(CoralRGB);
    /// <summary>Icons for things with no color of their own. Tan disappears on the Light theme's cream.</summary>
    public static IBrush NeutralIcon => Current.IsDark ? Brush(TanRGB) : Brush(Current.Text, 0.55);

    public static IBrush SafetyBrush(Safety s) => Brush(s.Rgb());

    public static RGB Rgb(this Safety s) => s switch
    {
        Safety.Safe => TealRGB,
        Safety.Review => YellowRGB,
        _ => PurpleRGB,
    };

    /// <summary>Used for sidebar icons, so each group is easy to spot.</summary>
    public static IBrush GroupBrush(CleanupGroup g) => g switch
    {
        CleanupGroup.Applications => Blue,
        CleanupGroup.AppData => Purple,
        CleanupGroup.AppCaches => Teal,
        CleanupGroup.DeveloperCaches => Orange,
        CleanupGroup.BuildOutput => Yellow,
        CleanupGroup.Sdks => Blue,
        CleanupGroup.Docker => Purple,
        CleanupGroup.Downloads => Teal,
        CleanupGroup.Media => Coral,
        CleanupGroup.Trash => Coral,
        _ => NeutralIcon,
    };

    /// <summary>Map colors when coloring by group: one distinct color per group, from the icon palette.</summary>
    public static RGB MapRgb(this CleanupGroup g) => g switch
    {
        CleanupGroup.Applications => BlueRGB,
        CleanupGroup.AppData => PurpleRGB,
        CleanupGroup.AppCaches => TealRGB,
        CleanupGroup.DeveloperCaches => OrangeRGB,
        CleanupGroup.BuildOutput => YellowRGB,
        CleanupGroup.Sdks => BlueRGB.Mixed(CreamRGB, 0.35),
        CleanupGroup.Docker => PurpleRGB.Mixed(NavyRGB, 0.40),
        CleanupGroup.Downloads => TealRGB.Mixed(CreamRGB, 0.40),
        CleanupGroup.Media => CoralRGB,
        CleanupGroup.Trash => CoralRGB.Mixed(NavyRGB, 0.40),
        CleanupGroup.OtherUsers => TanRGB.Mixed(NavyRGB, 0.45),
        CleanupGroup.System => TreemapPalette.SystemSlate,
        _ => TanRGB,
    };

    // MARK: - Picking and applying

    public static readonly string[] ThemeIds = ["system", "warren", "midnight", "light"];

    public static string ThemeTitle(string id) => id switch
    {
        "system" => L.T("Match System"),
        "midnight" => L.T("Midnight"),
        "light" => L.T("Light"),
        _ => L.T("Warren"),
    };

    public static Palette PaletteFor(string id, bool systemIsLight) => id switch
    {
        "system" => systemIsLight ? Palette.Light : Palette.Warren,
        "midnight" => Palette.Midnight,
        "light" => Palette.Light,
        _ => Palette.Warren,
    };

    /// <summary>Whether the desktop is set to light.</summary>
    static bool SystemIsLight(Application app) =>
        app.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Light;

    /// <summary>Sets the palette and the matching light or dark look for Avalonia's own controls.</summary>
    public static void Apply(Application app)
    {
        Current = PaletteFor(Settings.Theme, SystemIsLight(app));
        app.RequestedThemeVariant = Current.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        // Checkboxes, menus, lists and fields in the theme's own colors.
        var blue = BlueRGB.Mixed(NavyRGB, 0.25).Color;
        foreach (var name in new[] { "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3",
                                     "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3" })
            app.Resources[name] = blue;
        IBrush soft = Brush(Current.Text, 0.10), softer = Brush(Current.Text, 0.06), strong = Brush(Current.Text, 0.16),
               // Solid, because a menu's edge has nothing of ours behind it.
               line = Brush(Current.Card.Mixed(Current.Text, 0.18));
        foreach (var (name, brush) in new (string, IBrush)[]
                 {
                     ("SystemControlHighlightListAccentLowBrush", soft), ("SystemControlHighlightListAccentMediumBrush", strong),
                     ("SystemControlHighlightListAccentHighBrush", strong), ("SystemControlHighlightListLowBrush", softer),
                     ("SystemControlHighlightListMediumBrush", soft),
                     ("MenuFlyoutPresenterBackground", Card), ("MenuFlyoutPresenterBorderBrush", line),
                     ("MenuFlyoutItemForeground", Text), ("MenuFlyoutItemForegroundPointerOver", Text), ("MenuFlyoutItemForegroundPressed", Text),
                     ("MenuFlyoutItemBackgroundPointerOver", soft), ("MenuFlyoutItemBackgroundPressed", strong),
                     ("ToolTipBackground", Card), ("ToolTipForeground", Text), ("ToolTipBorderBrush", line),
                     ("ButtonBackground", soft), ("ButtonBackgroundPointerOver", strong), ("ButtonBackgroundPressed", strong),
                     ("ButtonForeground", Text), ("ButtonForegroundPointerOver", Text), ("ButtonForegroundPressed", Text),
                     ("ButtonBackgroundDisabled", softer), ("ButtonForegroundDisabled", TertiaryText),
                     ("ComboBoxBackground", soft), ("ComboBoxDropDownBackground", Card), ("ComboBoxForeground", Text),
                     ("TextControlBackground", softer), ("TextControlBackgroundPointerOver", soft), ("TextControlBackgroundFocused", softer),
                     ("TextControlForeground", Text), ("TextControlForegroundPointerOver", Text), ("TextControlForegroundFocused", Text),
                     ("TextControlBorderBrush", Separator), ("TextControlBorderBrushPointerOver", strong),
                     ("TextControlPlaceholderForeground", SecondaryText), ("TextControlPlaceholderForegroundPointerOver", SecondaryText),
                     ("TextControlPlaceholderForegroundFocused", TertiaryText),
                 })
            app.Resources[name] = brush;
    }
}

/// <summary>
/// Map colors, built from the icon palette. Well-known system folders always get the same color;
/// every other folder gets one picked from its path, so it stays put across rescans and zooms.
/// </summary>
public static class TreemapPalette
{
    /// <summary>Each brand color, plus a darker and a lighter version of it.</summary>
    public static readonly RGB[] Variants =
        new[] { Skin.TealRGB, Skin.CoralRGB, Skin.YellowRGB, Skin.BlueRGB, Skin.PurpleRGB, Skin.OrangeRGB }
        .SelectMany(b => new[] { b, b.Mixed(Skin.NavyRGB, 0.35), b.Mixed(Skin.CreamRGB, 0.30) })
        .ToArray();

    public static readonly RGB SystemSlate = RGB.Hex(0x3B4A68);

    /// <summary>Fixed colors for folders every Linux computer has.</summary>
    static readonly Dictionary<string, RGB> Fixed = new()
    {
        ["/usr"] = SystemSlate,
        ["/var"] = RGB.Hex(0x8C7A5E),
        ["/opt"] = Skin.BlueRGB,
        ["/snap"] = Skin.BlueRGB.Mixed(Skin.NavyRGB, 0.35),
        ["/home"] = Skin.TealRGB.Mixed(Skin.NavyRGB, 0.45),
        ["/boot"] = RGB.Hex(0x2F3D5C),
        ["/etc"] = RGB.Hex(0x3F5872),
        ["/root"] = RGB.Hex(0x5C3A40),
        ["/swapfile"] = RGB.Hex(0x4A5A7C),
        ["/swap.img"] = RGB.Hex(0x4A5A7C),
    };

    public static RGB Rgb(ScanNode node)
    {
        if (Fixed.TryGetValue(node.Path, out var color)) return color;
        var hash = StableHash(node.Path);
        if (node.Group == CleanupGroup.System)
            // Constant slate, a little lighter or darker so neighbours stay apart.
            return SystemSlate.Mixed(Skin.CreamRGB, (hash % 4) * 0.05);
        return Variants[(int)(hash % (ulong)Variants.Length)];
    }

    /// <summary>Navy or cream, whichever contrasts more with the tile (WCAG contrast ratio).</summary>
    public static RGB LabelColor(RGB tile)
    {
        var l = tile.Luminance + 0.05;
        var onNavy = l / (Skin.NavyRGB.Luminance + 0.05);
        var onCream = (Skin.CreamRGB.Luminance + 0.05) / l;
        return onNavy > onCream ? Skin.NavyRGB : Skin.CreamRGB;
    }

    /// <summary>FNV-1a: the same number on every launch.</summary>
    public static ulong StableHash(string s)
    {
        ulong hash = 0xcbf29ce484222325;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(s))
        {
            hash ^= b;
            hash *= 0x100000001b3;
        }
        return hash;
    }
}
