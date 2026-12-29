import SwiftUI

/// Every screen that can lead on to another one. Always open these with `NavigationLink(value:)`, never with
/// `navigationDestination(item:)` or `(isPresented:)`: iOS remembers such a screen and opens it again, instead of the
/// next one, when the customer taps a link inside it.
enum Route: Hashable {
    case providers(categoryId: UUID?, title: String)
    case provider(UUID)
    case book(ServiceInfo, providerName: String, districts: [String])
    /// The prices of a request that went to several providers.
    case prices(groupId: UUID)
    case reviews(providerId: UUID, providerName: String)
    case alerts
    /// The booking or chat an alert is about.
    case alert(AlertItem)
    case booking(Booking, showsComparison: Bool)
    /// A booking of which only the id is known.
    case bookingId(UUID)
    /// The same service with the same provider, another time.
    case bookAgain(Booking)
    case chat(ChatOpener)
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
            PriceRequestView(groupId: groupId).toolbar(.visible, for: .navigationBar)
        case .reviews(let providerId, let providerName):
            ReviewsListView(providerId: providerId, providerName: providerName)
        case .alerts:
            AlertsView()
        case .alert(let alert):
            AlertTargetView(alert: alert)
        case .booking(let booking, let showsComparison):
            BookingDetailView(booking: booking, showsComparison: showsComparison) { _ in }
        case .bookingId(let id):
            BookingLoaderView(bookingId: id)
        case .bookAgain(let booking):
            BookAgainView(booking: booking)
        case .chat(let opener):
            ChatView(opener: opener).toolbar(.visible, for: .navigationBar)
        }
    }
}
