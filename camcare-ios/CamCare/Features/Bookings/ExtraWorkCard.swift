import SwiftUI

/// Extra work found during the job, in the chat and on the booking: what else is broken, its price, and the two answers.
struct ExtraWorkCard: View {
    let extra: ExtraWork
    var busy = false
    var error: String?
    /// Where the card is shown without its buttons, for example on a booking whose job is over.
    var answerable = true
    let onPay: () -> Void
    let onDecline: () -> Void

    private var open: Bool { extra.status == .asked && answerable }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline) {
                Text("Extra work found").font(Fonts.headline).foregroundStyle(Palette.ink)
                Spacer(minLength: 8)
                StatusPill(text: Self.label(extra.status), kind: Self.kind(extra.status))
            }
            Text(extra.description).font(Fonts.body).foregroundStyle(Palette.ink)
            if extra.labor > 0, extra.parts > 0 {
                line("Work", extra.labor)
                line("Parts", extra.parts)
                Divider()
            }
            HStack(alignment: .firstTextBaseline) {
                Text("Total").font(Fonts.headline)
                Spacer(minLength: 12)
                Text(Format.money(extra.amount, extra.currency)).font(Fonts.app(20, .semibold, relativeTo: .title3))
            }
            .foregroundStyle(Palette.ink)
            if open {
                if let paid = extra.alreadyPaid {
                    Text("You already paid \(Format.money(paid, extra.currency)) for the first job. That price stays the same.")
                        .font(Fonts.caption).foregroundStyle(Palette.muted)
                }
                PayInAppNote()
                if let error { Text(error).font(Fonts.caption).foregroundStyle(Palette.danger) }
                Button(action: onPay) {
                    Text("Approve and pay \(Format.money(extra.amount, extra.currency))")
                }
                .buttonStyle(.primary)
                .disabled(busy)
                Button(action: onDecline) {
                    if busy { ProgressView() } else { Text("Only do the first job") }
                }
                .buttonStyle(.secondary)
                .disabled(busy)
                Text("The provider starts extra work only after you approve it.").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
    }

    private func line(_ title: LocalizedStringKey, _ amount: Decimal) -> some View {
        HStack(alignment: .firstTextBaseline) {
            Text(title)
            Spacer(minLength: 12)
            Text(Format.money(amount, extra.currency))
        }
        .font(Fonts.body).foregroundStyle(Palette.muted)
    }

    static func label(_ status: ExtraWork.Status) -> String {
        switch status {
        case .asked: String(localized: "Your turn")
        case .paid: String(localized: "Paid")
        case .declined: String(localized: "Only the first job")
        case .withdrawn: String(localized: "Taken back")
        case .unknown: String(localized: "Updated")
        }
    }

    private static func kind(_ status: ExtraWork.Status) -> StatusPill.Kind {
        switch status {
        case .asked: .active
        case .paid: .done
        default: .ended
        }
    }
}
