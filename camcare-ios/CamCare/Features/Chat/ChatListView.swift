import SwiftUI

/// The Chat tab: every chat with a provider, newest activity first, with unread counts.
struct ChatListView: View {
    @Environment(ChatCenter.self) private var center
    @Environment(TabRouter.self) private var router

    var body: some View {
        Group {
            if !center.loaded {
                SkeletonGroup {
                    VStack(spacing: 18) {
                        ForEach(0..<4, id: \.self) { _ in
                            HStack(spacing: 12) {
                                SkeletonBlock(width: 48, height: 48, radius: 24)
                                VStack(alignment: .leading, spacing: 8) {
                                    SkeletonBlock(width: 140, height: 15)
                                    SkeletonBlock(width: 200)
                                }
                                Spacer()
                            }
                        }
                    }
                    .padding(Metrics.screenPadding)
                }
                .frame(maxHeight: .infinity, alignment: .top)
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
        .routeDestinations()
    }

    private var emptyState: some View {
        EmptyStateView(systemImage: "bubble.left.and.bubble.right", title: "No chats yet",
                       message: "Ask a provider a question from their page, or message them from one of your bookings.",
                       actionTitle: "Find a provider") { router.tab = .home }
            .frame(maxHeight: .infinity)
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
                    Text(summary.lastMessage.map(ChatNote.preview) ?? (summary.bookingCode.map { String(localized: "Booking \($0)") } ?? String(localized: "Question before booking")))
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
