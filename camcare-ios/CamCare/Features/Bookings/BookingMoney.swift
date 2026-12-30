import SwiftUI

/// What cancelling a paid booking would mean right now (GET /api/v1/bookings/{id}/money).
struct CancellationTerms: Codable, Hashable, Sendable {
    let allowed: Bool
    let refund: Decimal
    let providerKeeps: Decimal
    let currency: String
    let freeUntil: Date?
    let notAllowedReason: String?
}

/// A refund owed to the customer: waiting until CamCare sends it, then sent.
struct RefundItem: Codable, Hashable, Identifiable, Sendable {
    let id: UUID
    let amount: Decimal
    let currency: String
    let state: String
    let createdAt: Date
    let sentAt: Date?
    /// Where it went, masked ("ABA •••• 6789"), when the customer had given an account.
    let sentTo: String?

    var isSent: Bool { state == "sent" }
}

/// Where the customer wants refunds sent. The server only ever shows the last digits.
struct RefundAccount: Codable, Hashable, Sendable {
    let bankName: String
    let accountName: String
    let accountNumberMasked: String
}

/// A reported problem, and how it ended. The customer reported it, or (with a `kind`) the provider did; then `reason` is
/// the provider's words and the customer is asked if they are right.
struct ProblemReport: Codable, Hashable, Identifiable, Sendable {
    enum Kind: String, Codable, Sendable {
        case cantRepair = "cant_repair"
        case customerAbsent = "customer_absent"
        /// The customer reported this one, and the provider is asked.
        case nobodyCame = "nobody_came"
    }

    let id: UUID
    let reason: String
    let isOpen: Bool
    /// "refund", "partial_refund" or "release".
    let decision: String?
    let refundAmount: Decimal?
    let providerResponse: String?
    let adminNote: String?
    let createdAt: Date
    let decidedAt: Date?
    var kind: Kind?
    /// Until when the other side is asked.
    var answerBy: Date?
    var customerAgreed: Bool?
    var customerResponse: String?
    var providerPhotoUrl: URL?
    var customerPhotoUrl: URL?
    var refundIfAgreed: Decimal?
    var providerKeepsIfAgreed: Decimal?
    /// Nobody reported it: CamCare looks at the job because nobody said if it was done.
    var automatic: Bool?
}

/// The money side of a booking: what was paid, whether CamCare still holds it, cancelling, refunds and a reported problem.
struct BookingMoney: Codable, Hashable, Sendable {
    let paidAmount: Decimal?
    let currency: String
    let heldByCamCare: Bool
    let cancellation: CancellationTerms?
    let canReport: Bool
    let refunds: [RefundItem]
    let dispute: ProblemReport?
    /// Where a waiting refund goes; nil until the customer says.
    let refundAccount: RefundAccount?
    /// After the job: ask whether anything was paid outside CamCare.
    var askOutsidePayment: Bool?
    /// Parts the customer paid for, and the provider's photos of the receipt (asked above $20).
    var partsTotal: Decimal?
    var receiptUrls: [URL]?

    /// A report that the other side is asked about has its own card; the customer's own report shows with the money.
    var ownReport: ProblemReport? { dispute?.kind == nil ? dispute : nil }

    /// Whether there is anything to say about the money.
    var hasNews: Bool { heldByCamCare || ownReport != nil || !refunds.isEmpty }

    var hasRefundToSend: Bool { refunds.contains { !$0.isSent } }

    /// Statuses where a payment may exist, so the money is worth loading.
    static func worthLoading(_ status: BookingStatus) -> Bool {
        switch status {
        case .paid, .inProgress, .awaitingConfirmation, .completed, .cancelled, .disputed, .refunded: true
        default: false
        }
    }
}

/// The provider's photos of the receipt for the parts, or of the new parts, so the customer sees what they paid for.
struct PartsReceiptCard: View {
    let photos: [URL]
    let parts: String

    @State private var viewing: URL?

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Label("Receipt for the parts", systemImage: "doc.text.image")
                .font(Fonts.headline).foregroundStyle(Palette.ink)
                .accessibilityAddTraits(.isHeader)
            Text("The provider added this for the \(parts) of parts you paid for.")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
            HStack(spacing: 8) {
                ForEach(photos, id: \.self) { url in
                    Button { viewing = url } label: {
                        AsyncImage(url: url) { $0.resizable().scaledToFill() } placeholder: { ProgressView() }
                            .frame(width: 84, height: 84)
                            .background(Palette.neutralTint)
                            .clipShape(.rect(cornerRadius: 12))
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(Text("Photo of the receipt"))
                }
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
        .fullScreenCover(item: $viewing) { PhotoViewer(url: $0) }
    }
}

/// On a paid booking: that CamCare holds the money until the job is done, any refund, and any reported problem.
struct BookingMoneyCard: View {
    let money: BookingMoney
    let onChooseAccount: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            if money.heldByCamCare, let paid = money.paidAmount {
                HStack(alignment: .top, spacing: 10) {
                    Image(systemName: "lock.shield.fill").foregroundStyle(Palette.success).accessibilityHidden(true)
                    Text("Your \(Format.money(paid, money.currency)) is held safely by CamCare. The provider is paid only after the job is done.")
                        .font(Fonts.body).foregroundStyle(Palette.ink)
                }
            }
            if let report = money.ownReport {
                ProblemReportView(report: report, currency: money.currency)
            }
            ForEach(money.refunds) { refund in
                HStack(alignment: .top, spacing: 10) {
                    Image(systemName: refund.isSent ? "checkmark.circle.fill" : "arrow.uturn.backward.circle.fill")
                        .foregroundStyle(refund.isSent ? Palette.success : Palette.primary)
                        .accessibilityHidden(true)
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Refund of \(Format.money(refund.amount, refund.currency))").font(Fonts.headline).foregroundStyle(Palette.ink)
                        if refund.isSent, let sent = refund.sentAt {
                            Text("Sent back to you on \(CambodiaTime.day(sent)).").font(Fonts.caption).foregroundStyle(Palette.muted)
                            if let account = refund.sentTo {
                                Text("To \(account)").font(Fonts.caption).foregroundStyle(Palette.muted)
                            }
                        } else {
                            Text(money.refundAccount == nil ? "Tell us where to send it." : "CamCare will send it to your account below.")
                                .font(Fonts.caption).foregroundStyle(Palette.muted)
                        }
                    }
                    Spacer(minLength: 0)
                    StatusPill(text: refund.isSent ? String(localized: "Sent") : waitingText, kind: refund.isSent ? .done : .waiting)
                }
                .accessibilityElement(children: .combine)
            }
            if money.hasRefundToSend { refundAccount }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
    }

    private var waitingText: String {
        money.refundAccount == nil ? String(localized: "Account needed") : String(localized: "On its way")
    }

    @ViewBuilder private var refundAccount: some View {
        if let account = money.refundAccount {
            HStack(spacing: 10) {
                Image(systemName: "building.columns.fill").foregroundStyle(Palette.primary).accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 2) {
                    Text(verbatim: "\(account.bankName) \(account.accountNumberMasked)").font(Fonts.label).foregroundStyle(Palette.ink)
                    Text(verbatim: account.accountName).font(Fonts.caption).foregroundStyle(Palette.muted)
                }
                Spacer(minLength: 8)
                Button("Change", action: onChooseAccount)
                    .font(Fonts.label)
                    .foregroundStyle(Palette.primaryDark)
                    .frame(minWidth: 44, minHeight: 44)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
            .background(Palette.page, in: .rect(cornerRadius: Metrics.fieldRadius))
        } else {
            Button("Add refund account", action: onChooseAccount).buttonStyle(.primary)
        }
    }
}

private struct ProblemReportView: View {
    let report: ProblemReport
    let currency: String

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Label(report.automatic == true ? "CamCare is checking this job" : "Problem reported", systemImage: "exclamationmark.bubble.fill")
                    .font(Fonts.headline).foregroundStyle(Palette.ink)
                Spacer()
                StatusPill(text: report.isOpen ? String(localized: "Being reviewed") : String(localized: "Decided"), kind: report.isOpen ? .problem : .ended)
            }
            if report.automatic == true {
                Text("Nobody said if this job was done, so CamCare asks both sides.").font(Fonts.body).foregroundStyle(Palette.muted)
            } else {
                Text(verbatim: "“\(report.reason)”").font(Fonts.body).foregroundStyle(Palette.muted)
            }
            if report.isOpen {
                Text("CamCare holds the payment and will look at both sides. We may call you.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            } else if let decision = report.decision {
                Text(decisionText(decision)).font(Fonts.body.weight(.semibold)).foregroundStyle(Palette.ink)
                if let note = report.adminNote, !note.isEmpty {
                    Text(note).font(Fonts.caption).foregroundStyle(Palette.muted)
                }
            }
        }
        .padding(12)
        .background(Palette.page, in: .rect(cornerRadius: Metrics.fieldRadius))
    }

    private func decisionText(_ decision: String) -> String {
        let amount = Format.money(report.refundAmount ?? 0, currency)
        return switch decision {
        case "refund": String(localized: "CamCare decided: you get the full \(amount) back.")
        case "partial_refund": String(localized: "CamCare decided: you get \(amount) back.")
        default: String(localized: "CamCare decided the job was done, so the provider is paid.")
        }
    }
}

/// "Report a problem": the provider did not come, or the work is not right. The money stays with CamCare until it is decided.
struct ReportProblemView: View {
    let bookingId: UUID
    let onReported: (BookingMoney) -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var text = ""
    @State private var sending = false
    @State private var error: String?
    @FocusState private var focused: Bool

    private var trimmed: String { text.trimmingCharacters(in: .whitespacesAndNewlines) }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text("Tell us what went wrong. CamCare keeps your payment safe until we have looked at it, and the provider can give their side.")
                    .font(Fonts.body).foregroundStyle(Palette.muted)
                VStack(alignment: .leading, spacing: 6) {
                    Text("What happened?").font(Fonts.label).foregroundStyle(Palette.ink)
                    TextEditor(text: $text)
                        .focused($focused)
                        .font(Fonts.body)
                        .frame(minHeight: 140)
                        .padding(8)
                        .scrollContentBackground(.hidden)
                        .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                        .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(error == nil ? Palette.border : Palette.danger, lineWidth: 1.5))
                        .accessibilityLabel(Text("What happened?"))
                    Text("For example: nobody came, the work is not finished, or something was damaged.")
                        .font(Fonts.caption).foregroundStyle(Palette.muted)
                }
                if let error {
                    Text(error).font(Fonts.app(13, .medium, relativeTo: .subheadline)).foregroundStyle(Palette.danger)
                }
                Button {
                    Task { await send() }
                } label: {
                    if sending { ProgressView().tint(.white) } else { Text("Send report") }
                }
                .buttonStyle(.primary)
                .disabled(sending)
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationTitle("Report a problem")
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
        }
        .onAppear { focused = true }
    }

    private func send() async {
        guard trimmed.count >= 10 else {
            error = String(localized: "Please describe the problem in a few more words.")
            return
        }

        struct Body: Encodable { let reason: String }
        sending = true
        defer { sending = false }
        do throws(APIError) {
            let money: BookingMoney = try await APIClient.shared.post("api/v1/bookings/\(bookingId.uuidString)/report", body: Body(reason: trimmed))
            onReported(money)
            dismiss()
        } catch {
            if error.isCancelled { return }
            self.error = error.message
        }
    }
}
