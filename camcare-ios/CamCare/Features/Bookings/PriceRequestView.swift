import SwiftUI

/// One price request that went to several providers: their prices side by side. When the customer pays one, it becomes the
/// job and the others close by themselves.
struct PriceRequestView: View {
    let groupId: UUID

    @State private var state: LoadState<PriceRequest> = .loading

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                switch state {
                case .loading:
                    SkeletonGroup {
                        VStack(spacing: 12) { ForEach(0..<3, id: \.self) { _ in SkeletonRow() } }
                    }
                case .failed(let message):
                    ErrorStateView(message: message) { Task { await load() } }.frame(maxWidth: .infinity)
                case .loaded(let request):
                    content(request)
                }
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationTitle(title)
        .navigationBarTitleDisplayMode(.inline)
        // Also runs when the customer comes back from one of the bookings, which they may have paid there.
        .task { await load() }
        .refreshable { await load() }
    }

    private var title: String {
        if case .loaded(let request) = state, request.booked != nil { return String(localized: "Your job") }
        return String(localized: "Your prices")
    }

    @ViewBuilder private func content(_ request: PriceRequest) -> some View {
        RequestSummary(problem: request.problem, start: request.booked?.booking.scheduledStart ?? request.scheduledStart, district: request.addressDistrict)
        if let booked = request.booked {
            OfferCard(offer: booked)
            let others = request.offers.filter { $0.id != booked.id }
            Text("The others you asked").font(Fonts.headline).foregroundStyle(Palette.ink).padding(.top, 6)
            ForEach(others) { OfferCard(offer: $0) }
            Text("We told them you chose someone else. You don't need to write to them.").font(Fonts.caption).foregroundStyle(Palette.muted)
        } else {
            Text("\(request.priceCount) of \(request.offers.count) providers sent a price").font(Fonts.headline).foregroundStyle(Palette.ink)
            ForEach(request.offers) { OfferCard(offer: $0) }
            if request.offers.contains(where: { !$0.booking.status.isPast }) {
                Text("You don't have to wait for all of them. When you pay one, the others close by themselves.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
    }

    private func load() async {
        do throws(APIError) {
            let request: PriceRequest = try await APIClient.shared.get("api/v1/price-requests/\(groupId.uuidString)",
                                                                       query: [URLQueryItem(name: "lang", value: Format.apiLanguage)])
            state = .loaded(request)
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            if case .loaded = state { return } // keep showing what we had
            state = .failed(error.message)
        }
    }
}

/// One provider's answer. The whole card opens the booking, with the price in detail, the chat and the way to accept.
private struct OfferCard: View {
    let offer: PriceOffer

    private var booking: Booking { offer.booking }

    var body: some View {
        NavigationLink {
            BookingDetailView(booking: booking, showsComparison: false) { _ in }
        } label: {
            VStack(alignment: .leading, spacing: 10) {
                HStack(alignment: .top, spacing: 12) {
                    Avatar(name: booking.otherPartyName ?? "?", size: 44, photoUrl: offer.photoUrl)
                    VStack(alignment: .leading, spacing: 3) {
                        Text(booking.otherPartyName ?? String(localized: "Provider")).font(Fonts.headline).foregroundStyle(Palette.ink).lineLimit(2)
                        ProviderFacts(average: offer.ratingAvg, count: offer.ratingCount, distanceKm: offer.distanceKm)
                    }
                    Spacer(minLength: 8)
                    if let price = offer.price, !booking.status.isPast || offer.isBooked {
                        Text(Format.money(price, booking.currency)).font(Fonts.app(20, .semibold, relativeTo: .title3)).foregroundStyle(Palette.ink)
                    } else {
                        StatusPill(text: pill, kind: booking.status.isPast ? .ended : .waiting)
                    }
                }
                if let line {
                    Text(line).font(Fonts.app(14, .regular, relativeTo: .subheadline)).foregroundStyle(Palette.muted)
                        .fixedSize(horizontal: false, vertical: true)
                }
                if !booking.status.isPast || offer.isBooked {
                    HStack(spacing: 4) {
                        Text(action)
                        Image(systemName: "chevron.right").font(.system(size: 12, weight: .semibold)).accessibilityHidden(true)
                    }
                    .font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.primaryDark)
                }
            }
            .multilineTextAlignment(.leading)
            .padding(14)
            .frame(maxWidth: .infinity, alignment: .leading)
            .card()
        }
        .buttonStyle(.plain)
        .accessibilityElement(children: .combine)
    }

    private var pill: String { booking.status.isPast ? booking.statusLabel : String(localized: "Waiting") }

    private var action: String {
        if offer.isBooked { return String(localized: "Open booking") }
        if booking.status == .paymentPending { return String(localized: "Pay to book this one") }
        return offer.price == nil ? String(localized: "Open the request") : String(localized: "See price and chat")
    }

    private var line: String? {
        if offer.isBooked { return booking.status.label }
        if booking.status.isPast { return BookingStatus.explanation(of: booking) }
        if let start = offer.priceStart, offer.price != nil { return String(localized: "Can come \(CambodiaTime.when(start))") }
        if booking.status == .requested, let due = booking.respondBy { return String(localized: "Answers by \(CambodiaTime.when(due))") }
        guard booking.status == .quoted else { return nil }
        return booking.quotationStatus == .revisionRequested ? String(localized: "You asked for a new price.") : String(localized: "This price is too old. Ask for a new one in the chat.")
    }
}

/// In the Bookings list: one row for the whole request, however many providers were asked.
struct PriceRequestCard: View {
    let bookings: [Booking]

    private var first: Booking { bookings[0] }
    private var active: [Booking] { bookings.filter { !$0.status.isPast } }
    private var prices: Int { active.filter { $0.status == .quoted && $0.quotationStatus == .pending }.count }

    var body: some View {
        HStack(alignment: .center, spacing: 14) {
            DateBadge(date: first.scheduledStart, highlighted: !active.isEmpty)
            VStack(alignment: .leading, spacing: 4) {
                Text(first.serviceTitle ?? String(localized: "Booking")).font(Fonts.headline).foregroundStyle(Palette.ink).lineLimit(1)
                Text("You asked \(bookings.count) providers").font(Fonts.caption).foregroundStyle(Palette.muted).lineLimit(1)
                StatusPill(text: pill.text, kind: pill.kind).padding(.top, 2)
            }
            Spacer(minLength: 0)
        }
        .padding(14)
        .card()
        .accessibilityElement(children: .combine)
    }

    private var pill: (text: String, kind: StatusPill.Kind) {
        if active.isEmpty { return (String(localized: "Closed"), .ended) }
        if active.contains(where: { $0.status == .paymentPending }) { return (BookingStatus.paymentPending.label, .waiting) }
        switch prices {
        case 0: return (String(localized: "Waiting for prices"), .waiting)
        case 1: return (String(localized: "1 price ready"), .active)
        default: return (String(localized: "\(prices) prices ready"), .active)
        }
    }
}
