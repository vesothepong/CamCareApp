import SwiftUI

/// A payment card around a KHQR: who is paid, how much, and the code. Always light, so it scans in dark mode too.
/// `amount` is what the code itself carries; nil for a code without an amount.
struct KhqrCard: View {
    let image: UIImage
    let name: String
    var amount: Decimal?
    var currency = "USD"
    var width: CGFloat = 270

    private let ink = Color(hex: 0x1E2230)
    private let red = Color(hex: 0xD3222F)

    var body: some View {
        VStack(spacing: 0) {
            lettering
                .frame(maxWidth: .infinity)
                .padding(.vertical, 12)
                .background(red)
            VStack(alignment: .leading, spacing: 2) {
                Text(verbatim: name)
                    .font(Fonts.app(14, .medium, relativeTo: .subheadline))
                    .foregroundStyle(Color(hex: 0x5B6272))
                    .lineLimit(1)
                if let amount {
                    HStack(alignment: .firstTextBaseline, spacing: 6) {
                        Text(verbatim: number(amount)).font(Fonts.app(30, .semibold, relativeTo: .title)).monospacedDigit()
                        Text(verbatim: currency).font(Fonts.app(14, .semibold, relativeTo: .subheadline))
                    }
                    .foregroundStyle(ink)
                    .minimumScaleFactor(0.6)
                    .lineLimit(1)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 22)
            .padding(.vertical, 14)
            DashedLine()
                .stroke(Color(hex: 0xD9DEE8), style: StrokeStyle(lineWidth: 2, dash: [6, 5]))
                .frame(height: 2)
            Image(uiImage: image)
                .interpolation(.none)
                .resizable()
                .scaledToFit()
                .overlay { centre }
                .padding(12)
        }
        .frame(width: width)
        .background(.white)
        .clipShape(.rect(cornerRadius: 22))
        .shadow(color: Color(hex: 0x28468C).opacity(0.16), radius: 16, y: 8)
    }

    /// The official KHQR lettering, once khqr-logo.png (in white) is added to Resources; until then plain text.
    @ViewBuilder private var lettering: some View {
        if let logo = UIImage(named: "khqr-logo") {
            Image(uiImage: logo).resizable().scaledToFit().frame(height: 24)
        } else {
            Text(verbatim: "KHQR")
                .font(Fonts.app(18, .semibold, relativeTo: .headline))
                .tracking(0.5)
                .foregroundStyle(.white)
        }
    }

    /// The official logo, once khqr-center.png is added to Resources; until then the currency sign.
    @ViewBuilder private var centre: some View {
        let side = width * 0.15
        if let logo = UIImage(named: "khqr-center") {
            Image(uiImage: logo).resizable().scaledToFit().padding(3).frame(width: side, height: side).background(.white, in: .circle)
        } else if amount != nil {
            Text(verbatim: currency == "KHR" ? "៛" : "$")
                .font(.system(size: side * (currency == "KHR" ? 0.7 : 0.5), weight: .bold))
                .foregroundStyle(.white)
                .frame(width: side - 6, height: side - 6)
                .background(red, in: .circle)
                .padding(3)
                .background(.white, in: .circle)
        }
    }

    private func number(_ amount: Decimal) -> String {
        amount.formatted(.number.precision(.fractionLength(currency == "KHR" ? 0 : 2)).locale(Locale(identifier: "en_US")))
    }
}

private struct DashedLine: Shape {
    func path(in rect: CGRect) -> Path {
        Path { path in
            path.move(to: CGPoint(x: rect.minX, y: rect.midY))
            path.addLine(to: CGPoint(x: rect.maxX, y: rect.midY))
        }
    }
}
