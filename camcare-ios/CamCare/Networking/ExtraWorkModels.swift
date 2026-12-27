import Foundation

/// Another problem the provider found during the job, with its own price (the backend's ExtraWorkView). The customer pays
/// it in the app before the provider starts on it, or keeps only the first job.
struct ExtraWork: Codable, Identifiable, Hashable, Sendable {
    enum Status: String, Codable, Sendable {
        case asked, paid, declined, withdrawn, unknown

        init(from decoder: Decoder) throws {
            self = Status(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .unknown
        }
    }

    let id: UUID
    let bookingId: UUID
    let description: String
    let labor: Decimal
    let parts: Decimal
    let amount: Decimal
    let currency: String
    let status: Status
    /// What the job cost so far, while the customer decides.
    let alreadyPaid: Decimal?
}

/// GET /api/v1/bookings/{id}/extra-work, oldest first.
struct ExtraWorkList: Codable, Sendable {
    let items: [ExtraWork]

    var waiting: ExtraWork? { items.first { $0.status == .asked } }
}
