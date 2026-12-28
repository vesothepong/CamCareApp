import SwiftUI

/// Chat for the whole signed-in app: the chat list, the unread count on the Chat tab, and the one live connection.
/// Open chat screens listen here for their own messages.
@Observable
final class ChatCenter {
    private(set) var summaries: [ConversationSummary] = []
    private(set) var loaded = false
    private(set) var loadError: String?
    private(set) var isLive = false
    private(set) var myId: UUID?

    /// The chat on screen right now: its new messages are read straight away, so they are not counted as unread.
    var openConversationId: UUID?

    var unreadTotal: Int { summaries.reduce(0) { $0 + $1.unread } }

    @ObservationIgnored private let socket = ChatSocket(tokenProvider: { try? await APIClient.shared.accessToken() })
    @ObservationIgnored private var listeners: [UUID: (ChatEvent) -> Void] = [:]

    init() {
        socket.onEvent = { [weak self] event in self?.receive(event) }
        socket.onConnectionChange = { [weak self] live in self?.isLive = live }
    }

    // MARK: Lifecycle

    func start(myId: UUID) {
        self.myId = myId
        socket.start()
        Task { await refresh() }
    }

    /// The app went to the background: iOS would cut the connection anyway.
    func pause() {
        socket.stop()
        isLive = false
    }

    /// Back in front: reconnect and catch up.
    func resume() {
        guard myId != nil, !socket.isRunning else { return }
        socket.start()
        Task { await refresh() }
        // Open chats reload when the socket reports `.reconnected`.
    }

    func stop() {
        socket.stop()
        listeners.removeAll()
    }

    // MARK: Chat list

    func refresh() async {
        do throws(APIError) {
            let page: ConversationPage = try await APIClient.shared.get("api/v1/conversations", query: [
                URLQueryItem(name: "page", value: "1"),
                URLQueryItem(name: "pageSize", value: "50"),
            ])
            summaries = page.items
            loadError = nil
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            loadError = error.message
        }
        loaded = true
    }

    /// The person read a chat: clear its badge straight away.
    func markedRead(_ conversationId: UUID) {
        if let index = summaries.firstIndex(where: { $0.id == conversationId }) {
            summaries[index].unread = 0
        }
    }

    // MARK: Live events

    /// Open chat screens register here; keep the returned id to stop listening.
    func listen(_ handler: @escaping (ChatEvent) -> Void) -> UUID {
        let id = UUID()
        listeners[id] = handler
        return id
    }

    func stopListening(_ id: UUID) {
        listeners[id] = nil
    }

    private func receive(_ event: ChatEvent) {
        switch event {
        case .message(let message):
            if let index = summaries.firstIndex(where: { $0.id == message.conversationId }) {
                var summary = summaries.remove(at: index)
                summary.lastMessage = Self.preview(of: message)
                summary.lastMessageAt = message.sentAt
                if message.senderId != myId && openConversationId != message.conversationId {
                    summary.unread += 1
                }
                summaries.insert(summary, at: 0)
            } else {
                Task { await refresh() } // a chat we have not seen yet
            }
        case .reconnected:
            Task { await refresh() }
        case .read:
            break
        }
        listeners.values.forEach { $0(event) }
    }

    static func preview(of message: ChatMessage) -> String {
        switch message.kind {
        case .photo: String(localized: "Photo")
        case .quotation: String(localized: "Price")
        default: ChatNote.text(message.body ?? "")
        }
    }
}
