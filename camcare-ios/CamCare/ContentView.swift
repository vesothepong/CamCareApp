import SwiftUI

/// The app's frame: the four tabs from the design (Home, Bookings, Chat, Profile).
struct ContentView: View {
    @State private var router = TabRouter()
    @State private var chat = ChatCenter()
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

            NavigationStack { BookingsView() }
                .tabItem { Label("Bookings", systemImage: "calendar") }
                .tag(AppTab.bookings)

            NavigationStack { ChatListView() }
                .tabItem { Label("Chat", systemImage: "bubble.left.and.bubble.right") }
                .badge(chat.unreadTotal)
                .tag(AppTab.chat)

            NavigationStack { ProfileView() }
                .tabItem { Label("Profile", systemImage: "person") }
                .tag(AppTab.profile)
        }
        .tint(Palette.primary)
        .environment(chat)
        .environment(router)
        // Runs again if the profile changes from the saved one (an offline start) to the real one.
        .task(id: myId) {
            if let myId { chat.start(myId: myId) }
        }
        .task {
            await session.reloadProfileIfNeeded()
            await session.syncLanguage()
        }
        .onChange(of: scenePhase) { _, phase in
            switch phase {
            case .active:
                chat.resume()
                Task { await session.reloadProfileIfNeeded() }
            case .background: chat.pause()
            default: break
            }
        }
        .onDisappear { chat.stop() }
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
