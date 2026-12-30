import SwiftUI

/// One booking: its status and what happens next, the details, the price (for jobs without a fixed one), and the customer's actions.
struct BookingDetailView: View {
    let onChange: (Booking) -> Void

    @State private var booking: Booking
    @State private var quotation: Quotation?
    @State private var working = false
    @State private var error: String?
    @State private var askCancel = false
    /// "Yes, it's done" about a job nobody closed: asked once more, because it pays the provider.
    @State private var confirmingLate = false
    @State private var cancelReason = ""
    @State private var refusing = false
    @State private var paying = false
    /// Other problems the provider found during the job.
    @State private var extraWork: ExtraWorkList?
    @State private var payingExtra: ExtraWork?
    /// For a finished job: whether it can be rated, and the customer's review once written.
    @State private var reviewState: BookingReviewState?
    @State private var rating = false
    /// Paid bookings: what was paid, whether CamCare holds it, cancelling with a refund, refunds and a reported problem.
    @State private var money: BookingMoney?
    @State private var reporting = false
    /// Writing the customer's side of a problem the provider reported.
    @State private var disagreeing = false
    @State private var choosingAccount = false
    @State private var reportingProvider = false
    @State private var myReport: MyReport?
    /// After a request ended without a job: other providers of the same service nearby.
    @State private var alternatives: Alternatives?
    /// For a paid job: what it waits for changes with the time, so the page looks at the clock again now and then.
    @State private var now = Date.now
    /// Counts finished actions, so the phone gives a short success tap each time.
    @State private var successes = 0

    @Environment(\.scenePhase) private var scenePhase

    private enum Decision: String { case accept, reject }

    /// Not when the customer came from the comparison itself: going back shows it.
    private let showsComparison: Bool

    init(booking: Booking, showsComparison: Bool = true, onChange: @escaping (Booking) -> Void) {
        _booking = State(initialValue: booking)
        self.showsComparison = showsComparison
        self.onChange = onChange
    }

    private var providerName: String { booking.otherPartyName ?? String(localized: "The provider") }

    private var isQuote: Bool { booking.bookingType == .quoteBased }

    private var journey: BookingJourney? { BookingJourney(booking) }

    /// The latest price, when it waits for the customer's answer.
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
                if booking.askDone == true { lateJobCard }
                if let arrival = booking.arrival(at: now) {
                    ArrivalCard(arrival: arrival, booking: booking, busy: working,
                                onCame: { Task { await run("came") } }, onNobody: { Task { await reportNobody() } }, onLeave: { Task { await cancel(because: Booking.notConfirmedReason) } })
                }
                if let money, let report = money.dispute, let kind = report.kind, kind == .nobodyCame {
                    NobodyCameCard(report: report, money: money, provider: providerName)
                } else if let money, let report = money.dispute, let kind = report.kind {
                    ProviderReportCard(report: report, kind: kind, money: money, busy: working,
                                       onAgree: { Task { await agree() } }, onDisagree: { disagreeing = true })
                }
                if money?.askOutsidePayment == true {
                    OutsidePaymentCard(bookingId: booking.id) { answered in
                        money = answered
                        successes += 1
                    }
                }
                if showsComparison, let groupId = booking.requestGroupId {
                    comparisonLink(groupId)
                }
                if booking.status == .requested, let due = booking.respondBy {
                    answerByCard(due)
                }
                if booking.status == .requested, booking.timeHeld == true {
                    timeHeldCard
                }
                if booking.timeWasTaken || booking.wasNotPaid {
                    NavigationLink(value: Route.bookAgain(booking)) {
                        Label("Choose another time", systemImage: "calendar")
                    }
                    .buttonStyle(.primary)
                }
                if let alternatives {
                    alternativesSection(alternatives)
                }
                if let extraWork {
                    ForEach(extraWork.items.filter { $0.status != .withdrawn }) { extra in
                        ExtraWorkCard(extra: extra, busy: working, answerable: booking.status == .inProgress,
                                      onPay: { payingExtra = extra },
                                      onDecline: { Task { await declineExtra(extra) } })
                    }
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
                if let money, money.hasNews {
                    BookingMoneyCard(money: money) { choosingAccount = true }
                }
                if let money, let receipts = money.receiptUrls, !receipts.isEmpty {
                    PartsReceiptCard(photos: receipts, parts: Format.money(money.partsTotal ?? 0, money.currency))
                }
                providerCard
                if let latest = quotation?.versions.last {
                    QuotationCardView(version: latest, isLatest: true)
                    if pendingQuotation != nil {
                        Text("Too high, or something to change? Write to the provider. They can send a new price.")
                            .font(Fonts.caption).foregroundStyle(Palette.muted)
                        Button("No, thank you") { refusing = true }.buttonStyle(.secondary)
                    }
                    let older = quotation!.versions.dropLast()
                    if !older.isEmpty {
                        DisclosureGroup("Earlier prices (\(older.count))") {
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
                    NavigationLink(value: Route.bookAgain(booking)) {
                        Label("Book again", systemImage: "arrow.clockwise")
                    }
                    .buttonStyle(.secondary)
                }
                // Before the job starts, the question above (or cancelling) is the way.
                if money?.canReport == true, booking.status != .paid {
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
        .task(id: scenePhase) {
            guard scenePhase == .active else { return }
            await refresh()
            // The provider accepts, sends a price or starts while the customer looks at this page: show it without a pull.
            while !Task.isCancelled {
                try? await Task.sleep(for: Self.checkEvery)
                if !Task.isCancelled, !isBusy { await checkForNews() }
            }
        }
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
        .sheet(isPresented: $disagreeing) {
            NavigationStack {
                DisagreeView(bookingId: booking.id, paid: Format.money(money?.paidAmount ?? 0, booking.currency)) { answered in
                    money = answered
                    successes += 1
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
        .sheet(isPresented: $paying, onDismiss: { Task { await refresh() } }) {
            NavigationStack {
                KhqrPaymentView(bookingId: booking.id, serviceTitle: booking.serviceTitle) {
                    Task { await refresh() }
                }
            }
        }
        .sheet(item: $payingExtra, onDismiss: { Task { await refresh() } }) { extra in
            NavigationStack {
                KhqrPaymentView(extra: extra) { Task { await refresh() } }
            }
        }
        .confirmationDialog("Say no to this price? Your request ends.", isPresented: $refusing, titleVisibility: .visible) {
            Button("No, thank you", role: .destructive) { Task { _ = await decide(.reject) } }
            Button("Keep it", role: .cancel) {}
        }
    }

    // MARK: Sections

    /// A day late, and nobody started the job or marked it done. The customer knows best; without an answer CamCare looks at it.
    private var lateJobCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Was this job done?").font(Fonts.headline).foregroundStyle(Palette.ink)
            Text(booking.scheduledStart.map { String(localized: "It was planned for \(CambodiaTime.when($0)). Your money is safe with CamCare until you answer.") }
                 ?? String(localized: "Your money is safe with CamCare until you answer."))
                .font(Fonts.body).foregroundStyle(Palette.muted)
            Button("Yes, it's done") { confirmingLate = true }
                .buttonStyle(.primary)
                .confirmationDialog("Was everything done? The provider gets paid.", isPresented: $confirmingLate, titleVisibility: .visible) {
                    Button("Yes, it's done") { Task { await run("confirm") } }
                    Button("Not yet", role: .cancel) {}
                }
            Button("No, there is a problem") { reporting = true }.buttonStyle(.secondary)
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.warningTint, in: .rect(cornerRadius: Metrics.cardRadius))
    }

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
            StatusPill(text: booking.statusLabel, kind: booking.status.pillKind)
            Text(BookingStatus.explanation(of: booking)).font(Fonts.body).foregroundStyle(Palette.ink)
            if let reason = booking.cancelReason, !reason.isEmpty, booking.status.isPast, !booking.timeWasTaken, !booking.wasNotPaid, booking.choseAnother != true,
               !booking.providerDidNotCome, !booking.leftUnconfirmed {
                Text("Reason: \(BookingEndReason.text(reason))").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
    }

    /// The same request went to other providers too.
    private func comparisonLink(_ groupId: UUID) -> some View {
        NavigationLink(value: Route.prices(groupId: groupId)) {
            HStack(spacing: 12) {
                Image(systemName: "person.2.fill").foregroundStyle(Palette.primaryDark).accessibilityHidden(true)
                Text(booking.isChosen || booking.status.isPast ? "See the others you asked" : "Compare with the others you asked")
                    .font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.primaryDark)
                Spacer(minLength: 8)
                Image(systemName: "chevron.right").font(.system(size: 13, weight: .semibold)).foregroundStyle(Palette.muted).accessibilityHidden(true)
            }
            .padding(14)
            .background(Palette.primaryTint, in: .rect(cornerRadius: Metrics.fieldRadius))
        }
        .buttonStyle(.plain)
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
            let today = found.freeToday == true
            Text(today ? "Free today" : isQuote ? "Ask another provider" : "Try another provider").font(Fonts.headline).foregroundStyle(Palette.ink)
            Text(found.providers.isEmpty ? "No other provider does this work yet."
                 : today ? "They do the same work and still have time today, closest to your address first."
                 : "They do the same work, closest to your address first.")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
            if isQuote, !found.providers.isEmpty {
                Label("Your photos and description are kept, so you don't write them again.", systemImage: "checkmark.circle")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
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
            NavigationLink(value: Route.chat(.booking(booking.id, title: booking.otherPartyName ?? String(localized: "Provider")))) {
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
            Button {
                Task { if await decide(.accept) { paying = true } }
            } label: {
                if let newTime = version.newTime {
                    Text("Accept \(newTime.short) and pay \(Format.money(version.total, version.currency))")
                } else {
                    Text("Accept and pay \(Format.money(version.total, version.currency))")
                }
            }
            .buttonStyle(.primary)
            PayInAppNote()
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
            if isQuote, [.requested, .quoted, .paymentPending].contains(booking.status) {
                Text("The provider sees only the area now, and the exact address after you pay.").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            if let problem = booking.problemDescription, !problem.isEmpty {
                DetailRow(icon: "text.bubble", title: "Your note", value: problem)
            }
            if let photos = booking.photos, !photos.isEmpty {
                HStack(spacing: 8) {
                    ForEach(photos, id: \.self) { url in
                        AsyncImage(url: url) { $0.resizable().scaledToFill() } placeholder: { ProgressView() }
                            .frame(width: 84, height: 84)
                            .background(Palette.neutralTint)
                            .clipShape(.rect(cornerRadius: 12))
                            .accessibilityLabel("Photo of the problem")
                    }
                }
                .padding(.leading, 34)
            }
            DetailRow(icon: "banknote", title: "Total", value: booking.total.map { Format.money($0, booking.currency) } ?? (isQuote ? String(localized: "When you have a price") : "–"))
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

    private static let checkEvery: Duration = .seconds(20)

    /// Something is being sent, or a sheet is open: news waits until it is closed.
    private var isBusy: Bool {
        working || paying || payingExtra != nil || reporting || disagreeing || choosingAccount || reportingProvider || askCancel || refusing || confirmingLate
    }

    /// Looks quietly for a change: without a connection the page just stays as it is.
    private func checkForNews() async {
        guard let fresh: Booking = try? await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)",
                                                                   query: [URLQueryItem(name: "lang", value: Format.apiLanguage)]),
              !isBusy, !Task.isCancelled else { return }
        now = .now
        if fresh.status != booking.status || fresh.quotationStatus != booking.quotationStatus || fresh.askDone != booking.askDone {
            await refresh()
            return
        }

        update(fresh)
        switch booking.status {
        case .quoted: // a new price or another time replaces the one on the page
            if let latest: Quotation = try? await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)/quotation") { quotation = latest }
        case .inProgress: // the provider may ask for extra work
            if let latest: ExtraWorkList = try? await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)/extra-work") { extraWork = latest }
        case .paid, .disputed: // cancelling costs more or less as the job comes closer
            if let latest: BookingMoney = try? await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)/money") { money = latest }
        default: break
        }
    }

    private func refresh() async {
        now = .now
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

        if BookingMoney.worthLoading(booking.status) {
            if let fresh: BookingMoney = try? await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)/money") {
                money = fresh
            }
        } else {
            money = nil
        }

        // Nobody came: they still need someone, so others are shown before the provider has answered.
        let nobodyCame = booking.status == .disputed && money?.dispute?.kind == .nobodyCame
        if booking.endedByProvider || nobodyCame {
            alternatives = try? await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)/alternatives")
        } else {
            alternatives = nil
        }
        if booking.endedByProvider || booking.wasNotPaid || nobodyCame {
            Task { await RequestDraftStore.shared.keep(booking, categoryId: alternatives?.categoryId) }
        }

        if booking.status.mayHaveExtraWork {
            if let fresh: ExtraWorkList = try? await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)/extra-work") {
                extraWork = fresh
            }
        }

        guard isQuote else { return }
        do throws(APIError) {
            quotation = try await APIClient.shared.get("api/v1/bookings/\(booking.id.uuidString)/quotation")
        } catch where error.status == 404 {
            quotation = nil // no price yet
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            self.error = error.message
        }
    }

    /// True when the backend took the answer.
    private func decide(_ decision: Decision) async -> Bool {
        guard let version = quotation?.versions.last else { return false }
        struct Body: Encodable { let decision: String }
        return await perform {
            try await APIClient.shared.post("api/v1/bookings/\(booking.id.uuidString)/quotation/\(version.id.uuidString)/decision",
                                            body: Body(decision: decision.rawValue))
        }
    }

    /// "Only do the first job".
    private func declineExtra(_ extra: ExtraWork) async {
        working = true
        defer { working = false }
        do throws(APIError) {
            let _: ExtraWork = try await APIClient.shared.post("api/v1/extra-work/\(extra.id.uuidString)/decline")
            error = nil
        } catch {
            if !error.isCancelled { self.error = error.message }
        }
        await refresh()
    }

    /// "Yes": the provider's report is right, so it is settled at once.
    private func agree() async {
        working = true
        defer { working = false }
        do throws(APIError) {
            let settled: BookingMoney = try await APIClient.shared.upload("api/v1/bookings/\(booking.id.uuidString)/problem/answer", file: nil, field: "photo",
                                                                          filename: "", mimeType: "", fields: ["agrees": "true"])
            money = settled
            error = nil
            successes += 1
        } catch {
            if !error.isCancelled { self.error = error.message }
        }
        await refresh()
    }

    /// "Nobody came": the provider is asked, and the money waits.
    private func reportNobody() async {
        working = true
        defer { working = false }
        do throws(APIError) {
            let reported: BookingMoney = try await APIClient.shared.post("api/v1/bookings/\(booking.id.uuidString)/nobody-came")
            money = reported
            error = nil
            successes += 1
        } catch {
            if !error.isCancelled { self.error = error.message }
        }
        await refresh()
    }

    /// - Parameter fixed: a reason the app writes itself, instead of what the customer typed.
    private func cancel(because fixed: String? = nil) async {
        struct Body: Encodable { let reason: String }
        let reason = fixed ?? cancelReason.trimmingCharacters(in: .whitespaces)
        await perform {
            try await APIClient.shared.post("api/v1/bookings/\(booking.id.uuidString)/cancel",
                                            body: Body(reason: reason.isEmpty ? "Cancelled by the customer in the app." : reason))
        }
    }

    private func run(_ action: String) async {
        await perform { try await APIClient.shared.post("api/v1/bookings/\(booking.id.uuidString)/\(action)") }
    }

    /// Runs one booking action. Swift does not carry the API's typed error through these closures, so it is checked here.
    @discardableResult
    private func perform(_ call: () async throws -> Booking) async -> Bool {
        working = true
        defer { working = false }
        do {
            update(try await call())
            error = nil
            successes += 1
            await refresh()
            return true
        } catch let failure as APIError {
            error = failure.message
            return false
        } catch {
            self.error = String(localized: "Something went wrong. Please try again.")
            return false
        }
    }

    private func update(_ fresh: Booking) {
        booking = fresh.keepingLabels(of: booking)
        onChange(booking)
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
            ReviewReasonsRow(reasons: review.reasons)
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

/// One price: its lines, total, validity and the provider's note.
struct QuotationCardView: View {
    let version: QuotationVersion
    let isLatest: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(version.newTime?.samePrice == true ? "New time" : "Price")
                    .font(Fonts.headline).foregroundStyle(Palette.ink)
                Spacer()
                StatusPill(text: statusText, kind: statusKind)
            }
            if let newTime = version.newTime { NewTimeNote(change: newTime) }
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
            if version.newTime?.samePrice == true {
                Text("The price is the same.").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            if version.newTime == nil, let start = version.proposedStart {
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
        case .pending: String(localized: "Your turn")
        case .accepted: String(localized: "Accepted")
        case .revisionRequested: String(localized: "New price asked")
        case .rejected: String(localized: "You said no")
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
        case "It could not be repaired.": String(localized: "It could not be repaired.")
        case "The customer was not home or said no.": String(localized: "You were not home or said no.")
        case "The provider did not do the job.": String(localized: "The provider did not do the job.")
        case "The provider did not come.": String(localized: "The provider did not come.")
        case Booking.notConfirmedReason: String(localized: "The provider did not confirm in time.")
        default: reason
        }
    }
}
