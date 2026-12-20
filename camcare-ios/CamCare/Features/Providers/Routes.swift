import Foundation

/// Places the Home tab can open. Each screen pushes these, and HomeView shows them.
enum Route: Hashable {
    case providers(categoryId: UUID?, title: String)
    case provider(UUID)
    case book(ServiceInfo, providerName: String, districts: [String])
    case reviews(providerId: UUID, providerName: String)
}
