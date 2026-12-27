import Foundation

/// A provider the customer can ask for a price, with the service the request would be for.
struct ProviderToAsk: Codable, Identifiable, Hashable, Sendable {
    let serviceId: UUID
    let providerId: UUID
    let businessName: String
    let photoUrl: URL?
    let ratingAvg: Decimal
    let ratingCount: Int
    let distanceKm: Int?

    var id: UUID { serviceId }
}

/// GET /api/v1/services/{id}/providers-to-ask: the provider the customer opened, and others who do the same work,
/// travel to the address and are free at the time.
struct ProvidersToAsk: Codable, Hashable, Sendable {
    /// How many providers one request can go to (the backend's RequestLimits.MaxProviders).
    static let most = 3

    let chosen: ProviderToAsk
    let others: [ProviderToAsk]
}

/// One provider's answer to a price request. `price` is there only while the customer can accept it, or has accepted it.
struct PriceOffer: Codable, Identifiable, Hashable, Sendable {
    let booking: Booking
    let photoUrl: URL?
    let ratingAvg: Decimal
    let ratingCount: Int
    let distanceKm: Int?
    let price: Decimal?
    let priceStart: Date?

    var id: UUID { booking.id }

    /// Paid by the customer: this one does the job.
    var isBooked: Bool { booking.isChosen }
}

/// GET /api/v1/price-requests/{id}: one request that went to several providers, with their answers, cheapest first.
struct PriceRequest: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let problem: String?
    let addressDistrict: String
    let scheduledStart: Date?
    let offers: [PriceOffer]

    var booked: PriceOffer? { offers.first(where: \.isBooked) }
    var priceCount: Int { offers.filter { $0.price != nil }.count }
}

/// What the Bookings tab shows as one row: a booking, or a price request that went to several providers. Once one of them
/// is paid, that booking takes the row and the closed ones disappear, because the customer has nothing left to do there.
enum BookingRow: Identifiable, Hashable {
    case one(Booking)
    case several(groupId: UUID, [Booking])

    var id: UUID {
        switch self {
        case .one(let booking): booking.id
        case .several(let groupId, _): groupId
        }
    }

    var isPast: Bool {
        switch self {
        case .one(let booking): booking.status.isPast
        case .several(_, let bookings): bookings.allSatisfy(\.status.isPast)
        }
    }

    /// Keeps the order of the list; a request takes the place of its newest booking.
    static func rows(from bookings: [Booking]) -> [BookingRow] {
        let groups = Dictionary(grouping: bookings.filter { $0.requestGroupId != nil }, by: \.requestGroupId)
        var seen: Set<UUID> = []
        return bookings.compactMap { booking in
            guard let groupId = booking.requestGroupId, let group = groups[groupId], group.count > 1 else { return .one(booking) }
            guard seen.insert(groupId).inserted else { return nil }
            if let chosen = group.first(where: \.isChosen) { return .one(chosen) }
            return .several(groupId: groupId, group)
        }
    }
}
