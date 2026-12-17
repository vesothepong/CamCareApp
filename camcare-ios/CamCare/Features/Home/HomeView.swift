import SwiftUI

/// Home: a greeting, the search box and the service categories, loaded from the backend.
struct HomeView: View {
    @State private var model = HomeModel()

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 24) {
                VStack(alignment: .leading, spacing: 4) {
                    Text(greeting).font(Fonts.display).foregroundStyle(Palette.ink)
                    Text("What needs fixing at home today?").font(Fonts.body).foregroundStyle(Palette.muted)
                }

                searchBox

                Text("Services").font(Fonts.title).foregroundStyle(Palette.ink)
                content
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationTitle("CamCare")
        .navigationBarTitleDisplayMode(.inline)
        .task { await model.loadIfNeeded() }
        .refreshable { await model.load() }
        .navigationDestination(for: Route.self) { route in
            switch route {
            case .providers(let categoryId, let title):
                ProviderListView(categoryId: categoryId, title: title)
            case .provider(let id):
                ProviderProfileView(providerId: id)
            case .book(let service, let providerName, let districts):
                BookingFormView(service: service, providerName: providerName, districts: districts)
            }
        }
    }

    @Environment(SessionStore.self) private var session

    private var greeting: String {
        if case .signedIn(let me) = session.state, !me.displayName.isEmpty, !me.displayName.hasPrefix("Customer ") {
            let first = me.displayName.split(separator: " ").first.map(String.init) ?? me.displayName
            return String(localized: "Hello, \(first)!")
        }

        return String(localized: "Hello!")
    }

    private var searchBox: some View {
        NavigationLink(value: Route.providers(categoryId: nil, title: "All providers")) {
            HStack(spacing: 10) {
                Image(systemName: "magnifyingglass").foregroundStyle(Palette.muted).accessibilityHidden(true)
                Text("Find a provider near you").font(Fonts.body).foregroundStyle(Palette.muted)
                Spacer()
            }
            .padding(.horizontal, 14)
            .frame(minHeight: Metrics.controlHeight)
            .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
            .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(Palette.border, lineWidth: 1.5))
        }
        .buttonStyle(.plain)
        .accessibilityLabel("Find a provider")
    }

    @ViewBuilder private var content: some View {
        switch model.state {
        case .loading:
            ProgressView().frame(maxWidth: .infinity, minHeight: 160)
        case .failed(let message):
            ErrorStateView(message: message) { Task { await model.load() } }
                .frame(maxWidth: .infinity)
        case .loaded(let categories) where categories.isEmpty:
            Text("No services yet. Check back soon.").font(Fonts.body).foregroundStyle(Palette.muted)
        case .loaded(let categories):
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 12), GridItem(.flexible(), spacing: 12)], spacing: 12) {
                ForEach(categories) { category in
                    NavigationLink(value: Route.providers(categoryId: category.id, title: category.name)) {
                        CategoryTile(category: category)
                    }
                    .buttonStyle(.plain)
                }
            }
        }
    }
}

private struct CategoryTile: View {
    let category: Category

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Image(systemName: CategoryIcon.symbol(for: category.name))
                .font(.system(size: 22, weight: .semibold))
                .foregroundStyle(Palette.primary)
                .frame(width: 44, height: 44)
                .background(Palette.primaryTint, in: .rect(cornerRadius: 12))
                .accessibilityHidden(true)
            Text(category.name)
                .font(Fonts.headline)
                .foregroundStyle(Palette.ink)
                .lineLimit(2)
                .multilineTextAlignment(.leading)
            Text(category.defaultBookingType == .quoteBased ? "Price after inspection" : "Fixed price")
                .font(Fonts.caption)
                .foregroundStyle(Palette.muted)
        }
        .frame(maxWidth: .infinity, minHeight: 132, alignment: .topLeading)
        .padding(16)
        .card()
        .accessibilityElement(children: .combine)
    }
}

/// Categories are created by admins, so icons are chosen from words in the name, with a fallback.
enum CategoryIcon {
    static func symbol(for name: String) -> String {
        let n = name.lowercased()
        if n.hasPrefix("ac ") || n.contains(" ac ") || n.contains("air con") || n.contains("cool") { return "snowflake" }
        if n.contains("plumb") || n.contains("water") || n.contains("pipe") { return "drop" }
        if n.contains("electr") { return "bolt" }
        if n.contains("clean") { return "sparkles" }
        if n.contains("pest") { return "ant" }
        if n.contains("paint") { return "paintbrush" }
        return "wrench.and.screwdriver"
    }
}

@MainActor
@Observable
final class HomeModel {
    enum State: Equatable {
        case loading
        case loaded([Category])
        case failed(String)
    }

    private(set) var state: State = .loading
    private let api: APIClient

    init(api: APIClient? = nil) {
        // `.shared` is resolved here, not as a default value: default values are not on the main actor.
        self.api = api ?? .shared
    }

    func loadIfNeeded() async {
        if case .loaded = state { return }
        await load()
    }

    func load() async {
        if case .loaded = state {} else { state = .loading }
        do throws(APIError) {
            let categories: [Category] = try await api.get("api/v1/categories", query: [URLQueryItem(name: "lang", value: Format.apiLanguage)])
            state = .loaded(categories)
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            state = .failed(error.message)
        }
    }
}

#if DEBUG
#Preview {
    NavigationStack { HomeView() }.environment(SessionStore.preview())
}
#endif
