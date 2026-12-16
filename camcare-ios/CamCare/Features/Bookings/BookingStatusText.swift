import Foundation

/// What each status means to a customer: a short label for the pill, its look, and a sentence about what happens next.
extension BookingStatus {
    var label: String {
        switch self {
        case .requested: "Waiting for provider"
        case .accepted: "Accepted"
        case .inspectionScheduled: "Inspection booked"
        case .quoted: "Quotation ready"
        case .paymentPending: "Waiting for payment"
        case .paid: "Paid"
        case .inProgress: "Job in progress"
        case .awaitingConfirmation: "Confirm the job"
        case .completed: "Completed"
        case .declined: "Declined"
        case .expired: "Expired"
        case .rejected: "Quotation declined"
        case .cancelled: "Cancelled"
        case .disputed: "Problem reported"
        case .refunded: "Refunded"
        case .unknown: "Updating"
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

    func explanation(isQuote: Bool) -> String {
        switch self {
        case .requested: "The provider has 2 hours to answer. If they don't, the request expires and nothing is charged."
        case .accepted: isQuote ? "The provider will arrange an inspection or send you a quotation." : "Accepted. You can pay now to confirm the time."
        case .inspectionScheduled: "The provider will visit to look at the problem, then send a quotation."
        case .quoted: "Review the quotation below: accept it, ask for a new price, or decline."
        case .paymentPending: "Pay within 15 minutes with KHQR to confirm the booking, or the time is released."
        case .paid: "Paid. The provider will come at the booked time."
        case .inProgress: "The provider has started the job."
        case .awaitingConfirmation: "The provider says the job is done. Confirm if you're happy. It confirms by itself after 48 hours."
        case .completed: "Done. Thank you for using CamCare."
        case .declined: "The provider could not take this job. Try another provider."
        case .expired: "The provider didn't answer in time. Nothing was charged."
        case .rejected: "You declined the quotation."
        case .cancelled: "This booking was cancelled."
        case .disputed: "CamCare support is looking at the problem you reported."
        case .refunded: "The payment was refunded."
        case .unknown: "This booking was updated. Pull down to refresh."
        }
    }
}
