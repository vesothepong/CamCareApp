import SwiftUI

/// The Bookings tab: active bookings first, past ones in their own list.
struct BookingsView: View {
    @State private var model: BookingsModel
    @State private var showPast = false
    @Environment(TabRouter.self) private var router

    /// Pass a model only for previews; the app always starts with an empty one that loads.
    init(model: BookingsModel? = nil) {
        _model = State(initialValue: model ?? BookingsModel())
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                Picker("Show", selection: $showPast) {
                    Text("Active").tag(false)
                    Text("Past").tag(true)
                }
                .pickerStyle(.segmented)

                switch model.state {
                case .loading:
                    SkeletonGroup {
                        VStack(spacing: 12) { ForEach(0..<3, id: \.self) { _ in SkeletonRow() } }
                    }
                case .failed(let message):
                    ErrorStateView(message: message) { Task { await model.load() } }.frame(maxWidth: .infinity)
                case .loaded(let bookings):
                    let shown = BookingRow.rows(from: bookings).filter { $0.isPast == showPast }
                    if shown.isEmpty {
                        if showPast {
                            EmptyStateView(systemImage: "clock.arrow.circlepath", title: "No past bookings",
                                           message: "Finished and cancelled bookings appear here.")
                        } else {
                            EmptyStateView(systemImage: "calendar.badge.plus", title: "Need something fixed?",
                                           message: "Your bookings appear here, from the request to the finished job.",
                                           actionTitle: "Browse services") { router.tab = .home }
                        }
                    }
                    ForEach(shown) { row in
                        Group {
                            switch row {
                            case .one(let booking):
                                NavigationLink(value: booking) { BookingCard(booking: booking) }
                            case .several(let groupId, let asked):
                                NavigationLink(value: Route.prices(groupId: groupId)) { PriceRequestCard(bookings: asked) }
                            }
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationTitle("My bookings")
        .navigationDestination(for: Booking.self) { booking in
            BookingDetailView(booking: booking) { updated in model.replace(updated) }
        }
        .routeDestinations()
        .task { await model.load() }
        .refreshable { await model.load() }
    }
}

/// One booking in the list: its date like a calendar page, what and who, and where it stands.
struct BookingCard: View {
    let booking: Booking

    var body: some View {
        HStack(alignment: .center, spacing: 14) {
            DateBadge(date: booking.scheduledStart, highlighted: !booking.status.isPast)
            VStack(alignment: .leading, spacing: 4) {
                HStack(alignment: .firstTextBaseline) {
                    Text(booking.serviceTitle ?? String(localized: "Booking"))
                        .font(Fonts.headline).foregroundStyle(Palette.ink).lineLimit(1)
                    Spacer(minLength: 8)
                    if let total = booking.total {
                        Text(Format.money(total, booking.currency))
                            .font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.ink)
                    }
                }
                Text(subtitle).font(Fonts.caption).foregroundStyle(Palette.muted).lineLimit(1)
                StatusPill(text: booking.statusLabel, kind: booking.status.pillKind)
                    .padding(.top, 2)
            }
        }
        .padding(14)
        .card()
        .accessibilityElement(children: .combine)
    }

    /// "Sokha Cool Air, 09:00", or the booking code when there is no provider name or time yet.
    private var subtitle: String {
        let time = booking.scheduledStart.map { CambodiaTime.time($0) } ?? String(localized: "Time to be agreed")
        return [booking.otherPartyName, time].compactMap { $0 }.joined(separator: ", ")
    }
}

@MainActor
@Observable
final class BookingsModel {
    private(set) var state: LoadState<[Booking]> = .loading
    private let api: APIClient

    init(api: APIClient? = nil) {
        // `.shared` is resolved here, not as a default value: default values are not on the main actor.
        self.api = api ?? .shared
    }

    func load() async {
        do throws(APIError) {
            let page: BookingPage = try await api.get("api/v1/bookings", query: [
                URLQueryItem(name: "pageSize", value: "50"),
                URLQueryItem(name: "lang", value: Format.apiLanguage),
            ])
            state = .loaded(page.items)
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            if case .loaded = state { return } // keep showing what we had
            state = .failed(error.message)
        }
    }

    #if DEBUG
    /// A model that already shows these bookings (for Xcode previews, which are never signed in).
    static func preview(_ bookings: [Booking]) -> BookingsModel {
        let model = BookingsModel()
        model.state = .loaded(bookings)
        return model
    }
    #endif

    func replace(_ booking: Booking) {
        guard case .loaded(var list) = state, let i = list.firstIndex(where: { $0.id == booking.id }) else { return }
        list[i] = booking
        state = .loaded(list)
    }
}

#if DEBUG
#Preview("My bookings") {
    NavigationStack { BookingsView(model: .preview(PreviewData.bookings)) }
        .environment(TabRouter())
}

#Preview("Booking card") {
    BookingCard(booking: PreviewData.bookings[0]).padding()
}
#endif
