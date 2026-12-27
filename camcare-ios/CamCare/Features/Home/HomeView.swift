import SwiftUI

/// Home: a greeting, the next job, a search for what needs fixing, the services, and the best-rated providers.
struct HomeView: View {
    @State private var model = HomeModel()
    @State private var search = ""
    @State private var places = JobPlaceStore.shared
    @FocusState private var searchFocused: Bool
    @Environment(SessionStore.self) private var session
    @Environment(TabRouter.self) private var router

    private static let columns = [GridItem(.flexible(), spacing: 12), GridItem(.flexible(), spacing: 12)]

    private var query: String { search.trimmingCharacters(in: .whitespacesAndNewlines) }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                header

                if query.isEmpty { JobPlaceButton() }

                if query.isEmpty, let job = model.nextJob {
                    NavigationLink {
                        if let groupId = job.requestGroupId, !job.isChosen, job.status != .paymentPending {
                            PriceRequestView(groupId: groupId)
                        } else {
                            BookingDetailView(booking: job) { updated in model.replace(updated) }
                        }
                    } label: {
                        NextJobCard(booking: job)
                    }
                    .buttonStyle(.plain)
                    .transition(.opacity)
                }

                searchField

                if query.isEmpty {
                    Text("Services").font(Fonts.app(18, .semibold, relativeTo: .title3)).foregroundStyle(Palette.ink)
                        .padding(.top, 4)
                    content
                    topRated
                } else {
                    searchResults
                }
            }
            .padding(.horizontal, Metrics.screenPadding)
            .padding(.top, 8)
            .padding(.bottom, 24)
            .animation(.snappy, value: model.nextJob?.id)
        }
        .scrollDismissesKeyboard(.interactively)
        .background(Palette.page)
        .toolbar(.hidden, for: .navigationBar)
        .task {
            // Categories and top providers load once; bookings every time Home appears, so the job card is current.
            // A guest has no bookings: only what anyone can browse loads.
            async let categories: Void = model.loadIfNeeded()
            async let jobs: Void = loadJobs()
            _ = await (categories, jobs)
        }
        // Again for every new job address: the closest providers change with it.
        .task(id: places.place) { await model.loadTopRated(near: places.place) }
        .refreshable {
            async let categories: Void = model.load()
            async let jobs: Void = loadJobs()
            async let top: Void = model.loadTopRated(near: places.place)
            _ = await (categories, jobs, top)
        }
        .routeDestinations()
    }

    // MARK: Header

    private var signedIn: Bool {
        if case .signedIn = session.state { true } else { false }
    }

    private func loadJobs() async {
        if signedIn { await model.loadJobs() }
    }

    private var firstName: String? {
        if case .signedIn(let me) = session.state, !me.displayName.isEmpty, !me.displayName.hasPrefix("Customer ") {
            return me.displayName.split(separator: " ").first.map(String.init) ?? me.displayName
        }
        return nil
    }

    private var partOfDay: String {
        let hour = CambodiaTime.calendar.component(.hour, from: .now)
        if hour < 12 { return String(localized: "Good morning,") }
        if hour < 17 { return String(localized: "Good afternoon,") }
        return String(localized: "Good evening,")
    }

    private var header: some View {
        HStack(alignment: .center) {
            VStack(alignment: .leading, spacing: 0) {
                Text(partOfDay).font(Fonts.app(14, .regular, relativeTo: .subheadline)).foregroundStyle(Palette.muted)
                Text(firstName ?? String(localized: "Welcome to CamCare"))
                    .font(Fonts.app(24, .semibold, relativeTo: .largeTitle))
                    .foregroundStyle(Palette.ink)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
            }
            .accessibilityElement(children: .combine)
            .accessibilityAddTraits(.isHeader)
            Spacer(minLength: 12)
            if signedIn {
                AlertBellButton()
            }
            Button {
                router.tab = .profile
            } label: {
                Avatar(name: firstName ?? "?", size: 44)
            }
            .buttonStyle(.plain)
            .accessibilityLabel("Your profile")
        }
    }

    // MARK: Search

    private var searchField: some View {
        HStack(spacing: 10) {
            Image(systemName: "magnifyingglass").foregroundStyle(Palette.muted).accessibilityHidden(true)
            TextField("AC leaking, a broken tap…", text: $search)
                .font(Fonts.body)
                .foregroundStyle(Palette.ink)
                .focused($searchFocused)
                .submitLabel(.search)
                .accessibilityLabel("Search for a service")
            if !search.isEmpty {
                Button {
                    search = ""
                    searchFocused = false
                } label: {
                    Image(systemName: "xmark.circle.fill").foregroundStyle(Palette.muted)
                        .frame(width: 44, height: 44)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Clear search")
            }
        }
        .padding(.leading, 16)
        .padding(.trailing, search.isEmpty ? 16 : 0)
        .frame(height: 50)
        .background(Palette.surface, in: .rect(cornerRadius: 16))
        .overlay(RoundedRectangle(cornerRadius: 16).stroke(searchFocused ? Palette.primary : Palette.cardStroke, lineWidth: searchFocused ? 1.5 : 1))
        .shadow(color: Palette.cardShadow, radius: 7, y: 4)
    }

    @ViewBuilder private var searchResults: some View {
        let categories: [Category] = if case .loaded(let all) = model.state { all } else { [] }
        let found = ServiceSearch.matches(query, in: categories)
        VStack(spacing: 0) {
            if found.isEmpty {
                Text("No service matches “\(query)”.")
                    .font(Fonts.body).foregroundStyle(Palette.muted)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(16)
            }
            ForEach(found) { category in
                NavigationLink(value: Route.providers(categoryId: category.id, title: category.name)) {
                    HStack(spacing: 12) {
                        ServiceIcon(kind: .init(categoryName: category.name), size: 26)
                            .frame(width: 40, height: 40)
                            .background(Palette.primaryTint, in: .rect(cornerRadius: 12))
                        Text(category.name).font(Fonts.headline).foregroundStyle(Palette.ink)
                        Spacer()
                        Image(systemName: "chevron.right").font(.system(size: 13, weight: .semibold)).foregroundStyle(Palette.muted)
                            .accessibilityHidden(true)
                    }
                    .padding(.horizontal, 16)
                    .frame(minHeight: 60)
                    .contentShape(.rect)
                }
                .buttonStyle(.plain)
                Divider().padding(.leading, 68)
            }
            NavigationLink(value: Route.providers(categoryId: nil, title: String(localized: "All providers"))) {
                HStack {
                    Text("See all providers").font(Fonts.label).foregroundStyle(Palette.primaryDark)
                    Spacer()
                }
                .padding(.horizontal, 16)
                .frame(minHeight: 52)
                .contentShape(.rect)
            }
            .buttonStyle(.plain)
        }
        .card()
    }

    // MARK: Services

    @ViewBuilder private var content: some View {
        switch model.state {
        case .loading:
            SkeletonGroup {
                LazyVGrid(columns: Self.columns, spacing: 12) {
                    ForEach(0..<4, id: \.self) { _ in
                        VStack(alignment: .leading, spacing: 12) {
                            SkeletonBlock(width: 48, height: 48, radius: 14)
                            Spacer(minLength: 0)
                            SkeletonBlock(width: 100, height: 15)
                            SkeletonBlock(width: 70)
                        }
                        .frame(maxWidth: .infinity, minHeight: 120, alignment: .topLeading)
                        .padding(14)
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

    // MARK: Top rated

    @ViewBuilder private var topRated: some View {
        if !model.topRated.isEmpty {
            HStack(alignment: .firstTextBaseline) {
                Text(places.place == nil ? "Top rated" : "Closest to you").font(Fonts.app(18, .semibold, relativeTo: .title3)).foregroundStyle(Palette.ink)
                Spacer()
                NavigationLink(value: Route.providers(categoryId: nil, title: String(localized: "All providers"))) {
                    Text("See all").font(Fonts.app(14, .medium, relativeTo: .subheadline)).foregroundStyle(Palette.primaryDark)
                        .frame(minHeight: 44)
                }
                .buttonStyle(.plain)
            }
            .padding(.top, 4)

            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 12) {
                    ForEach(model.topRated) { provider in
                        NavigationLink(value: Route.provider(provider.providerId)) {
                            TopProviderCard(provider: provider)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(.vertical, 10)
            }
            .contentMargins(.horizontal, Metrics.screenPadding, for: .scrollContent)
            .scrollClipDisabled()
            .padding(.horizontal, -Metrics.screenPadding)
            .padding(.top, -14)
        }
    }
}

/// A small provider card for the row of providers on Home.
private struct TopProviderCard: View {
    let provider: ProviderSummary

    var body: some View {
        HStack(spacing: 10) {
            Avatar(name: provider.businessName, size: 44, letters: 2, photoUrl: provider.photoUrl)
            VStack(alignment: .leading, spacing: 1) {
                Text(provider.businessName).font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.ink).lineLimit(1)
                Text(provider.fromPrice.map { String(localized: "From \(Format.money($0, provider.currency ?? "USD"))") } ?? String(localized: "Price on request"))
                    .font(Fonts.caption).foregroundStyle(Palette.muted).lineLimit(1)
                if let away = Format.distance(provider.distanceKm) {
                    Text(away).font(Fonts.caption).foregroundStyle(Palette.muted).lineLimit(1)
                }
                if provider.ratingCount > 0 {
                    HStack(spacing: 4) {
                        Image(systemName: "star.fill").font(.system(size: 11)).foregroundStyle(Palette.star).accessibilityHidden(true)
                        Text("\(provider.ratingAvg.formatted(.number.precision(.fractionLength(1)))) (\(provider.ratingCount) reviews)")
                            .font(Fonts.caption).foregroundStyle(Palette.ink).lineLimit(1)
                    }
                } else {
                    Text("New on CamCare").font(Fonts.caption).foregroundStyle(Palette.muted)
                }
            }
            Spacer(minLength: 0)
        }
        .padding(12)
        .frame(width: 214, alignment: .leading)
        .background(Palette.surface, in: .rect(cornerRadius: 18))
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(Palette.cardStroke, lineWidth: 1))
        .shadow(color: Palette.cardShadow, radius: 7, y: 4)
        .accessibilityElement(children: .combine)
        .accessibilityHint("Opens the provider's page")
    }
}

/// Finds services from what the customer types: the category name, or everyday words ("leak", "tap", "light").
enum ServiceSearch {
    private static let words: [String: [String]] = [
        "ac": ["ac", "air", "aircon", "cool", "cold", "hot", "leak", "drip", "noise", "ម៉ាស៊ីនត្រជាក់", "ត្រជាក់"],
        "plumbing": ["tap", "pipe", "leak", "water", "toilet", "sink", "drain", "shower", "pump", "tank", "ទឹក", "បំពង់", "បង្គន់"],
        "electrical": ["light", "lamp", "bulb", "switch", "socket", "plug", "power", "wire", "fuse", "fan", "electric", "ភ្លើង", "អគ្គិសនី"],
        "cleaning": ["clean", "dust", "sofa", "mop", "floor", "house", "kitchen", "សម្អាត"],
    ]

    static func matches(_ query: String, in categories: [Category]) -> [Category] {
        let q = query.lowercased()
        let typed = q.split(whereSeparator: { !$0.isLetter && !$0.isNumber }).map(String.init).filter { $0.count >= 2 }
        return categories.filter { category in
            let name = category.name.lowercased()
            if name.contains(q) { return true }
            let key: String? = switch ServiceIcon.Kind(categoryName: category.name) {
            case .airConditioner: "ac"
            case .plumbing: "plumbing"
            case .electrical: "electrical"
            case .cleaning: "cleaning"
            case .symbol: nil
            }
            let known = key.flatMap { words[$0] } ?? []
            return typed.contains { word in
                name.split(separator: " ").contains { $0.hasPrefix(word) } || known.contains { $0.hasPrefix(word) || word.hasPrefix($0) }
            }
        }
    }
}

/// The one bold thing on Home: the booking that needs the customer, or the next job coming up, with its step track.
private struct NextJobCard: View {
    let booking: Booking

    private var journey: BookingJourney? { BookingJourney(booking) }

    /// "Paid. They come at 09:00." reads better than the bare status once the job is paid.
    private var statusLine: String {
        if booking.status == .paid, let start = booking.scheduledStart {
            return String(localized: "Paid. They come at \(CambodiaTime.time(start)).")
        }
        return booking.status.label
    }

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
                Text(statusLine).font(Fonts.app(14, .medium, relativeTo: .subheadline))
                Spacer()
                Image(systemName: "chevron.right").font(.system(size: 13, weight: .semibold)).accessibilityHidden(true)
            }
        }
        .foregroundStyle(Palette.onPrimary)
        .padding(.horizontal, 18)
        .padding(.vertical, 16)
        .background(Palette.primary, in: .rect(cornerRadius: 22))
        .accessibilityElement(children: .combine)
        .accessibilityHint(Text("Opens the booking"))
    }
}

private struct CategoryTile: View {
    let category: Category

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            ServiceIcon(kind: .init(categoryName: category.name), size: 32)
                .frame(width: 48, height: 48)
                .background(Palette.primaryTint, in: .rect(cornerRadius: 14))
            Spacer(minLength: 10)
            Text(category.name)
                .font(Fonts.app(15, .semibold, relativeTo: .headline))
                .foregroundStyle(Palette.ink)
                .lineLimit(2)
                .multilineTextAlignment(.leading)
            Text(category.defaultBookingType == .quoteBased ? "Price on request" : "Fixed price")
                .font(Fonts.caption)
                .foregroundStyle(Palette.muted)
        }
        .frame(maxWidth: .infinity, minHeight: 120, alignment: .topLeading)
        .padding(14)
        .card()
        .accessibilityElement(children: .combine)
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
    /// The closest (or best-rated) providers across all services. Empty hides the row.
    private(set) var topRated: [ProviderSummary] = []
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

    /// The closest providers who travel to the job address, or the best rated while there is none.
    func loadTopRated(near place: JobPlace?) async {
        let sort: ProviderSort = place == nil ? .rating : .distance
        if let page: ProviderPage = try? await api.get("api/v1/providers", query: [
            URLQueryItem(name: "sort", value: sort.rawValue),
            URLQueryItem(name: "page", value: "1"),
            URLQueryItem(name: "pageSize", value: "10"),
        ] + (place?.searchQuery ?? [])), !Task.isCancelled {
            topRated = page.items
        }
    }

    func load() async {
        if case .loaded = state {} else { state = .loading }
        do throws(APIError) {
            let categories: [Category] = try await api.get("api/v1/categories", query: [URLQueryItem(name: "lang", value: Format.apiLanguage)])
            state = .loaded(categories)
            CategoryDirectory.store(categories)
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            state = .failed(error.message)
        }
    }
}

#if DEBUG
#Preview {
    NavigationStack { HomeView() }.environment(SessionStore.preview()).environment(TabRouter())
}
#endif
