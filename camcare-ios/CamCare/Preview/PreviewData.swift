#if DEBUG
import Foundation

/// Sample data for Xcode previews. Previews are never signed in, so screens that need an account show these instead.
enum PreviewData {
    static let me = Me(id: UUID(), displayName: "Dara Sok", phone: "+85512345678", email: nil, roles: ["customer"], language: "en")

    static let bookings: [Booking] = [
        booking(code: "CC-1004", status: .paymentPending, title: "AC repair", provider: "Sokha Cool Air", total: 35, inDays: 1),
        booking(code: "CC-1003", status: .quoted, title: "Pipe leak repair", provider: "Phnom Penh Plumbing", total: nil, inDays: 2),
        booking(code: "CC-1002", status: .requested, title: "Standard home clean", provider: "Bright Home Cleaning", total: 25, inDays: 3),
        booking(code: "CC-1001", status: .completed, title: "Electrical check", provider: "Vibol Electric", total: 20, inDays: -5),
    ]

    private static func booking(code: String, status: BookingStatus, title: String, provider: String, total: Decimal?, inDays: Int) -> Booking {
        let start = Calendar.current.date(byAdding: .day, value: inDays, to: .now)!
        return Booking(id: UUID(), code: code, status: status, bookingType: total == nil ? .quoteBased : .fixedPrice,
                       serviceId: UUID(), providerId: UUID(), addressLine: "House 12, Street 51", addressDistrict: "Daun Penh",
                       problemDescription: nil, scheduledStart: start, scheduledEnd: start.addingTimeInterval(7200),
                       total: total, currency: "USD", cancelReason: nil, createdAt: .now, statusChangedAt: .now,
                       serviceTitle: title, otherPartyName: provider)
    }
}
#endif
