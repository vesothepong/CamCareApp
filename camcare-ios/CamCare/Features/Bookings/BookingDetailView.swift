import SwiftUI

/// One booking: its status and what happens next, the details, the quotation (for quote-based jobs), and the customer's actions.
struct BookingDetailView: View {
    let onChange: (Booking) -> Void

    @State private var booking: Booking
    @State private var quotation: Quotation?
    @State private var working = false
    @State private var error: String?
    @State private var askCancel = false
    @State private var cancelReason = ""
    @State private var pendingDecision: Decision?
    @State private var paying = false
    @State private var chatting = false
    /// For a finished job: whether it can be rated, and the customer's review once written.
    @State private var reviewState: BookingReviewState?
    @State private var rating = false
    /// Paid bookings: what was paid, whether CamCare holds it, cancelling with a refund, refunds and a reported problem.
    @State private var money: BookingMoney?
    @State private var reporting = false
    @State private var choosingAccount = false
    @State private var reportingProvider = false
    @State private var myReport: MyReport?
    /// After a request ended without a job: other providers of the same service nearby.
    @State private var alternatives: Alternatives?
    /// Counts finished actions, so the phone gives a short success tap each time.
    @State private var successes = 0

    enum Decision: String, Identifiable {
        case accept, requestRevision = "request_revision", reject
        var id: String { rawValue }
    }

    init(booking: Booking, onChange: @escaping (Booking) -> Void) {
        _booking = State(initialValue: booking)
        self.onChange = onChange
    }

    private var isQuote: Bool { booking.bookingType == .quoteBased }

    private var journey: BookingJourney? { BookingJourney(booking) }

    /// The latest quotation version, when it waits for the customer's answer.
    private var pendingQuotation: QuotationVersion? {
        guard booking.status == .quoted, let latest = quotation?.versions.last, latest.status == .pending else { return nil }
        return latest
    }

    /// A finished job the customer has not rated yet.
    private var canRate: Bool { booking.status == .completed && reviewState?.canReview == true }

    private var hasMainAction: Bool {
        booking.status == .paymentPending || booking.status == .awaitingConfirmation || pendingQuotation != nil || canRate
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                header
                if let journey {
                    BookingTimeline(journey: journey, explanation: BookingStatus.explanation(of: booking))
                        .padding(16)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .card()
                } else {
                    statusCard
                }
                if booking.status == .requested, let due = booking.respondBy {
                    answerByCard(due)
                }
                if booking.status == .requested, booking.timeHeld == true {
                    timeHeldCard
                }
                if let asked = booking.visitToAnswer() {
                    VisitTimeCard(booking: booking, asked: asked) { accept in
                        Task { await answerVisit(asked, accept: accept) }
                    }
                }
                if let alternatives {
                    alternativesSection(alternatives)
                }
                if let error {
                    Text(error)
                        .font(Fonts.app(13, .medium, relativeTo: .subheadline))
                        .foregroundStyle(Palette.danger)
                        .padding(12)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Palette.dangerTint, in: .rect(cornerRadius: Metrics.fieldRadius))
                }
                if let review = reviewState?.review {
                    YourReviewCard(review: review)
                }
                if let money, money.heldByCamCare || money.dispute != nil || !money.refunds.isEmpty {
                    BookingMoneyCard(money: money) { choosingAccount = true }
                }
                providerCard
                if let latest = quotation?.versions.last {
                    QuotationCardView(version: latest, isLatest: true)
                    if pendingQuotation != nil {
                        HStack(spacing: 10) {
                            Button("Ask for a new price") { pendingDecision = .requestRevision }.buttonStyle(.secondary)
                            Button("Decline") { pendingDecision = .reject }.buttonStyle(.secondary)
                        }
                    }
                    let older = quotation!.versions.dropLast()
                    if !older.isEmpty {
                        DisclosureGroup("Earlier versions (\(older.count))") {
                            VStack(spacing: 12) {
                                ForEach(older.reversed()) { QuotationCardView(version: $0, isLatest: false) }
                            }
                            .padding(.top, 8)
                        }
                        .font(Fonts.label)
                        .tint(Palette.primaryDark)
                    }
                }
                details
                if booking.status == .completed {
                    NavigationLink {
                        BookAgainView(booking: booking)
                    } label: {
                        Label("Book again", systemImage: "arrow.clockwise")
                    }
                    .buttonStyle(.secondary)
                }
                if money?.canReport == true {
                    Button {
                        reporting = true
                    } label: {
                        Label("Report a problem", systemImage: "exclamationmark.bubble")
                    }
                    .buttonStyle(.secondary)
                }
                providerReport
                if booking.status.customerCanCancel || money?.cancellation?.allowed == true {
                    Button("Cancel booking", role: .destructive) { askCancel = true }
                        .font(Fonts.label)
                        .foregroundStyle(Palette.danger)
                        .frame(maxWidth: .infinity, minHeight: 44)
                }
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .bottomActionBar(isPresented: hasMainAction) { mainAction }
        .sensoryFeedback(.success, trigger: successes)
        .navigationTitle(booking.code)
        .navigationBarTitleDisplayMode(.inline)
        .disabled(working)
        .overlay { if working { ProgressView() } }
        .task { await refresh() }
        .refreshable { await refresh() }
        .alert("Cancel this booking?", isPresented: $askCancel) {
            TextField("Reason (optional)", text: $cancelReason)
            Button("Cancel booking", role: .destructive) { Task { await cancel() } }
            Button("Keep it", role: .cancel) {}
        } message: {
            Text(cancelMessage)
        }
        .sheet(isPresented: $reporting) {
            NavigationStack {
                ReportProblemView(bookingId: booking.id) { reported in
                    money = reported
                    successes += 1
                    Task { await refresh() }
                }
            }
        }
        .sheet(isPresented: $choosingAccount) {
            NavigationStack {
                RefundAccountView(bookingId: booking.id, current: money?.refundAccount) { saved in
                    money = saved
                    successes += 1
                }
            }
        }
        .sheet(isPresented: $reportingProvider) {
            NavigationStack {
                ReportProviderView(bookingId: booking.id, providerName: booking.otherPartyName ?? String(localized: "The provider")) { sent in
                    myReport = sent
                    successes += 1
                }
            }
        }
        .navigationDestination(isPresented: $rating) {
            RateJobView(booking: booking) { review in
                reviewState = BookingReviewState(canReview: false, review: review)
            }
        }
        .navigationDestination(isPresented: $chatting) {
            ChatView(opener: .booking(booking.id, title: booking.otherPartyName ?? String(localized: "Provider")))
        }
        .sheet(isPresented: $paying, onDismiss: { Task { await refresh() } }) {
            NavigationStack {
                KhqrPaymentView(bookingId: booking.id, serviceTitle: booking.serviceTitle) {
                    Task { await refresh() }
                }
            }
        }
        .confirmationDialog(dialogTitle, isPresented: Binding(get: { pendingDecision != nil }, set: { if !$0 { pendingDecision = nil } }),
                            titleVisibility: .visible, presenting: pendingDecision) { decision in
            Button(dialogButton(decision), role: decision == .reject ? .destructive : nil) {
                Task { await decide(decision) }
            }
            Button("Not now", role: .cancel) {}
        }
    }

    // MARK: Sections

    /// Behaviour, not the job: "Report the provider", or that the report is with an admin.
    @ViewBuilder private var providerReport: some View {
        if let myReport, myReport.isOpen {
            Label("You reported this provider. An admin will look at it and let you know.", systemImage: "flag.fill")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
                .frame(maxWidth: .infinity, alignment: .leading)
        } else {
            Button { reportingProvider = true } label: {
                Label("Report the provider", systemImage: "flag")
                    .font(Fonts.label)
                    .frame(maxWidth: .infinity, minHeight: 44)
            }
            .foregroundStyle(Palette.danger)
            .accessibilityHint(Text("For rudeness, a safety worry or asking to pay outside CamCare"))
        }
    }

    private var header: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(booking.serviceTitle ?? String(localized: "Booking")).font(Fonts.title).foregroundStyle(Palette.ink)
            Label(booking.addressDistrict, systemImage: "mappin.and.ellipse")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
        }
    }

    /// For bookings that ended early (declined, cancelled, refunded…): the status and what it means.
    private var statusCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            StatusPill(text: booking.status.label, kind: booking.status.pillKind)
            Text(BookingStatus.explanation(of: booking)).font(Fonts.body).foregroundStyle(Palette.ink)
            if let reason = booking.cancelReason, !reason.isEmpty, booking.status.isPast {
                Text("Reason: \(BookingEndReason.text(reason))").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
    }

    /// While the request waits: when the provider must answer. The clock pauses at night, so it can be the next morning.
    private func answerByCard(_ due: Date) -> some View {
        Label {
            VStack(alignment: .leading, spacing: 2) {
                Text("\(booking.otherPartyName ?? String(localized: "The provider")) answers by \(CambodiaTime.when(due))")
                    .font(Fonts.headline).foregroundStyle(Palette.ink)
                Text("If they don't, the request ends and nothing is charged. Providers' answer time pauses from 9:00 PM to 7:00 AM.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        } icon: {
            Image(systemName: "clock").foregroundStyle(Palette.warning)
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.warningTint, in: .rect(cornerRadius: Metrics.fieldRadius))
    }

    /// Someone else was accepted for this time first. The customer keeps their place, or looks elsewhere.
    private var timeHeldCard: some View {
        Label {
            VStack(alignment: .leading, spacing: 2) {
                Text("Another customer was accepted for this time").font(Fonts.headline).foregroundStyle(Palette.ink)
                Text("They have 15 minutes to pay. If they don't, the provider can still accept you. If they do, we close your request and tell you right away.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        } icon: {
            Image(systemName: "person.2.fill").foregroundStyle(Palette.primaryDark)
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.primaryTint, in: .rect(cornerRadius: Metrics.fieldRadius))
    }

    /// The request ended without a job: others who do the same work, nearby first.
    private func alternativesSection(_ found: Alternatives) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Try another provider").font(Fonts.headline).foregroundStyle(Palette.ink)
            Text(found.providers.isEmpty ? "No other provider does this work yet." : "They do the same work, closest to your address first.")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
            ForEach(found.providers) { provider in
                NavigationLink(value: Route.provider(provider.providerId)) {
                    ProviderCard(provider: provider)
                }
                .buttonStyle(.plain)
            }
        }
    }

    private var providerCard: some View {
        HStack(spacing: 12) {
            Avatar(name: booking.otherPartyName ?? "?", size: 44)
            VStack(alignment: .leading, spacing: 2) {
                Text(booking.otherPartyName ?? String(localized: "Provider")).font(Fonts.headline).foregroundStyle(Palette.ink)
                Text("Your provider").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            Spacer(minLength: 8)
            Button {
                chatting = true
            } label: {
                Label("Message", systemImage: "bubble.left.fill")
                    .font(Fonts.label)
                    .padding(.horizontal, 14)
                    .frame(minHeight: 44)
                    .foregroundStyle(Palette.primaryDark)
                    .background(Palette.primaryTint, in: .capsule)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(Text("Message \(booking.otherPartyName ?? String(localized: "the provider"))"))
        }
        .padding(14)
        .card()
    }

    /// The one thing the customer should do now, fixed at the bottom of the screen.
    @ViewBuilder private var mainAction: some View {
        if booking.status == .paymentPending {
            Button {
                paying = true
            } label: {
                Label("Pay \(booking.total.map { Format.money($0, booking.currency) } ?? "") with KHQR", systemImage: "qrcode")
            }
            .buttonStyle(.primary)
        } else if booking.status == .awaitingConfirmation {
            Button("Confirm the job is done") { Task { await run("confirm") } }
                .buttonStyle(.primary)
        } else if let version = pendingQuotation {
            Button("Accept \(Format.money(version.total, version.currency))") { pendingDecision = .accept }
                .buttonStyle(.primary)
        } else if canRate {
            Button {
                rating = true
            } label: {
                Label("Rate this job", systemImage: "star")
            }
            .buttonStyle(.primary)
        }
    }

    private var details: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Details").font(Fonts.headline).foregroundStyle(Palette.ink)
            DetailRow(icon: "calendar", title: "When",
                      value: booking.scheduledStart.map { String(localized: "\(CambodiaTime.day($0)) at \(CambodiaTime.time($0))") } ?? String(localized: "Not set yet"))
            DetailRow(icon: "mappin.and.ellipse", title: "Address",
                      value: [booking.addressLine, booking.addressDistrict].compactMap { $0 }.joined(separator: ", "))
            if let point = booking.mapPoint { PinPreview(point: point) }
            if let problem = booking.problemDescription, !problem.isEmpty {
                DetailRow(icon: "text.bubble", title: "Your note", value: problem)
            }
            DetailRow(icon: "banknote", title: "Total", value: booking.total.map { Format.money($0, booking.currency) } ?? (isQuote ? String(localized: "After the quotation") : "–"))
            DetailRow(icon: "number", title: "Booking code", value: booking.code)
        }
        .padding(16)
        .card()
    }

    // MARK: Actions

    /// What cancelling means for the money: nothing charged yet, a full refund, or 80% back when it is late.
    private var cancelMessage: String {
        guard let terms = money?.cancellation, terms.allowed else {
            return String(localized: "The provider will be told. Nothing has been charged yet.")
        }

        let refund = Format.money(terms.refund, terms.currency)
        if terms.providerKeeps > 0 {
            return String(localized: "It is less than 3 hours before the job, so you get \(refund) back and the provider keeps \(Format.money(terms.providerKeeps, terms.currency)) for keeping the time free.")
        }

        if let until = terms.freeUntil {
            return String(localized: "You get the full \(refund) back. Free cancellation ends \(CambodiaTime.day(until)) at \(CambodiaTime.time(until)).")
        }

        return String(localized: "You get the full \(refund) back.")
    }

    private var dialogTitle: String {
        switch pendingDecision {
        case .accept: String(localized: "Accept this quotation? You then pay with KHQR.")
        case .requestRevision: String(localized: "Ask the provider for a new price?")
        case .reject: String(localized: "Decline this quotation? The booking ends.")
        case nil: ""
        }
    }

    private func dialogButton(_ decision: Decision) -> String {
        switch decision {
        case .accept: String(localized: "Accept quotation")
        case .requestRevision: String(localized: "Ask for a new price")
        case .reject: String(localized: "Decline quotation")
        }
    }

    private func refresh() async {
        do throws(APIError) {
            let fresh: Booking = try await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)",
                                                                query: [URLQueryItem(name: "lang", value: Format.apiLanguage)])
            update(fresh)
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            self.error = error.message
        }

        if booking.status == .completed {
            reviewState = try? await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)/review")
        }

        if let mine: [MyReport] = try? await APIClient.shared.get("api/v1/reports/mine") {
            myReport = mine.first { $0.bookingId == booking.id && $0.reviewId == nil }
        }

        if booking.endedByProvider {
            alternatives = try? await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)/alternatives")
        } else {
            alternatives = nil
        }

        if BookingMoney.worthLoading(booking.status) {
            if let fresh: BookingMoney = try? await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)/money") {
                money = fresh
            }
        } else {
            money = nil
        }

        guard isQuote else { return }
        do throws(APIError) {
            quotation = try await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)/quotation")
        } catch where error.status == 404 {
            quotation = nil // no quotation yet
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            self.error = error.message
        }
    }

    private func decide(_ decision: Decision) async {
        guard let version = quotation?.versions.last else { return }
        struct Body: Encodable { let decision: String }
        await perform {
            try await APIClient.shared.post("api/v1/bookings/\(booking.id.uuidString)/quotation/\(version.id.uuidString)/decision",
                                            body: Body(decision: decision.rawValue))
        }
    }

    /// Says which time the customer saw, so a time that the provider changed a moment ago is never accepted by mistake.
    private func answerVisit(_ start: Date, accept: Bool) async {
        struct Body: Encodable { let start: Date; let accept: Bool }
        await perform {
            try await APIClient.shared.post("api/v1/bookings/\(booking.id.uuidString)/visit/answer", body: Body(start: start, accept: accept))
        }
        if error != nil { await refresh() } // the time may have changed: show the booking as it is now
    }

    private func cancel() async {
        struct Body: Encodable { let reason: String }
        let reason = cancelReason.trimmingCharacters(in: .whitespaces)
        await perform {
            try await APIClient.shared.post("api/v1/bookings/\(booking.id.uuidString)/cancel",
                                            body: Body(reason: reason.isEmpty ? "Cancelled by the customer in the app." : reason))
        }
    }

    private func run(_ action: String) async {
        await perform { try await APIClient.shared.post("api/v1/bookings/\(booking.id.uuidString)/\(action)") }
    }

    /// Runs one booking action. Swift does not carry the API's typed error through these closures, so it is checked here.
    private func perform(_ call: () async throws -> Booking) async {
        working = true
        defer { working = false }
        do {
            update(try await call())
            error = nil
            successes += 1
            await refresh()
        } catch let failure as APIError {
            error = failure.message
        } catch {
            self.error = String(localized: "Something went wrong. Please try again.")
        }
    }

    private func update(_ fresh: Booking) {
        booking = fresh.keepingLabels(of: booking)
        onChange(booking)
    }
}

/// The provider asks for another visit time: both times, why, and the customer's answer. Until then the first one counts.
private struct VisitTimeCard: View {
    let booking: Booking
    let asked: Date
    let answer: (Bool) -> Void

    private var isBooked: Bool { booking.status == .inspectionScheduled }

    private var title: String {
        let provider = booking.otherPartyName ?? String(localized: "The provider")
        return isBooked ? String(localized: "\(provider) asks to change the visit")
                        : String(localized: "\(provider) asks for another visit time")
    }

    private static func text(_ date: Date) -> String { "\(CambodiaTime.day(date)), \(CambodiaTime.time(date))" }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(title)
                .font(Fonts.headline).foregroundStyle(Palette.ink)
                .fixedSize(horizontal: false, vertical: true)
            if let current = booking.scheduledStart {
                time(isBooked ? "Now" : "You asked for", current, strong: false)
            }
            time("New time", asked, strong: true)
            if let reason = booking.proposedVisitReason, !reason.isEmpty {
                Text("Reason: \(reason)").font(Fonts.body).foregroundStyle(Palette.muted)
            }
            Button("Accept new time") { answer(true) }.buttonStyle(.primary)
            Button(isBooked ? "Keep old time" : "Keep my time") { answer(false) }.buttonStyle(.secondary)
            Text("Nothing changes until you accept.").font(Fonts.caption).foregroundStyle(Palette.muted)
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.warningTint, in: .rect(cornerRadius: Metrics.fieldRadius))
    }

    private func time(_ label: LocalizedStringKey, _ date: Date, strong: Bool) -> some View {
        VStack(alignment: .leading, spacing: 1) {
            Text(label).font(Fonts.caption).foregroundStyle(Palette.muted)
            Text(verbatim: Self.text(date))
                .font(strong ? Fonts.headline : Fonts.body)
                .foregroundStyle(strong ? Palette.primaryDark : Palette.ink)
        }
        .accessibilityElement(children: .combine)
    }
}

/// The customer's own review of this job, after they posted it.
private struct YourReviewCard: View {
    let review: MyReview

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Your review").font(Fonts.headline).foregroundStyle(Palette.ink)
            HStack(spacing: 2) {
                ForEach(1...5, id: \.self) { star in
                    Image(systemName: star <= review.rating ? "star.fill" : "star")
                        .font(.system(size: 16))
                        .foregroundStyle(star <= review.rating ? Palette.star : Palette.border)
                }
            }
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(Text("\(review.rating) out of 5 stars"))
            if let comment = review.comment, !comment.isEmpty {
                Text(comment).font(Fonts.body).foregroundStyle(Palette.ink)
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
    }
}

private struct DetailRow: View {
    let icon: String
    let title: LocalizedStringKey
    let value: String

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: icon).foregroundStyle(Palette.primary).frame(width: 22).accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(Fonts.caption).foregroundStyle(Palette.muted)
                Text(value).font(Fonts.body).foregroundStyle(Palette.ink)
            }
        }
        .accessibilityElement(children: .combine)
    }
}

/// One version of a quotation: its lines, total, validity and the provider's note.
struct QuotationCardView: View {
    let version: QuotationVersion
    let isLatest: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(version.versionNo == 1 ? "Quotation" : "Quotation, version \(version.versionNo)")
                    .font(Fonts.headline).foregroundStyle(Palette.ink)
                Spacer()
                StatusPill(text: statusText, kind: statusKind)
            }
            ForEach(Array(version.lines.enumerated()), id: \.offset) { _, line in
                HStack(alignment: .firstTextBaseline) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(line.description).font(Fonts.body).foregroundStyle(Palette.ink)
                        if line.quantity != 1 {
                            Text(verbatim: "\(line.quantity.formatted()) × \(Format.money(line.unitPrice, version.currency))")
                                .font(Fonts.caption).foregroundStyle(Palette.muted)
                        }
                    }
                    Spacer()
                    Text(Format.money(line.amount, version.currency)).font(Fonts.body).foregroundStyle(Palette.ink)
                }
            }
            Divider()
            HStack {
                Text("Total").font(Fonts.headline)
                Spacer()
                Text(Format.money(version.total, version.currency)).font(Fonts.app(18, .semibold, relativeTo: .headline))
            }
            .foregroundStyle(Palette.ink)
            if let start = version.proposedStart {
                Label("Job: \(CambodiaTime.day(start)) at \(CambodiaTime.time(start))", systemImage: "calendar")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            if let note = version.note, !note.isEmpty {
                Text(verbatim: "“\(note)”").font(Fonts.body).foregroundStyle(Palette.muted)
            }
            if version.status == .pending {
                Text("Valid until \(CambodiaTime.day(version.validUntil))").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
        .padding(16)
        .card()
        .opacity(isLatest ? 1 : 0.8)
    }

    private var statusText: String {
        switch version.status {
        case .pending: String(localized: "Waiting for you")
        case .accepted: String(localized: "Accepted")
        case .revisionRequested: String(localized: "New price asked")
        case .rejected: String(localized: "Declined")
        case .expired: String(localized: "Expired")
        case .superseded: String(localized: "Replaced")
        case .unknown: String(localized: "Updated")
        }
    }

    private var statusKind: StatusPill.Kind {
        switch version.status {
        case .pending: .active
        case .accepted: .done
        case .revisionRequested: .waiting
        default: .ended
        }
    }
}

/// "Book again": the same service from the same provider, with the booking form ready.
struct BookAgainView: View {
    let booking: Booking
    @State private var profile: ProviderProfile?
    @State private var error: String?

    var body: some View {
        Group {
            if let profile {
                if let service = profile.services.first(where: { $0.id == booking.serviceId }) {
                    BookingFormView(service: service, providerName: profile.businessName, districts: profile.bookingDistricts)
                } else {
                    // The provider no longer offers that service: their profile shows what they do now.
                    ProviderProfileView(providerId: profile.providerId)
                }
            } else if let error {
                ErrorStateView(message: error) { Task { await load() } }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .background(Palette.page)
        .task { if profile == nil { await load() } }
    }

    private func load() async {
        do throws(APIError) {
            profile = try await APIClient.shared.get("api/v1/providers/\(booking.providerId.uuidString)",
                                                     query: [URLQueryItem(name: "lang", value: Format.apiLanguage)])
            error = nil
        } catch {
            if !error.isCancelled { self.error = error.message }
        }
    }
}

/// Why a booking ended. Reasons that CamCare wrote are translated; a person's own words stay as written.
enum BookingEndReason {
    static func text(_ reason: String) -> String {
        switch reason {
        case "The provider took another booking for this time.": String(localized: "The provider took another booking for this time.")
        case "The provider did not answer in time.": String(localized: "The provider did not answer in time.")
        case "The payment was not completed in time.": String(localized: "The payment was not completed in time.")
        default: reason
        }
    }
}
