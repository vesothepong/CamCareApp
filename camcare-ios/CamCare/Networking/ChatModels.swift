import Foundation

enum MessageKind: String, Codable, Sendable {
    case text, photo, system, quotation, unknown

    init(from decoder: Decoder) throws {
        self = MessageKind(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .unknown
    }
}

/// A quotation as it is now, shown as a card inside the chat.
struct QuotationCardInfo: Codable, Hashable, Sendable {
    let versionId: UUID
    let versionNo: Int
    let total: Decimal
    let currency: String
    let status: QuotationStatus
    let validUntil: Date
    /// The booking it is for: one chat can hold quotations of several bookings.
    var bookingId: UUID? = nil
}

/// One chat message (REST answers and the live "message" event have the same shape).
/// `photoUrl` is a private link that stops working after 15 minutes; reload the messages for a fresh one.
struct ChatMessage: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let conversationId: UUID
    let senderId: UUID
    let kind: MessageKind
    let body: String?
    let photoUrl: URL?
    let quotation: QuotationCardInfo?
    let sentAt: Date
    var readAt: Date?
}

/// The live "read" event: the other person read these messages.
struct ReadReceipt: Codable, Sendable {
    let conversationId: UUID
    let readerId: UUID
    let messageIds: [UUID]
    let readAt: Date
}

/// A chat, as POST /bookings/{id}/conversation and /providers/{id}/conversation return it.
struct Conversation: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let bookingId: UUID?
    let customerId: UUID
    let providerId: UUID
    let canWrite: Bool
    let createdAt: Date
}

/// One line of the chat list.
struct ConversationSummary: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let bookingId: UUID?
    let bookingCode: String?
    let customerId: UUID
    let providerId: UUID
    let otherPartyName: String
    var lastMessage: String?
    var lastMessageAt: Date?
    var unread: Int
    let createdAt: Date
}

struct ConversationPage: Codable, Sendable {
    let items: [ConversationSummary]
    let total: Int
    let page: Int
    let pageSize: Int
}

/// How a chat screen finds its conversation.
enum ChatOpener: Hashable, Sendable {
    /// The chat of a booking (created the first time either side opens it).
    case booking(UUID, title: String)
    /// A question to a provider before booking.
    case provider(UUID, title: String)
    /// A chat picked from the chat list.
    case summary(ConversationSummary)

    var title: String {
        switch self {
        case .booking(_, let title), .provider(_, let title): title
        case .summary(let summary): summary.otherPartyName
        }
    }

    var subtitle: String? {
        if case .summary(let summary) = self, let code = summary.bookingCode { "Booking \(code)" } else { nil }
    }

    /// The route that returns the conversation (the same one each time, so opening twice is safe).
    var openPath: String {
        switch self {
        case .booking(let id, _): "api/v1/bookings/\(id.uuidString)/conversation"
        case .provider(let id, _): "api/v1/providers/\(id.uuidString)/conversation"
        case .summary(let s):
            if let booking = s.bookingId { "api/v1/bookings/\(booking.uuidString)/conversation" }
            else { "api/v1/providers/\(s.providerId.uuidString)/conversation" }
        }
    }
}
