import SwiftUI

/// The CamCare mark (the same as the app icon and the website logo): a house drawn as one roof line
/// and one wall line, with a marigold light inside. Coordinates come from the 64 × 64 logo drawing.
enum BrandMark {
    /// The roof: "M14 31 32 16l18 15".
    struct Roof: Shape {
        func path(in rect: CGRect) -> Path {
            let p = BrandMark.point(in: rect)
            var path = Path()
            path.move(to: p(14, 31))
            path.addLine(to: p(32, 16))
            path.addLine(to: p(50, 31))
            return path
        }
    }

    /// The walls and floor with rounded corners: "M20 28v18a3 3 0 0 0 3 3h18a3 3 0 0 0 3-3V28".
    struct Walls: Shape {
        func path(in rect: CGRect) -> Path {
            let p = BrandMark.point(in: rect)
            let radius = 3 * rect.width / 64
            var path = Path()
            path.move(to: p(20, 28))
            path.addArc(tangent1End: p(20, 49), tangent2End: p(23, 49), radius: radius)
            path.addArc(tangent1End: p(44, 49), tangent2End: p(44, 46), radius: radius)
            path.addLine(to: p(44, 28))
            return path
        }
    }

    /// The light in the middle of the house, as a fraction of the drawing.
    static let lightCenter = UnitPoint(x: 32 / 64, y: 38 / 64)
    static let lightDiameter: CGFloat = 10 / 64
    static let lineWidth: CGFloat = 5 / 64

    fileprivate static func point(in rect: CGRect) -> (CGFloat, CGFloat) -> CGPoint {
        { x, y in CGPoint(x: rect.minX + x / 64 * rect.width, y: rect.minY + y / 64 * rect.height) }
    }
}

/// The intro on a cold start: the house draws itself, its light switches on, and the name appears.
/// It covers the app while the saved sign-in is checked, and leaves once both are done (about 1.6 s).
/// With Reduce Motion on, the finished mark shows straight away and simply fades out.
struct SplashView: View {
    /// True once the app knows whether someone is signed in.
    let isReady: Bool
    let onFinished: () -> Void

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var roof: CGFloat = 0
    @State private var walls: CGFloat = 0
    @State private var lightOn = false
    @State private var ringScale: CGFloat = 1
    @State private var ringOpacity: Double = 0
    @State private var nameShown = false
    @State private var introDone = false
    @State private var showSpinner = false
    /// A live copy of `isReady`. The intro's task keeps the view as it was when the task started,
    /// so it must read readiness from state, or a quick sign-in check would never let the splash go.
    @State private var ready = false
    @State private var finished = false

    private let markSize: CGFloat = 132

    var body: some View {
        ZStack {
            Palette.primary.ignoresSafeArea()

            VStack(spacing: 20) {
                mark
                Text(verbatim: "CamCare")
                    .font(Fonts.app(32, .semibold, relativeTo: .largeTitle))
                    .foregroundStyle(Palette.onPrimary)
                    .opacity(nameShown ? 1 : 0)
                    .offset(y: nameShown ? 0 : 10)
            }
            // Sits a little above the middle, where the eye lands first.
            .offset(y: -24)

            if showSpinner {
                ProgressView()
                    .tint(Palette.onPrimary)
                    .frame(maxHeight: .infinity, alignment: .bottom)
                    .padding(.bottom, 64)
                    .transition(.opacity)
            }
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(verbatim: "CamCare"))
        .task { await play() }
        .onChange(of: isReady, initial: true) { _, now in
            ready = now
            finishIfPossible()
        }
    }

    private var mark: some View {
        let line = StrokeStyle(lineWidth: markSize * BrandMark.lineWidth, lineCap: .round, lineJoin: .round)
        let light = markSize * BrandMark.lightDiameter
        let lightOffset = CGSize(width: (BrandMark.lightCenter.x - 0.5) * markSize,
                                 height: (BrandMark.lightCenter.y - 0.5) * markSize)
        return ZStack {
            // The light's glow: one soft ring that spreads out and fades as the light comes on.
            Circle()
                .stroke(Palette.accent, lineWidth: 3)
                .frame(width: light, height: light)
                .scaleEffect(ringScale)
                .opacity(ringOpacity)
                .offset(lightOffset)

            BrandMark.Walls()
                .trim(from: 0, to: walls)
                .stroke(Palette.onPrimary, style: line)
            BrandMark.Roof()
                .trim(from: 0, to: roof)
                .stroke(Palette.onPrimary, style: line)

            Circle()
                .fill(Palette.accent)
                .frame(width: light, height: light)
                .scaleEffect(lightOn ? 1 : 0.01)
                .offset(lightOffset)
        }
        .frame(width: markSize, height: markSize)
    }

    private func play() async {
        if reduceMotion {
            roof = 1; walls = 1; lightOn = true; nameShown = true
            try? await Task.sleep(for: .milliseconds(600))
            introDone = true
            finishIfPossible()
            return
        }

        try? await Task.sleep(for: .milliseconds(150))
        withAnimation(.easeOut(duration: 0.42)) { roof = 1 }
        try? await Task.sleep(for: .milliseconds(300))
        withAnimation(.easeInOut(duration: 0.5)) { walls = 1 }
        try? await Task.sleep(for: .milliseconds(480))
        withAnimation(.spring(response: 0.35, dampingFraction: 0.55)) { lightOn = true }
        ringOpacity = 0.8
        withAnimation(.easeOut(duration: 0.7)) {
            ringScale = 4.2
            ringOpacity = 0
        }
        try? await Task.sleep(for: .milliseconds(150))
        withAnimation(.easeOut(duration: 0.35)) { nameShown = true }
        try? await Task.sleep(for: .milliseconds(450))
        introDone = true
        finishIfPossible()

        // Still checking the sign-in after the intro (a slow connection): show that something is happening.
        try? await Task.sleep(for: .seconds(1))
        if !ready, !finished { withAnimation { showSpinner = true } }
    }

    private func finishIfPossible() {
        guard introDone, ready, !finished else { return }
        finished = true
        onFinished()
    }
}

#Preview("Splash") {
    SplashView(isReady: true) {}
}
