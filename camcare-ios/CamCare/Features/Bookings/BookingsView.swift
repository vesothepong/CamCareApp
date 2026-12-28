import SwiftUI

/// The Bookings tab: active bookings first, past ones in their own list.
struct BookingsView: View {
    @State private var model: BookingsModel
    @State private var showPast = false
    @Environment(TabRouter.self) private var router
    @Environment(\.scenePhase) private var scenePhase

    private struct Shown: Equatable {
        let past: Bool
        let active: Bool
    }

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

                switch showPast ? model.past : model.active {
                case .loading:
                    SkeletonGroup {
                        VStack(spacing: 12) { ForEach(0..<3, id: \.self) { _ in SkeletonRow() } }
                    }
                case .failed(let message):
                    ErrorStateView(message: message) { Task { await model.load(past: showPast) } }.frame(maxWidth: .infinity)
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
                    if showPast, model.hasMorePast {
                        Button {
                            Task { await model.loadMorePast() }
                        } label: {
                            if model.loadingMore { ProgressView() } else { Text("Show more") }
                        }
                        .buttonStyle(.secondary)
                        .disabled(model.loadingMore)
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
        // Also when the other list is picked, and when the app comes back to the front.
        .task(id: Shown(past: showPast, active: scenePhase == .active)) {
            if scenePhase == .active { await model.load(past: showPast) }
        }
        .refreshable { await model.load(past: showPast) }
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
    /// Everything that is still going on, however long ago it was booked.
    private(set) var active: LoadState<[Booking]> = .loading
    /// What is over, the latest first, a page at a time.
    private(set) var past: LoadState<[Booking]> = .loading
    private(set) var hasMorePast = false
    private(set) var loadingMore = false
    private static let pastPageSize = 20
    private let api: APIClient

    init(api: APIClient? = nil) {
        // `.shared` is resolved here, not as a default value: default values are not on the main actor.
        self.api = api ?? .shared
    }

    func load(past wantsPast: Bool) async {
        do throws(APIError) {
            if wantsPast {
                let page = try await BookingPage.past(1, size: Self.pastPageSize, api: api)
                past = .loaded(page.items)
                hasMorePast = page.items.count < page.total
            } else {
                active = .loaded(try await BookingPage.allActive(api: api))
            }
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            // Keep showing what we had.
            if wantsPast {
                if case .loaded = past { return }
                past = .failed(error.message)
            } else {
                if case .loaded = active { return }
                active = .failed(error.message)
            }
        }
    }

    func loadMorePast() async {
        guard case .loaded(let shown) = past, !loadingMore else { return }
        loadingMore = true
        defer { loadingMore = false }
        guard let page = try? await BookingPage.past(shown.count / Self.pastPageSize + 1, size: Self.pastPageSize, api: api) else { return }
        // A booking that ended in the meantime moves the others down a place, so one can come twice.
        let known = Set(shown.map(\.id))
        let all = shown + page.items.filter { !known.contains($0.id) }
        past = .loaded(all)
        hasMorePast = !page.items.isEmpty && all.count < page.total
    }

    #if DEBUG
    /// A model that already shows these bookings (for Xcode previews, which are never signed in).
    static func preview(_ bookings: [Booking]) -> BookingsModel {
        let model = BookingsModel()
        model.active = .loaded(bookings.filter { !$0.status.isPast })
        model.past = .loaded(bookings.filter(\.status.isPast))
        return model
    }
    #endif

    func replace(_ booking: Booking) {
        active = Self.replacing(booking, in: active)
        past = Self.replacing(booking, in: past)
    }

    private static func replacing(_ booking: Booking, in state: LoadState<[Booking]>) -> LoadState<[Booking]> {
        guard case .loaded(var list) = state, let i = list.firstIndex(where: { $0.id == booking.id }) else { return state }
        list[i] = booking
        return .loaded(list)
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
