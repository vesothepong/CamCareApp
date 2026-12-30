import Foundation

/// The two ways a service is booked (from the backend's booking_type).
enum BookingType: String, Codable, Sendable {
    case fixedPrice = "fixed_price"
    case quoteBased = "quote_based"
    case unknown

    init(from decoder: Decoder) throws {
        let raw = try decoder.singleValueContainer().decode(String.self)
        self = BookingType(rawValue: raw) ?? .unknown
    }
}

/// GET /api/v1/categories
struct Category: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let name: String
    let defaultBookingType: BookingType
}

enum ProviderType: String, Codable, Sendable {
    case individual, company, unknown

    init(from decoder: Decoder) throws {
        self = ProviderType(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .unknown
    }
}

/// One provider in the search results (GET /api/v1/providers).
struct ProviderSummary: Codable, Identifiable, Hashable, Sendable {
    let providerId: UUID
    let businessName: String
    let ratingAvg: Decimal
    let ratingCount: Int
    let fromPrice: Decimal?
    let currency: String?
    let serviceCount: Int
    let avgResponseMinutes: Int?
    /// The provider's profile photo, a link that works for an hour. Nil without one, or from older servers.
    let photoUrl: URL?
    /// About how far their base is from the job address, in whole kilometres. Nil when either is not known.
    var distanceKm: Int? = nil
    /// False only in a search for anyone, for providers who do not travel to the address.
    var serves: Bool? = nil

    var id: UUID { providerId }
}

struct ProviderPage: Codable, Sendable {
    let items: [ProviderSummary]
    let total: Int
    let page: Int
    let pageSize: Int
}

/// A provider's public profile (GET /api/v1/providers/{id}).
struct ProviderProfile: Codable, Sendable {
    let providerId: UUID
    let businessName: String
    let type: ProviderType
    let bio: String?
    let ratingAvg: Decimal
    let ratingCount: Int
    let avgResponseMinutes: Int?
    let verifiedSince: Date?
    let districts: [String]
    let services: [ServiceInfo]
    /// Jobs finished and confirmed by the customer. Missing from older servers.
    let completedJobs: Int?
    /// The newest few reviews; "See all" loads the rest.
    let recentReviews: [Review]?
    /// Profile photo and photos of past work (links that work for an hour). Missing from older servers.
    let photoUrl: URL?
    let workPhotos: [ProviderPhoto]?
    /// What CamCare checked before approving: "national_id", "certificate_or_reference", ...
    let checkedDocuments: [String]?
    /// How far they travel from their base. Nil while they still work by district.
    var radiusKm: Int? = nil
}

/// A photo of a provider's past work.
struct ProviderPhoto: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let url: URL
    let caption: String?
}

/// What went wrong, for 1 to 3 stars.
enum ReviewReason: String, CaseIterable, Sendable {
    case late, poorWork = "poor_work", rude, mess, price, other

    var title: String {
        switch self {
        case .late: String(localized: "Came late")
        case .poorWork: String(localized: "Poor work")
        case .rude: String(localized: "Not polite")
        case .mess: String(localized: "Left a mess")
        case .price: String(localized: "Price problem")
        case .other: String(localized: "Something else")
        }
    }

    /// The reasons to show under a review. "Something else" is left out: the customer's own words say it.
    static func shown(_ names: [String]?) -> [ReviewReason] {
        (names ?? []).compactMap(ReviewReason.init(rawValue:)).filter { $0 != .other }
    }
}

/// What the customer has filled in on the rating card, and whether it can be posted.
struct RatingDraft: Equatable, Sendable {
    static let lowRating = 3
    static let maxComment = 1000

    var rating = 0
    var reasons: Set<ReviewReason> = []
    var comment = ""

    var text: String { comment.trimmingCharacters(in: .whitespacesAndNewlines) }
    /// 1 to 3 stars: ask what went wrong.
    var asksWhy: Bool { (1...Self.lowRating).contains(rating) }
    var needsWords: Bool { asksWhy && reasons.contains(.other) && text.count < 5 }
    var canPost: Bool { rating > 0 && comment.count <= Self.maxComment && (!asksWhy || !reasons.isEmpty) && !needsWords }
    /// In the order of the list; none for a good rating, also when the stars were changed afterwards.
    var sentReasons: [String] { asksWhy ? ReviewReason.allCases.filter(reasons.contains).map(\.rawValue) : [] }
}

/// A review as everyone sees it: the reviewer's short name ("Srey P."), never their phone.
struct Review: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let authorName: String
    let rating: Int
    let comment: String?
    let serviceTitle: String
    let createdAt: Date
    var reasons: [String]?
}

/// GET /api/v1/providers/{id}/reviews
struct ReviewPage: Codable, Sendable {
    let items: [Review]
    let total: Int
    let page: Int
    let pageSize: Int
}

/// The customer's own review of one booking.
struct MyReview: Codable, Hashable, Sendable {
    let rating: Int
    let comment: String?
    let createdAt: Date
    var reasons: [String]?
}

/// GET /api/v1/bookings/{id}/review: whether the job can still be rated, and the review if there is one.
struct BookingReviewState: Codable, Sendable {
    let canReview: Bool
    let review: MyReview?
}

/// One service a provider offers. `title` is already in the language the app asked for.
struct ServiceInfo: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let providerId: UUID
    let categoryId: UUID
    let title: String
    let description: String?
    let bookingType: BookingType
    let basePrice: Decimal?
    let currency: String
    let durationMinutes: Int?
    /// Paying books it at once, without waiting for the provider. Only on a provider's page.
    var instantBooking: Bool? = nil
}

/// How the backend sorts search results.
enum ProviderSort: String, CaseIterable, Identifiable, Sendable {
    case distance, rating, price, response

    var id: String { rawValue }

    var label: String {
        switch self {
        case .distance: String(localized: "Closest first")
        case .rating: String(localized: "Best rated")
        case .price: String(localized: "Lowest price")
        case .response: String(localized: "Fastest reply")
        }
    }
}

/// A free time for a service (GET /api/v1/services/{id}/availability?date=…).
struct Slot: Codable, Hashable, Sendable {
    let start: Date
    let end: Date
}

/// A time in the provider's hours, free or already taken (GET …/availability?date=…&include=taken).
/// An older server sends only free times, without `available`: those count as free.
struct SlotState: Codable, Hashable, Sendable {
    let start: Date
    let end: Date
    let available: Bool

    var slot: Slot { Slot(start: start, end: end) }

    private enum CodingKeys: String, CodingKey { case start, end, available }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        start = try c.decode(Date.self, forKey: .start)
        end = try c.decode(Date.self, forKey: .end)
        available = try c.decodeIfPresent(Bool.self, forKey: .available) ?? true
    }
}

/// Free and total times on one day (GET …/availability/days). Total 0: closed. Free 0: full.
struct DayAvailability: Codable, Hashable, Sendable {
    let date: String
    let free: Int
    let total: Int
    /// Only for today: the provider works, but no job can still start 2 hours ahead and finish before they close.
    let tooLate: Bool?
}

/// POST /api/v1/bookings answers with the new booking's id and code (CC-1000 and up).
struct BookingCreated: Codable, Sendable {
    let id: UUID
    let code: String
    let status: String
    /// Set when several providers were asked: where the customer compares their prices.
    var requestGroupId: UUID? = nil
}

/// Where a booking is in its life (the backend's booking_status).
enum BookingStatus: String, Codable, Sendable, CaseIterable {
    case requested, accepted, quoted, paid, completed, declined, expired, rejected, cancelled, disputed, refunded
    case inspectionScheduled = "inspection_scheduled"
    case paymentPending = "payment_pending"
    case inProgress = "in_progress"
    case awaitingConfirmation = "awaiting_confirmation"
    case unknown

    init(from decoder: Decoder) throws {
        self = BookingStatus(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .unknown
    }

    /// Finished one way or another: shown under "Past".
    var isPast: Bool {
        switch self {
        case .completed, .declined, .expired, .rejected, .cancelled, .refunded: true
        default: false
        }
    }

    /// Asked for or going on: the customer cannot ask the same provider for the same time again.
    var isOpen: Bool {
        switch self {
        case .requested, .accepted, .inspectionScheduled, .quoted, .paymentPending: true
        default: isPaidJob
        }
    }

    var isPaidJob: Bool {
        switch self {
        case .paid, .inProgress, .awaitingConfirmation: true
        default: false
        }
    }

    /// The job was started, so the provider may have asked for extra work.
    var mayHaveExtraWork: Bool {
        switch self {
        case .inProgress, .awaitingConfirmation, .completed, .disputed, .refunded: true
        default: false
        }
    }

    /// Either side can still cancel (the backend allows it until the booking is paid).
    var customerCanCancel: Bool {
        switch self {
        case .requested, .accepted, .inspectionScheduled, .quoted, .paymentPending: true
        default: false
        }
    }
}

/// A booking as the customer sees it (GET /api/v1/bookings and /bookings/{id}).
struct Booking: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let code: String
    let status: BookingStatus
    let bookingType: BookingType
    let serviceId: UUID
    let providerId: UUID
    let addressLine: String?
    let addressDistrict: String
    let problemDescription: String?
    let scheduledStart: Date?
    let scheduledEnd: Date?
    let total: Decimal?
    let currency: String
    let cancelReason: String?
    let createdAt: Date
    let statusChangedAt: Date
    var serviceTitle: String?
    var otherPartyName: String?
    /// While the request waits for the provider: when it ends without an answer (2 hours counted 07:00 to 21:00, 6 for a price request).
    var respondBy: Date? = nil
    /// The pin the customer set on the map. Missing on bookings made without one.
    var latitude: Double? = nil
    var longitude: Double? = nil
    /// The request waits, but the provider accepted another customer for this time, who is paying now.
    var timeHeld: Bool? = nil
    /// A cancelled booking: true when the provider cancelled it, false when the customer did.
    var cancelledByProvider: Bool? = nil

    /// Where the price stands, for jobs without a fixed one.
    var quotationStatus: QuotationStatus? = nil
    /// The price request this booking belongs to, when several providers were asked.
    var requestGroupId: UUID? = nil
    /// CamCare closed it, because the customer paid another provider they had asked.
    var choseAnother: Bool? = nil

    /// Photos sent with a price request, as links that work for 15 minutes. Only on the booking page.
    var photos: [URL]? = nil

    /// The job is a day late and nobody closed it: the customer is asked if it was done.
    var askDone: Bool? = nil

    /// When the provider said "I'm coming"; and while they have not, from when the customer is told and can leave for free.
    var providerConfirmedAt: Date? = nil
    var unconfirmedFrom: Date? = nil
    /// Half an hour after the time of a paid job that was not started: did the provider come?
    var askCameFrom: Date? = nil

    /// What a paid job that has not started is waiting for.
    enum Arrival: Equatable { case confirmed, unconfirmed, didTheyCome }

    func arrival(at now: Date = .now) -> Arrival? {
        guard status == .paid, askDone != true else { return nil }
        if let askCameFrom, now >= askCameFrom { return .didTheyCome }
        if let unconfirmedFrom, now >= unconfirmedFrom { return .unconfirmed }
        return providerConfirmedAt == nil ? nil : .confirmed
    }

    /// Written as the reason when the customer leaves because the provider did not say that they are coming.
    static let notConfirmedReason = "The provider did not confirm in time."

    var leftUnconfirmed: Bool { status == .cancelled && cancelReason == Self.notConfirmedReason }
    var providerDidNotCome: Bool { status == .cancelled && cancelReason == "The provider did not come." }

    /// Another customer paid for the time first. CamCare closed this request; the provider declined nobody.
    var timeWasTaken: Bool { status == .declined && cancelReason == "The provider took another booking for this time." }

    /// The customer did not pay within 15 minutes, so the time went back to everyone.
    var wasNotPaid: Bool { status == .expired && cancelReason == "The payment was not completed in time." }

    /// The customer paid this one.
    var isChosen: Bool { status.isPaidJob || [.completed, .disputed, .refunded].contains(status) }

    /// It ended because of the provider, not the customer: other providers are offered.
    var endedByProvider: Bool {
        switch status {
        case .declined: true
        case .expired: !wasNotPaid
        case .cancelled, .refunded: cancelledByProvider == true || leftUnconfirmed
        default: false
        }
    }

    var mapPoint: MapPoint? {
        guard let latitude, let longitude else { return nil }
        return MapPoint(latitude: latitude, longitude: longitude)
    }

    /// Whether its time and another time share any minute.
    func overlaps(_ slot: Slot) -> Bool {
        guard let scheduledStart, let scheduledEnd else { return false }
        return scheduledStart < slot.end && slot.start < scheduledEnd
    }

    /// Lifecycle actions answer without the labels; keep the ones we already had.
    func keepingLabels(of old: Booking) -> Booking {
        var copy = self
        copy.serviceTitle = serviceTitle ?? old.serviceTitle
        copy.otherPartyName = otherPartyName ?? old.otherPartyName
        return copy
    }
}

struct BookingPage: Codable, Sendable {
    let items: [Booking]
    let total: Int

    /// Every booking of the customer that is still going on. A price request that went to several providers counts as going
    /// on, with all of its bookings, while one of them is.
    @MainActor
    static func allActive(api: APIClient) async throws(APIError) -> [Booking] {
        var found: [Booking] = []
        while true {
            let page = try await list(active: true, page: found.count / 100 + 1, size: 100, api: api)
            found += page.items
            if page.items.isEmpty || found.count >= page.total { return found }
        }
    }

    /// Bookings that are over, the latest first.
    @MainActor
    static func past(_ page: Int, size: Int, api: APIClient) async throws(APIError) -> BookingPage {
        try await list(active: false, page: page, size: size, api: api)
    }

    @MainActor
    private static func list(active: Bool, page: Int, size: Int, api: APIClient) async throws(APIError) -> BookingPage {
        try await api.get("api/v1/bookings", query: [
            URLQueryItem(name: "active", value: active ? "true" : "false"),
            URLQueryItem(name: "page", value: String(page)),
            URLQueryItem(name: "pageSize", value: String(size)),
            URLQueryItem(name: "lang", value: Format.apiLanguage),
        ])
    }
}

enum QuotationStatus: String, Codable, Sendable {
    case pending, accepted, rejected, expired, superseded
    case revisionRequested = "revision_requested"
    case unknown

    init(from decoder: Decoder) throws {
        self = QuotationStatus(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .unknown
    }
}

enum LineKind: String, Codable, Sendable {
    case labor, material, extra, inspection, unknown

    init(from decoder: Decoder) throws {
        self = LineKind(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .unknown
    }
}

struct QuotationLine: Codable, Hashable, Sendable {
    let kind: LineKind
    let description: String
    let quantity: Decimal
    let unitPrice: Decimal
    let amount: Decimal
}

struct QuotationVersion: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let versionNo: Int
    let status: QuotationStatus
    let total: Decimal
    let currency: String
    let validUntil: Date
    let note: String?
    let proposedStart: Date?
    let proposedEnd: Date?
    let createdAt: Date
    let lines: [QuotationLine]
    /// Set while the price waits for an answer and is for another time: the time the customer knows.
    var previousStart: Date? = nil
    /// With `previousStart`: only the time changed.
    var samePrice: Bool? = nil

    var newTime: NewTime? { NewTime(old: previousStart, new: proposedStart, samePrice: samePrice) }
}

/// GET /api/v1/bookings/{id}/quotation: every version, oldest first.
struct Quotation: Codable, Sendable {
    let id: UUID
    let status: QuotationStatus
    let versions: [QuotationVersion]
}

// MARK: Payments

enum PaymentStatus: String, Codable, Sendable {
    case pending, succeeded, failed, refunded
    case partiallyRefunded = "partially_refunded"
    case unknown

    init(from decoder: Decoder) throws {
        self = PaymentStatus(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .unknown
    }
}

/// A KHQR payment for one booking (POST /bookings/{id}/payments/khqr and GET /payments/{id}).
/// `qr` is the KHQR text to draw as a QR code; the backend only sends it while the payment is pending.
struct KhqrPayment: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let bookingId: UUID
    let bookingCode: String
    let status: PaymentStatus
    let amount: Decimal
    let currency: String
    let qr: String?
    let md5: String?
    let expiresAt: Date?
    let paidAt: Date?
    let bookingStatus: BookingStatus

    /// Seconds the code still works, never below zero.
    func secondsLeft(at now: Date) -> Int {
        guard let expiresAt else { return 0 }
        return max(0, Int(expiresAt.timeIntervalSince(now).rounded(.up)))
    }

    func isExpired(at now: Date) -> Bool { status == .pending && secondsLeft(at: now) == 0 }
}
