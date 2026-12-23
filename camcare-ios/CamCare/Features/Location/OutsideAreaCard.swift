import SwiftUI

/// The provider does not travel to the job address: says so, and leads to those who do. It asks first whether there
/// is anybody, so the button never opens a list with the same provider in it.
struct OutsideAreaCard: View {
    let providerName: String
    let categoryId: UUID?

    @State private var places = JobPlaceStore.shared
    @State private var others: Others = .looking

    private enum Others: Equatable {
        case looking, found(Int), nobody
        /// The question failed: the list can still be opened, and tries again.
        case unknown
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Label {
                Text("\(providerName) doesn't travel to your address.")
                    .font(Fonts.app(14, .medium, relativeTo: .subheadline))
            } icon: {
                Image(systemName: "mappin.slash")
            }
            .foregroundStyle(Palette.warning)
            switch others {
            case .looking:
                ProgressView().frame(minHeight: 44)
            case .found(1):
                link("See the provider who does")
            case .found(let count):
                link("See \(count) providers who do")
            case .unknown:
                link("See providers who do")
            case .nobody:
                Text("Nobody else does this work there yet. Send them a message to ask, or try another address.")
                    .font(Fonts.app(13, .regular, relativeTo: .subheadline))
                    .foregroundStyle(Palette.ink)
            }
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.warningTint, in: .rect(cornerRadius: 16))
        .task(id: places.place) { await look() }
    }

    private func link(_ title: LocalizedStringKey) -> some View {
        NavigationLink(value: Route.providers(categoryId: categoryId, title: categoryId.flatMap { CategoryDirectory.names[$0] } ?? String(localized: "All providers"))) {
            Text(title)
                .font(Fonts.app(14, .semibold, relativeTo: .subheadline))
                .foregroundStyle(Palette.primaryDark)
                .padding(.horizontal, 16)
                .frame(minHeight: 44)
                .background(Palette.surface, in: .rect(cornerRadius: Metrics.controlRadius))
        }
        .buttonStyle(.plain)
    }

    /// The same search as the list behind the button.
    private func look() async {
        guard let place = places.place else { others = .unknown; return }
        others = .looking
        var query = place.searchQuery + [URLQueryItem(name: "page", value: "1"), URLQueryItem(name: "pageSize", value: "1")]
        if let categoryId { query.append(URLQueryItem(name: "categoryId", value: categoryId.uuidString)) }
        let page: ProviderPage? = try? await APIClient.shared.get("api/v1/providers", query: query)
        guard !Task.isCancelled else { return }
        others = page.map { $0.total == 0 ? .nobody : .found($0.total) } ?? .unknown
    }
}

extension ProviderProfile {
    /// The districts the booking form offers: only the provider's own while they work by district, all of them
    /// (an empty list) once the distance decides.
    var bookingDistricts: [String] { radiusKm == nil ? districts : [] }
}
