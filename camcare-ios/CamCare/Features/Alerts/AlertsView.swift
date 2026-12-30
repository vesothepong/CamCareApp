import SwiftUI

/// The bell on Home: what CamCare told you (accepted, a new price, the job started, a refund…), newest first.
/// Opening one goes to its booking or chat and marks it read.
struct AlertsView: View {
    @Environment(AlertCenter.self) private var alerts

    var body: some View {
        Group {
            if !alerts.loaded {
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = alerts.loadError, alerts.items.isEmpty {
                ErrorStateView(message: error) { Task { await alerts.refresh() } }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if alerts.items.isEmpty {
                ScrollView {
                    EmptyStateView(systemImage: "bell",
                                   title: "No alerts yet",
                                   message: "When a provider accepts, sends a price or starts the job, you'll see it here.")
                        .padding(.top, 40)
                }
            } else {
                List {
                    ForEach(alerts.items) { alert in
                        Group {
                            if alert.bookingId != nil {
                                NavigationLink(value: Route.alert(alert)) { AlertRow(alert: alert) }
                            } else {
                                Button { alerts.markRead(alert) } label: { AlertRow(alert: alert) }
                            }
                        }
                        .listRowBackground(alert.read ? Palette.surface : Palette.primaryTint.opacity(0.5))
                    }
                }
                .listStyle(.plain)
            }
        }
        .background(Palette.page)
        .navigationTitle("Alerts")
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            if alerts.unread > 0 {
                ToolbarItem(placement: .topBarTrailing) {
                    Button("Mark all read") { Task { await alerts.markAllRead() } }
                        .font(Fonts.label)
                }
            }
        }
        .task { await alerts.refresh() }
        .refreshable { await alerts.refresh() }
    }
}

/// Opens what an alert is about, and marks the alert read.
struct AlertTargetView: View {
    let alert: AlertItem
    @Environment(AlertCenter.self) private var alerts

    var body: some View {
        Group {
            if let booking = alert.bookingId {
                if alert.conversationId != nil || ["quotation_received", "extra_asked"].contains(alert.kind) { // answered in the chat
                    ChatView(opener: .booking(booking, title: String(localized: "Chat")))
                } else {
                    BookingLoaderView(bookingId: booking)
                }
            }
        }
        .onAppear { alerts.markRead(alert) }
    }
}

private struct AlertRow: View {
    let alert: AlertItem

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: Self.icon(alert.kind))
                .font(.system(size: 17, weight: .semibold))
                .foregroundStyle(Self.tint(alert.kind))
                .frame(width: 40, height: 40)
                .background(Self.tint(alert.kind).opacity(0.12), in: .circle)
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 3) {
                Text(alert.title)
                    .font(alert.read ? Fonts.body : Fonts.headline)
                    .foregroundStyle(Palette.ink)
                if let body = alert.body {
                    Text(body).font(Fonts.label).foregroundStyle(Palette.muted).lineLimit(3)
                }
                Text(CambodiaTime.when(alert.createdAt)).font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            Spacer(minLength: 4)
            if !alert.read {
                Circle().fill(Palette.primary).frame(width: 9, height: 9).padding(.top, 6)
                    .accessibilityHidden(true)
            }
        }
        .padding(.vertical, 6)
        .contentShape(.rect)
        .accessibilityElement(children: .combine)
        .accessibilityValue(alert.read ? Text("") : Text("Unread"))
    }

    static func icon(_ kind: String) -> String {
        switch kind {
        case "booking_accepted", "job_done", "job_coming": "checkmark.circle"
        case "booking_declined", "booking_expired", "booking_cancelled": "xmark.circle"
        case "quotation_received": "tag"
        case "extra_asked": "wrench.adjustable"
        case "visit_booked", "job_soon": "calendar"
        case "visit_time_asked", "job_not_confirmed": "calendar.badge.clock"
        case "job_started": "wrench.and.screwdriver"
        case "refund_sent", "no_show_refund": "arrow.uturn.backward.circle"
        case "dispute_decided": "checkmark.shield"
        case "provider_report", "job_question", "job_checked", "job_ask_came", "nobody_came_denied": "exclamationmark.bubble"
        case "message": "bubble.left"
        case "report_received", "report_action_taken", "report_no_action": "flag"
        case "report_warning": "exclamationmark.triangle"
        case "review_hidden": "eye.slash"
        default: "bell"
        }
    }

    static func tint(_ kind: String) -> Color {
        switch kind {
        case "booking_accepted", "job_done", "refund_sent", "job_coming", "no_show_refund": Palette.success
        case "job_not_confirmed", "job_ask_came": Palette.warning
        case "booking_declined", "booking_expired", "booking_cancelled", "report_no_action", "review_hidden": Palette.muted
        case "report_warning": Palette.danger
        default: Palette.primary
        }
    }
}

/// Opens a booking from its id (an alert only knows the id).
struct BookingLoaderView: View {
    let bookingId: UUID
    @State private var booking: Booking?
    @State private var error: String?

    var body: some View {
        Group {
            if let booking {
                BookingDetailView(booking: booking) { _ in }
            } else if let error {
                ErrorStateView(message: error) { Task { await load() } }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .background(Palette.page)
        .task { if booking == nil { await load() } }
    }

    private func load() async {
        do throws(APIError) {
            booking = try await APIClient.shared.get("api/v1/bookings/\(bookingId.uuidString)",
                                                     query: [URLQueryItem(name: "lang", value: Format.apiLanguage)])
            error = nil
        } catch {
            if !error.isCancelled { self.error = error.message }
        }
    }
}

/// The bell button on Home, with the unread count.
struct AlertBellButton: View {
    @Environment(AlertCenter.self) private var alerts

    var body: some View {
        NavigationLink(value: Route.alerts) {
            Image(systemName: alerts.unread > 0 ? "bell.badge" : "bell")
                .font(.system(size: 20, weight: .medium))
                .symbolRenderingMode(.palette)
                .foregroundStyle(alerts.unread > 0 ? Palette.danger : Palette.ink, Palette.ink)
                .frame(width: 44, height: 44)
                .background(Palette.surface, in: .circle)
                .overlay(Circle().stroke(Palette.border, lineWidth: 1))
        }
        .buttonStyle(.plain)
        .accessibilityLabel(alerts.unread > 0 ? Text("Alerts, \(alerts.unread) unread") : Text("Alerts"))
    }
}
