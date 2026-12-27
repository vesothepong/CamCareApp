import SwiftUI

/// The last step of asking for a price: who gets the request. The provider the customer opened is always asked; up to two
/// others can get the same request, so prices can be compared without writing it again.
struct ChooseProvidersView: View {
    let model: BookingFormModel
    let providerName: String
    let send: @MainActor () async -> Void

    private var count: Int { model.alsoAsk.count + 1 }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                ScreenHeader(title: String(localized: "Who do you want to ask?"),
                             subtitle: String(localized: "Choose up to 3. You write it only once."))
                RequestSummary(problem: model.problem, start: model.selectedSlot?.start, district: model.district)
                if let error = model.error {
                    Text(error)
                        .font(Fonts.app(13, .medium, relativeTo: .subheadline))
                        .foregroundStyle(Palette.danger)
                        .padding(12)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Palette.dangerTint, in: .rect(cornerRadius: Metrics.fieldRadius))
                }
                switch model.askable {
                case .loading:
                    SkeletonGroup {
                        VStack(spacing: 12) { ForEach(0..<3, id: \.self) { _ in SkeletonRow() } }
                    }
                case .failed(let message):
                    // The request can still go to the provider they chose.
                    ErrorStateView(message: message) { Task { await model.loadAskable() } }.frame(maxWidth: .infinity)
                case .loaded(let found):
                    ProviderChoice(provider: found.chosen, on: true, locked: true) {}
                    ForEach(found.others) { other in
                        ProviderChoice(provider: other, on: model.alsoAsk.contains(other.id), locked: false) { model.toggle(other) }
                            .disabled(!model.alsoAsk.contains(other.id) && count == ProvidersToAsk.most)
                    }
                    Text(aboutOthers(found))
                        .font(Fonts.caption).foregroundStyle(Palette.muted)
                }
            }
            .padding(.horizontal, Metrics.screenPadding)
            .padding(.top, 8)
            .padding(.bottom, 24)
        }
        .background(Palette.page)
        .toolbar(.hidden, for: .navigationBar)
        .sensoryFeedback(.selection, trigger: model.alsoAsk)
        .bottomActionBar(isPresented: true) {
            VStack(spacing: 8) {
                Button {
                    Task { await send() }
                } label: {
                    if model.sending {
                        ProgressView().tint(Palette.onPrimary)
                    } else {
                        Text(count > 1 ? String(localized: "Ask \(count) providers for a price") : String(localized: "Ask \(providerName) for a price"))
                    }
                }
                .buttonStyle(.primary)
                .disabled(model.sending || model.isLoadingAskable)
                Text(count > 1 ? "Free. You pay only the one you choose." : "Free to ask. Add others to compare prices.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
        .task { await model.loadAskable() }
    }

    private func aboutOthers(_ found: ProvidersToAsk) -> String {
        if !found.others.isEmpty { return String(localized: "They do the same work and travel to your address.") }
        return model.selectedSlot == nil ? String(localized: "No other provider near you does this work yet.")
                                         : String(localized: "No other provider near you is free at this time.")
    }
}

/// What the customer wrote, small, so they see what the providers will get.
struct RequestSummary: View {
    let problem: String?
    let start: Date?
    let district: String

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            if let problem, !problem.isEmpty {
                Text(problem).font(Fonts.app(15, .medium, relativeTo: .body)).foregroundStyle(Palette.ink).lineLimit(2)
            }
            Text(verbatim: [start.map { CambodiaTime.when($0) } ?? String(localized: "Any time that suits them"), district].joined(separator: ", "))
                .font(Fonts.caption).foregroundStyle(Palette.muted)
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.primaryTint, in: .rect(cornerRadius: 16))
        .accessibilityElement(children: .combine)
    }
}

private struct ProviderChoice: View {
    let provider: ProviderToAsk
    let on: Bool
    /// The provider the customer came from: always asked.
    let locked: Bool
    let toggle: () -> Void
    @Environment(\.isEnabled) private var enabled

    var body: some View {
        Button(action: toggle) {
            HStack(spacing: 12) {
                Avatar(name: provider.businessName, size: 48, photoUrl: provider.photoUrl)
                VStack(alignment: .leading, spacing: 3) {
                    Text(provider.businessName).font(Fonts.headline).foregroundStyle(Palette.ink).lineLimit(2)
                    ProviderFacts(average: provider.ratingAvg, count: provider.ratingCount, distanceKm: provider.distanceKm)
                    if locked { Text("Your choice").font(Fonts.caption).foregroundStyle(Palette.muted) }
                }
                .multilineTextAlignment(.leading)
                Spacer(minLength: 8)
                Image(systemName: on ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: 26))
                    .foregroundStyle(on ? Palette.primary : Palette.border)
                    .accessibilityHidden(true)
            }
            .padding(14)
            .card()
            .overlay {
                if on { RoundedRectangle(cornerRadius: Metrics.cardRadius).stroke(Palette.primary, lineWidth: 1.5) }
            }
            .opacity(enabled ? 1 : 0.55)
        }
        .buttonStyle(.plain)
        .allowsHitTesting(!locked)
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// "4.9 (12)" and "About 3 km away" on one line.
struct ProviderFacts: View {
    let average: Decimal
    let count: Int
    let distanceKm: Int?

    var body: some View {
        HStack(spacing: 8) {
            RatingLine(average: average, count: count)
            if let away = Format.distance(distanceKm) {
                Text(away).font(Fonts.caption).foregroundStyle(Palette.muted).lineLimit(1)
            }
        }
    }
}
