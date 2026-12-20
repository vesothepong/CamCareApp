import SwiftUI

/// CamCare's own line icons for the launch services: blue strokes with one marigold detail.
/// Categories are created by admins, so the icon is chosen from words in the name; others get a wrench.
struct ServiceIcon: View {
    enum Kind {
        case airConditioner, plumbing, electrical, cleaning
        case symbol(String)

        init(categoryName: String) {
            let n = categoryName.lowercased()
            if n.hasPrefix("ac ") || n.contains(" ac ") || n == "ac" || n.contains("air con") || n.contains("cool") || n.contains("ម៉ាស៊ីនត្រជាក់") {
                self = .airConditioner
            } else if n.contains("plumb") || n.contains("water") || n.contains("pipe") || n.contains("ទឹក") {
                self = .plumbing
            } else if n.contains("electr") || n.contains("អគ្គិសនី") {
                self = .electrical
            } else if n.contains("clean") || n.contains("សម្អាត") {
                self = .cleaning
            } else if n.contains("pest") {
                self = .symbol("ant")
            } else if n.contains("paint") {
                self = .symbol("paintbrush")
            } else {
                self = .symbol("wrench.and.screwdriver")
            }
        }
    }

    let kind: Kind
    var size: CGFloat = 32
    var tint: Color = Palette.primary
    /// False draws everything in `tint` (for faint background art).
    var showsAccent = true

    var body: some View {
        switch kind {
        case .symbol(let name):
            Image(systemName: name)
                .font(.system(size: size * 0.7, weight: .semibold))
                .foregroundStyle(tint)
                .frame(width: size, height: size)
                .accessibilityHidden(true)
        default:
            Canvas { context, canvasSize in
                let scale = canvasSize.width / 64
                let transform = CGAffineTransform(scaleX: scale, y: scale)
                let lines = StrokeStyle(lineWidth: 5 * scale, lineCap: .round, lineJoin: .round)
                let accentLines = StrokeStyle(lineWidth: 4 * scale, lineCap: .round, lineJoin: .round)
                let parts = Self.paths(for: kind)
                context.stroke(parts.main.applying(transform), with: .color(tint), style: lines)
                let fill = showsAccent ? Palette.accent : tint
                let stroke = showsAccent ? Palette.star : tint
                if let filled = parts.accentFill { context.fill(filled.applying(transform), with: .color(fill)) }
                if let stroked = parts.accentStroke { context.stroke(stroked.applying(transform), with: .color(stroke), style: accentLines) }
            }
            .frame(width: size, height: size)
            .accessibilityHidden(true)
        }
    }

    /// Drawn on a 64 × 64 grid.
    private static func paths(for kind: Kind) -> (main: Path, accentFill: Path?, accentStroke: Path?) {
        switch kind {
        case .airConditioner:
            var main = Path()
            main.addRoundedRect(in: CGRect(x: 8, y: 10, width: 48, height: 20), cornerSize: CGSize(width: 6, height: 6))
            main.move(to: CGPoint(x: 16, y: 23))
            main.addLine(to: CGPoint(x: 48, y: 23))
            for x in [20.0, 32.0, 44.0] {
                main.move(to: CGPoint(x: x, y: 38))
                main.addCurve(to: CGPoint(x: x, y: 51), control1: CGPoint(x: x + 3, y: 42), control2: CGPoint(x: x - 3, y: 46))
            }
            let dot = Path(ellipseIn: CGRect(x: 46, y: 14, width: 6, height: 6))
            return (main, dot, nil)

        case .plumbing:
            var main = Path()
            main.move(to: CGPoint(x: 8, y: 24))
            main.addLine(to: CGPoint(x: 32, y: 24))
            main.addArc(center: CGPoint(x: 32, y: 30), radius: 6, startAngle: .degrees(-90), endAngle: .degrees(0), clockwise: false)
            main.addLine(to: CGPoint(x: 38, y: 36))
            main.move(to: CGPoint(x: 20, y: 24))
            main.addLine(to: CGPoint(x: 20, y: 14))
            main.move(to: CGPoint(x: 13, y: 14))
            main.addLine(to: CGPoint(x: 27, y: 14))
            var drop = Path()
            drop.move(to: CGPoint(x: 38, y: 44))
            drop.addCurve(to: CGPoint(x: 33, y: 54), control1: CGPoint(x: 34, y: 49), control2: CGPoint(x: 33, y: 52))
            drop.addArc(center: CGPoint(x: 38, y: 54), radius: 5, startAngle: .degrees(180), endAngle: .degrees(0), clockwise: true)
            drop.addCurve(to: CGPoint(x: 38, y: 44), control1: CGPoint(x: 43, y: 52), control2: CGPoint(x: 42, y: 49))
            drop.closeSubpath()
            return (main, drop, nil)

        case .electrical:
            var main = Path()
            let center = CGPoint(x: 32, y: 22)
            main.move(to: CGPoint(x: 32, y: 8))
            main.addArc(center: center, radius: 14, startAngle: .degrees(-90), endAngle: .degrees(124.8), clockwise: true)
            main.addLine(to: CGPoint(x: 24, y: 40))
            main.addLine(to: CGPoint(x: 40, y: 40))
            main.addLine(to: CGPoint(x: 40, y: 33.5))
            main.addArc(center: center, radius: 14, startAngle: .degrees(55.2), endAngle: .degrees(-90), clockwise: true)
            main.closeSubpath()
            main.move(to: CGPoint(x: 26, y: 48))
            main.addLine(to: CGPoint(x: 38, y: 48))
            main.move(to: CGPoint(x: 28, y: 55))
            main.addLine(to: CGPoint(x: 36, y: 55))
            var spark = Path()
            spark.move(to: CGPoint(x: 28, y: 26))
            spark.addLine(to: CGPoint(x: 32, y: 31))
            spark.addLine(to: CGPoint(x: 36, y: 26))
            return (main, nil, spark)

        case .cleaning:
            var main = Path()
            main.move(to: CGPoint(x: 22, y: 26))
            main.addLine(to: CGPoint(x: 36, y: 26))
            main.addLine(to: CGPoint(x: 41, y: 35))
            main.addLine(to: CGPoint(x: 41, y: 53))
            main.addQuadCurve(to: CGPoint(x: 38, y: 56), control: CGPoint(x: 41, y: 56))
            main.addLine(to: CGPoint(x: 20, y: 56))
            main.addQuadCurve(to: CGPoint(x: 17, y: 53), control: CGPoint(x: 17, y: 56))
            main.addLine(to: CGPoint(x: 17, y: 35))
            main.closeSubpath()
            main.move(to: CGPoint(x: 25, y: 26))
            main.addLine(to: CGPoint(x: 25, y: 17))
            main.addLine(to: CGPoint(x: 41, y: 17))
            var sparkle = Path()
            sparkle.move(to: CGPoint(x: 52, y: 10)); sparkle.addLine(to: CGPoint(x: 52, y: 20))
            sparkle.move(to: CGPoint(x: 47, y: 15)); sparkle.addLine(to: CGPoint(x: 57, y: 15))
            sparkle.move(to: CGPoint(x: 53, y: 34)); sparkle.addLine(to: CGPoint(x: 53, y: 40))
            sparkle.move(to: CGPoint(x: 50, y: 37)); sparkle.addLine(to: CGPoint(x: 56, y: 37))
            return (main, nil, sparkle)

        case .symbol:
            return (Path(), nil, nil)
        }
    }
}

/// Category names by id, so screens that only know a service's category id can name it.
/// Home fills it when it loads the categories; the provider page loads it if Home has not.
@MainActor
enum CategoryDirectory {
    private(set) static var names: [UUID: String] = [:]

    static func store(_ categories: [Category]) {
        for category in categories { names[category.id] = category.name }
    }

    static func loadIfNeeded() async {
        guard names.isEmpty else { return }
        if let categories: [Category] = try? await APIClient.shared.get("api/v1/categories", query: [URLQueryItem(name: "lang", value: Format.apiLanguage)]) {
            store(categories)
        }
    }
}

#if DEBUG
#Preview {
    HStack(spacing: 16) {
        ForEach(["AC repair", "Plumbing", "Electrical", "Home cleaning", "Roofing"], id: \.self) { name in
            ServiceIcon(kind: .init(categoryName: name))
                .frame(width: 48, height: 48)
                .background(Palette.primaryTint, in: .rect(cornerRadius: 14))
        }
    }
    .padding()
}
#endif
