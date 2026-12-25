import Foundation

/// What each status means to a customer: a short label for the pill, its look, and a sentence about what happens next.
extension BookingStatus {
    var label: String {
        switch self {
        case .requested: String(localized: "Waiting for provider")
        case .accepted: String(localized: "Accepted")
        case .inspectionScheduled: String(localized: "Visit booked")
        case .quoted: String(localized: "Quotation ready")
        case .paymentPending: String(localized: "Waiting for payment")
        case .paid: String(localized: "Paid")
        case .inProgress: String(localized: "Job in progress")
        case .awaitingConfirmation: String(localized: "Confirm the job")
        case .completed: String(localized: "Completed")
        case .declined: String(localized: "Declined")
        case .expired: String(localized: "Expired")
        case .rejected: String(localized: "Quotation declined")
        case .cancelled: String(localized: "Cancelled")
        case .disputed: String(localized: "Problem reported")
        case .refunded: String(localized: "Refunded")
        case .unknown: String(localized: "Updating")
        }
    }

    var pillKind: StatusPill.Kind {
        switch self {
        case .quoted, .awaitingConfirmation: .active
        case .requested, .paymentPending: .waiting
        case .accepted, .inspectionScheduled, .inProgress, .unknown: .progress
        case .paid, .completed: .done
        case .declined, .expired, .rejected, .cancelled, .refunded: .ended
        case .disputed: .problem
        }
    }

    /// What the status means for this booking: the general sentence, or who cancelled it.
    static func explanation(of booking: Booking) -> String {
        switch (booking.status, booking.cancelledByProvider) {
        case (.cancelled, true?): String(localized: "Sorry, the provider cancelled this booking.")
        case (.cancelled, false?): String(localized: "You cancelled this booking.")
        case (.inspectionScheduled, _) where booking.scheduledStart != nil:
            String(localized: "Visit: \(CambodiaTime.when(booking.scheduledStart ?? .now)). The provider looks at the problem, then sends you a price. Nothing to pay yet.")
        default: booking.status.explanation(isQuote: booking.bookingType == .quoteBased)
        }
    }

    func explanation(isQuote: Bool) -> String {
        switch self {
        case .requested: String(localized: "The provider has 2 hours to answer. If they don't, the request expires and nothing is charged.")
        case .accepted: isQuote ? String(localized: "The provider will tell you when they come to look, or send you a price straight away.") : String(localized: "Accepted. You can pay now to confirm the time.")
        case .inspectionScheduled: String(localized: "The provider will visit to look at the problem, then send a quotation.")
        case .quoted: String(localized: "Review the quotation below: accept it, ask for a new price, or decline.")
        case .paymentPending: String(localized: "Pay within 15 minutes with KHQR to confirm the booking, or the time is released.")
        case .paid: String(localized: "Paid. The provider will come at the booked time.")
        case .inProgress: String(localized: "The provider has started the job.")
        case .awaitingConfirmation: String(localized: "The provider says the job is done. Confirm if you're happy. It confirms by itself after 48 hours.")
        case .completed: String(localized: "Done. Thank you for using CamCare.")
        case .declined: String(localized: "The provider could not take this job. Try another provider.")
        case .expired: String(localized: "The provider didn't answer in time. Nothing was charged.")
        case .rejected: String(localized: "You declined the quotation.")
        case .cancelled: String(localized: "This booking was cancelled.")
        case .disputed: String(localized: "CamCare support is looking at the problem you reported.")
        case .refunded: String(localized: "The payment was refunded.")
        case .unknown: String(localized: "This booking was updated. Pull down to refresh.")
        }
    }
}
