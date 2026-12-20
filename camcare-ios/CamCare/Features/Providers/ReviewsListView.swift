import SwiftUI

/// Every review of a provider, newest first, 20 at a time.
struct ReviewsListView: View {
    let providerId: UUID
    let providerName: String

    @State private var items: [Review] = []
    @State private var total = 0
    @State private var page = 0
    @State private var state: LoadState<Void> = .loading
    @State private var loadingMore = false

    var body: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 12) {
                ScreenHeader(title: String(localized: "Reviews"), subtitle: providerName)
                    .padding(.bottom, 4)
                switch state {
                case .loading:
                    SkeletonGroup { VStack(spacing: 12) { ForEach(0..<4, id: \.self) { _ in SkeletonRow() } } }
                case .failed(let message):
                    ErrorStateView(message: message) { Task { await reload() } }.frame(maxWidth: .infinity)
                case .loaded where items.isEmpty:
                    EmptyStateView(systemImage: "star", title: "No reviews yet",
                                   message: "Customers can rate a job once it is finished.")
                case .loaded:
                    Text(total == 1 ? String(localized: "1 review") : String(localized: "\(total) reviews"))
                        .font(Fonts.label).foregroundStyle(Palette.muted)
                    ForEach(items) { review in
                        ReviewCard(review: review)
                            .task { if review == items.last { await loadMore() } }
                    }
                    if loadingMore { ProgressView().frame(maxWidth: .infinity) }
                }
            }
            .padding(.horizontal, Metrics.screenPadding)
            .padding(.top, 8)
            .padding(.bottom, 24)
        }
        .background(Palette.page)
        .toolbar(.hidden, for: .navigationBar)
        .task { if case .loading = state { await reload() } }
        .refreshable { await reload() }
    }

    private func fetch(_ number: Int) async throws(APIError) -> ReviewPage {
        try await APIClient.shared.get("api/v1/providers/\(providerId.uuidString)/reviews", query: [
            URLQueryItem(name: "page", value: String(number)),
            URLQueryItem(name: "pageSize", value: "20"),
            URLQueryItem(name: "lang", value: Format.apiLanguage),
        ])
    }

    private func reload() async {
        do throws(APIError) {
            let first = try await fetch(1)
            items = first.items
            total = first.total
            page = 1
            state = .loaded(())
        } catch {
            if error.isCancelled { return }
            state = .failed(error.message)
        }
    }

    private func loadMore() async {
        guard !loadingMore, items.count < total else { return }
        loadingMore = true
        defer { loadingMore = false }
        if let next = try? await fetch(page + 1) {
            let known = Set(items.map(\.id))
            items += next.items.filter { !known.contains($0.id) }
            total = next.total
            page += 1
        }
    }
}
