import Foundation

/// The two ways a service is booked (from the backend's booking_type).
enum BookingType: String, Codable, Sendable {
    case fixedPrice = "fixed_price"
    case quoteBased = "quote_based"
    case unknown

    init(from decoder: Decoder) throws {
        let raw = try decoder.singleValueContainer().decode(String.self)
        self = BookingType(rawValue: raw) ?? .unknown
    }
}

/// GET /api/v1/categories
struct Category: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let name: String
    let defaultBookingType: BookingType
}
