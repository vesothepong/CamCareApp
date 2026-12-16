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
            .foregroundStyle(isEnabled ? Color.white : Color(hex: 0x6B7280))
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
            .overlay(RoundedRectangle(cornerRadius: Metrics.controlRadius).stroke(Color(hex: 0xC9D8FF), lineWidth: 1.5))
            .opacity(configuration.isPressed ? 0.85 : 1)
    }
}

extension ButtonStyle where Self == PrimaryButtonStyle {
    static var primary: PrimaryButtonStyle { PrimaryButtonStyle() }
}

extension ButtonStyle where Self == SecondaryButtonStyle {
    static var secondary: SecondaryButtonStyle { SecondaryButtonStyle() }
}

/// White card with the soft blue shadow.
struct CardModifier: ViewModifier {
    func body(content: Content) -> some View {
        content
            .background(Palette.surface, in: .rect(cornerRadius: Metrics.cardRadius))
            .shadow(color: Color(red: 40 / 255, green: 70 / 255, blue: 140 / 255).opacity(0.08), radius: 9, y: 4)
    }
}

extension View {
    func card() -> some View { modifier(CardModifier()) }
}

/// A text field in the design's style: 48 pt, rounded 12, grey border, red border on error.
struct AppTextField: View {
    let label: String
    @Binding var text: String
    var prompt: String = ""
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
        case .active: .white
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
