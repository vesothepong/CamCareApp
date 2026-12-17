import SwiftUI

// The design system's building blocks, so every screen looks the same.

/// The main blue button (48 pt tall, rounded 14).
struct PrimaryButtonStyle: ButtonStyle {
    @Environment(\.isEnabled) private var isEnabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(Fonts.app(15, .semibold, relativeTo: .headline))
            .frame(maxWidth: .infinity, minHeight: Metrics.controlHeight)
            .padding(.horizontal, 20)
            .foregroundStyle(isEnabled ? Palette.onPrimary : Palette.disabledText)
            .background(isEnabled ? Palette.primary : Palette.disabled, in: .rect(cornerRadius: Metrics.controlRadius))
            .opacity(configuration.isPressed ? 0.85 : 1)
    }
}

/// The white button with a light blue border.
struct SecondaryButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(Fonts.app(15, .semibold, relativeTo: .headline))
            .frame(maxWidth: .infinity, minHeight: Metrics.controlHeight)
            .padding(.horizontal, 20)
            .foregroundStyle(Palette.primaryDark)
            .background(Palette.surface, in: .rect(cornerRadius: Metrics.controlRadius))
            .overlay(RoundedRectangle(cornerRadius: Metrics.controlRadius).stroke(Palette.primaryBorder, lineWidth: 1.5))
            .opacity(configuration.isPressed ? 0.85 : 1)
    }
}

extension ButtonStyle where Self == PrimaryButtonStyle {
    static var primary: PrimaryButtonStyle { PrimaryButtonStyle() }
}

extension ButtonStyle where Self == SecondaryButtonStyle {
    static var secondary: SecondaryButtonStyle { SecondaryButtonStyle() }
}

/// A card: white with a soft blue shadow in light mode, a raised surface with a hairline in dark mode.
struct CardModifier: ViewModifier {
    func body(content: Content) -> some View {
        content
            .background(Palette.surface, in: .rect(cornerRadius: Metrics.cardRadius))
            .overlay(RoundedRectangle(cornerRadius: Metrics.cardRadius).stroke(Palette.cardStroke, lineWidth: 1))
            .shadow(color: Palette.cardShadow, radius: 9, y: 4)
    }
}

extension View {
    func card() -> some View { modifier(CardModifier()) }
}

/// A text field in the design's style: 48 pt, rounded 12, grey border, red border on error.
struct AppTextField: View {
    let label: LocalizedStringKey
    @Binding var text: String
    var prompt: LocalizedStringKey = ""
    var error: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(label).font(Fonts.label).foregroundStyle(Palette.ink)
            TextField(prompt, text: $text)
                .font(Fonts.body)
                .padding(.horizontal, 14)
                .frame(minHeight: Metrics.controlHeight)
                .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius)
                    .stroke(error == nil ? Palette.border : Palette.danger, lineWidth: 1.5))
            if let error {
                Text(error).font(Fonts.app(12, .medium, relativeTo: .caption)).foregroundStyle(Palette.danger)
            }
        }
    }
}

/// The status pill: colour AND shape differ per kind, so it reads without colour too (accessibility checklist).
struct StatusPill: View {
    enum Kind { case active, waiting, progress, done, ended, problem }

    let text: String
    let kind: Kind

    var body: some View {
        HStack(spacing: 6) {
            marker
            Text(text).font(Fonts.app(12, .semibold, relativeTo: .caption))
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 4)
        .foregroundStyle(foreground)
        .background(background, in: .capsule)
    }

    @ViewBuilder private var marker: some View {
        switch kind {
        case .waiting: Circle().stroke(lineWidth: 2).frame(width: 8, height: 8)
        case .done: RoundedRectangle(cornerRadius: 2).frame(width: 8, height: 8)
        case .ended: Rectangle().frame(width: 8, height: 3)
        case .problem: Rectangle().frame(width: 7, height: 7).rotationEffect(.degrees(45))
        default: Circle().frame(width: 8, height: 8)
        }
    }

    private var foreground: Color {
        switch kind {
        case .active: Palette.onPrimary
        case .waiting: Palette.warning
        case .progress: Palette.primaryDark
        case .done: Palette.success
        case .ended: Palette.muted
        case .problem: Palette.danger
        }
    }

    private var background: Color {
        switch kind {
        case .active: Palette.primary
        case .waiting: Palette.warningTint
        case .progress: Palette.primaryTint
        case .done: Palette.successTint
        case .ended: Palette.neutralTint
        case .problem: Palette.dangerTint
        }
    }
}

/// What a screen shows when loading failed: the reason, and a way to try again.
struct ErrorStateView: View {
    let message: String
    let retry: () -> Void

    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: "wifi.exclamationmark")
                .font(.system(size: 36))
                .foregroundStyle(Palette.muted)
                .accessibilityHidden(true)
            Text(message)
                .font(Fonts.body)
                .foregroundStyle(Palette.ink)
                .multilineTextAlignment(.center)
            Button("Try again", action: retry)
                .buttonStyle(.secondary)
                .frame(maxWidth: 220)
        }
        .padding(24)
    }
}

/// Placeholder for tabs built in later steps.
struct ComingSoonView: View {
    let title: String
    let step: String

    var body: some View {
        VStack(spacing: 8) {
            Text(title).font(Fonts.title).foregroundStyle(Palette.ink)
            Text("Coming in step \(step).").font(Fonts.body).foregroundStyle(Palette.muted)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Palette.page)
        .navigationTitle(title)
    }
}

#Preview("Components") {
    VStack(spacing: 16) {
        Button("Book now") {}.buttonStyle(.primary)
        Button("View profile") {}.buttonStyle(.secondary)
        AppTextField(label: "Phone number", text: .constant("012 345 678"))
        HStack {
            StatusPill(text: "Paid", kind: .done)
            StatusPill(text: "Waiting", kind: .waiting)
            StatusPill(text: "Cancelled", kind: .ended)
        }
    }
    .padding()
    .background(Palette.page)
}

/// A round badge with the first letter of a name, until providers can upload photos.
struct Avatar: View {
    let name: String
    let size: CGFloat

    var body: some View {
        Text(name.first.map { String($0).uppercased() } ?? "?")
            .font(Fonts.app(size * 0.4, .semibold, relativeTo: .title))
            .foregroundStyle(Palette.primaryDark)
            .frame(width: size, height: size)
            .background(Palette.primaryTint, in: .circle)
            .accessibilityHidden(true)
    }
}

/// The small blue check shown next to verified providers (every listed provider is verified).
struct VerifiedBadge: View {
    var body: some View {
        Image(systemName: "checkmark")
            .font(.system(size: 9, weight: .bold))
            .foregroundStyle(Palette.onPrimary)
            .frame(width: 18, height: 18)
            .background(Palette.primary, in: .circle)
            .accessibilityLabel("Verified")
    }
}

struct RatingLine: View {
    let average: Decimal
    let count: Int

    var body: some View {
        HStack(spacing: 4) {
            Image(systemName: count == 0 ? "sparkles" : "star.fill")
                .font(.system(size: 12))
                .foregroundStyle(count == 0 ? Palette.primary : Palette.star)
                .accessibilityHidden(true)
            Text(Format.rating(average, count: count)).font(Fonts.label).foregroundStyle(Palette.ink)
        }
        .accessibilityLabel(count == 0 ? "New provider, no reviews yet" : "Rated \(average.formatted(.number.precision(.fractionLength(1)))) out of 5, from \(count) reviews")
    }
}

/// A filter pill (44 pt tall, as the design system asks for touch targets).
struct Chip: View {
    let text: String
    let on: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Text(text)
                .font(Fonts.label)
                .padding(.horizontal, 16)
                .frame(minHeight: 44)
                .foregroundStyle(on ? Palette.onPrimary : Palette.ink)
                .background(on ? Palette.primary : Palette.surface, in: .capsule)
                .overlay(Capsule().stroke(on ? Palette.primary : Palette.border, lineWidth: 1.5))
        }
        .buttonStyle(.plain)
    }
}

/// Places its children in rows, wrapping to the next row when one is full.
struct FlowLayout: Layout {
    var spacing: CGFloat = 8

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let width = proposal.width ?? .infinity
        var x: CGFloat = 0, y: CGFloat = 0, rowHeight: CGFloat = 0, widest: CGFloat = 0
        for view in subviews {
            let size = view.sizeThatFits(.unspecified)
            if x > 0 && x + size.width > width {
                x = 0
                y += rowHeight + spacing
                rowHeight = 0
            }
            x += size.width + spacing
            rowHeight = max(rowHeight, size.height)
            widest = max(widest, x - spacing)
        }
        return CGSize(width: widest, height: y + rowHeight)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var x = bounds.minX, y = bounds.minY, rowHeight: CGFloat = 0
        for view in subviews {
            let size = view.sizeThatFits(.unspecified)
            if x > bounds.minX && x + size.width > bounds.maxX {
                x = bounds.minX
                y += rowHeight + spacing
                rowHeight = 0
            }
            view.place(at: CGPoint(x: x, y: y), proposal: ProposedViewSize(size))
            x += size.width + spacing
            rowHeight = max(rowHeight, size.height)
        }
    }
}
