import Foundation

/// Why a customer reports a provider. Raw values are the API's.
enum ReportReason: String, Codable, CaseIterable, Sendable {
    case unsafe, rude, noShow = "no_show", late, unfairPrice = "unfair_price", payOutside = "pay_outside", other
    case fakeReview = "fake_review", abusiveReview = "abusive_review", unknown

    init(from decoder: Decoder) throws {
        self = ReportReason(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .unknown
    }

    /// What a customer can report a provider for, safety first.
    static let customer: [ReportReason] = [.unsafe, .rude, .noShow, .late, .unfairPrice, .payOutside, .other]

    var title: String {
        switch self {
        case .unsafe: String(localized: "I felt unsafe")
        case .rude: String(localized: "Rude or abusive to me")
        case .noShow: String(localized: "Did not come")
        case .late: String(localized: "Came very late")
        case .unfairPrice: String(localized: "Charged more than agreed")
        case .payOutside: String(localized: "Asked me to pay outside CamCare")
        case .other, .fakeReview, .abusiveReview, .unknown: String(localized: "Something else")
        }
    }
}

/// A report the person made (GET /api/v1/reports/mine). They see whether it is still open, never the outcome's detail.
struct MyReport: Codable, Identifiable, Sendable {
    let id: UUID
    let bookingId: UUID
    let bookingCode: String
    let reviewId: UUID?
    let reason: ReportReason
    let status: String
    let createdAt: Date
    let closedAt: Date?

    var isOpen: Bool { status == "open" }
}
