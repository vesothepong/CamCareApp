import SwiftUI

/// The app's frame: the four tabs from the design (Home, Bookings, Chat, Profile).
struct ContentView: View {
    @State private var router = TabRouter()
    @State private var chat = ChatCenter()
    @State private var alerts = AlertCenter()
    @Environment(SessionStore.self) private var session
    @Environment(\.scenePhase) private var scenePhase

    private var myId: UUID? {
        if case .signedIn(let me) = session.state { me.id } else { nil }
    }

    var body: some View {
        @Bindable var router = router
        TabView(selection: $router.tab) {
            NavigationStack { HomeView() }
                .tabItem { Label("Home", systemImage: "house") }
                .tag(AppTab.home)

            // A guest (looking around without an account) sees why these tabs need one, and how to sign in.
            NavigationStack {
                if myId == nil { SignInNeededView(reason: .bookings) } else { BookingsView() }
            }
            .tabItem { Label("Bookings", systemImage: "calendar") }
            .tag(AppTab.bookings)

            NavigationStack {
                if myId == nil { SignInNeededView(reason: .chat) } else { ChatListView() }
            }
            .tabItem { Label("Chat", systemImage: "bubble.left.and.bubble.right") }
            .badge(myId == nil ? 0 : chat.unreadTotal)
            .tag(AppTab.chat)

            NavigationStack {
                if myId == nil { SignInNeededView(reason: .profile) } else { ProfileView() }
            }
            .tabItem { Label("Profile", systemImage: "person") }
            .tag(AppTab.profile)
        }
        .tint(Palette.primary)
        .environment(chat)
        .environment(alerts)
        .environment(router)
        // Runs again if the profile changes from the saved one (an offline start) to the real one.
        .task(id: myId) {
            if let myId {
                chat.start(myId: myId)
                alerts.start()
            } else {
                alerts.reset()
            }
        }
        .task {
            await session.reloadProfileIfNeeded()
            await session.syncLanguage()
        }
        .onChange(of: scenePhase) { _, phase in
            switch phase {
            case .active:
                chat.resume()
                if myId != nil { alerts.start() }
                Task { await session.reloadProfileIfNeeded() }
            case .background:
                chat.pause()
                alerts.stop()
            default: break
            }
        }
        .onDisappear {
            chat.stop()
            alerts.stop()
        }
    }
}

enum AppTab: Hashable {
    case home, bookings, chat, profile
}

#if DEBUG
#Preview {
    ContentView().environment(SessionStore.preview())
}
#endif
