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
struct RootView: View {
    @Environment(SessionStore.self) private var session

    var body: some View {
        @Bindable var session = session
        Group {
            switch session.state {
            case .checking:
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity).background(Palette.page)
            case .signedOut:
                SignInFlow()
            case .signedIn:
                ContentView()
                    .fullScreenCover(isPresented: $session.needsName) { NameView() }
            }
        }
        .animation(.default, value: session.state)
        // The palette is light-only for now; keep system sheets and alerts light too, so nothing is half dark.
        .preferredColorScheme(.light)
    }
}
