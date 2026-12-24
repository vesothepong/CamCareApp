import SwiftUI

/// A payment card around a KHQR: who is paid, how much, and the code. It follows "KHQR - digital payment", the card in
/// Bakong's design files for businesses. Always light, so it scans in dark mode too.
/// `amount` is what the code itself carries; nil for a code without an amount.
struct KhqrCard: View {
    let image: UIImage
    let name: String
    var amount: Decimal?
    var currency = "USD"
    var width: CGFloat = 280

    private let red = Color(hex: 0xE21A1A)

    var body: some View {
        VStack(spacing: 0) {
            Image(uiImage: UIImage(named: "khqr-logo") ?? UIImage())
                .resizable()
                .scaledToFit()
                .frame(width: width * 0.22)
                .frame(maxWidth: .infinity)
                .frame(height: width * 0.174)
                .background(red)
            VStack(alignment: .leading, spacing: 2) {
                Text(verbatim: name)
                    .font(Fonts.app(14, .regular, relativeTo: .subheadline))
                    .lineLimit(1)
                if let amount {
                    HStack(alignment: .firstTextBaseline, spacing: 8) {
                        Text(verbatim: number(amount)).font(Fonts.app(28, .semibold, relativeTo: .title)).monospacedDigit()
                        Text(verbatim: currency).font(Fonts.app(14, .regular, relativeTo: .subheadline))
                    }
                    .minimumScaleFactor(0.6)
                    .lineLimit(1)
                }
            }
            .foregroundStyle(.black)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, width * 0.14)
            .padding(.top, 20)
            .padding(.bottom, 14)
            .overlay(alignment: .topTrailing) {
                FoldedCorner().fill(red).frame(width: width * 0.082, height: width * 0.082)
            }
            DashedLine()
                .stroke(.black.opacity(0.5), style: StrokeStyle(lineWidth: 1, dash: [6, 6]))
                .frame(height: 1)
            Image(uiImage: image)
                .interpolation(.none)
                .resizable()
                .scaledToFit()
                .overlay { centre }
                .padding(width * 0.09)
        }
        .frame(width: width)
        .background(.white)
        .clipShape(.rect(cornerRadius: 20))
        .shadow(color: .black.opacity(0.16), radius: 12)
    }

    /// Bakong's round logo, if khqr-center.png is added to Resources. Their own payment card has none.
    @ViewBuilder private var centre: some View {
        if let logo = UIImage(named: "khqr-center") {
            Image(uiImage: logo).resizable().scaledToFit().padding(3)
                .frame(width: width * 0.13, height: width * 0.13)
                .background(.white, in: .circle)
        }
    }

    private func number(_ amount: Decimal) -> String {
        amount.formatted(.number.precision(.fractionLength(currency == "KHR" ? 0 : 2)).locale(Locale(identifier: "en_US")))
    }
}

/// The red triangle that hangs from the right end of the header.
private struct FoldedCorner: Shape {
    func path(in rect: CGRect) -> Path {
        Path { path in
            path.move(to: CGPoint(x: rect.minX, y: rect.minY))
            path.addLine(to: CGPoint(x: rect.maxX, y: rect.minY))
            path.addLine(to: CGPoint(x: rect.maxX, y: rect.maxY))
            path.closeSubpath()
        }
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
