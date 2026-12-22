import SwiftUI

/// Providers for a category (or all), who travel to the job address, closest first. Filters for rating and sort order. Loads 20 at a time.
struct ProviderListView: View {
    let title: String

    @State private var model: ProviderListModel
    @State private var showingFilters = false
    @State private var places = JobPlaceStore.shared

    init(categoryId: UUID?, title: String) {
        self.title = title
        _model = State(initialValue: ProviderListModel(categoryId: categoryId))
    }

    var body: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 12) {
                JobPlaceButton()
                filterSummary
                content
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationTitle(title)
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            Button {
                showingFilters = true
            } label: {
                Label("Filters", systemImage: "line.3.horizontal.decrease.circle")
            }
        }
        .sheet(isPresented: $showingFilters) {
            FiltersSheet(filters: model.filters, hasPlace: places.place != nil) { new in
                model.filters = new
                Task { await model.reload() }
            }
            .presentationDetents([.medium, .large])
        }
        .task(id: places.place) { await model.load(near: places.place) }
        .refreshable { await model.reload() }
    }

    private var filterSummary: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                Chip(text: model.sort.label, on: true) { showingFilters = true }
                Chip(text: model.filters.minRating.map { String(localized: "\($0)+ stars") } ?? String(localized: "Any rating"), on: model.filters.minRating != nil) { showingFilters = true }
            }
        }
    }

    @ViewBuilder private var content: some View {
        switch model.state {
        case .loading:
            SkeletonGroup {
                VStack(spacing: 12) { ForEach(0..<4, id: \.self) { _ in SkeletonRow() } }
            }
        case .failed(let message):
            ErrorStateView(message: message) { Task { await model.reload() } }.frame(maxWidth: .infinity)
        case .loaded where model.items.isEmpty && !model.others.isEmpty:
            VStack(alignment: .leading, spacing: 4) {
                Text("Nobody travels to this address yet").font(Fonts.headline).foregroundStyle(Palette.ink)
                Text("These are the closest. Send them a message to ask, or try another address.").font(Fonts.body).foregroundStyle(Palette.muted)
            }
            .padding(.vertical, 8)
            ForEach(model.others) { provider in
                NavigationLink(value: Route.provider(provider.providerId)) { ProviderCard(provider: provider) }
                    .buttonStyle(.plain)
            }
        case .loaded where model.items.isEmpty:
            if model.filters == ProviderFilters() {
                EmptyStateView(systemImage: "person.2.slash", title: "No providers here yet",
                               message: "New providers join every week. Pull down to check again.")
            } else {
                EmptyStateView(systemImage: "line.3.horizontal.decrease.circle", title: "No providers match",
                               message: "Try a lower rating.",
                               actionTitle: "Clear filters") {
                    model.filters = ProviderFilters()
                    Task { await model.reload() }
                }
            }
        case .loaded:
            Text(model.total == 1 ? "1 provider" : "\(model.total) providers")
                .font(Fonts.label).foregroundStyle(Palette.muted)
            ForEach(model.items) { provider in
                NavigationLink(value: Route.provider(provider.providerId)) {
                    ProviderCard(provider: provider)
                }
                .buttonStyle(.plain)
                .task {
                    if provider == model.items.last { await model.loadMore() }
                }
            }
            if model.loadingMore {
                ProgressView().frame(maxWidth: .infinity)
            }
        }
    }
}

struct ProviderCard: View {
    let provider: ProviderSummary

    var body: some View {
        HStack(alignment: .top, spacing: 14) {
            Avatar(name: provider.businessName, size: 56, photoUrl: provider.photoUrl)
            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 6) {
                    Text(provider.businessName).font(Fonts.headline).foregroundStyle(Palette.ink).lineLimit(2)
                    VerifiedBadge()
                }
                RatingLine(average: provider.ratingAvg, count: provider.ratingCount)
                if let away = Format.distance(provider.distanceKm) {
                    Label(away, systemImage: "mappin.and.ellipse").font(Fonts.caption).foregroundStyle(Palette.muted)
                }
                if provider.serves == false {
                    Text("Doesn't travel to your address").font(Fonts.app(12, .medium, relativeTo: .caption)).foregroundStyle(Palette.warning)
                }
                if let reply = Format.response(provider.avgResponseMinutes) {
                    Text(reply).font(Fonts.caption).foregroundStyle(Palette.muted)
                }
                Text(provider.fromPrice.map { String(localized: "From \(Format.money($0, provider.currency ?? "USD"))") } ?? String(localized: "Price after inspection"))
                    .font(Fonts.app(14, .semibold, relativeTo: .subheadline))
                    .foregroundStyle(Palette.primaryDark)
            }
            Spacer(minLength: 0)
            Image(systemName: "chevron.right").foregroundStyle(Palette.muted).accessibilityHidden(true)
        }
        .padding(16)
        .card()
        .accessibilityElement(children: .combine)
        .accessibilityHint("Opens the provider's profile")
    }
}

// MARK: - Filters

struct ProviderFilters: Equatable {
    var minRating: Int?
    /// Nil: closest first when the job address is known, best rated otherwise.
    var sort: ProviderSort?
}

private struct FiltersSheet: View {
    @State var filters: ProviderFilters
    let hasPlace: Bool
    let apply: (ProviderFilters) -> Void
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            Form {
                Picker("Sort by", selection: Binding(get: { filters.sort ?? (hasPlace ? .distance : .rating) }, set: { filters.sort = $0 })) {
                    // "Closest first" needs an address to measure from.
                    ForEach(ProviderSort.allCases.filter { hasPlace || $0 != .distance }) { Text($0.label).tag($0) }
                }
                Picker("Rating", selection: $filters.minRating) {
                    Text("Any rating").tag(Int?.none)
                    ForEach([4, 3], id: \.self) { Text("\($0) stars or more").tag(Int?.some($0)) }
                }
            }
            .font(Fonts.body)
            .navigationTitle("Filters")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Reset") { filters = ProviderFilters() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Show results") {
                        apply(filters)
                        dismiss()
                    }
                }
            }
        }
    }
}

// MARK: - Model

@MainActor
@Observable
final class ProviderListModel {
    enum State: Equatable { case loading, loaded, failed(String) }

    let categoryId: UUID?
    var filters = ProviderFilters()
    private(set) var state: State = .loading
    private(set) var items: [ProviderSummary] = []
    private(set) var total = 0
    /// The closest providers who do not travel to the address, shown when nobody does.
    private(set) var others: [ProviderSummary] = []
    private var place: JobPlace?
    private var loaded = false
    private(set) var loadingMore = false
    private var page = 0
    private let api: APIClient
    private static let pageSize = 20

    init(categoryId: UUID?, api: APIClient? = nil) {
        self.categoryId = categoryId
        // `.shared` is resolved here, not as a default value: default values are not on the main actor.
        self.api = api ?? .shared
    }

    /// The order in use: closest first when there is an address to measure from.
    var sort: ProviderSort {
        if place == nil { return filters.sort.flatMap { $0 == .distance ? nil : $0 } ?? .rating }
        return filters.sort ?? .distance
    }

    /// Loads the first time, and again when the job address changed. Coming back to the list keeps it as it was.
    func load(near new: JobPlace?) async {
        if loaded, new == place { return }
        place = new
        items = []
        others = []
        await reload()
    }

    func reload() async {
        if items.isEmpty { state = .loading }
        do throws(APIError) {
            let first = try await fetch(page: 1)
            items = first.items
            total = first.total
            page = 1
            others = []
            if first.total == 0, place != nil, let far = try? await fetch(page: 1, anywhere: true) {
                others = Array(far.items.filter { $0.serves == false }.prefix(5))
            }
            loaded = true
            state = .loaded
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            state = .failed(error.message)
        }
    }

    func loadMore() async {
        guard state == .loaded, !loadingMore, items.count < total else { return }
        loadingMore = true
        defer { loadingMore = false }
        do throws(APIError) {
            let next = try await fetch(page: page + 1)
            let known = Set(items.map(\.id))
            items += next.items.filter { !known.contains($0.id) }
            total = next.total
            page += 1
        } catch {
            // The list stays as it is; scrolling to the end again tries once more.
        }
    }

    private func fetch(page: Int, anywhere: Bool = false) async throws(APIError) -> ProviderPage {
        var query = [
            URLQueryItem(name: "sort", value: sort.rawValue),
            URLQueryItem(name: "page", value: String(page)),
            URLQueryItem(name: "pageSize", value: String(Self.pageSize)),
        ]
        if let categoryId { query.append(URLQueryItem(name: "categoryId", value: categoryId.uuidString)) }
        if let place { query += place.searchQuery }
        if anywhere { query.append(URLQueryItem(name: "anywhere", value: "true")) }
        if let minRating = filters.minRating { query.append(URLQueryItem(name: "minRating", value: String(minRating))) }
        return try await api.get("api/v1/providers", query: query)
    }
}
