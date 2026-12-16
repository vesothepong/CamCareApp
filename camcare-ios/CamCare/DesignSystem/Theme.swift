import CoreText
import SwiftUI

/// Colours from the CamCare design system (Phase 3, "Foundations").
enum Palette {
    static let primary = Color(hex: 0x2F62F0)
    static let primaryDark = Color(hex: 0x2149B8)
    static let primaryTint = Color(hex: 0xE8EFFF)
    static let accent = Color(hex: 0xFFC93C)
    static let ink = Color(hex: 0x1E2230)
    static let muted = Color(hex: 0x5B6272)
    static let border = Color(hex: 0xD9DEE8)
    static let page = Color(hex: 0xF4F7FD)
    static let surface = Color.white
    static let success = Color(hex: 0x176B3D)
    static let successTint = Color(hex: 0xE4F5EC)
    static let warning = Color(hex: 0x7A4B00)
    static let warningTint = Color(hex: 0xFFF1C2)
    static let danger = Color(hex: 0xB42318)
    static let dangerTint = Color(hex: 0xFDECEA)
    static let neutralTint = Color(hex: 0xEEF0F4)
    static let disabled = Color(hex: 0xE3E6EC)
}

extension Color {
    init(hex: UInt32) {
        self.init(
            red: Double((hex >> 16) & 0xFF) / 255,
            green: Double((hex >> 8) & 0xFF) / 255,
            blue: Double(hex & 0xFF) / 255)
    }
}

/// Poppins for English and Noto Sans Khmer for Khmer, in the three weights the design uses.
/// Sizes follow Dynamic Type, so text grows when the person picks larger text in Settings.
enum Fonts {
    enum Weight { case regular, medium, semibold }

    static func app(_ size: CGFloat, _ weight: Weight = .regular, relativeTo style: Font.TextStyle = .body) -> Font {
        let khmer = AppLanguage.current == .khmer
        let family = khmer ? "NotoSansKhmer" : "Poppins"
        let suffix = switch weight {
        case .regular: "Regular"
        case .medium: "Medium"
        case .semibold: "SemiBold"
        }
        return .custom("\(family)-\(suffix)", size: size, relativeTo: style)
    }

    // The design's type scale. Fixed at launch: iOS restarts the app when its language changes in Settings.
    static let display = app(28, .semibold, relativeTo: .largeTitle)
    static let title = app(22, .semibold, relativeTo: .title2)
    static let headline = app(16, .semibold, relativeTo: .headline)
    static let body = app(15, .regular, relativeTo: .body)
    static let label = app(13, .medium, relativeTo: .subheadline)
    static let caption = app(12, .regular, relativeTo: .caption)

    /// Makes the .ttf files in the app available by name. Safe to call more than once.
    static func registerBundledFonts() {
        let urls = Bundle.main.urls(forResourcesWithExtension: "ttf", subdirectory: nil) ?? []
        for url in urls {
            CTFontManagerRegisterFontsForURL(url as CFURL, .process, nil)
        }
    }
}

enum Metrics {
    static let cardRadius: CGFloat = 20
    static let controlRadius: CGFloat = 14
    static let fieldRadius: CGFloat = 12
    static let controlHeight: CGFloat = 48
    static let screenPadding: CGFloat = 20
}
