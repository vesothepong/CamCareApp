import SwiftUI

/// Around the time of a paid job: the provider confirmed, has not confirmed, or should have come by now.
struct ArrivalCard: View {
    let arrival: Booking.Arrival
    let booking: Booking
    var busy = false
    let onCame: () -> Void
    let onNobody: () -> Void
    let onLeave: () -> Void

    @State private var leaving = false
    @State private var confirming = false

    private var name: String { booking.otherPartyName ?? String(localized: "The provider") }
    private var time: String { booking.scheduledStart.map { CambodiaTime.when($0) } ?? "" }
    private var chat: Route { .chat(.booking(booking.id, title: booking.otherPartyName ?? String(localized: "Provider"))) }

    var body: some View {
        switch arrival {
        case .confirmed:
            Label {
                Text("\(name) confirmed: they are coming.").font(Fonts.headline).foregroundStyle(Palette.ink)
            } icon: {
                Image(systemName: "checkmark.circle.fill").foregroundStyle(Palette.success)
            }
            .padding(14)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(Palette.successTint, in: .rect(cornerRadius: Metrics.fieldRadius))
        case .unconfirmed:
            card(title: Text("\(name) hasn't confirmed yet"),
                 text: Text("The job is \(time). You can keep waiting, or choose another provider and get all your money back.")) {
                NavigationLink("Write to them", value: chat).buttonStyle(.primary)
                Button("Choose another provider", action: { leaving = true }).buttonStyle(.secondary)
                    .confirmationDialog("Choose another provider?", isPresented: $leaving, titleVisibility: .visible) {
                        Button("Cancel and get my money back", role: .destructive, action: onLeave)
                        Button("Keep waiting", role: .cancel) {}
                    } message: {
                        Text("This booking ends and you get all your money back. Then we show you other providers.")
                    }
            }
        case .didTheyCome:
            card(title: Text("Did \(name) come?"),
                 text: Text("The job was \(time), but it was not started. Your money is safe with CamCare.")) {
                Button("Yes, they came", action: onCame).buttonStyle(.primary)
                NavigationLink("Not yet, I'll wait", value: chat).buttonStyle(.secondary)
                Button("Nobody came", role: .destructive) { confirming = true }
                    .font(Fonts.label)
                    .foregroundStyle(Palette.danger)
                    .frame(maxWidth: .infinity, minHeight: 44)
                    .confirmationDialog("Nobody came to you?", isPresented: $confirming, titleVisibility: .visible) {
                        Button("Yes, nobody came", role: .destructive, action: onNobody)
                        Button("Go back", role: .cancel) {}
                    } message: {
                        Text("We ask \(name). They have 2 hours to answer. If they don't, you get all your money back.")
                    }
            }
        }
    }

    private func card(title: Text, text: Text, @ViewBuilder actions: () -> some View) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            title.font(Fonts.headline).foregroundStyle(Palette.ink).accessibilityAddTraits(.isHeader)
            text.font(Fonts.body).foregroundStyle(Palette.muted)
            actions()
        }
        .disabled(busy)
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.warningTint, in: .rect(cornerRadius: Metrics.cardRadius))
    }
}

/// After "Nobody came": the provider is asked, then the money goes back, or CamCare decides when they say they came.
struct NobodyCameCard: View {
    let report: ProblemReport
    let money: BookingMoney
    let provider: String

    private var refund: String { Format.money(report.refundIfAgreed ?? money.paidAmount ?? 0, money.currency) }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            StatusPill(text: pill.text, kind: pill.kind)
            Text("You said that nobody came").font(Fonts.app(18, .semibold, relativeTo: .title3)).foregroundStyle(Palette.ink)
                .accessibilityAddTraits(.isHeader)
            if let words = report.providerResponse {
                Text("\(provider) says they came").font(Fonts.headline).foregroundStyle(Palette.ink)
                ReportedWords(text: words, photo: report.providerPhotoUrl, photoLabel: "Photo from the provider")
            }
            if !report.isOpen {
                Text(ending).font(Fonts.body.weight(.semibold)).foregroundStyle(Palette.ink)
                if let note = report.adminNote, !note.isEmpty {
                    Text(note).font(Fonts.caption).foregroundStyle(Palette.muted)
                }
            } else if report.providerResponse != nil {
                Text("CamCare looks at both sides and answers within 1 day. Your \(Format.money(money.paidAmount ?? 0, money.currency)) stays safe until then.")
                    .font(Fonts.body).foregroundStyle(Palette.ink)
            } else {
                Text("We're sorry. We asked \(provider). If they don't answer by \(report.answerBy.map { CambodiaTime.when($0) } ?? ""), you get all \(refund) back.")
                    .font(Fonts.body).foregroundStyle(Palette.ink)
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
    }

    private var pill: (text: String, kind: StatusPill.Kind) {
        if !report.isOpen { return (String(localized: "Decided"), .ended) }
        return report.providerResponse == nil ? (String(localized: "Waiting for provider"), .waiting) : (String(localized: "Being reviewed"), .problem)
    }

    private var ending: String {
        guard report.decision != "release", let back = report.refundAmount else {
            return String(localized: "CamCare decided that the job was done, so the provider is paid.")
        }
        let amount = Format.money(back, money.currency)
        return report.providerResponse == nil ? String(localized: "\(provider) didn't come. You get \(amount) back.") : String(localized: "CamCare decided: you get \(amount) back.")
    }
}
