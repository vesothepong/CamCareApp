import Foundation

/// One alert in the bell: what happened, and the booking or chat it is about.
struct AlertItem: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let kind: String
    let title: String
    let body: String?
    let bookingId: UUID?
    let conversationId: UUID?
    let createdAt: Date
    var read: Bool
}

struct AlertPage: Codable, Sendable {
    let items: [AlertItem]
    let total: Int
    let unread: Int
}

/// Telegram alerts: whether the server has a bot, and whether this person's Telegram is connected.
struct TelegramStatus: Codable, Equatable, Sendable {
    let available: Bool
    let linked: Bool
    let linkedAt: Date?
    let botUsername: String?
}

struct TelegramLink: Codable, Sendable {
    let url: URL
    let expiresAt: Date
}

/// Other providers of the same service, after a request ended without a job.
struct Alternatives: Codable, Sendable {
    var categoryId: UUID? = nil
    let district: String
    let providers: [ProviderSummary]
    /// The job was for today: each of these has a free time today.
    var freeToday: Bool? = nil
}
