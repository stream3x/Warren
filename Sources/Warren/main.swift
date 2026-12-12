import Foundation

// A Mac set to Hebrew mirrors its apps on its own. When only Warren runs in Hebrew (its language
// picked in System Settings, or with -AppleLanguages), AppKit and SwiftUI stay left-to-right unless
// told otherwise before the app starts. The argument domain lasts for this launch only.
let language = Bundle.main.preferredLocalizations.first ?? "en"
if Locale.Language(identifier: language).characterDirection == .rightToLeft {
    var arguments = UserDefaults.standard.volatileDomain(forName: UserDefaults.argumentDomain)
    arguments["AppleTextDirection"] = true
    arguments["NSForceRightToLeftWritingDirection"] = true
    UserDefaults.standard.setVolatileDomain(arguments, forName: UserDefaults.argumentDomain)
}

WarrenApp.main()
