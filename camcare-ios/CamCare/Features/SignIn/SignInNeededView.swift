import SwiftUI

/// What a guest sees where an account is needed: why, and the way to sign in or make an account.
struct SignInNeededView: View {
    enum Reason { case book, bookings, chat, profile }

    let reason: Reason
    @Environment(SessionStore.self) private var session

    var body: some View {
        ScrollView {
            VStack(spacing: 8) {
                EmptyStateView(systemImage: icon, title: title, message: message,
                               actionTitle: "Sign in or create an account") { session.leaveGuest() }
                Text("Free, with your email. It takes a minute.")
                    .font(Fonts.caption)
                    .foregroundStyle(Palette.muted)
            }
            .padding(.top, 48)
            .padding(.horizontal, Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationTitle(navigationTitle)
    }

    private var icon: String {
        switch reason {
        case .book: "calendar.badge.plus"
        case .bookings: "calendar"
        case .chat: "bubble.left.and.bubble.right"
        case .profile: "person.crop.circle"
        }
    }

    private var title: LocalizedStringKey {
        switch reason {
        case .book: "Sign in to book"
        case .bookings: "Your bookings live here"
        case .chat: "Chat with providers"
        case .profile: "Make your CamCare account"
        }
    }

    private var message: LocalizedStringKey {
        switch reason {
        case .book: "Providers need your name and phone number to come to your home and reach you about the job."
        case .bookings: "Sign in to request a job, pay safely with KHQR and follow it until it's done."
        case .chat: "Sign in to ask providers questions and talk about your jobs."
        case .profile: "Sign in to book trusted providers, pay with KHQR and get alerts on Telegram."
        }
    }

    private var navigationTitle: LocalizedStringKey {
        switch reason {
        case .book: "Book"
        case .bookings: "My bookings"
        case .chat: "Chat"
        case .profile: "Profile"
        }
    }
}
