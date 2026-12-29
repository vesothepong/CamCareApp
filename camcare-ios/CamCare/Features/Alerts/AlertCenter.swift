import Foundation

/// The bell for the whole signed-in app: CamCare's alerts (accepted, a new price, the job started…), newest first,
/// and how many are unread. Checked when the app opens or comes back, and every minute while it is open.
@MainActor
@Observable
final class AlertCenter {
    private(set) var items: [AlertItem] = []
    private(set) var unread = 0
    private(set) var loaded = false
    private(set) var loadError: String?

    @ObservationIgnored private var polling: Task<Void, Never>?
    @ObservationIgnored private let api: APIClient

    init(api: APIClient? = nil) {
        self.api = api ?? .shared
    }

    /// Starts checking every minute; stops when the app goes to the background.
    func start() {
        polling?.cancel()
        polling = Task { [weak self] in
            while !Task.isCancelled {
                await self?.refresh()
                try? await Task.sleep(for: .seconds(60))
            }
        }
    }

    func stop() {
        polling?.cancel()
        polling = nil
    }

    func refresh() async {
        do throws(APIError) {
            let page: AlertPage = try await api.get("api/v1/notifications", query: [URLQueryItem(name: "pageSize", value: "50")])
            apply(page)
            loadError = nil
        } catch {
            if error.isCancelled { return }
            loadError = error.message
        }
        loaded = true
    }

    /// Opening an alert marks it read here straight away, and on the server.
    func markRead(_ alert: AlertItem) {
        guard let index = items.firstIndex(where: { $0.id == alert.id }), !items[index].read else { return }
        items[index].read = true
        unread = max(0, unread - 1)
        Task {
            let page: AlertPage? = try? await api.post("api/v1/notifications/\(alert.id.uuidString)/read")
            if let page { apply(page) }
        }
    }

    func markAllRead() async {
        for index in items.indices { items[index].read = true }
        unread = 0
        if let page: AlertPage = try? await api.post("api/v1/notifications/read-all") {
            apply(page)
        }
    }

    /// Someone signed out: nothing of theirs stays on screen.
    func reset() {
        stop()
        items = []
        unread = 0
        loaded = false
        loadError = nil
    }

    private func apply(_ page: AlertPage) {
        items = page.items
        unread = page.unread
    }
}
