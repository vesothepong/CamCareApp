import SwiftUI

/// Gets a KHQR code for a booking or its extra work, then asks the backend every few seconds whether Bakong has seen the transfer.
@Observable
final class KhqrPaymentModel {
    enum Phase: Equatable {
        case starting
        case waiting(KhqrPayment)
        case expired(KhqrPayment)
        case paid(KhqrPayment)
        case failed(String)
    }

    /// Where a code is made: for the job, or for extra work found during it.
    private let codePath: String
    private(set) var phase: Phase = .starting

    var isPaid: Bool {
        if case .paid = phase { return true }
        return false
    }
    private(set) var qrImage: UIImage?
    /// A short note when one check could not reach the server; the code stays on screen and checking carries on.
    private(set) var connectionNote: String?
    private(set) var simulating = false

    /// How often the backend is asked again (it checks Bakong each time).
    static let checkEvery: Duration = .seconds(3)

    init(bookingId: UUID) {
        codePath = "api/v1/bookings/\(bookingId.uuidString)/payments/khqr"
    }

    init(extraWorkId: UUID) {
        codePath = "api/v1/extra-work/\(extraWorkId.uuidString)/payments/khqr"
    }

    var payment: KhqrPayment? {
        switch phase {
        case .waiting(let p), .expired(let p), .paid(let p): p
        case .starting, .failed: nil
        }
    }

    /// Changes whenever a new code is shown, so the view restarts its checking loop for it.
    var waitingId: UUID? {
        if case .waiting(let p) = phase { p.id } else { nil }
    }

    /// Asks for a code. The backend returns the same open code if one exists, so a second tap never makes two.
    func start() async {
        phase = .starting
        connectionNote = nil
        do throws(APIError) {
            let payment: KhqrPayment = try await APIClient.shared.post(codePath)
            apply(payment)
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            phase = .failed(error.message)
        }
    }

    /// Runs while a code is on screen: checks once a second whether it ran out, and asks the server every few seconds.
    func keepChecking() async {
        var lastCheck = ContinuousClock.now
        while !Task.isCancelled, case .waiting(let payment) = phase {
            if payment.isExpired(at: .now) {
                // One last look: a transfer made in the final seconds still counts.
                await check(payment.id)
                if case .waiting(let still) = phase, still.id == payment.id {
                    phase = .expired(still)
                }
                return
            }

            if ContinuousClock.now - lastCheck >= Self.checkEvery {
                lastCheck = .now
                await check(payment.id)
            }
            try? await Task.sleep(for: .seconds(1))
        }
    }

    func check(_ paymentId: UUID) async {
        do throws(APIError) {
            let fresh: KhqrPayment = try await APIClient.shared.get("api/v1/payments/\(paymentId.uuidString)")
            connectionNote = nil
            apply(fresh)
        } catch where error.code == APIError.offline.code {
            connectionNote = String(localized: "No connection. We'll keep checking. If you've paid, your payment is safe.")
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            connectionNote = error.message
        }
    }

    #if DEBUG
    /// Development only: tells the backend's Bakong simulator that this code was paid.
    func simulatePaid() async {
        guard case .waiting(let payment) = phase else { return }
        simulating = true
        defer { simulating = false }
        do throws(APIError) {
            let _: Empty = try await APIClient.shared.post("api/v1/dev/payments/\(payment.id.uuidString)/simulate-paid")
            await check(payment.id)
        } catch {
            connectionNote = String(localized: "Simulator: \(error.message)")
        }
    }
    #endif

    private func apply(_ payment: KhqrPayment) {
        switch payment.status {
        case .pending:
            if payment.isExpired(at: .now) {
                phase = .expired(payment)
            } else {
                if payment.id != self.payment?.id || qrImage == nil {
                    qrImage = payment.qr.flatMap { QRCode.image(for: $0) }
                }
                phase = .waiting(payment)
            }
        case .succeeded:
            phase = .paid(payment)
        case .failed:
            phase = .failed(String(localized: "This code was replaced or stopped working. Get a new code to pay."))
        case .refunded, .partiallyRefunded, .unknown:
            phase = .failed(String(localized: "This payment can't be used any more. Pull to refresh the booking to see its status."))
        }
    }
}
