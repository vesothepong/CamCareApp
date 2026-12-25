import SwiftUI

// The pieces of the redesign shared by several screens: where a booking is in its journey (the step track on
// Home and the timeline on a booking), the date badge on booking rows, empty states, loading placeholders,
// and the fixed action bar at the bottom of a screen.

// MARK: - Journey

/// The steps a booking goes through, and which one is happening now. A quotation job has one more: the provider may
/// come to look before they give a price.
/// Bookings that ended early (declined, cancelled…) have no journey: their screens show the status instead.
struct BookingJourney: Equatable {
    let steps: [String]
    /// The step in progress. Steps before it are done; `steps.count` means the whole job is done.
    let current: Int

    init?(_ booking: Booking) {
        let quote = booking.bookingType == .quoteBased
        let agreeing: [String] = quote
            ? [String(localized: "Visit, if needed"), String(localized: "Quotation")]
            : [String(localized: "Accepted")]
        let job: [String] = [String(localized: "Paid"), String(localized: "Job day"), String(localized: "Done")]
        steps = [String(localized: "Requested")] + agreeing + job
        let paid = quote ? 3 : 2
        switch booking.status {
        case .requested: current = quote ? 0 : 1
        case .inspectionScheduled: current = 1
        case .accepted: current = quote ? 1 : 2
        case .quoted: current = quote ? 2 : 1
        case .paymentPending: current = paid
        case .paid, .inProgress: current = paid + 1
        case .awaitingConfirmation: current = paid + 2
        case .completed: current = paid + 3
        default: return nil
        }
    }

    var isFinished: Bool { current >= steps.count }

    /// "Step 3 of 5: Paid", for VoiceOver.
    var spokenSummary: String {
        isFinished
            ? String(localized: "All steps done")
            : String(localized: "Step \(current + 1) of \(steps.count): \(steps[current])")
    }
}

extension BookingStatus {
    /// The booking waits for the customer: a quotation to answer, a payment, or a finished job to confirm.
    var needsCustomer: Bool {
        self == .quoted || self == .paymentPending || self == .awaitingConfirmation
    }
}

/// The compact track on the Home card: one dot per step, joined by lines. Drawn for a blue background.
struct JobTrack: View {
    let journey: BookingJourney
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        HStack(spacing: 4) {
            ForEach(journey.steps.indices, id: \.self) { index in
                dot(index)
                if index < journey.steps.count - 1 {
                    Capsule()
                        .fill(index < journey.current ? Palette.accent : Palette.onPrimary.opacity(0.35))
                        .frame(height: 2)
                }
            }
        }
        .frame(height: 18)
        .accessibilityElement()
        .accessibilityLabel(journey.spokenSummary)
    }

    @ViewBuilder private func dot(_ index: Int) -> some View {
        if index < journey.current {
            Circle().fill(Palette.accent).frame(width: 10, height: 10)
        } else if index == journey.current {
            Circle().fill(Palette.accent).frame(width: 12, height: 12)
                .padding(3)
                .background(Palette.accent.opacity(0.35), in: .circle)
        } else {
            Circle().strokeBorder(Palette.onPrimary.opacity(0.55), lineWidth: 2).frame(width: 10, height: 10)
        }
    }
}

/// The timeline on a booking: each step on its own line, the current one in blue with what happens next.
struct BookingTimeline: View {
    let journey: BookingJourney
    let explanation: String

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            ForEach(journey.steps.indices, id: \.self) { index in
                row(index)
            }
        }
        .accessibilityElement(children: .combine)
    }

    private func row(_ index: Int) -> some View {
        let isLast = index == journey.steps.count - 1
        let isCurrent = index == journey.current
        return HStack(alignment: .top, spacing: 12) {
            VStack(spacing: 4) {
                marker(index)
                if !isLast {
                    Capsule()
                        .fill(index < journey.current ? Palette.success : Palette.border)
                        .frame(width: 2)
                        .frame(maxHeight: .infinity)
                }
            }
            .frame(width: 22)

            VStack(alignment: .leading, spacing: 4) {
                Text(journey.steps[index])
                    .font(isCurrent ? Fonts.headline : Fonts.body)
                    .foregroundStyle(isCurrent ? Palette.primaryDark : (index < journey.current ? Palette.ink : Palette.muted))
                if isCurrent {
                    Text(explanation)
                        .font(Fonts.app(13, .regular, relativeTo: .subheadline))
                        .foregroundStyle(Palette.ink)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            .padding(.bottom, isLast ? 0 : 16)
            Spacer(minLength: 0)
        }
        .fixedSize(horizontal: false, vertical: true)
    }

    @ViewBuilder private func marker(_ index: Int) -> some View {
        if index < journey.current {
            Image(systemName: "checkmark.circle.fill")
                .font(.system(size: 20))
                .foregroundStyle(Palette.success)
                .frame(width: 22, height: 22)
        } else if index == journey.current {
            Circle().fill(Palette.primary).frame(width: 12, height: 12)
                .frame(width: 22, height: 22)
                .background(Palette.primaryTint, in: .circle)
        } else {
            Circle().strokeBorder(Palette.border, lineWidth: 2).frame(width: 16, height: 16)
                .frame(width: 22, height: 22)
        }
    }
}

// MARK: - Date badge

/// The day and month of a booking in a small block, so a list of bookings reads like a calendar.
struct DateBadge: View {
    let date: Date?
    var highlighted = true

    /// Cambodia time, in the app's language.
    private static var style: Date.FormatStyle {
        Date.FormatStyle(locale: AppLanguage.current.locale, timeZone: CambodiaTime.zone)
    }

    var body: some View {
        VStack(spacing: 0) {
            if let date {
                Text(date.formatted(Self.style.day()))
                    .font(Fonts.app(20, .semibold, relativeTo: .title3))
                Text(date.formatted(Self.style.month(.abbreviated)))
                    .font(Fonts.app(12, .medium, relativeTo: .caption))
            } else {
                Image(systemName: "calendar.badge.clock").font(.system(size: 20))
            }
        }
        .lineLimit(1)
        .minimumScaleFactor(0.8)
        .foregroundStyle(highlighted ? Palette.primaryDark : Palette.muted)
        .frame(width: 52, height: 56)
        .background(highlighted ? Palette.primaryTint : Palette.neutralTint, in: .rect(cornerRadius: 14))
        .accessibilityHidden(true)
    }
}

// MARK: - Empty states

/// An empty screen that says what belongs here and offers the next step.
struct EmptyStateView: View {
    let systemImage: String
    let title: LocalizedStringKey
    let message: LocalizedStringKey
    var actionTitle: LocalizedStringKey?
    var action: (() -> Void)?

    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: systemImage)
                .font(.system(size: 28, weight: .medium))
                .foregroundStyle(Palette.primary)
                .frame(width: 64, height: 64)
                .background(Palette.primaryTint, in: .circle)
                .accessibilityHidden(true)
            Text(title).font(Fonts.headline).foregroundStyle(Palette.ink).multilineTextAlignment(.center)
            Text(message).font(Fonts.body).foregroundStyle(Palette.muted).multilineTextAlignment(.center)
            if let actionTitle, let action {
                Button(actionTitle, action: action)
                    .buttonStyle(.secondary)
                    .frame(maxWidth: 300)
                    .padding(.top, 4)
            }
        }
        .padding(.vertical, 32)
        .padding(.horizontal, 24)
        .frame(maxWidth: .infinity)
    }
}

// MARK: - Loading placeholders

/// A grey block that stands in for text or a picture while a screen loads. It pulses gently,
/// unless the person turned on Reduce Motion.
struct SkeletonBlock: View {
    var width: CGFloat?
    var height: CGFloat = 14
    var radius: CGFloat = 6

    var body: some View {
        RoundedRectangle(cornerRadius: radius)
            .fill(Palette.neutralTint)
            .frame(width: width, height: height)
    }
}

/// Wraps placeholder blocks: one pulse for the whole group, hidden from VoiceOver, which hears "Loading" instead.
struct SkeletonGroup<Content: View>: View {
    @ViewBuilder let content: Content
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var dim = false

    var body: some View {
        content
            .opacity(dim ? 0.55 : 1)
            .onAppear {
                guard !reduceMotion else { return }
                withAnimation(.easeInOut(duration: 0.9).repeatForever(autoreverses: true)) { dim = true }
            }
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(Text("Loading"))
    }
}

/// A card-shaped placeholder: a square on the left and three lines, like a provider or booking row.
struct SkeletonRow: View {
    var body: some View {
        HStack(alignment: .top, spacing: 14) {
            SkeletonBlock(width: 52, height: 52, radius: 14)
            VStack(alignment: .leading, spacing: 8) {
                SkeletonBlock(width: 160, height: 16)
                SkeletonBlock(width: 110)
                SkeletonBlock(width: 80)
            }
            Spacer(minLength: 0)
        }
        .padding(16)
        .card()
    }
}

// MARK: - Fixed action bar

extension View {
    /// Keeps the screen's main action at the bottom, within thumb reach, above the home indicator.
    /// Scroll content stops above it. Shows nothing when `content` is empty.
    func bottomActionBar<Bar: View>(isPresented: Bool, @ViewBuilder content: () -> Bar) -> some View {
        safeAreaInset(edge: .bottom, spacing: 0) {
            if isPresented {
                VStack(spacing: 8) { content() }
                    .padding(.horizontal, Metrics.screenPadding)
                    .padding(.top, 12)
                    .padding(.bottom, 8)
                    .frame(maxWidth: .infinity)
                    .background(Palette.surface)
                    .overlay(alignment: .top) { Rectangle().fill(Palette.border).frame(height: 0.5) }
            }
        }
    }
}

// MARK: - Tabs

/// Which tab is showing. Shared so an empty screen can send the person to Home ("Browse services").
@Observable
final class TabRouter {
    var tab: AppTab = .home
}
