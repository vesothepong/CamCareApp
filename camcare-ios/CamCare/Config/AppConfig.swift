import Foundation

/// Where the app finds the CamCare backend.
enum AppConfig {
    /// The Simulator reaches the backend on your Mac as localhost (from `docker compose up`).
    /// A real iPhone needs your Mac's network address instead (step 9.8 adds a setting for it),
    /// and the live app will use the HTTPS address chosen at deployment (Phase 12).
    static let apiBaseURL = URL(string: "http://localhost:8080/")!
}
