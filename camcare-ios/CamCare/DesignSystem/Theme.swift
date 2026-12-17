import CoreText
import SwiftUI
import UIKit

/// Colours from the CamCare design system (Phase 3, "Foundations"), each with a light and a dark value.
/// Dark values keep text at 4.5:1 or more on their surfaces; the brand blue stays the same in both.
enum Palette {
    static let primary = Color(hex: 0x2F62F0)
    /// Blue for text and emphasis: deep blue on light, a lighter blue on dark so it stays readable.
    static let primaryDark = Color(light: 0x2149B8, dark: 0x9DB8FF)
    static let primaryTint = Color(light: 0xE8EFFF, dark: 0x1F2B4D)
    static let primaryBorder = Color(light: 0xC9D8FF, dark: 0x34467A)
    static let onPrimary = Color.white
    static let accent = Color(hex: 0xFFC93C)
    static let ink = Color(light: 0x1E2230, dark: 0xEEF1F7)
    static let muted = Color(light: 0x5B6272, dark: 0xA3ABBD)
    static let border = Color(light: 0xD9DEE8, dark: 0x3A4152)
    static let page = Color(light: 0xF4F7FD, dark: 0x10131A)
    static let surface = Color(light: 0xFFFFFF, dark: 0x1B1F29)
    static let success = Color(light: 0x176B3D, dark: 0x5BD08E)
    static let successTint = Color(light: 0xE4F5EC, dark: 0x12301F)
    static let warning = Color(light: 0x7A4B00, dark: 0xF5C451)
    static let warningTint = Color(light: 0xFFF1C2, dark: 0x3A2E0C)
    static let danger = Color(light: 0xB42318, dark: 0xFF8A7E)
    static let dangerTint = Color(light: 0xFDECEA, dark: 0x3D1714)
    static let neutralTint = Color(light: 0xEEF0F4, dark: 0x272C38)
    static let disabled = Color(light: 0xE3E6EC, dark: 0x2A2F3B)
    static let disabledText = Color(light: 0x6B7280, dark: 0x8A91A0)
    static let star = Color(light: 0xE8A300, dark: 0xF5B92E)
    /// Light mode lifts cards with a soft blue shadow; dark mode uses a hairline instead.
    static let cardShadow = Color(uiColor: UIColor { traits in
        traits.userInterfaceStyle == .dark ? .clear : UIColor(red: 40 / 255, green: 70 / 255, blue: 140 / 255, alpha: 0.08)
    })
    static let cardStroke = Color(uiColor: UIColor { traits in
        traits.userInterfaceStyle == .dark ? UIColor(hex: 0x2A3040) : .clear
    })
}

extension Color {
    init(hex: UInt32) {
        self.init(
            red: Double((hex >> 16) & 0xFF) / 255,
            green: Double((hex >> 8) & 0xFF) / 255,
            blue: Double(hex & 0xFF) / 255)
    }

    /// A colour that follows the iPhone's light or dark appearance.
    init(light: UInt32, dark: UInt32) {
        self.init(uiColor: UIColor { traits in
            UIColor(hex: traits.userInterfaceStyle == .dark ? dark : light)
        })
    }
}

extension UIColor {
    convenience init(hex: UInt32) {
        self.init(
            red: CGFloat((hex >> 16) & 0xFF) / 255,
            green: CGFloat((hex >> 8) & 0xFF) / 255,
            blue: CGFloat(hex & 0xFF) / 255,
            alpha: 1)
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
