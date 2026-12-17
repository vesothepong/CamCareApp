import Foundation

/// The signed-in person, as GET /api/v1/me returns them.
struct Me: Codable, Equatable, Sendable {
    let id: UUID
    let displayName: String
    let phone: String?
    let email: String?
    let roles: [String]
    let language: String

    /// Stands in for the id until the real profile loads (an offline start without a saved profile).
    static let unknownId = UUID(uuid: (0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0))
}

/// The tokens from a sign-in. The access token lasts 15 minutes; the refresh token 30 days and changes on every use.
struct SessionTokens: Codable, Equatable, Sendable {
    let accessToken: String
    let accessTokenExpiresAt: Date
    let refreshToken: String
    let refreshTokenExpiresAt: Date
}

/// Who is signed in, and the tokens that prove it. One instance for the whole app.
@MainActor
@Observable
final class SessionStore {
    enum State: Equatable {
        case checking
        case signedOut
        case signedIn(Me)
    }

    private(set) var state: State = .checking

    /// True right after a new account was created, so the app asks for the customer's name once.
    var needsName = false

    private let api: APIClient
    private var tokens: SessionTokens?
    private var refreshing: Task<SessionTokens?, Never>?
    private static let keychainKey = "tokens"
    /// The signed-in person, kept so the app still knows who you are when it opens without a connection.
    private static let meKey = "me"

    /// True when the app opened offline and is showing the saved profile; it is reloaded once CamCare is reachable.
    private(set) var profileIsSaved = false

    init(api: APIClient? = nil) {
        // `.shared` is resolved here, not as a default value: default values are not on the main actor.
        self.api = api ?? .shared
        self.api.accessToken = { [weak self] in await self?.validAccessToken() }
        self.api.onSessionExpired = { [weak self] in self?.endLocally() }
    }

    #if DEBUG
    /// A store that is already signed in, for Xcode previews. It has its own API client, so it never touches the real session.
    static func preview(_ me: Me? = nil) -> SessionStore {
        let store = SessionStore(api: APIClient(baseURL: { AppConfig.defaultServer }))
        store.state = .signedIn(me ?? PreviewData.me)
        return store
    }
    #endif

    // MARK: Starting up

    /// On launch: use the saved session if there is one and it still works.
    func restore() async {
        guard let data = Keychain.load(Self.keychainKey),
              let saved = try? JSONCoding.decoder.decode(SessionTokens.self, from: data),
              saved.refreshTokenExpiresAt > .now else {
            endLocally()
            return
        }

        tokens = saved
        do throws(APIError) {
            let me: Me = try await api.get("api/v1/me")
            signIn(me)
        } catch where error.code == APIError.offline.code || error.isCancelled {
            // No connection right now: keep the session with the profile saved last time.
            // The screens show their own "can't reach" message, and reloadProfileIfNeeded() catches up later.
            let savedMe = Keychain.load(Self.meKey).flatMap { try? JSONCoding.decoder.decode(Me.self, from: $0) }
            // Signed in before this version saved the profile: show the app with a blank profile until CamCare answers.
            state = .signedIn(savedMe ?? Me(id: Me.unknownId, displayName: "", phone: nil, email: nil, roles: ["customer"], language: AppLanguage.current.code))
            profileIsSaved = true
        } catch {
            endLocally()
        }
    }

    /// After an offline start: load the real profile once CamCare answers. Called when the app comes to the front.
    func reloadProfileIfNeeded() async {
        guard profileIsSaved, case .signedIn = state else { return }
        if let me: Me = try? await api.get("api/v1/me") {
            signIn(me)
        }
    }

    /// Shows the app for this person and saves their profile for the next offline start.
    private func signIn(_ me: Me) {
        state = .signedIn(me)
        profileIsSaved = false
        if let data = try? JSONCoding.encoder.encode(me) {
            Keychain.save(data, for: Self.meKey)
        }
    }

    // MARK: Signing in with a phone number

    /// Sends a 6-digit code by SMS (in development, it is printed in the 'docker compose' window).
    func requestCode(phone: String) async throws(APIError) {
        struct Body: Encodable { let phone: String }
        let _: CodeSent = try await api.post("api/v1/auth/otp/request", body: Body(phone: phone), signedIn: false)
    }

    /// Checks the code. Returns true if this phone number has just become a new CamCare account.
    @discardableResult
    func verify(phone: String, code: String) async throws(APIError) -> Bool {
        struct Body: Encodable { let phone: String; let code: String }
        let answer: TokenAnswer = try await api.post("api/v1/auth/otp/verify", body: Body(phone: phone, code: code), signedIn: false)
        store(answer.tokens)
        let me: Me = try await api.get("api/v1/me")

        // This app is for customers. Providers and admins use the web platform.
        guard me.roles.contains("customer") else {
            await signOut()
            throw APIError(status: 403, code: "app.customers_only", message: String(localized: "This app is for customers. Providers and admins sign in on the CamCare website."))
        }

        needsName = answer.isNewUser ?? false
        signIn(me)
        return needsName
    }

    /// Saves the name a new customer chose.
    func saveName(_ name: String) async throws(APIError) {
        struct Body: Encodable { let displayName: String }
        let me: Me = try await api.patch("api/v1/me", body: Body(displayName: name))
        needsName = false
        signIn(me)
    }

    /// Tells the backend which language this phone uses, so texts and notifications from CamCare match it.
    /// Called when the app opens; it only sends something when the language changed.
    func syncLanguage() async {
        guard case .signedIn(let me) = state, !me.displayName.isEmpty else { return }
        let language = AppLanguage.current.code
        guard me.language != language else { return }
        struct Body: Encodable { let language: String }
        if let updated: Me = try? await api.patch("api/v1/me", body: Body(language: language)) {
            signIn(updated)
        }
    }

    // MARK: Signing out

    /// Ends this session on the server too, so the saved refresh token can never be used again.
    func signOut() async {
        if let refresh = tokens?.refreshToken {
            struct Body: Encodable { let refreshToken: String }
            do throws(APIError) {
                let _: Empty = try await api.post("api/v1/auth/logout", body: Body(refreshToken: refresh), signedIn: false)
            } catch {
                // Signing out on this phone goes ahead even if the server could not be reached.
            }
        }

        endLocally()
    }

    private func endLocally() {
        tokens = nil
        needsName = false
        refreshing?.cancel()
        refreshing = nil
        Keychain.delete(Self.keychainKey)
        Keychain.delete(Self.meKey)
        profileIsSaved = false
        state = .signedOut
    }

    // MARK: Tokens

    /// An access token that is good for at least another minute, refreshing it if needed.
    /// Only one refresh runs at a time: the backend treats a refresh token used twice as stolen and ends every session.
    private func validAccessToken() async -> String? {
        guard let current = tokens else { return nil }
        if current.accessTokenExpiresAt.timeIntervalSinceNow > 60 {
            return current.accessToken
        }

        if refreshing == nil {
            refreshing = Task { await self.refresh(using: current.refreshToken) }
        }

        let renewed = await refreshing?.value
        refreshing = nil
        return renewed?.accessToken
    }

    private func refresh(using refreshToken: String) async -> SessionTokens? {
        struct Body: Encodable { let refreshToken: String }
        do throws(APIError) {
            let answer: TokenAnswer = try await api.post("api/v1/auth/refresh", body: Body(refreshToken: refreshToken), signedIn: false)
            store(answer.tokens)
            return answer.tokens
        } catch where error.code == APIError.offline.code || error.isCancelled {
            return nil
        } catch {
            endLocally()
            return nil
        }
    }

    private func store(_ new: SessionTokens) {
        tokens = new
        if let data = try? JSONCoding.encoder.encode(new) {
            Keychain.save(data, for: Self.keychainKey)
        }
    }
}

/// POST /auth/otp/request answers 202 with how long the code lasts.
private struct CodeSent: Decodable {
    let expiresInSeconds: Int
}

/// POST /auth/otp/verify and /auth/refresh.
private struct TokenAnswer: Decodable {
    let accessToken: String
    let expiresInSeconds: Int
    let refreshToken: String
    let refreshTokenExpiresAt: Date
    let isNewUser: Bool?

    var tokens: SessionTokens {
        SessionTokens(
            accessToken: accessToken,
            accessTokenExpiresAt: .now.addingTimeInterval(TimeInterval(expiresInSeconds)),
            refreshToken: refreshToken,
            refreshTokenExpiresAt: refreshTokenExpiresAt)
    }
}
