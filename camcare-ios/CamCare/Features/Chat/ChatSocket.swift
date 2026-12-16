import Foundation

/// Something that happened in a chat while the app is open.
enum ChatEvent: Sendable {
    case message(ChatMessage)
    case read(ReadReceipt)
    /// The live connection came back after a break: screens reload what they may have missed.
    case reconnected
}

/// A small SignalR client (JSON protocol over a WebSocket) for the backend's /hubs/chat.
/// The hub only pushes: "message" and "read". Sending goes through the REST routes.
///
/// Protocol in short: every frame ends with the record separator 0x1E. The client first sends a handshake
/// {"protocol":"json","version":1} and gets {} back. Then type 1 = invocation (an event), 6 = ping, 7 = close.
/// Both sides ping every 15 seconds; the server drops a client it has not heard from in 30.
final class ChatSocket {
    var onEvent: (ChatEvent) -> Void = { _ in }
    var onConnectionChange: (Bool) -> Void = { _ in }

    private let tokenProvider: () async -> String?
    private var runner: Task<Void, Never>?
    private var hasConnectedBefore = false
    private var current: URLSessionWebSocketTask?

    private static let separator = "\u{1e}"

    init(tokenProvider: @escaping () async -> String?) {
        self.tokenProvider = tokenProvider
    }

    var isRunning: Bool { runner != nil }

    /// Connects and stays connected, retrying with a growing pause (1 s up to 30 s) after a break.
    func start() {
        guard runner == nil else { return }
        runner = Task { [weak self] in
            var pause = 1.0
            while !Task.isCancelled {
                guard let self else { return }
                let began = Date.now
                await self.connectOnce()
                if Task.isCancelled { return }
                // A connection that lasted a while was healthy: start the pauses over.
                if Date.now.timeIntervalSince(began) > 30 { pause = 1 }
                try? await Task.sleep(for: .seconds(pause))
                pause = min(pause * 2, 30)
            }
        }
    }

    func stop() {
        runner?.cancel()
        runner = nil
        current?.cancel(with: .goingAway, reason: nil)
        current = nil
    }

    private func connectOnce() async {
        guard let token = await tokenProvider(),
              var components = URLComponents(url: AppConfig.apiBaseURL.appending(path: "hubs/chat"), resolvingAgainstBaseURL: false)
        else { return }
        components.scheme = components.scheme == "https" ? "wss" : "ws"
        components.queryItems = [URLQueryItem(name: "access_token", value: token)]
        guard let url = components.url else { return }

        let socket = URLSession.shared.webSocketTask(with: url)
        current = socket
        socket.resume()
        let pinger = Task {
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(15))
                try? await socket.send(.string(#"{"type":6}"# + Self.separator))
            }
        }
        defer {
            pinger.cancel()
            socket.cancel(with: .goingAway, reason: nil)
            if current === socket { current = nil }
            onConnectionChange(false)
        }

        do {
            try await socket.send(.string(#"{"protocol":"json","version":1}"# + Self.separator))
            var shookHands = false
            while !Task.isCancelled {
                let text: String
                switch try await socket.receive() {
                case .string(let value): text = value
                case .data(let data): text = String(decoding: data, as: UTF8.self)
                @unknown default: continue
                }

                for record in text.split(separator: Character(Self.separator)) {
                    let data = Data(record.utf8)
                    if !shookHands {
                        // The handshake answer is {} or {"error": "..."}.
                        guard !record.contains("\"error\"") else { return }
                        shookHands = true
                        onConnectionChange(true)
                        if hasConnectedBefore { onEvent(.reconnected) }
                        hasConnectedBefore = true
                        continue
                    }
                    if !handle(data) { return }
                }
            }
        } catch {
            // The connection broke (network change, server restart, app in background). The loop tries again.
        }
    }

    /// Returns false when the server closed the connection.
    private func handle(_ data: Data) -> Bool {
        struct Envelope: Decodable { let type: Int; let target: String? }
        struct Invocation<Argument: Decodable>: Decodable { let arguments: [Argument] }

        guard let envelope = try? JSONDecoder().decode(Envelope.self, from: data) else { return true }
        switch envelope.type {
        case 1:
            switch envelope.target {
            case "message":
                if let message = (try? JSONCoding.decoder.decode(Invocation<ChatMessage>.self, from: data))?.arguments.first {
                    onEvent(.message(message))
                }
            case "read":
                if let receipt = (try? JSONCoding.decoder.decode(Invocation<ReadReceipt>.self, from: data))?.arguments.first {
                    onEvent(.read(receipt))
                }
            default:
                break
            }
            return true
        case 7:
            return false
        default:
            return true // 6 = ping, and anything newer
        }
    }
}
