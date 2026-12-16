import UIKit

/// The app's language: English or Khmer.
///
/// The choice lives in iOS itself (Settings › CamCare › Language), like every well-behaved iPhone app, so the whole app,
/// system alerts, the keyboard suggestion and dates all switch together. The Profile screen opens that page.
enum AppLanguage: String, CaseIterable, Identifiable {
    case english = "en"
    case khmer = "km"

    var id: String { rawValue }

    /// The language iOS picked for this app from the ones it ships with.
    static var current: AppLanguage {
        Bundle.main.preferredLocalizations.first?.hasPrefix("km") == true ? .khmer : .english
    }

    /// The code the backend uses ("en" or "km").
    var code: String { rawValue }

    var locale: Locale { Locale(identifier: self == .khmer ? "km_KH" : "en_KH") }

    /// Each language written in itself, so anyone can find their own.
    var nativeName: String {
        switch self {
        case .english: "English"
        case .khmer: "ខ្មែរ"
        }
    }

    /// Opens this app's page in Settings, where iOS shows the Language choice.
    static func openSettings() {
        if let url = URL(string: UIApplication.openSettingsURLString) {
            UIApplication.shared.open(url)
        }
    }
}
