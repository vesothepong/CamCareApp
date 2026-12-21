import SwiftUI

/// The CamCare customer app for iPhone.
@main
struct CamCareApp: App {
    @State private var session: SessionStore

    init() {
        // The brand fonts ship inside the app; register them before the first screen draws.
        Fonts.registerBundledFonts()
        _session = State(initialValue: SessionStore())
    }

    var body: some Scene {
        WindowGroup {
            RootView()
                .environment(session)
                .task { await session.restore() }
        }
    }
}

/// Shows sign-in or the app, depending on whether someone is signed in.
/// Starts with the intro animation, which stays until the saved sign-in has been checked.
struct RootView: View {
    @Environment(SessionStore.self) private var session
    @State private var showSplash = true

    var body: some View {
        @Bindable var session = session
        ZStack {
            Group {
                switch session.state {
                case .checking:
                    Palette.page.ignoresSafeArea()
                case .signedOut:
                    if session.browsingAsGuest {
                        ContentView()
                    } else {
                        SignInFlow()
                    }
                case .signedIn:
                    ContentView()
                        .fullScreenCover(isPresented: $session.needsPhone) { PhoneRequiredView() }
                }
            }
            .animation(.default, value: session.state)
            .animation(.default, value: session.browsingAsGuest)

            if showSplash {
                SplashView(isReady: session.state != .checking) {
                    withAnimation(.easeOut(duration: 0.35)) { showSplash = false }
                }
                .transition(.opacity.combined(with: .scale(scale: 1.06)))
                .zIndex(1)
            }
        }
        .statusBarHidden(showSplash)
    }
}
