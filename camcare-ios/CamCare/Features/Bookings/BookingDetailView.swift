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

    enum Decision: String, Identifiable {
        case accept, requestRevision = "request_revision", reject
        var id: String { rawValue }
    }

    init(booking: Booking, onChange: @escaping (Booking) -> Void) {
        _booking = State(initialValue: booking)
        self.onChange = onChange
    }

    private var isQuote: Bool { booking.bookingType == .quoteBased }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                statusCard
                if let error {
                    Text(error)
                        .font(Fonts.app(13, .medium, relativeTo: .subheadline))
                        .foregroundStyle(Palette.danger)
                        .padding(12)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Palette.dangerTint, in: .rect(cornerRadius: Metrics.fieldRadius))
                }
                actions
                if let latest = quotation?.versions.last {
                    QuotationCardView(version: latest, isLatest: true)
                    if latest.status == .pending && booking.status == .quoted {
                        decisionButtons(for: latest)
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
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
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
            Text("The provider will be told. Nothing has been charged yet.")
        }
        .navigationDestination(isPresented: $chatting) {
            ChatView(opener: .booking(booking.id, title: booking.otherPartyName ?? "Provider"))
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

    private var statusCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text(booking.serviceTitle ?? "Booking").font(Fonts.title).foregroundStyle(Palette.ink)
                Spacer()
            }
            StatusPill(text: booking.status.label, kind: booking.status.pillKind)
            Text(booking.status.explanation(isQuote: isQuote)).font(Fonts.body).foregroundStyle(Palette.ink)
            if let reason = booking.cancelReason, !reason.isEmpty, booking.status.isPast {
                Text("Reason: \(reason)").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
    }

    @ViewBuilder private var actions: some View {
        VStack(spacing: 10) {
            if booking.status == .paymentPending {
                Button {
                    paying = true
                } label: {
                    Label("Pay \(booking.total.map { Format.money($0, booking.currency) } ?? "") with KHQR", systemImage: "qrcode")
                }
                .buttonStyle(.primary)
            }
            if booking.status == .awaitingConfirmation {
                Button("Confirm the job is done") { Task { await run("confirm") } }
                    .buttonStyle(.primary)
            }
            Button {
                chatting = true
            } label: {
                Label("Message \(booking.otherPartyName ?? "the provider")", systemImage: "bubble.left")
            }
            .buttonStyle(.secondary)
            if booking.status.customerCanCancel {
                Button("Cancel booking") { askCancel = true }
                    .buttonStyle(.secondary)
            }
        }
    }

    private func decisionButtons(for version: QuotationVersion) -> some View {
        VStack(spacing: 10) {
            Button("Accept \(Format.money(version.total, version.currency))") { pendingDecision = .accept }
                .buttonStyle(.primary)
            HStack(spacing: 10) {
                Button("Ask for a new price") { pendingDecision = .requestRevision }.buttonStyle(.secondary)
                Button("Decline") { pendingDecision = .reject }.buttonStyle(.secondary)
            }
        }
    }

    private var details: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Details").font(Fonts.headline).foregroundStyle(Palette.ink)
            DetailRow(icon: "person", title: "Provider", value: booking.otherPartyName ?? "–")
            DetailRow(icon: "calendar", title: "When",
                      value: booking.scheduledStart.map { "\(CambodiaTime.day($0)) at \(CambodiaTime.time($0))" } ?? "Not set yet")
            DetailRow(icon: "mappin.and.ellipse", title: "Address",
                      value: [booking.addressLine, booking.addressDistrict].compactMap { $0 }.joined(separator: ", "))
            if let problem = booking.problemDescription, !problem.isEmpty {
                DetailRow(icon: "text.bubble", title: "Your note", value: problem)
            }
            DetailRow(icon: "banknote", title: "Total", value: booking.total.map { Format.money($0, booking.currency) } ?? (isQuote ? "After the quotation" : "–"))
            DetailRow(icon: "number", title: "Booking code", value: booking.code)
        }
        .padding(16)
        .card()
    }

    // MARK: Actions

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

private struct DetailRow: View {
    let icon: String
    let title: String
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
                            Text("\(line.quantity.formatted()) × \(Format.money(line.unitPrice, version.currency))")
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
                Text("“\(note)”").font(Fonts.body).foregroundStyle(Palette.muted)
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
