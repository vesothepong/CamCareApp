import Foundation

enum MessageKind: String, Codable, Sendable {
    case text, photo, system, quotation, unknown

    init(from decoder: Decoder) throws {
        self = MessageKind(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .unknown
    }
}

/// A price as it is now, shown as a card inside the chat.
struct QuotationCardInfo: Codable, Hashable, Identifiable, Sendable {
    let versionId: UUID
    let versionNo: Int
    let total: Decimal
    let currency: String
    let status: QuotationStatus
    let validUntil: Date
    /// The booking it is for: one chat can hold prices of several bookings.
    var bookingId: UUID? = nil
    var lines: [QuotationLine]? = nil
    var note: String? = nil
    /// When the provider will do the job for this price.
    var jobStart: Date? = nil
    var jobEnd: Date? = nil
    /// Where the booking stands: an accepted price still has to be paid.
    var bookingStatus: BookingStatus? = nil
    /// Set while the price waits for an answer and is for another time: the time the customer knows.
    var previousStart: Date? = nil
    /// With `previousStart`: only the time changed.
    var samePrice: Bool? = nil

    var id: UUID { versionId }

    /// The provider wants another time than the customer expects.
    var newTime: NewTime? { NewTime(old: previousStart, new: jobStart, samePrice: samePrice) }

    /// What the customer can still do with this price.
    enum Step: Equatable { case answer, pay, paid, replaced, declined, tooLate, ended }

    func step(at now: Date = .now) -> Step {
        switch status {
        case .superseded: return .replaced
        case .rejected: return .declined
        case .expired: return .tooLate
        case .accepted:
            switch bookingStatus {
            case .paymentPending: return .pay
            case .expired: return .tooLate
            case .cancelled, .refunded: return .ended
            default: return .paid
            }
        case .pending:
            if let bookingStatus, bookingStatus != .quoted { return .ended }
            return validUntil > now ? .answer : .tooLate
        case .revisionRequested, .unknown: return .ended
        }
    }
}

/// A price for another time than the customer expects: the old time and the new one.
struct NewTime: Hashable, Sendable {
    let old: Date
    let new: Date
    /// Only the time changed, the total is the same as before.
    let samePrice: Bool

    init?(old: Date?, new: Date?, samePrice: Bool?) {
        guard let old, let new, old != new else { return nil }
        self.old = old
        self.new = new
        self.samePrice = samePrice == true
    }

    /// For the pay button: the time alone when the day stays the same, "30 Dec, 8:30 AM" when the day changes too.
    var short: String {
        CambodiaTime.apiDate(old) == CambodiaTime.apiDate(new) ? CambodiaTime.time(new) : CambodiaTime.when(new)
    }
}

/// A price request as it is now, shown as a card inside the chat.
struct RequestCardInfo: Codable, Hashable, Sendable {
    let bookingId: UUID
    let bookingCode: String
    let status: BookingStatus
    let serviceTitle: String?
    let serviceTitleKm: String?
    let problem: String?
    let district: String
    let start: Date?
    /// Closed by itself, because the customer paid another provider they had asked.
    var choseAnother: Bool? = nil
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
    /// The booking of a price request's card, and of the photos sent with it.
    var bookingId: UUID? = nil
    var request: RequestCardInfo? = nil
    /// Set on the card of extra work the provider asked for during a job.
    var extra: ExtraWork? = nil
}

/// The messages as the chat shows them: a request's photos go on its card. Photos whose card is on an earlier page
/// that is not loaded yet stay where they are.
struct ChatLines: Equatable {
    let shown: [ChatMessage]
    let photos: [UUID: [URL]]

    init(_ messages: [ChatMessage]) {
        let cards = Set(messages.compactMap { $0.request == nil ? nil : $0.bookingId })
        func isOnCard(_ message: ChatMessage) -> Bool {
            guard message.kind == .photo, let booking = message.bookingId else { return false }
            return cards.contains(booking)
        }
        shown = messages.filter { !isOnCard($0) }
        var found: [UUID: [URL]] = [:]
        for message in messages where isOnCard(message) {
            if let booking = message.bookingId, let url = message.photoUrl { found[booking, default: []].append(url) }
        }
        photos = found
    }
}

/// The short notes the backend writes into a chat, in the app's language. People's own words stay as they wrote them.
enum ChatNote {
    static func text(_ body: String) -> String {
        if body == "Asked for a new price." { return String(localized: "Asked for a new price.") }
        if body == "The provider took another booking for this time." { return String(localized: "The provider took another booking for this time.") }
        if body == "Only the first job, no extra work." { return String(localized: "Only the first job, no extra work.") }
        if body == "Took back the extra work." { return String(localized: "The provider took back the extra work.") }
        if let price = inside(body, "Paid ", " for the extra work. The provider can start it.") {
            return String(localized: "Paid \(price) for the extra work. The provider can start it.")
        }
        if body == "The customer chose another provider." { return String(localized: "You chose another provider.") }
        if let price = inside(body, "Accepted the price: ", ".") { return String(localized: "Accepted the price: \(price).") }
        if let price = inside(body, "Said no to the price: ", ".") { return String(localized: "Said no to the price: \(price).") }
        if let price = inside(body, "Paid ", " in CamCare. The provider can now see the address.") {
            return String(localized: "Paid \(price) in CamCare. The provider can now see the address.")
        }
        if let reason = inside(body, "Can't do this job: ", "") { return String(localized: "Can't do this job: \(reason)") }
        if body == "Reported a problem: it can't be repaired." { return String(localized: "The provider reported a problem: it can't be repaired.") }
        if body == "Reported a problem: the customer isn't home or says no." { return String(localized: "The provider reported a problem: you aren't home or say no.") }
        if let price = inside(body, "Can't do this job. The customer gets the full ", " back.") { return String(localized: "The provider can't do this job. You get the full \(price) back.") }
        if let price = inside(body, "Agreed. Refund: ", ".") { return String(localized: "You agreed. Refund: \(price).") }
        if body == "Doesn't agree with the report. CamCare decides." { return String(localized: "You don't agree with the report. CamCare decides.") }
        if body == "Says that nobody came." { return String(localized: "You said that nobody came.") }
        if body == "Says that they came. CamCare decides." { return String(localized: "The provider says they came. CamCare decides.") }
        if let price = inside(body, "Didn't come. The customer gets the full ", " back.") { return String(localized: "The provider didn't come. You get the full \(price) back.") }
        if body == "Nobody said if this job was done, so CamCare checks it." { return String(localized: "Nobody said if this job was done, so CamCare checks it.") }
        return body
    }

    /// The last message in the chat list: the same notes, and what a request or a price card says.
    static func preview(_ body: String) -> String {
        if let problem = inside(body, "Asked for a price: ", "") { return String(localized: "Asked for a price: \(problem)") }
        if let price = amount(body, after: "Price: ") { return String(localized: "Price: \(price)") }
        if let price = amount(body, after: "New price: ") { return String(localized: "New price: \(price)") }
        return text(body)
    }

    /// Only a card's text is one amount and nothing else ("$10.00"); a person's own words stay as they are.
    private static func amount(_ body: String, after start: String) -> String? {
        guard let rest = inside(body, start, ""), !rest.contains(" ") || rest.hasSuffix(" KHR"), rest.contains(where: \.isNumber) else { return nil }
        return rest
    }

    private static func inside(_ body: String, _ start: String, _ end: String) -> String? {
        guard body.hasPrefix(start), body.hasSuffix(end), body.count > start.count + end.count else { return nil }
        return String(body.dropFirst(start.count).dropLast(end.count))
    }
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
