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

enum ProviderType: String, Codable, Sendable {
    case individual, company, unknown

    init(from decoder: Decoder) throws {
        self = ProviderType(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .unknown
    }
}

/// One provider in the search results (GET /api/v1/providers).
struct ProviderSummary: Codable, Identifiable, Hashable, Sendable {
    let providerId: UUID
    let businessName: String
    let ratingAvg: Decimal
    let ratingCount: Int
    let fromPrice: Decimal?
    let currency: String?
    let serviceCount: Int
    let avgResponseMinutes: Int?

    var id: UUID { providerId }
}

struct ProviderPage: Codable, Sendable {
    let items: [ProviderSummary]
    let total: Int
    let page: Int
    let pageSize: Int
}

/// A provider's public profile (GET /api/v1/providers/{id}).
struct ProviderProfile: Codable, Sendable {
    let providerId: UUID
    let businessName: String
    let type: ProviderType
    let bio: String?
    let ratingAvg: Decimal
    let ratingCount: Int
    let avgResponseMinutes: Int?
    let verifiedSince: Date?
    let districts: [String]
    let services: [ServiceInfo]
}

/// One service a provider offers. `title` is already in the language the app asked for.
struct ServiceInfo: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let providerId: UUID
    let categoryId: UUID
    let title: String
    let description: String?
    let bookingType: BookingType
    let basePrice: Decimal?
    let currency: String
    let durationMinutes: Int?
}

/// How the backend sorts search results.
enum ProviderSort: String, CaseIterable, Identifiable, Sendable {
    case rating, price, response

    var id: String { rawValue }

    var label: String {
        switch self {
        case .rating: "Best rated"
        case .price: "Lowest price"
        case .response: "Fastest reply"
        }
    }
}

/// A free time for a service (GET /api/v1/services/{id}/availability?date=…).
struct Slot: Codable, Hashable, Sendable {
    let start: Date
    let end: Date
}

/// POST /api/v1/bookings answers with the new booking's id and code (CC-1000 and up).
struct BookingCreated: Codable, Sendable {
    let id: UUID
    let code: String
    let status: String
}
