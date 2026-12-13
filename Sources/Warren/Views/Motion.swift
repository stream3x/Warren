import SwiftUI

/// Animation curves shared by the app.
enum Motion {
    /// A strong ease-out: moves at once, then settles. SwiftUI's own `.easeOut` starts slowly.
    static func easeOut(duration: Double) -> Animation {
        .timingCurve(0.23, 1, 0.32, 1, duration: duration)
    }
}
