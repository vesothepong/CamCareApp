import SwiftUI

/// Places the Home tab can open. Each screen pushes these, and HomeView shows them.
enum Route: Hashable {
    case providers(categoryId: UUID?, title: String)
    case provider(UUID)
    case book(ServiceInfo, providerName: String, districts: [String])
    /// The prices of a request that went to several providers.
    case prices(groupId: UUID)
    case reviews(providerId: UUID, providerName: String)
}

extension View {
    /// Shows the screens a `Route` leads to. Every tab that can open a provider uses it, so their profile,
    /// reviews and booking work wherever they are opened from.
    func routeDestinations() -> some View {
        navigationDestination(for: Route.self) { RouteScreen(route: $0) }
    }
}

private struct RouteScreen: View {
    let route: Route
    @Environment(SessionStore.self) private var session

    var body: some View {
        switch route {
        case .providers(let categoryId, let title):
            ProviderListView(categoryId: categoryId, title: title)
        case .provider(let id):
            ProviderProfileView(providerId: id)
        case .book(let service, let providerName, let districts):
            if case .signedIn = session.state {
                BookingFormView(service: service, providerName: providerName, districts: districts)
            } else {
                SignInNeededView(reason: .book)
            }
        case .prices(let groupId):
            PriceRequestView(groupId: groupId)
        case .reviews(let providerId, let providerName):
            ReviewsListView(providerId: providerId, providerName: providerName)
        }
    }
}
