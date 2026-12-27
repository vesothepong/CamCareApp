import SwiftUI

/// Pay for a booking with KHQR: the code to scan in any Bakong member bank app, how long it stays valid,
/// and a live answer once the transfer arrives. Shown as a sheet from the booking.
struct KhqrPaymentView: View {
    let serviceTitle: String?
    /// Called once the payment succeeded, before the sheet closes, so the booking can reload.
    let onPaid: () -> Void
    private let isExtra: Bool

    @State private var model: KhqrPaymentModel
    @Environment(\.dismiss) private var dismiss
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    init(bookingId: UUID, serviceTitle: String?, onPaid: @escaping () -> Void) {
        _model = State(initialValue: KhqrPaymentModel(bookingId: bookingId))
        self.serviceTitle = serviceTitle
        self.onPaid = onPaid
        isExtra = false
    }

    /// Paying for extra work found during the job.
    init(extra: ExtraWork, onPaid: @escaping () -> Void) {
        _model = State(initialValue: KhqrPaymentModel(extraWorkId: extra.id))
        serviceTitle = extra.description
        self.onPaid = onPaid
        isExtra = true
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 20) {
                switch model.phase {
                case .starting:
                    ProgressView("Getting your payment code…")
                        .font(Fonts.body)
                        .frame(maxWidth: .infinity, minHeight: 360)
                case .waiting(let payment):
                    codeCard(payment)
                    waitingRow
                    steps
                    #if DEBUG
                    simulateButton
                    #endif
                case .expired(let payment):
                    expiredCard(payment)
                case .paid(let payment):
                    paidCard(payment)
                case .failed(let message):
                    ErrorStateView(message: message) { Task { await model.start() } }
                        .frame(minHeight: 360)
                }
            }
            .padding(Metrics.screenPadding)
            .animation(reduceMotion ? nil : .snappy, value: model.phase)
        }
        .background(Palette.page)
        .navigationTitle("Pay with KHQR")
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .cancellationAction) {
                if case .paid = model.phase {
                    EmptyView()
                } else {
                    Button("Close") { dismiss() }
                }
            }
        }
        .task { await model.start() }
        .task(id: model.waitingId) { await model.keepChecking() }
        .sensoryFeedback(.success, trigger: model.isPaid)
        .sensoryFeedback(.success, trigger: model.phase) { _, new in
            if case .paid = new { true } else { false }
        }
        .interactiveDismissDisabled(model.phase == .starting)
    }

    // MARK: Waiting for payment

    private func codeCard(_ payment: KhqrPayment) -> some View {
        VStack(spacing: 16) {
            VStack(spacing: 4) {
                Text(serviceTitle ?? String(localized: "CamCare booking")).font(Fonts.label).foregroundStyle(Palette.muted)
                Text("Booking \(payment.bookingCode)").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            .accessibilityElement(children: .combine)

            if let image = model.qrImage {
                KhqrCard(image: image, name: payment.qr.flatMap { KhqrOwner(khqr: $0)?.name } ?? "CamCare",
                         amount: payment.amount, currency: payment.currency)
                    .accessibilityElement(children: .ignore)
                    .accessibilityLabel("KHQR payment code for \(Format.money(payment.amount, payment.currency))")
            } else {
                Text("The code could not be drawn. Close and try again.")
                    .font(Fonts.body).foregroundStyle(Palette.danger)
            }

            TimelineView(.periodic(from: .now, by: 1)) { context in
                let left = payment.secondsLeft(at: context.date)
                Label("Code works for \(left / 60):\(String(format: "%02d", left % 60))", systemImage: "clock")
                    .font(Fonts.label.monospacedDigit())
                    .foregroundStyle(left <= 60 ? Palette.warning : Palette.muted)
                    .accessibilityLabel("Code works for \(left / 60) minutes \(left % 60) seconds")
            }

            if let image = model.qrImage {
                ShareLink(item: Image(uiImage: image),
                          preview: SharePreview("KHQR \(payment.bookingCode)", image: Image(uiImage: image))) {
                    Label("Save or share code", systemImage: "square.and.arrow.down")
                }
                .buttonStyle(.secondary)
            }
        }
        .padding(20)
        .frame(maxWidth: .infinity)
        .card()
    }

    private var waitingRow: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 10) {
                ProgressView().tint(Palette.primary)
                Text("Waiting for your payment…").font(Fonts.headline).foregroundStyle(Palette.ink)
            }
            .accessibilityElement(children: .combine)
            if let note = model.connectionNote {
                Text(note).font(Fonts.caption).foregroundStyle(Palette.warning)
            } else {
                Text("This page updates by itself as soon as your bank sends the money.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(16)
        .background(Palette.primaryTint, in: .rect(cornerRadius: Metrics.fieldRadius))
    }

    private var steps: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("How to pay").font(Fonts.headline).foregroundStyle(Palette.ink)
            StepRow(number: 1, text: "Open your bank app (ABA, ACLEDA, Wing, or any Bakong member bank).")
            StepRow(number: 2, text: "Tap Scan and point it at the code. On this phone, save the code first, then scan it from your photos.")
            StepRow(number: 3, text: "Check the amount and confirm. Come back here to see it confirmed.")
            HStack(alignment: .top, spacing: 10) {
                Image(systemName: "lock.shield.fill").foregroundStyle(Palette.success).accessibilityHidden(true)
                Text("CamCare holds your payment safely and pays the provider only after the job is done. Cancel up to 3 hours before for a full refund.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            .padding(.top, 4)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(16)
        .card()
    }

    #if DEBUG
    private var simulateButton: some View {
        Button {
            Task { await model.simulatePaid() }
        } label: {
            Label(model.simulating ? "Simulating…" : "Simulate payment (development)", systemImage: "hammer")
        }
        .buttonStyle(.secondary)
        .disabled(model.simulating)
    }
    #endif

    // MARK: Results

    private func expiredCard(_ payment: KhqrPayment) -> some View {
        VStack(spacing: 14) {
            Image(systemName: "clock.badge.exclamationmark")
                .font(.system(size: 44)).foregroundStyle(Palette.warning)
                .accessibilityHidden(true)
            Text("This code has expired").font(Fonts.title).foregroundStyle(Palette.ink)
            Text("Nothing was charged. Get a new code to pay \(Format.money(payment.amount, payment.currency)).")
                .font(Fonts.body).foregroundStyle(Palette.muted).multilineTextAlignment(.center)
            Button("Get a new code") { Task { await model.start() } }
                .buttonStyle(.primary)
        }
        .padding(24)
        .frame(maxWidth: .infinity)
        .card()
    }

    private func paidCard(_ payment: KhqrPayment) -> some View {
        VStack(spacing: 14) {
            Image(systemName: "checkmark.circle.fill")
                .font(.system(size: 64)).foregroundStyle(Palette.success)
                .accessibilityHidden(true)
            Text("Payment received").font(Fonts.title).foregroundStyle(Palette.ink)
            Text("\(Format.money(payment.amount, payment.currency)) for booking \(payment.bookingCode).")
                .font(Fonts.body).foregroundStyle(Palette.ink).multilineTextAlignment(.center)
            if let paidAt = payment.paidAt {
                Text("Paid \(CambodiaTime.day(paidAt)) at \(CambodiaTime.time(paidAt))")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            Text(isExtra ? "The provider can start the extra work now." : "Your booking is confirmed. The provider has been told.")
                .font(Fonts.body).foregroundStyle(Palette.muted).multilineTextAlignment(.center)
            Button("Done") {
                onPaid()
                dismiss()
            }
            .buttonStyle(.primary)
        }
        .padding(24)
        .frame(maxWidth: .infinity)
        .card()
        .accessibilityElement(children: .contain)
    }
}

private struct StepRow: View {
    let number: Int
    let text: String

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            Text(verbatim: "\(number)")
                .font(Fonts.label)
                .foregroundStyle(Palette.primaryDark)
                .frame(width: 26, height: 26)
                .background(Palette.primaryTint, in: .circle)
                .accessibilityHidden(true)
            Text(text).font(Fonts.body).foregroundStyle(Palette.ink)
                .fixedSize(horizontal: false, vertical: true)
        }
        .accessibilityElement(children: .combine)
        .accessibilityLabel("Step \(number). \(text)")
    }
}
