import PhotosUI
import SwiftUI

/// The provider reported that the paid job can't be done: what they say, what happens with the money, and "Is this right?".
/// Yes settles it at once. No, or no answer within 24 hours, goes to CamCare.
struct ProviderReportCard: View {
    let report: ProblemReport
    let kind: ProblemReport.Kind
    let money: BookingMoney
    var busy = false
    let onAgree: () -> Void
    let onDisagree: () -> Void

    @State private var confirming = false

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            StatusPill(text: pill.text, kind: pill.kind)
            Text(kind == .customerAbsent ? "The provider says you weren't home or said no" : "The provider says it can't be repaired")
                .font(Fonts.app(18, .semibold, relativeTo: .title3)).foregroundStyle(Palette.ink)
                .accessibilityAddTraits(.isHeader)
            ReportedWords(text: report.reason, photo: report.providerPhotoUrl, photoLabel: "Photo from the provider")
            if report.isOpen {
                if report.customerAgreed == false { yourSide } else { question }
            } else {
                decision
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
        .confirmationDialog(confirmText, isPresented: $confirming, titleVisibility: .visible) {
            Button("Yes, that's right", action: onAgree)
            Button("Go back", role: .cancel) {}
        }
    }

    private var pill: (text: String, kind: StatusPill.Kind) {
        if !report.isOpen { return (String(localized: "Decided"), .ended) }
        return report.customerAgreed == false ? (String(localized: "Being reviewed"), .problem) : (String(localized: "Your turn"), .active)
    }

    private var refund: String { Format.money(report.refundIfAgreed ?? money.paidAmount ?? 0, money.currency) }
    private var keeps: Decimal { report.providerKeepsIfAgreed ?? 0 }

    private var confirmText: String {
        String(localized: "You get \(refund) back and the provider keeps \(Format.money(keeps, money.currency)). This can't be changed later.")
    }

    // MARK: Is this right?

    @ViewBuilder private var question: some View {
        HStack(alignment: .top, spacing: 10) {
            Image(systemName: "lock.shield.fill").foregroundStyle(Palette.success).accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                Text("You get \(refund) back").font(Fonts.headline).foregroundStyle(Palette.ink)
                Text(keeps > 0 ? "The provider keeps \(Format.money(keeps, money.currency)) for coming to you." : "Your money is safe with CamCare.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.successTint, in: .rect(cornerRadius: Metrics.fieldRadius))

        Text("Is this right?").font(Fonts.headline).foregroundStyle(Palette.ink)
        Button {
            if keeps > 0 { confirming = true } else { onAgree() }
        } label: {
            if busy { ProgressView().tint(.white) } else { Text(keeps > 0 ? "Yes, that's right" : "Yes, give me my money back") }
        }
        .buttonStyle(.primary)
        .disabled(busy)
        Button("No, that's not right", action: onDisagree)
            .buttonStyle(.secondary)
            .disabled(busy)
        Text(deadline).font(Fonts.caption).foregroundStyle(Palette.muted)
    }

    private var deadline: String {
        guard let until = report.answerBy, until > .now else {
            return String(localized: "The time to answer is over, so CamCare is looking at it. You can still answer until it is decided.")
        }
        return String(localized: "If you don't answer by \(CambodiaTime.when(until)), CamCare looks at it and decides.")
    }

    // MARK: After the answer

    @ViewBuilder private var yourSide: some View {
        if let words = report.customerResponse {
            Text("You said it isn't right").font(Fonts.headline).foregroundStyle(Palette.ink)
            ReportedWords(text: words, photo: report.customerPhotoUrl, photoLabel: "Your photo")
        }
        Text("CamCare looks at both sides and answers within 1 day. Your \(Format.money(money.paidAmount ?? 0, money.currency)) stays safe until then.")
            .font(Fonts.body).foregroundStyle(Palette.ink)
    }

    @ViewBuilder private var decision: some View {
        let back = Format.money(report.refundAmount ?? 0, money.currency)
        Text(report.customerAgreed == true ? "You agreed. You get \(back) back." : "CamCare decided: you get \(back) back.")
            .font(Fonts.body.weight(.semibold)).foregroundStyle(Palette.ink)
        if let note = report.adminNote, !note.isEmpty {
            Text(note).font(Fonts.caption).foregroundStyle(Palette.muted)
        }
    }
}

/// What one side wrote, with the photo they sent.
private struct ReportedWords: View {
    let text: String
    let photo: URL?
    let photoLabel: LocalizedStringKey

    @State private var viewing: URL?

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(verbatim: "“\(text)”").font(Fonts.body).foregroundStyle(Palette.ink)
            if let photo {
                Button { viewing = photo } label: {
                    AsyncImage(url: photo) { $0.resizable().scaledToFill() } placeholder: { ProgressView() }
                        .frame(width: 110, height: 110)
                        .background(Palette.neutralTint)
                        .clipShape(.rect(cornerRadius: 12))
                }
                .buttonStyle(.plain)
                .accessibilityLabel(Text(photoLabel))
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.page, in: .rect(cornerRadius: Metrics.fieldRadius))
        .fullScreenCover(item: $viewing) { PhotoViewer(url: $0) }
    }
}

/// "Tell us what happened": the customer's side, when the provider's report isn't right.
struct DisagreeView: View {
    let bookingId: UUID
    let paid: String
    let onSent: (BookingMoney) -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var text = ""
    @State private var picked: PhotosPickerItem?
    @State private var photo: Data?
    @State private var sending = false
    @State private var error: String?
    @FocusState private var focused: Bool

    private var trimmed: String { text.trimmingCharacters(in: .whitespacesAndNewlines) }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text("CamCare reads both sides. Your \(paid) stays safe until then. The provider can't take it.")
                    .font(Fonts.body).foregroundStyle(Palette.muted)
                VStack(alignment: .leading, spacing: 6) {
                    Text("Your side").font(Fonts.label).foregroundStyle(Palette.ink)
                    TextEditor(text: $text)
                        .focused($focused)
                        .font(Fonts.body)
                        .frame(minHeight: 140)
                        .padding(8)
                        .scrollContentBackground(.hidden)
                        .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                        .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(error == nil ? Palette.border : Palette.danger, lineWidth: 1.5))
                        .accessibilityLabel(Text("Your side"))
                    Text("For example: I was home the whole time, or he never opened the unit.")
                        .font(Fonts.caption).foregroundStyle(Palette.muted)
                }
                photoRow
                if let error {
                    Text(error).font(Fonts.app(13, .medium, relativeTo: .subheadline)).foregroundStyle(Palette.danger)
                }
                Button {
                    Task { await send() }
                } label: {
                    if sending { ProgressView().tint(.white) } else { Text("Send to CamCare") }
                }
                .buttonStyle(.primary)
                .disabled(sending)
                Text("CamCare answers within 1 day.").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            .padding(Metrics.screenPadding)
        }
        .scrollDismissesKeyboard(.interactively)
        .background(Palette.page)
        .navigationTitle("Tell us what happened")
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
        }
        .onAppear { focused = true }
        .onChange(of: picked) { _, item in
            guard let item else { return }
            picked = nil
            Task { await read(item) }
        }
    }

    @ViewBuilder private var photoRow: some View {
        if let photo, let image = UIImage(data: photo) {
            HStack(spacing: 12) {
                Image(uiImage: image).resizable().scaledToFill()
                    .frame(width: 84, height: 84)
                    .clipShape(.rect(cornerRadius: 12))
                    .accessibilityLabel(Text("Your photo"))
                Button("Remove photo") { self.photo = nil }
                    .font(Fonts.label).foregroundStyle(Palette.danger)
                    .frame(minHeight: 44)
            }
        } else {
            PhotosPicker(selection: $picked, matching: .images) {
                Label("Add a photo (optional)", systemImage: "camera")
            }
            .buttonStyle(.secondary)
        }
    }

    private func read(_ item: PhotosPickerItem) async {
        guard let data = try? await item.loadTransferable(type: Data.self), let jpeg = PhotoPrep.jpeg(from: data) else {
            error = String(localized: "This photo could not be read. Try another one.")
            return
        }
        photo = jpeg
        error = nil
    }

    private func send() async {
        guard trimmed.count >= 10 else {
            error = String(localized: "Please describe the problem in a few more words.")
            return
        }

        sending = true
        defer { sending = false }
        do throws(APIError) {
            let money: BookingMoney = try await APIClient.shared.upload("api/v1/bookings/\(bookingId.uuidString)/problem/answer", file: photo, field: "photo",
                                                                        filename: "photo.jpg", mimeType: "image/jpeg", fields: ["agrees": "false", "text": trimmed])
            onSent(money)
            dismiss()
        } catch {
            if error.isCancelled { return }
            self.error = error.message
        }
    }
}

/// After every job, before the stars: "Did you pay the provider anything outside CamCare?" Only CamCare sees the answer.
struct OutsidePaymentCard: View {
    let bookingId: UUID
    let onAnswered: (BookingMoney) -> Void

    @State private var saidYes = false
    @State private var amount = ""
    @State private var note = ""
    @State private var sending = false
    @State private var error: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Did you pay the provider anything outside CamCare?")
                .font(Fonts.headline).foregroundStyle(Palette.ink)
                .accessibilityAddTraits(.isHeader)
            Label("Only CamCare sees your answer. The provider doesn't.", systemImage: "lock.fill")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
            if saidYes {
                AppTextField(label: "How much? (USD)", text: $amount, prompt: "5.00")
                    .keyboardType(.decimalPad)
                AppTextField(label: "What for? (optional)", text: $note)
                Text("You did nothing wrong. This helps us keep prices fair.").font(Fonts.caption).foregroundStyle(Palette.muted)
                if let error { Text(error).font(Fonts.caption).foregroundStyle(Palette.danger) }
                Button {
                    Task { await sendYes() }
                } label: {
                    if sending { ProgressView().tint(.white) } else { Text("Send") }
                }
                .buttonStyle(.primary)
                .disabled(sending)
                Button("Go back") {
                    saidYes = false
                    error = nil
                }
                .font(Fonts.label).foregroundStyle(Palette.primaryDark)
                .frame(maxWidth: .infinity, minHeight: 44)
            } else {
                if let error { Text(error).font(Fonts.caption).foregroundStyle(Palette.danger) }
                Button {
                    Task { await send(paid: false, amount: nil, note: nil) }
                } label: {
                    if sending { ProgressView() } else { Text("No, only in CamCare") }
                }
                .buttonStyle(.secondary)
                Button("Yes, I did") { saidYes = true }.buttonStyle(.secondary)
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
        .disabled(sending)
    }

    private func sendYes() async {
        guard let value = TypedAmount.read(amount) else {
            error = String(localized: "Type the amount, for example 5 or 5.50.")
            return
        }
        let words = note.trimmingCharacters(in: .whitespacesAndNewlines)
        await send(paid: true, amount: value, note: words.isEmpty ? nil : String(words.prefix(200)))
    }

    private func send(paid: Bool, amount: Decimal?, note: String?) async {
        struct Body: Encodable { let paid: Bool; let amount: Decimal?; let note: String? }
        sending = true
        defer { sending = false }
        do throws(APIError) {
            let money: BookingMoney = try await APIClient.shared.post("api/v1/bookings/\(bookingId.uuidString)/outside-payment",
                                                                      body: Body(paid: paid, amount: amount, note: note))
            onAnswered(money)
        } catch {
            if error.isCancelled { return }
            self.error = error.message
        }
    }
}

/// An amount as people type it: "5", "5.50" or "5,50", also with Khmer digits. Nothing for anything else, or for zero.
enum TypedAmount {
    static func read(_ text: String) -> Decimal? {
        var plain = ""
        for character in text.trimmingCharacters(in: .whitespaces) {
            if let digit = character.wholeNumberValue, (0...9).contains(digit) {
                plain += String(digit)
            } else if character == "." || character == "," {
                plain += "."
            } else {
                return nil
            }
        }

        let parts = plain.split(separator: ".", omittingEmptySubsequences: false)
        guard let whole = parts.first, (1...6).contains(whole.count), parts.count <= 2,
              parts.count == 1 || (1...2).contains(parts[1].count),
              let value = Decimal(string: plain, locale: Locale(identifier: "en_US_POSIX")), value > 0 else { return nil }
        return value
    }
}
