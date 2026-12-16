import SwiftUI

/// The app's frame: the four tabs from the design (Home, Bookings, Chat, Profile).
struct ContentView: View {
    @State private var tab: AppTab = .home

    var body: some View {
        TabView(selection: $tab) {
            NavigationStack { HomeView() }
                .tabItem { Label("Home", systemImage: "house") }
                .tag(AppTab.home)

            NavigationStack { ComingSoonView(title: "My bookings", step: "9.5") }
                .tabItem { Label("Bookings", systemImage: "calendar") }
                .tag(AppTab.bookings)

            NavigationStack { ComingSoonView(title: "Chat", step: "9.7") }
                .tabItem { Label("Chat", systemImage: "bubble.left.and.bubble.right") }
                .tag(AppTab.chat)

            NavigationStack { ProfilePlaceholder() }
                .tabItem { Label("Profile", systemImage: "person") }
                .tag(AppTab.profile)
        }
        .tint(Palette.primary)
    }
}

enum AppTab: Hashable {
    case home, bookings, chat, profile
}

/// Until step 9.8: who is signed in, and a way to sign out.
private struct ProfilePlaceholder: View {
    @Environment(SessionStore.self) private var session

    var body: some View {
        VStack(spacing: 16) {
            if case .signedIn(let me) = session.state {
                Text(me.displayName).font(Fonts.title).foregroundStyle(Palette.ink)
                if let phone = me.phone {
                    Text(phone).font(Fonts.body).foregroundStyle(Palette.muted)
                }
            }
            Button("Sign out") { Task { await session.signOut() } }
                .buttonStyle(.secondary)
                .frame(maxWidth: 220)
            Text("The full profile comes in step 9.8.").font(Fonts.caption).foregroundStyle(Palette.muted)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Palette.page)
        .navigationTitle("Profile")
    }
}

#Preview {
    ContentView().environment(SessionStore())
}
