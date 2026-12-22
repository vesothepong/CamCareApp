import Foundation

/// How to reach CamCare, from the server's settings (never a personal phone). GET /api/v1/support.
struct SupportContacts: Decodable, Equatable {
    let available: Bool
    let telegram: String?
    let telegramUrl: URL?
    let email: String?
    let hours: String?
}

/// The privacy policy or the terms, in English or Khmer. GET /api/v1/legal/{kind}?lang=.
struct LegalDocument: Decodable, Equatable {
    enum Kind: String { case privacy, terms }

    struct Section: Decodable, Equatable, Hashable {
        let heading: String
        let body: String
    }

    let kind: String
    let language: String
    let title: String
    let updated: String
    let sections: [Section]
}

/// Whether the account can be deleted now, and what must be done first. GET /api/v1/me/deletion.
struct DeletionCheck: Decodable, Equatable {
    struct Blocker: Decodable, Equatable, Hashable {
        let code: String
        let message: String
        let bookingCodes: [String]
    }

    let canDelete: Bool
    let needsPassword: Bool
    let blockers: [Blocker]
}
