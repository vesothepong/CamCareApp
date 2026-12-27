import SwiftUI

/// Rating a finished job: 1 to 5 stars and an optional review, once. The review shows on the provider's page
/// with the customer's first name.
struct RateJobView: View {
    let booking: Booking
    let onPosted: (MyReview) -> Void

    @State private var draft = RatingDraft()
    @State private var sending = false
    @State private var error: String?
    @State private var posted = 0
    @FocusState private var writing: Bool
    @Environment(\.dismiss) private var dismiss

    private var providerName: String { booking.otherPartyName ?? String(localized: "the provider") }

    private static let words = ["", String(localized: "Poor"), String(localized: "Not great"), String(localized: "Okay"),
                                String(localized: "Good"), String(localized: "Excellent")]

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                ScreenHeader(title: booking.serviceTitle ?? String(localized: "Your job"), subtitle: finishedText)

                HStack(spacing: 10) {
                    Image(systemName: "checkmark.circle.fill").font(.system(size: 22)).foregroundStyle(Palette.success)
                        .accessibilityHidden(true)
                    Text("Done and paid. Thanks for using CamCare.")
                        .font(Fonts.app(14, .medium, relativeTo: .subheadline)).foregroundStyle(Palette.success)
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 12)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(Palette.successTint, in: .rect(cornerRadius: 16))

                card

                Button("Not now") { dismiss() }
                    .font(Fonts.app(14, .medium, relativeTo: .subheadline))
                    .foregroundStyle(Palette.primaryDark)
                    .frame(maxWidth: .infinity, minHeight: 44)
            }
            .padding(.horizontal, Metrics.screenPadding)
            .padding(.top, 8)
            .padding(.bottom, 24)
        }
        .scrollDismissesKeyboard(.interactively)
        .background(Palette.page)
        .toolbar(.hidden, for: .navigationBar)
        .sensoryFeedback(.selection, trigger: draft.rating)
        .sensoryFeedback(.selection, trigger: draft.reasons)
        .sensoryFeedback(.success, trigger: posted)
    }

    private var finishedText: String? {
        let date = booking.scheduledEnd ?? booking.statusChangedAt
        let day = date.formatted(Date.FormatStyle(locale: AppLanguage.current.locale, timeZone: CambodiaTime.zone).weekday(.abbreviated).day().month(.abbreviated))
        return String(localized: "Finished on \(day)")
    }

    private var card: some View {
        VStack(spacing: 12) {
            Avatar(name: providerName, size: 64, letters: 2, filled: true)
            Text("How did \(providerName) do?")
                .font(Fonts.app(18, .semibold, relativeTo: .title3))
                .foregroundStyle(Palette.ink)
                .multilineTextAlignment(.center)
                .accessibilityAddTraits(.isHeader)

            HStack(spacing: 4) {
                ForEach(1...5, id: \.self) { star in
                    Button {
                        draft.rating = star
                    } label: {
                        Image(systemName: star <= draft.rating ? "star.fill" : "star")
                            .font(.system(size: 32))
                            .foregroundStyle(star <= draft.rating ? Palette.star : Palette.border)
                            .frame(width: 48, height: 48)
                            .contentShape(.rect)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(star == 1 ? Text("1 star") : Text("\(star) stars"))
                    .accessibilityAddTraits(star == draft.rating ? .isSelected : [])
                }
            }
            .accessibilityElement(children: .contain)
            .accessibilityLabel("Rating")

            Text(draft.rating == 0 ? String(localized: "Tap a star to rate") : Self.words[draft.rating])
                .font(Fonts.app(14, .medium, relativeTo: .subheadline))
                .foregroundStyle(draft.rating == 0 ? Palette.muted : Palette.warning)
                .frame(minHeight: 21)
                .animation(nil, value: draft.rating)

            if draft.asksWhy { reasonsSection }

            VStack(alignment: .leading, spacing: 6) {
                Text(commentLabel).font(Fonts.app(13, .regular, relativeTo: .subheadline)).foregroundStyle(Palette.muted)
                TextField(draft.asksWhy ? "For example: came 1 hour late and did not call." : "Came on time, cleaned both units and showed me the dirty filter.", text: $draft.comment, axis: .vertical)
                    .lineLimit(4...8)
                    .font(Fonts.body)
                    .padding(12)
                    .background(Palette.surface, in: .rect(cornerRadius: 14))
                    .overlay(RoundedRectangle(cornerRadius: 14).stroke(writing ? Palette.primary : Palette.border, lineWidth: writing ? 1.5 : 1))
                    .focused($writing)
                    .accessibilityLabel("Your review")
                if draft.comment.count > 900 {
                    Text(verbatim: "\(draft.comment.count)/1000").font(Fonts.caption).foregroundStyle(draft.comment.count > 1000 ? Palette.danger : Palette.muted)
                        .frame(maxWidth: .infinity, alignment: .trailing)
                }
            }

            if let error {
                Text(error)
                    .font(Fonts.app(13, .medium, relativeTo: .subheadline))
                    .foregroundStyle(Palette.danger)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }

            Button {
                Task { await post() }
            } label: {
                if sending { ProgressView().tint(Palette.onPrimary) } else { Text("Post review") }
            }
            .buttonStyle(.primary)
            .disabled(!draft.canPost || sending)
            .padding(.top, 4)

            Text("Your first name and review show on \(providerName)'s page.")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center)
        }
        .padding(.horizontal, 18)
        .padding(.top, 22)
        .padding(.bottom, 18)
        .background(Palette.surface, in: .rect(cornerRadius: 22))
        .overlay(RoundedRectangle(cornerRadius: 22).stroke(Palette.cardStroke, lineWidth: 1))
        .shadow(color: Palette.cardShadow, radius: 7, y: 4)
    }

    /// What the words are for: praise after a good rating, more detail after a low one.
    private var commentLabel: LocalizedStringKey {
        if draft.needsWords { return "Say in a few words what went wrong" }
        return draft.asksWhy ? "Tell us more (optional)" : "Tell others what went well (optional)"
    }

    /// For 1 to 3 stars: one tap is enough, no typing.
    private var reasonsSection: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(draft.rating == RatingDraft.lowRating ? "What could be better?" : "What went wrong?")
                .font(Fonts.headline).foregroundStyle(Palette.ink)
                .accessibilityAddTraits(.isHeader)
            Text("Tap one or more.").font(Fonts.caption).foregroundStyle(Palette.muted)
            FlowLayout(spacing: 8) {
                ForEach(ReviewReason.allCases, id: \.self) { reason in
                    let chosen = draft.reasons.contains(reason)
                    Button {
                        if chosen { draft.reasons.remove(reason) } else { draft.reasons.insert(reason) }
                    } label: {
                        Text(reason.title)
                            .font(Fonts.app(14, .medium, relativeTo: .subheadline))
                            .foregroundStyle(chosen ? Palette.onPrimary : Palette.ink)
                            .padding(.horizontal, 14)
                            .frame(minHeight: 44)
                            .background(chosen ? Palette.primary : Palette.surface, in: .capsule)
                            .overlay(Capsule().stroke(chosen ? Palette.primary : Palette.border, lineWidth: 1))
                    }
                    .buttonStyle(.plain)
                    .accessibilityAddTraits(chosen ? .isSelected : [])
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private func post() async {
        struct Body: Encodable {
            let rating: Int
            let reasons: [String]
            let comment: String?
        }
        writing = false
        sending = true
        defer { sending = false }
        let text = draft.text
        do throws(APIError) {
            let review: MyReview = try await APIClient.shared.post("api/v1/bookings/\(booking.id.uuidString)/review",
                                                                   body: Body(rating: draft.rating, reasons: draft.sentReasons, comment: text.isEmpty ? nil : text))
            posted += 1
            onPosted(review)
            dismiss()
        } catch {
            if error.isCancelled { return }
            self.error = error.message
        }
    }
}
