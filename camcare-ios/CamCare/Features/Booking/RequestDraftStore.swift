import SwiftUI

/// A photo of the problem, ready to send.
struct ProblemPhoto: Identifiable {
    let id = UUID()
    let jpeg: Data
    let preview: UIImage
}

/// What the customer wrote and photographed for a request that ended without a job, so asking again, for another time or
/// another provider, never starts from nothing. It lives only while the app runs.
struct RequestDraft {
    let bookingId: UUID
    let serviceId: UUID
    let categoryId: UUID?
    let problem: String
    var photos: [ProblemPhoto] = []

    /// The same service, or the same kind of work from another provider.
    func fits(_ service: ServiceInfo) -> Bool {
        service.id == serviceId || (categoryId != nil && service.categoryId == categoryId)
    }
}

@MainActor
@Observable
final class RequestDraftStore {
    static let shared = RequestDraftStore()

    private(set) var draft: RequestDraft?

    func draft(for service: ServiceInfo) -> RequestDraft? {
        guard let draft, draft.fits(service) else { return nil }
        return draft
    }

    /// Keeps the words at once, and the photos as soon as they are downloaded.
    func keep(_ booking: Booking, categoryId: UUID?) async {
        guard draft?.bookingId != booking.id, let problem = booking.problemDescription, !problem.isEmpty else { return }
        draft = RequestDraft(bookingId: booking.id, serviceId: booking.serviceId, categoryId: categoryId, problem: problem)
        for url in booking.photos ?? [] {
            guard let (data, _) = try? await URLSession.shared.data(from: url),
                  let jpeg = PhotoPrep.jpeg(from: data), let preview = UIImage(data: jpeg) else { continue }
            guard draft?.bookingId == booking.id else { return } // sent or replaced meanwhile
            draft?.photos.append(ProblemPhoto(jpeg: jpeg, preview: preview))
        }
    }

    func clear() { draft = nil }
}
