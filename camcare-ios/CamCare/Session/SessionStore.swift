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

    /// Why a signed-in person was just signed out, shown once on the welcome screen.
    enum EndReason: Equatable {
        case suspended
        case deleted
    }

    private(set) var endReason: EndReason?

    /// True when the signed-in account has no phone number yet: the app asks for it before anything else,
    /// because providers need it to reach the customer about a job.
    var needsPhone = false

    private let api: APIClient
    private var tokens: SessionTokens?
    private var refreshing: Task<Result<SessionTokens?, APIError>, Never>?
    private static let keychainKey = "tokens"
    /// The signed-in person, kept so the app still knows who you are when it opens without a connection.
    private static let meKey = "me"

    /// True when the app opened offline and is showing the saved profile; it is reloaded once CamCare is reachable.
    private(set) var profileIsSaved = false

    /// Someone looking around before making an account: they can browse services, providers and reviews.
    /// Booking, bookings, chat and the profile ask them to sign in. Remembered until they sign in.
    private(set) var browsingAsGuest = UserDefaults.standard.bool(forKey: SessionStore.guestKey)
    private static let guestKey = "browsingAsGuest"

    init(api: APIClient? = nil) {
        // `.shared` is resolved here, not as a default value: default values are not on the main actor.
        self.api = api ?? .shared
        self.api.accessToken = { [weak self] () async throws(APIError) -> String? in try await self?.validAccessToken() }
        self.api.onSessionExpired = { [weak self] code in
            self?.endLocally(reason: code == "auth.account_suspended" ? .suspended : code == "auth.account_deleted" ? .deleted : nil)
        }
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

        // A slow or missing connection must not hold the app on the splash: after a few seconds it opens
        // with the profile saved last time, and the check below finishes in the background.
        // The check itself is never cancelled, because a renewal the phone stops waiting for would be lost.
        let check = Task { await self.checkSavedSession() }
        let fallback = Task {
            try? await Task.sleep(for: Self.launchWait)
            if !Task.isCancelled, self.state == .checking { self.openWithSavedProfile() }
        }
        await check.value
        fallback.cancel()
    }

    /// How long the splash waits for CamCare before the app opens with the saved profile.
    private static let launchWait: Duration = .seconds(3)

    private func checkSavedSession() async {
        do throws(APIError) {
            let me: Me = try await api.get("api/v1/me")
            // Signed out in the meantime (a 401 while checking): don't sign back in.
            guard tokens != nil else { return }
            signIn(me)
        } catch where error.isTemporary {
            // No connection right now, or CamCare is busy: keep the session. The screens show their own "can't reach" message,
            // and reloadProfileIfNeeded() catches up when the app comes back to the front.
            if state == .checking { openWithSavedProfile() }
        } catch {
            endLocally()
        }
    }

    /// Opens the app with the profile saved at the last sign-in, until CamCare answers.
    private func openWithSavedProfile() {
        let savedMe = Keychain.load(Self.meKey).flatMap { try? JSONCoding.decoder.decode(Me.self, from: $0) }
        // Signed in before this version saved the profile: show the app with a blank profile until CamCare answers.
        state = .signedIn(savedMe ?? Me(id: Me.unknownId, displayName: "", phone: nil, email: nil, roles: ["customer"], language: AppLanguage.current.code))
        profileIsSaved = true
    }

    /// After an offline start: load the real profile once CamCare answers. Called when the app comes to the front.
    func reloadProfileIfNeeded() async {
        guard profileIsSaved, case .signedIn = state else { return }
        if let me: Me = try? await api.get("api/v1/me") {
            signIn(me)
        }
    }

    /// Opens the app without an account, to look around first.
    func browseAsGuest() {
        browsingAsGuest = true
        UserDefaults.standard.set(true, forKey: Self.guestKey)
    }

    /// A guest wants to sign in or make an account: back to the welcome screen.
    func leaveGuest() {
        browsingAsGuest = false
        UserDefaults.standard.removeObject(forKey: Self.guestKey)
    }

    /// Shows the app for this person and saves their profile for the next offline start.
    private func signIn(_ me: Me) {
        leaveGuest()
        endReason = nil
        state = .signedIn(me)
        profileIsSaved = false
        needsPhone = (me.phone ?? "").isEmpty
        if let data = try? JSONCoding.encoder.encode(me) {
            Keychain.save(data, for: Self.meKey)
        }
    }

    // MARK: Signing in with email and password

    /// Signs in with email and password.
    func signIn(email: String, password: String) async throws(APIError) {
        struct Body: Encodable { let email: String; let password: String }
        let answer: TokenAnswer = try await api.post("api/v1/auth/login", body: Body(email: email, password: password), signedIn: false)
        try await finishSignIn(answer)
    }

    /// Creates a customer account and signs in. The phone number is required so providers can call about a job.
    func register(name: String, email: String, phone: String, password: String) async throws(APIError) {
        struct Body: Encodable { let email: String; let password: String; let displayName: String; let phone: String; let language: String }
        let body = Body(email: email, password: password, displayName: name, phone: phone, language: AppLanguage.current.code)
        let answer: TokenAnswer = try await api.post("api/v1/auth/register", body: body, signedIn: false)
        try await finishSignIn(answer)
    }

    /// Emails a 6-digit code to reset the password (in development it is written to the 'docker compose' log).
    /// The answer is the same whether or not the email has an account.
    func requestPasswordReset(email: String) async throws(APIError) {
        struct Body: Encodable { let email: String }
        let _: CodeSent = try await api.post("api/v1/auth/password/forgot", body: Body(email: email), signedIn: false)
    }

    /// Sets a new password with the emailed code, and signs in.
    func resetPassword(email: String, code: String, newPassword: String) async throws(APIError) {
        struct Body: Encodable { let email: String; let code: String; let newPassword: String }
        let answer: TokenAnswer = try await api.post("api/v1/auth/password/reset",
                                                     body: Body(email: email, code: code, newPassword: newPassword), signedIn: false)
        try await finishSignIn(answer)
    }

    private func finishSignIn(_ answer: TokenAnswer) async throws(APIError) {
        store(answer.tokens)
        let me: Me = try await api.get("api/v1/me")

        // This app is for customers. Admins use the web platform.
        guard me.roles.contains("customer") else {
            await signOut()
            throw APIError(status: 403, code: "app.customers_only", message: String(localized: "This app is for customers. Admins sign in on the CamCare website."))
        }

        signIn(me)
    }

    /// Saves a new name.
    func saveName(_ name: String) async throws(APIError) {
        struct Body: Encodable { let displayName: String }
        let me: Me = try await api.patch("api/v1/me", body: Body(displayName: name))
        signIn(me)
    }

    /// Saves the phone number providers use to reach this customer.
    func savePhone(_ phone: String) async throws(APIError) {
        struct Body: Encodable { let phone: String }
        let me: Me = try await api.patch("api/v1/me", body: Body(phone: phone))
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
        JobPlaceStore.shared.clear()
        RequestDraftStore.shared.clear()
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

    /// Deletes the account for good (the server anonymises it and ends every session), then signs out here.
    /// The password is asked again so a phone left unlocked cannot delete someone's account.
    func deleteAccount(password: String) async throws(APIError) {
        struct Body: Encodable { let password: String; let confirm: Bool }
        let _: Empty = try await api.post("api/v1/me/delete", body: Body(password: password, confirm: true))
        endLocally(reason: .deleted)
        JobPlaceStore.shared.clear()
        RequestDraftStore.shared.clear()
    }

    /// The welcome screen showed why the person was signed out.
    func clearEndReason() {
        endReason = nil
    }

    private func endLocally(reason: EndReason? = nil) {
        if case .signedIn = state { endReason = reason } else if reason == nil { endReason = nil }
        tokens = nil
        needsPhone = false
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
    private func validAccessToken() async throws(APIError) -> String? {
        guard let current = tokens else { return nil }
        if current.accessTokenExpiresAt.timeIntervalSinceNow > 60 {
            return current.accessToken
        }

        if refreshing == nil {
            refreshing = Task { await self.refresh(using: current.refreshToken) }
        }

        let renewed = await refreshing?.value
        refreshing = nil
        switch renewed {
        case .success(let tokens): return tokens?.accessToken
        case .failure(let error): throw error
        case nil: return nil
        }
    }

    /// Nil when the sign-in has ended; a failure when that is not known, so the person stays signed in.
    private func refresh(using refreshToken: String) async -> Result<SessionTokens?, APIError> {
        struct Body: Encodable { let refreshToken: String }
        do throws(APIError) {
            let answer: TokenAnswer = try await api.post("api/v1/auth/refresh", body: Body(refreshToken: refreshToken), signedIn: false)
            store(answer.tokens)
            return .success(answer.tokens)
        } catch where error.isTemporary {
            return .failure(error)
        } catch {
            endLocally()
            return .success(nil)
        }
    }

    private func store(_ new: SessionTokens) {
        tokens = new
        if let data = try? JSONCoding.encoder.encode(new) {
            Keychain.save(data, for: Self.keychainKey)
        }
    }
}

/// POST /auth/password/forgot answers 202 with how long the code lasts.
private struct CodeSent: Decodable {
    let expiresInSeconds: Int
}

/// POST /auth/login, /auth/register, /auth/password/reset and /auth/refresh.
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
