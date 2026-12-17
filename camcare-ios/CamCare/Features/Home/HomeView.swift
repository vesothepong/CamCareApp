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

                if let job = model.nextJob {
                    NavigationLink {
                        BookingDetailView(booking: job) { updated in model.replace(updated) }
                    } label: {
                        NextJobCard(booking: job)
                    }
                    .buttonStyle(.plain)
                }

                searchBox

                Text("Services").font(Fonts.title).foregroundStyle(Palette.ink)
                content
            }
            .padding(Metrics.screenPadding)
            .animation(.snappy, value: model.nextJob?.id)
        }
        .background(Palette.page)
        .navigationTitle("CamCare")
        .navigationBarTitleDisplayMode(.inline)
        .task {
            // Categories load once; bookings every time Home appears, so the job card is current.
            async let categories: Void = model.loadIfNeeded()
            async let jobs: Void = model.loadJobs()
            _ = await (categories, jobs)
        }
        .refreshable {
            async let categories: Void = model.load()
            async let jobs: Void = model.loadJobs()
            _ = await (categories, jobs)
        }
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

    private static let columns = [GridItem(.flexible(), spacing: 12), GridItem(.flexible(), spacing: 12)]

    private var greeting: String {
        if case .signedIn(let me) = session.state, !me.displayName.isEmpty, !me.displayName.hasPrefix("Customer ") {
            let first = me.displayName.split(separator: " ").first.map(String.init) ?? me.displayName
            return String(localized: "Hello, \(first)!")
        }

        return String(localized: "Hello!")
    }

    private var searchBox: some View {
        NavigationLink(value: Route.providers(categoryId: nil, title: String(localized: "All providers"))) {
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
            SkeletonGroup {
                LazyVGrid(columns: Self.columns, spacing: 12) {
                    ForEach(0..<4, id: \.self) { _ in
                        VStack(alignment: .leading, spacing: 12) {
                            SkeletonBlock(width: 44, height: 44, radius: 12)
                            SkeletonBlock(width: 100, height: 16)
                            SkeletonBlock(width: 70)
                        }
                        .frame(maxWidth: .infinity, minHeight: 132, alignment: .topLeading)
                        .padding(16)
                        .card()
                    }
                }
            }
        case .failed(let message):
            ErrorStateView(message: message) { Task { await model.load() } }
                .frame(maxWidth: .infinity)
        case .loaded(let categories) where categories.isEmpty:
            EmptyStateView(systemImage: "wrench.and.screwdriver", title: "No services yet",
                           message: "Services appear here as soon as providers join. Pull down to check again.")
        case .loaded(let categories):
            LazyVGrid(columns: Self.columns, spacing: 12) {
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

/// The one bold thing on Home: the booking that needs the customer, or the next job coming up, with its step track.
private struct NextJobCard: View {
    let booking: Booking

    private var journey: BookingJourney? { BookingJourney(booking) }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(alignment: .firstTextBaseline) {
                Text(booking.status.needsCustomer ? String(localized: "Needs your answer") : String(localized: "Your next job"))
                    .font(Fonts.app(13, .medium, relativeTo: .subheadline))
                Spacer()
                if let start = booking.scheduledStart {
                    Text(verbatim: "\(CambodiaTime.day(start)), \(CambodiaTime.time(start))")
                        .font(Fonts.app(13, .regular, relativeTo: .subheadline))
                        .lineLimit(1)
                        .minimumScaleFactor(0.85)
                }
            }

            VStack(alignment: .leading, spacing: 2) {
                Text(booking.serviceTitle ?? String(localized: "Booking"))
                    .font(Fonts.app(19, .semibold, relativeTo: .title3))
                if let provider = booking.otherPartyName {
                    Text(provider).font(Fonts.body)
                }
            }

            if let journey {
                JobTrack(journey: journey)
            }

            HStack {
                Text(booking.status.label).font(Fonts.label)
                Spacer()
                Image(systemName: "chevron.right").font(.system(size: 13, weight: .semibold)).accessibilityHidden(true)
            }
        }
        .foregroundStyle(Palette.onPrimary)
        .padding(18)
        .background(Palette.primary, in: .rect(cornerRadius: Metrics.cardRadius))
        .accessibilityElement(children: .combine)
        .accessibilityHint(Text("Opens the booking"))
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
    /// Active bookings, for the job card. Empty if they could not load: Home still works without them.
    private(set) var jobs: [Booking] = []
    private let api: APIClient

    /// The booking to show on Home: one that waits for the customer first, otherwise the soonest one coming up.
    var nextJob: Booking? {
        let active = jobs.filter { !$0.status.isPast && BookingJourney($0) != nil && $0.status != .completed }
        let soonest: (Booking, Booking) -> Bool = { ($0.scheduledStart ?? .distantFuture) < ($1.scheduledStart ?? .distantFuture) }
        return active.filter(\.status.needsCustomer).min(by: soonest) ?? active.min(by: soonest)
    }

    func loadJobs() async {
        if let page: BookingPage = try? await api.get("api/v1/bookings", query: [
            URLQueryItem(name: "pageSize", value: "50"),
            URLQueryItem(name: "lang", value: Format.apiLanguage),
        ]) {
            jobs = page.items
        }
    }

    /// A booking changed on its own screen (paid, confirmed…): show the change here straight away.
    func replace(_ booking: Booking) {
        if let index = jobs.firstIndex(where: { $0.id == booking.id }) { jobs[index] = booking }
    }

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
