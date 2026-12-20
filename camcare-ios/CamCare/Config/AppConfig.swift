import Foundation

/// Where the app finds the CamCare backend.
enum AppConfig {
    /// Where a debug build looks first. The Simulator reaches the backend on your Mac as localhost (from `docker compose up`).
    /// A real iPhone finds the Mac by its Bonjour name on the same Wi-Fi or hotspot, so a changing IP address needs no edit.
    /// Check the name on the Mac with `scutil --get LocalHostName` (System Settings › General › Sharing).
    #if targetEnvironment(simulator)
    static let defaultServer = URL(string: "http://localhost:8080/")!
    #else
    static let defaultServer = URL(string: "http://Ross-MacBook-Pro.local:8080/")!
    #endif

    /// UserDefaults key for the address typed on the Profile screen (debug builds only).
    static let serverKey = "debug.serverAddress"

    /// The server every request goes to. In debug builds a real iPhone uses your Mac's network address instead
    /// (the server button on the welcome screen, or Profile › Developer); a change takes effect on the next request.
    /// The live app will use the HTTPS address chosen at deployment (Phase 12).
    static var apiBaseURL: URL {
        #if DEBUG
        if let saved = UserDefaults.standard.string(forKey: serverKey), let url = serverURL(from: saved) {
            return url
        }
        #endif
        return defaultServer
    }

    /// True in the Simulator, where localhost is your Mac. On a real iPhone localhost is the iPhone itself.
    static var isSimulator: Bool {
        #if targetEnvironment(simulator)
        true
        #else
        false
        #endif
    }

    /// Turns what someone typed ("192.168.1.20:8080", "http://my-mac.local:8080") into a server address, or nil.
    static func serverURL(from typed: String) -> URL? {
        var text = typed.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return nil }
        if !text.contains("://") { text = "http://" + text }
        if !text.hasSuffix("/") { text += "/" }
        guard let url = URL(string: text), let scheme = url.scheme, ["http", "https"].contains(scheme), url.host() != nil else {
            return nil
        }
        return url
    }
}
