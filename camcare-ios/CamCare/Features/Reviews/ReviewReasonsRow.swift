import SwiftUI

/// The reasons under a low rating, for example "Came late". Shows nothing when there are none.
struct ReviewReasonsRow: View {
    let reasons: [String]?

    var body: some View {
        let shown = ReviewReason.shown(reasons)
        if !shown.isEmpty {
            FlowLayout(spacing: 6) {
                ForEach(shown, id: \.self) { reason in
                    Text(reason.title)
                        .font(Fonts.app(12, .medium, relativeTo: .caption))
                        .foregroundStyle(Palette.warning)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 4)
                        .background(Palette.warningTint, in: .capsule)
                }
            }
        }
    }
}
