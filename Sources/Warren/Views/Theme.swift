import SwiftUI

/// An sRGB color with its components kept, so it can be mixed and its brightness checked.
struct RGB: Equatable, Hashable {
    var r: Double, g: Double, b: Double

    init(_ hex: UInt32) {
        r = Double((hex >> 16) & 0xFF) / 255
        g = Double((hex >> 8) & 0xFF) / 255
        b = Double(hex & 0xFF) / 255
    }

    init(r: Double, g: Double, b: Double) { self.r = r; self.g = g; self.b = b }

    var color: Color { Color(.sRGB, red: r, green: g, blue: b) }

    /// Moves `amount` (0…1) of the way toward `other`.
    func mixed(with other: RGB, _ amount: Double) -> RGB {
        RGB(r: r + (other.r - r) * amount, g: g + (other.g - g) * amount, b: b + (other.b - b) * amount)
    }

    /// Relative luminance (WCAG).
    var luminance: Double {
        func channel(_ c: Double) -> Double { c <= 0.03928 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4) }
        return 0.2126 * channel(r) + 0.7152 * channel(g) + 0.0722 * channel(b)
    }
}

/// Warren's palette, taken from the app icon.
enum Theme {
    // Icon colors.
    static let navyRGB = RGB(0x16223B)     // icon background
    static let creamRGB = RGB(0xFFF4E2)    // magnifier lens ring
    static let tealRGB = RGB(0x10C2A8)
    static let coralRGB = RGB(0xFF5A3C)
    static let yellowRGB = RGB(0xFFC531)
    static let blueRGB = RGB(0x4D9DFF)
    static let purpleRGB = RGB(0xA67CFF)
    static let orangeRGB = RGB(0xDE7B21)   // the hamster
    static let tanRGB = RGB(0xE8D9BF)      // magnifier handle

    static let navy = navyRGB.color
    static let cream = creamRGB.color
    static let teal = tealRGB.color
    static let coral = coralRGB.color
    static let yellow = yellowRGB.color
    static let blue = blueRGB.color
    static let purple = purpleRGB.color
    static let orange = orangeRGB.color
    static let tan = tanRGB.color

    // Theme-dependent colors: surfaces, text and the accent come from the current palette.
    static var sidebar: Color { current.sidebar.color }
    static var background: Color { current.background.color }
    static var panel: Color { current.panel.color }
    static var card: Color { current.card.color }
    static var toolbar: Color { current.toolbar.color }
    static var codeBackground: Color { current.codeBackground.color }
    static var separator: Color { current.text.color.opacity(0.10) }

    static var text: Color { current.text.color }
    static var secondaryText: Color { current.text.color.opacity(0.62) }

    /// Links and the main buttons: the theme's own text tone, not a hue, so the map's
    /// colors are the only bright color in the window.
    static var accent: Color { current.accent.color }
    /// Text on a button filled with `accent`.
    static var onAccent: Color { current.onAccent.color }
    /// Checkboxes, toggles and other system controls. A muted tone, so their white tick reads.
    static var controlTint: Color { current.controlTint.color }
    static let danger = coral
    /// Icons for things with no color of their own (System, Other files…). Tan disappears
    /// on the Light theme's cream, so there it's a muted navy.
    static var neutralIcon: Color {
        current.colorScheme == .light ? current.text.color.opacity(0.55) : tan
    }

    /// The palette in use. Set by the window's root view from the person's theme choice.
    nonisolated(unsafe) static var current = Palette.warren
}

/// One theme's colors.
struct Palette: Equatable {
    let id: String
    let colorScheme: ColorScheme
    let sidebar: RGB
    let background: RGB
    let panel: RGB
    let card: RGB
    let toolbar: RGB
    let codeBackground: RGB
    let text: RGB
    let accent: RGB
    let onAccent: RGB
    let controlTint: RGB

    /// Navy and cream from the app icon.
    static let warren = Palette(
        id: "warren", colorScheme: .dark,
        sidebar: Theme.navyRGB.mixed(with: RGB(0x000000), 0.25),
        background: Theme.navyRGB,
        panel: Theme.navyRGB.mixed(with: Theme.creamRGB, 0.05),
        card: Theme.navyRGB.mixed(with: Theme.creamRGB, 0.09),
        toolbar: Theme.navyRGB,
        codeBackground: Theme.navyRGB.mixed(with: RGB(0x000000), 0.35),
        text: Theme.creamRGB,
        accent: Theme.creamRGB,
        onAccent: Theme.navyRGB,
        controlTint: Theme.navyRGB.mixed(with: Theme.creamRGB, 0.42))

    /// Neutral graphite, like macOS dark mode, with the icon's accent colors.
    static let midnight = Palette(
        id: "midnight", colorScheme: .dark,
        sidebar: RGB(0x161618),
        background: RGB(0x1E1E20),
        panel: RGB(0x242427),
        card: RGB(0x2D2D31),
        toolbar: RGB(0x1E1E20),
        codeBackground: RGB(0x111113),
        text: RGB(0xF2F2F5),
        accent: RGB(0xF2F2F5),
        onAccent: RGB(0x1E1E20),
        controlTint: RGB(0x8C8C95))

    /// Cream from the icon with navy text, for daytime.
    static let light = Palette(
        id: "light", colorScheme: .light,
        sidebar: RGB(0xF2E6D2),
        background: RGB(0xFFF9F0),
        panel: RGB(0xFBF1E2),
        card: RGB(0xFFFFFF),
        toolbar: RGB(0xF2E6D2),
        codeBackground: RGB(0xF2E6D2),
        text: Theme.navyRGB,
        accent: Theme.navyRGB,
        onAccent: Theme.creamRGB,
        controlTint: Theme.navyRGB.mixed(with: Theme.creamRGB, 0.25))
}

/// The theme picked in Settings › Appearance.
enum AppTheme: String, CaseIterable, Identifiable {
    case system, warren, midnight, light

    var id: String { rawValue }

    var title: String {
        switch self {
        case .system: String(localized: "Match System")
        case .warren: String(localized: "Warren", comment: "Theme name")
        case .midnight: String(localized: "Midnight", comment: "Theme name")
        case .light: String(localized: "Light", comment: "Theme name")
        }
    }

    /// The palette to use, given whether macOS is in light or dark mode.
    func palette(systemScheme: ColorScheme) -> Palette {
        switch self {
        case .system: systemScheme == .light ? .light : .warren
        case .warren: .warren
        case .midnight: .midnight
        case .light: .light
        }
    }
}

extension Safety {
    var color: Color {
        switch self {
        case .safe: Theme.teal
        case .review: Theme.yellow
        case .managed: Theme.purple
        }
    }
}

extension CleanupGroup {
    /// Used for sidebar icons, so each group is easy to spot.
    var color: Color {
        switch self {
        case .applications: Theme.blue
        case .appData: Theme.purple
        case .appCaches: Theme.teal
        case .developerCaches: Theme.orange
        case .buildOutput: Theme.yellow
        case .xcode: Theme.blue
        case .docker: Theme.purple
        case .downloads: Theme.teal
        case .media: Theme.coral
        case .trash: Theme.coral
        case .otherUsers: Theme.neutralIcon
        case .system: Theme.neutralIcon
        case .other: Theme.neutralIcon
        }
    }
}

/// A rounded box in the card color, used for panels and suggestion cards.
struct CardBackground: ViewModifier {
    func body(content: Content) -> some View {
        content
            .padding(12)
            .background(Theme.card, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Theme.separator))
    }
}

extension View {
    func card() -> some View { modifier(CardBackground()) }
}

extension View {
    /// A main action button: filled with the theme's accent, or dimmed once its job is done
    /// (e.g. "Deselect all safe").
    func accentButton(dimmed: Bool = false) -> some View {
        buttonStyle(AccentButtonStyle(dimmed: dimmed))
    }
}

/// Draws the fill itself: the system's prominent style darkens light tints such as cream
/// into a muddy tan.
struct AccentButtonStyle: ButtonStyle {
    var dimmed = false

    func makeBody(configuration: Configuration) -> some View {
        AccentButtonLabel(configuration: configuration, dimmed: dimmed)
    }

    fileprivate struct AccentButtonLabel: View {
        let configuration: ButtonStyleConfiguration
        let dimmed: Bool
        @Environment(\.controlSize) private var controlSize
        @Environment(\.isEnabled) private var isEnabled

        var body: some View {
            let large = controlSize == .large
            configuration.label
                .font(large ? .body.weight(.medium) : .callout.weight(.medium))
                .padding(.horizontal, large ? 14 : 9)
                .padding(.vertical, large ? 7 : 3)
                .foregroundStyle(dimmed ? Theme.text : Theme.onAccent)
                .background(
                    RoundedRectangle(cornerRadius: large ? 8 : 6, style: .continuous)
                        .fill(dimmed ? Theme.text.opacity(0.18) : Theme.accent)
                )
                .opacity(isEnabled ? (configuration.isPressed ? 0.8 : 1) : 0.45)
                // Answers the press at once.
                .scaleEffect(configuration.isPressed ? 0.97 : 1)
                .animation(Motion.easeOut(duration: 0.12), value: configuration.isPressed)
                .contentShape(Rectangle())
        }
    }
}
