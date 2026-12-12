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

    // Surfaces, from darkest to lightest.
    static let sidebar = navyRGB.mixed(with: RGB(0x000000), 0.25).color
    static let background = navy
    static let panel = navyRGB.mixed(with: creamRGB, 0.05).color
    static let card = navyRGB.mixed(with: creamRGB, 0.09).color
    static let separator = creamRGB.color.opacity(0.10)

    // Text.
    static let text = cream
    static let secondaryText = cream.opacity(0.62)

    static let accent = teal
    static let danger = coral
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
        case .otherUsers: Theme.tan
        case .system: Theme.tan
        case .other: Theme.tan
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
