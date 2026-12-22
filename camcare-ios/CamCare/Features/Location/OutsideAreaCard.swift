import SwiftUI

/// The provider does not travel to the job address: says so, and leads to those who do.
struct OutsideAreaCard: View {
    let providerName: String
    let categoryId: UUID?

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Label {
                Text("\(providerName) doesn't travel to your address.")
                    .font(Fonts.app(14, .medium, relativeTo: .subheadline))
            } icon: {
                Image(systemName: "mappin.slash")
            }
            .foregroundStyle(Palette.warning)
            NavigationLink(value: Route.providers(categoryId: categoryId, title: categoryId.flatMap { CategoryDirectory.names[$0] } ?? String(localized: "All providers"))) {
                Text("See providers who do")
                    .font(Fonts.app(14, .semibold, relativeTo: .subheadline))
                    .foregroundStyle(Palette.primaryDark)
                    .padding(.horizontal, 16)
                    .frame(minHeight: 44)
                    .background(Palette.surface, in: .rect(cornerRadius: Metrics.controlRadius))
            }
            .buttonStyle(.plain)
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.warningTint, in: .rect(cornerRadius: 16))
    }
}

extension ProviderProfile {
    /// The districts the booking form offers: only the provider's own while they work by district, all of them
    /// (an empty list) once the distance decides.
    var bookingDistricts: [String] { radiusKm == nil ? districts : [] }
}
