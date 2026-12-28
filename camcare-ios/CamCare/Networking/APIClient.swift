import Foundation

/// An error the app can show. `code` is the backend's stable code (for example "otp.expired"), `message` is readable text.
struct APIError: Error, LocalizedError, Equatable {
    let status: Int
    let code: String
    let message: String

    var errorDescription: String? { message }

    static let offline = APIError(status: 0, code: "network.offline", message: String(localized: "Can't reach CamCare. Check your internet connection and try again."))
    static let unreadable = APIError(status: 0, code: "network.unreadable", message: String(localized: "CamCare sent an answer the app could not read. Please update the app."))
    static let cancelled = APIError(status: 0, code: "request.cancelled", message: String(localized: "The request was stopped. Try again."))

    /// Says nothing about the sign-in: no connection, too many requests, or CamCare is restarting. It must never sign anyone out.
    var isTemporary: Bool { status == 0 || status == 429 || status >= 500 }

    /// The request was stopped by the app (a screen closed, or a pull-to-refresh replaced it), not by the network.
    /// Screens ignore it instead of showing "Can't reach CamCare".
    var isCancelled: Bool { code == Self.cancelled.code }
}

/// Talks to the CamCare backend. Every screen goes through here, so errors and dates are handled one way.
@MainActor
final class APIClient {
    static let shared = APIClient(baseURL: { AppConfig.apiBaseURL })

    /// Read for every request, so a server address changed in a debug build is used straight away.
    private let baseURL: () -> URL
    private let session: URLSession

    /// Supplies a valid access token (refreshing it first if it is about to expire). Nil means "not signed in".
    /// It throws when the token can't be renewed right now (no connection, or CamCare is busy): the call then fails with
    /// that reason, and nobody is signed out.
    var accessToken: () async throws(APIError) -> String? = { () async throws(APIError) -> String? in nil }

    /// Called when the backend says the session is no longer valid (401 on a signed-in call), with its code:
    /// "auth.account_suspended" and "auth.account_deleted" say why; anything else means the sign-in ran out.
    var onSessionExpired: (String) -> Void = { _ in }

    init(baseURL: @escaping () -> URL, session: URLSession = .shared) {
        self.baseURL = baseURL
        self.session = session
    }

    func get<Response: Decodable>(_ path: String, query: [URLQueryItem] = []) async throws(APIError) -> Response {
        try await send(makeRequest(path, method: "GET", query: query), signedIn: true)
    }

    /// `signedIn: false` for the sign-in routes themselves: no token is sent and a 401 means a wrong code, not an expired session.
    func post<Response: Decodable>(_ path: String, body: some Encodable, signedIn: Bool = true) async throws(APIError) -> Response {
        try await send(json(path, method: "POST", body: body), signedIn: signedIn)
    }

    func patch<Response: Decodable>(_ path: String, body: some Encodable) async throws(APIError) -> Response {
        try await send(json(path, method: "PATCH", body: body), signedIn: true)
    }

    func post<Response: Decodable>(_ path: String) async throws(APIError) -> Response {
        try await send(makeRequest(path, method: "POST"), signedIn: true)
    }

    func delete<Response: Decodable>(_ path: String) async throws(APIError) -> Response {
        try await send(makeRequest(path, method: "DELETE"), signedIn: true)
    }

    /// Sends a form (multipart/form-data) with text fields and one file, for photos. Without a file only the fields go.
    func upload<Response: Decodable>(_ path: String, file: Data?, field: String, filename: String, mimeType: String,
                                     fields: [String: String] = [:]) async throws(APIError) -> Response {
        var request = makeRequest(path, method: "POST")
        let boundary = "CamCare-\(UUID().uuidString)"
        request.setValue("multipart/form-data; boundary=\(boundary)", forHTTPHeaderField: "Content-Type")
        request.timeoutInterval = 60

        var body = Data()
        for (name, value) in fields {
            body.append(Data("--\(boundary)\r\nContent-Disposition: form-data; name=\"\(name)\"\r\n\r\n\(value)\r\n".utf8))
        }
        if let file {
            body.append(Data("--\(boundary)\r\nContent-Disposition: form-data; name=\"\(field)\"; filename=\"\(filename)\"\r\nContent-Type: \(mimeType)\r\n\r\n".utf8))
            body.append(file)
            body.append(Data("\r\n".utf8))
        }
        body.append(Data("--\(boundary)--\r\n".utf8))
        request.httpBody = body
        return try await send(request, signedIn: true)
    }

    private func json(_ path: String, method: String, body: some Encodable) throws(APIError) -> URLRequest {
        var request = makeRequest(path, method: method)
        do {
            request.httpBody = try JSONCoding.encoder.encode(body)
        } catch {
            throw APIError(status: 0, code: "request.encode", message: String(localized: "The app could not prepare this request."))
        }
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        return request
    }

    private func makeRequest(_ path: String, method: String, query: [URLQueryItem] = []) -> URLRequest {
        var components = URLComponents(url: baseURL().appending(path: path), resolvingAgainstBaseURL: false)!
        if !query.isEmpty {
            components.queryItems = query
        }

        var request = URLRequest(url: components.url!)
        request.httpMethod = method
        request.timeoutInterval = 20
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue(AppLanguage.current.code, forHTTPHeaderField: "Accept-Language") // errors come back in this language
        return request
    }

    private func send<Response: Decodable>(_ unsigned: URLRequest, signedIn: Bool) async throws(APIError) -> Response {
        var request = unsigned
        if signedIn, let token = try await accessToken() {
            request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        }

        let data: Data
        let response: URLResponse
        do {
            (data, response) = try await session.data(for: request)
        } catch is CancellationError {
            throw .cancelled
        } catch let error as URLError where error.code == .cancelled {
            throw .cancelled
        } catch {
            throw .offline
        }

        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        guard (200..<300).contains(status) else {
            if status == 401 && signedIn {
                let reason = Self.problem(from: data, status: status)
                onSessionExpired(reason.code)
                if reason.code == "auth.account_suspended" || reason.code == "auth.account_deleted" { throw reason }
                throw APIError(status: 401, code: "auth.expired", message: String(localized: "Your sign-in has expired. Please sign in again."))
            }

            throw Self.problem(from: data, status: status)
        }

        // Routes that answer 204 have no body; callers ask for `Empty`.
        if Response.self == Empty.self {
            return Empty() as! Response
        }

        do {
            return try JSONCoding.decoder.decode(Response.self, from: data)
        } catch {
            #if DEBUG
            print("CamCare: could not decode \(Response.self) from \(request.url?.path() ?? ""): \(error)")
            #endif
            throw .unreadable
        }
    }

    /// The backend answers errors as ProblemDetails: { title, status, detail, code, errors }.
    private static func problem(from data: Data, status: Int) -> APIError {
        struct Problem: Decodable {
            let title: String?
            let detail: String?
            let code: String?
            let errors: [String: [String]]?
        }

        let problem = try? JSONDecoder().decode(Problem.self, from: data)
        let firstFieldError = problem?.errors?.values.first?.first
        let message = problem?.detail ?? firstFieldError ?? problem?.title ?? String(localized: "Something went wrong (\(status)). Please try again.")
        return APIError(status: status, code: problem?.code ?? "http.\(status)", message: message)
    }
}

/// For routes that answer with no body.
struct Empty: Codable {}

/// JSON settings that match the backend: camelCase names, ISO 8601 dates (with or without fractions of a second).
enum JSONCoding {
    static let decoder: JSONDecoder = {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let text = try decoder.singleValueContainer().decode(String.self)
            guard let date = parseDate(text) else {
                throw DecodingError.dataCorrupted(.init(codingPath: decoder.codingPath, debugDescription: "Not an ISO 8601 date: \(text)"))
            }

            return date
        }
        return decoder
    }()

    static let encoder: JSONEncoder = {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        return encoder
    }()

    /// .NET writes up to 7 decimals of a second ("2026-12-16T01:23:45.1234567+00:00"); Foundation reads up to 3.
    nonisolated static func parseDate(_ text: String) -> Date? {
        var value = text
        if let dot = value.firstIndex(of: "."),
           let end = value[dot...].firstIndex(where: { $0 == "Z" || $0 == "+" || $0 == "-" }) {
            let fraction = value[value.index(after: dot)..<end].prefix(3)
            value = String(value[..<dot]) + "." + fraction.padding(toLength: 3, withPad: "0", startingAt: 0) + String(value[end...])
        }

        let withFraction = Date.ISO8601FormatStyle(includingFractionalSeconds: true)
        let withoutFraction = Date.ISO8601FormatStyle()
        return (try? withFraction.parse(value)) ?? (try? withoutFraction.parse(value))
    }
}
