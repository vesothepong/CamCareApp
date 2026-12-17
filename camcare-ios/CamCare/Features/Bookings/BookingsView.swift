import SwiftUI

/// The Bookings tab: active bookings first, past ones in their own list.
struct BookingsView: View {
    @State private var model: BookingsModel
    @State private var showPast = false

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
                    ProgressView().frame(maxWidth: .infinity, minHeight: 200)
                case .failed(let message):
                    ErrorStateView(message: message) { Task { await model.load() } }.frame(maxWidth: .infinity)
                case .loaded(let bookings):
                    let shown = bookings.filter { $0.status.isPast == showPast }
                    if shown.isEmpty {
                        VStack(spacing: 8) {
                            Text(showPast ? "No past bookings" : "No active bookings").font(Fonts.headline).foregroundStyle(Palette.ink)
                            Text(showPast ? "Finished and cancelled bookings appear here." : "Book a service from the Home tab.")
                                .font(Fonts.body).foregroundStyle(Palette.muted)
                        }
                        .frame(maxWidth: .infinity, minHeight: 200)
                    }
                    ForEach(shown) { booking in
                        NavigationLink(value: booking) {
                            BookingCard(booking: booking)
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
        .task { await model.load() }
        .refreshable { await model.load() }
    }
}

struct BookingCard: View {
    let booking: Booking

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .top) {
                VStack(alignment: .leading, spacing: 4) {
                    Text(booking.serviceTitle ?? String(localized: "Booking")).font(Fonts.headline).foregroundStyle(Palette.ink)
                    Text(booking.otherPartyName ?? "").font(Fonts.caption).foregroundStyle(Palette.muted)
                }
                Spacer()
                StatusPill(text: booking.status.label, kind: booking.status.pillKind)
            }
            HStack(spacing: 12) {
                Label(booking.scheduledStart.map { "\(CambodiaTime.day($0)), \(CambodiaTime.time($0))" } ?? String(localized: "Time to be agreed"),
                      systemImage: "calendar")
                Spacer()
                if let total = booking.total {
                    Text(Format.money(total, booking.currency)).font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.ink)
                }
            }
            .font(Fonts.caption)
            .foregroundStyle(Palette.muted)
            Text(booking.code).font(Fonts.caption).foregroundStyle(Palette.muted)
        }
        .padding(16)
        .card()
        .accessibilityElement(children: .combine)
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
}

#Preview("Booking card") {
    BookingCard(booking: PreviewData.bookings[0]).padding()
}
#endif
