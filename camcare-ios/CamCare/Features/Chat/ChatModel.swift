import SwiftUI

/// A message the person sent from this phone that the server has not confirmed yet.
struct OutgoingMessage: Identifiable, Equatable {
    let id = UUID()
    let text: String?
    let photo: Data?
    let preview: UIImage?
    let createdAt = Date.now
    var failure: String?
}

/// One chat screen: loads the conversation and its messages, sends text and photos, and follows live events.
@Observable
final class ChatModel {
    enum Load: Equatable { case loading, failed(String), ready }

    let opener: ChatOpener
    private(set) var load: Load = .loading
    private(set) var conversation: Conversation?
    /// Oldest first, as the screen shows them.
    private(set) var messages: [ChatMessage] = []
    private(set) var outgoing: [OutgoingMessage] = []
    private(set) var hasOlder = false
    private(set) var loadingOlder = false
    /// Bumped when a new message arrives, so the screen scrolls down.
    private(set) var newestChange = 0
    var draft = ""

    static let pageSize = 30

    init(opener: ChatOpener) {
        self.opener = opener
    }

    var canWrite: Bool { conversation?.canWrite ?? false }

    // MARK: Loading

    /// The screen appeared. The first time it loads everything; coming back (from a photo, or the booking)
    /// only fetches what is new, so the chat does not flash a spinner and jump.
    func appear() async {
        if load == .ready, conversation != nil {
            await reloadLatest()
        } else {
            await open()
        }
    }

    func open() async {
        load = .loading
        do throws(APIError) {
            let conversation: Conversation = try await APIClient.shared.post(opener.openPath)
            self.conversation = conversation
            let latest = try await fetch(before: nil)
            messages = []
            merge(latest)
            hasOlder = latest.count == Self.pageSize
            load = .ready
            newestChange += 1
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            load = .failed(error.message)
        }
    }

    /// Fetches the newest messages again: after a reconnect, or for fresh photo links (they last 15 minutes).
    func reloadLatest() async {
        guard conversation != nil, let latest = try? await fetch(before: nil) else { return }
        let hadNewest = messages.last?.id
        merge(latest)
        if messages.last?.id != hadNewest { newestChange += 1 }
    }

    @ObservationIgnored private var lastLinkRefresh = Date.distantPast

    /// A photo did not load, most likely because its link expired. Fetch fresh links, at most once a minute,
    /// so a photo that really is missing cannot start an endless reload.
    func refreshPhotoLinks() async {
        guard Date.now.timeIntervalSince(lastLinkRefresh) > 60 else { return }
        lastLinkRefresh = .now
        await reloadLatest()
    }

    func loadOlder() async {
        guard hasOlder, !loadingOlder, let oldest = messages.first else { return }
        loadingOlder = true
        defer { loadingOlder = false }
        guard let older = try? await fetch(before: oldest.sentAt) else { return }
        merge(older)
        hasOlder = older.count == Self.pageSize
    }

    private func fetch(before: Date?) async throws(APIError) -> [ChatMessage] {
        guard let conversation else { return [] }
        var query = [URLQueryItem(name: "limit", value: String(Self.pageSize))]
        if let before {
            let formatter = ISO8601DateFormatter()
            formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds] // UTC with "Z"
            query.append(URLQueryItem(name: "before", value: formatter.string(from: before)))
        }
        return try await APIClient.shared.get("api/v1/conversations/\(conversation.id.uuidString)/messages", query: query)
    }

    /// Adds messages, replacing ones we already have (a fresh photo link, a price's new state), oldest first.
    private func merge(_ incoming: [ChatMessage]) {
        var byId = Dictionary(messages.map { ($0.id, $0) }, uniquingKeysWith: { _, new in new })
        for message in incoming { byId[message.id] = message }
        messages = byId.values.sorted { $0.sentAt < $1.sentAt }
    }

    // MARK: Live

    func handle(_ event: ChatEvent, myId: UUID?) async {
        guard let conversation else { return }
        switch event {
        case .message(let message) where message.conversationId == conversation.id:
            merge([message])
            newestChange += 1
            // A card or a note means a price, an answer or a payment: the cards already on screen have a new state too.
            if message.kind == .system || message.kind == .quotation { await reloadLatest() }
            if message.senderId != myId { await markRead() }
        case .read(let receipt) where receipt.conversationId == conversation.id:
            let ids = Set(receipt.messageIds)
            for index in messages.indices where ids.contains(messages[index].id) {
                messages[index].readAt = receipt.readAt
            }
        case .reconnected:
            await reloadLatest()
        default:
            break
        }
    }

    /// Tells the server the person has seen the chat (the other side sees "Seen").
    func markRead() async {
        guard let conversation else { return }
        let _: ReadReceipt? = try? await APIClient.shared.post("api/v1/conversations/\(conversation.id.uuidString)/read")
    }

    // MARK: Prices

    /// The price being answered, so its buttons show progress and can't be tapped twice.
    private(set) var answering: UUID?
    private(set) var priceError: String?

    /// Accepts a price (it then waits 15 minutes for the payment) or says no. True when the backend took the answer.
    func answer(_ price: QuotationCardInfo, accept: Bool) async -> Bool {
        guard let booking = price.bookingId, answering == nil else { return false }
        struct Body: Encodable { let decision: String }
        answering = price.versionId
        defer { answering = nil }
        do throws(APIError) {
            let _: Booking = try await APIClient.shared.post(
                "api/v1/bookings/\(booking.uuidString)/quotation/\(price.versionId.uuidString)/decision",
                body: Body(decision: accept ? "accept" : "reject"))
            priceError = nil
            await reloadLatest()
            return true
        } catch {
            if !error.isCancelled { priceError = error.message }
            await reloadLatest() // the price may have been replaced a moment ago
            return false
        }
    }

    // MARK: Extra work

    private(set) var decliningExtra: UUID?
    private(set) var extraError: String?

    /// "Only do the first job".
    func declineExtra(_ extra: ExtraWork) async {
        guard decliningExtra == nil else { return }
        decliningExtra = extra.id
        defer { decliningExtra = nil }
        do throws(APIError) {
            let _: ExtraWork = try await APIClient.shared.post("api/v1/extra-work/\(extra.id.uuidString)/decline")
            extraError = nil
        } catch {
            if !error.isCancelled { extraError = error.message }
        }
        await reloadLatest()
    }

    // MARK: Sending

    func sendDraft() async {
        let text = draft.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return }
        draft = ""
        let message = OutgoingMessage(text: text, photo: nil, preview: nil)
        outgoing.append(message)
        newestChange += 1
        await deliver(message)
    }

    func sendPhoto(_ data: Data) async {
        guard let jpeg = PhotoPrep.jpeg(from: data) else {
            var failed = OutgoingMessage(text: nil, photo: nil, preview: nil)
            failed.failure = String(localized: "This photo could not be read. Try another one.")
            outgoing.append(failed)
            return
        }
        let message = OutgoingMessage(text: nil, photo: jpeg, preview: UIImage(data: jpeg))
        outgoing.append(message)
        newestChange += 1
        await deliver(message)
    }

    func retry(_ message: OutgoingMessage) async {
        guard let index = outgoing.firstIndex(of: message) else { return }
        outgoing[index].failure = nil
        await deliver(outgoing[index])
    }

    func discard(_ message: OutgoingMessage) {
        outgoing.removeAll { $0.id == message.id }
    }

    private func deliver(_ message: OutgoingMessage) async {
        guard let conversation else { return }
        let base = "api/v1/conversations/\(conversation.id.uuidString)"
        struct Body: Encodable { let body: String }
        do throws(APIError) {
            let sent: ChatMessage
            if let photo = message.photo {
                sent = try await APIClient.shared.upload("\(base)/photos", file: photo, field: "photo",
                                                         filename: "photo.jpg", mimeType: "image/jpeg")
            } else if let text = message.text {
                sent = try await APIClient.shared.post("\(base)/messages", body: Body(body: text))
            } else {
                return
            }
            outgoing.removeAll { $0.id == message.id }
            merge([sent])
            newestChange += 1
        } catch {
            if let index = outgoing.firstIndex(where: { $0.id == message.id }) {
                outgoing[index].failure = error.message
            }
        }
    }
}
