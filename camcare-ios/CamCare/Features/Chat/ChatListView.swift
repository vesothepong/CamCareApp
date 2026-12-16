import SwiftUI

/// The Chat tab: every chat with a provider, newest activity first, with unread counts.
struct ChatListView: View {
    @Environment(ChatCenter.self) private var center

    var body: some View {
        Group {
            if !center.loaded {
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = center.loadError, center.summaries.isEmpty {
                ErrorStateView(message: error) { Task { await center.refresh() } }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if center.summaries.isEmpty {
                emptyState
            } else {
                List(center.summaries) { summary in
                    NavigationLink(value: ChatOpener.summary(summary)) {
                        ChatRow(summary: summary)
                    }
                    .listRowBackground(Palette.surface)
                }
                .listStyle(.plain)
                .refreshable { await center.refresh() }
            }
        }
        .background(Palette.page)
        .navigationTitle("Chat")
        .navigationDestination(for: ChatOpener.self) { ChatView(opener: $0) }
    }

    private var emptyState: some View {
        VStack(spacing: 10) {
            Image(systemName: "bubble.left.and.bubble.right")
                .font(.system(size: 40)).foregroundStyle(Palette.primary)
                .accessibilityHidden(true)
            Text("No chats yet").font(Fonts.headline).foregroundStyle(Palette.ink)
            Text("Message a provider from their page, or from one of your bookings.")
                .font(Fonts.body).foregroundStyle(Palette.muted).multilineTextAlignment(.center)
        }
        .padding(32)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

private struct ChatRow: View {
    let summary: ConversationSummary

    var body: some View {
        HStack(spacing: 12) {
            Avatar(name: summary.otherPartyName, size: 48)
            VStack(alignment: .leading, spacing: 3) {
                HStack(alignment: .firstTextBaseline) {
                    Text(summary.otherPartyName)
                        .font(summary.unread > 0 ? Fonts.headline : Fonts.app(16, .medium, relativeTo: .headline))
                        .foregroundStyle(Palette.ink)
                        .lineLimit(1)
                    Spacer(minLength: 8)
                    if let at = summary.lastMessageAt {
                        Text(Self.when(at)).font(Fonts.caption)
                            .foregroundStyle(summary.unread > 0 ? Palette.primaryDark : Palette.muted)
                    }
                }
                HStack(spacing: 8) {
                    Text(summary.lastMessage ?? (summary.bookingCode.map { "Booking \($0)" } ?? "Question before booking"))
                        .font(Fonts.body)
                        .foregroundStyle(summary.unread > 0 ? Palette.ink : Palette.muted)
                        .lineLimit(1)
                    Spacer(minLength: 8)
                    if summary.unread > 0 {
                        Text(summary.unread > 99 ? "99+" : "\(summary.unread)")
                            .font(Fonts.app(12, .semibold, relativeTo: .caption))
                            .foregroundStyle(.white)
                            .padding(.horizontal, 7)
                            .frame(minWidth: 22, minHeight: 22)
                            .background(Palette.primary, in: .capsule)
                    }
                }
            }
        }
        .padding(.vertical, 6)
        .accessibilityElement(children: .combine)
        .accessibilityValue(summary.unread > 0 ? "\(summary.unread) unread" : "")
    }

    /// "14:05" today, "Yesterday", or the day.
    static func when(_ date: Date) -> String {
        let calendar = CambodiaTime.calendar
        if calendar.isDateInToday(date) { return CambodiaTime.time(date) }
        if calendar.isDateInYesterday(date) { return String(localized: "Yesterday") }
        return CambodiaTime.day(date)
    }
}
