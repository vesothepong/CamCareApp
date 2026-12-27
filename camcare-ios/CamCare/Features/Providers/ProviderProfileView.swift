import SwiftUI

/// A provider's public page: who they are and how they are rated, their services with prices, and the newest reviews.
struct ProviderProfileView: View {
    let providerId: UUID

    @State private var state: LoadState<ProviderProfile> = .loading
    @State private var asking = false
    @State private var categoryNames: [UUID: String] = [:]
    @State private var viewing: WorkPhotoViewer.Start?
    @State private var showingChecks = false
    @State private var places = JobPlaceStore.shared
    @State private var reach: ProviderReach?

    private var profile: ProviderProfile? {
        if case .loaded(let p) = state { p } else { nil }
    }

    var body: some View {
        GeometryReader { geo in
            ScrollView {
                VStack(alignment: .leading, spacing: 0) {
                    band(topInset: geo.safeAreaInsets.top)
                    switch state {
                    case .loading:
                        SkeletonGroup {
                            VStack(alignment: .leading, spacing: 14) {
                                SkeletonBlock(width: 76, height: 76, radius: 38)
                                SkeletonBlock(width: 200, height: 24)
                                SkeletonBlock(height: 64, radius: 18)
                                ForEach(0..<2, id: \.self) { _ in SkeletonRow() }
                            }
                        }
                        .padding(.horizontal, Metrics.screenPadding)
                        .padding(.top, -38)
                    case .failed(let message):
                        ErrorStateView(message: message) { Task { await load() } }
                            .frame(maxWidth: .infinity)
                            .padding(.top, 24)
                    case .loaded(let p):
                        content(p)
                            .padding(.horizontal, Metrics.screenPadding)
                            .padding(.top, -44)
                            .padding(.bottom, 24)
                    }
                }
            }
            .ignoresSafeArea(edges: .top)
            .animation(.easeOut(duration: 0.2), value: showingChecks)
        }
        .background(Palette.page)
        .toolbar(.hidden, for: .navigationBar)
        .bottomActionBar(isPresented: profile != nil) {
            if let p = profile { actions(p) }
        }
        .navigationDestination(isPresented: $asking) {
            if let p = profile {
                ChatView(opener: .provider(providerId, title: p.businessName))
            }
        }
        .task {
            categoryNames = CategoryDirectory.names
            if case .loading = state { await load() }
        }
        .refreshable { await load() }
        .task(id: places.place) {
            guard let place = places.place else { reach = nil; return }
            let answer = await ProviderReach.check(providerId, pin: place.pin, district: place.district)
            if !Task.isCancelled { reach = answer }
        }
        .fullScreenCover(item: $viewing) { start in
            WorkPhotoViewer(photos: profile?.workPhotos ?? [], start: start)
        }
    }

    // MARK: Header band

    private var mainKind: ServiceIcon.Kind {
        guard let id = profile?.services.first?.categoryId, let name = categoryNames[id] else { return .airConditioner }
        return ServiceIcon.Kind(categoryName: name)
    }

    private func band(topInset: CGFloat) -> some View {
        ZStack(alignment: .topLeading) {
            Palette.primaryTint
            ServiceIcon(kind: mainKind, size: 140, tint: Palette.primaryBorder, showsAccent: false)
                .opacity(profile == nil ? 0 : 0.7)
                .frame(maxWidth: .infinity, alignment: .trailing)
                .padding(.trailing, -8)
                .padding(.top, topInset + 20)
            BackCircleButton()
                .padding(.leading, Metrics.screenPadding)
                .padding(.top, topInset + 6)
        }
        .frame(height: topInset + 104)
    }

    // MARK: Content

    private func content(_ p: ProviderProfile) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            VStack(alignment: .leading, spacing: 6) {
                Avatar(name: p.businessName, size: 68, letters: 2, filled: true, photoUrl: p.photoUrl)
                    .padding(4)
                    .background(Palette.page, in: .circle)
                Text(p.businessName)
                    .font(Fonts.app(24, .semibold, relativeTo: .largeTitle))
                    .foregroundStyle(Palette.ink)
                    .accessibilityAddTraits(.isHeader)
                FlowLayout(spacing: 8) {
                    Button { showingChecks.toggle() } label: {
                        Label("Verified provider", systemImage: "checkmark.seal.fill")
                            .font(Fonts.app(12, .medium, relativeTo: .caption))
                            .foregroundStyle(Palette.success)
                            .padding(.horizontal, 10)
                            .padding(.vertical, 4)
                            .frame(minHeight: 28)
                            .background(Palette.successTint, in: .capsule)
                    }
                    .buttonStyle(.plain)
                    .accessibilityHint(Text("Shows what CamCare checked"))
                    if let summary = summary(p) {
                        Text(summary).font(Fonts.app(13, .regular, relativeTo: .subheadline)).foregroundStyle(Palette.muted)
                    }
                }
            }

            if showingChecks {
                VerifiedChecks(documents: p.checkedDocuments ?? [], since: p.verifiedSince)
                    .transition(.opacity.combined(with: .move(edge: .top)))
            }

            stats(p)

            if let reach, !reach.serves {
                OutsideAreaCard(providerName: p.businessName, categoryId: p.services.first?.categoryId)
            }

            if let bio = p.bio, !bio.isEmpty {
                Text(bio).font(Fonts.body).foregroundStyle(Palette.ink)
            }
            if let reply = Format.response(p.avgResponseMinutes) {
                Label(reply, systemImage: "clock").font(Fonts.caption).foregroundStyle(Palette.muted)
            }

            if let photos = p.workPhotos, !photos.isEmpty {
                workPhotos(photos)
            }

            Text("Services").font(Fonts.app(18, .semibold, relativeTo: .title3)).foregroundStyle(Palette.ink)
                .padding(.top, 4)
            if p.services.isEmpty {
                Text("No services listed yet.").font(Fonts.body).foregroundStyle(Palette.muted)
            }
            ForEach(p.services) { service in
                ServiceRow(service: service, providerName: p.businessName, districts: p.bookingDistricts)
            }

            reviews(p)
        }
    }

    /// Photos of past work in a row that scrolls sideways; a tap opens them full screen.
    private func workPhotos(_ photos: [ProviderPhoto]) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Past work").font(Fonts.app(18, .semibold, relativeTo: .title3)).foregroundStyle(Palette.ink)
                .accessibilityAddTraits(.isHeader)
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 10) {
                    ForEach(Array(photos.enumerated()), id: \.element.id) { index, photo in
                        Button { viewing = WorkPhotoViewer.Start(index: index) } label: {
                            AsyncImage(url: photo.url) { phase in
                                if case .success(let image) = phase {
                                    image.resizable().scaledToFill()
                                } else {
                                    Palette.primaryTint
                                }
                            }
                            .frame(width: 132, height: 132)
                            .clipShape(.rect(cornerRadius: 14))
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel(photo.caption.map { Text($0) } ?? Text("Work photo \(index + 1) of \(photos.count)"))
                        .accessibilityHint(Text("Opens the photo full screen"))
                    }
                }
                .padding(.horizontal, Metrics.screenPadding)
            }
            .padding(.horizontal, -Metrics.screenPadding)
        }
        .padding(.top, 4)
    }

    /// "AC repair, About 2 km away"
    private func summary(_ p: ProviderProfile) -> String? {
        var seen = Set<UUID>()
        let categories = p.services.compactMap { s -> String? in
            guard seen.insert(s.categoryId).inserted else { return nil }
            return categoryNames[s.categoryId]
        }
        let place: String? = if let away = Format.distance(reach?.distanceKm) { away } else if let radius = p.radiusKm {
            String(localized: "Travels up to \(radius) km")
        } else { districtSummary(p) }
        let parts = [categories.prefix(2).joined(separator: ", "), place ?? ""].filter { !$0.isEmpty }
        return parts.isEmpty ? nil : parts.joined(separator: ", ")
    }

    /// For providers who still work by district: "Toul Kork and 5 more districts"
    private func districtSummary(_ p: ProviderProfile) -> String? {
        switch p.districts.count {
        case 0: nil
        case 1: p.districts[0]
        case 2: String(localized: "\(p.districts[0]) and \(p.districts[1])")
        default: String(localized: "\(p.districts[0]) and \(p.districts.count - 1) more districts")
        }
    }

    private func stats(_ p: ProviderProfile) -> some View {
        HStack(spacing: 0) {
            Stat(value: p.ratingCount == 0 ? String(localized: "New") : p.ratingAvg.formatted(.number.precision(.fractionLength(1))),
                 label: p.ratingCount == 0 ? String(localized: "No reviews yet") : String(localized: "\(p.ratingCount) reviews"),
                 star: p.ratingCount > 0)
            Divider().frame(height: 36)
            Stat(value: "\(p.completedJobs ?? 0)", label: (p.completedJobs ?? 0) == 1 ? String(localized: "job done") : String(localized: "jobs done"))
            Divider().frame(height: 36)
            Stat(value: Self.tenure(since: p.verifiedSince), label: String(localized: "on CamCare"))
        }
        .padding(.vertical, 12)
        .background(Palette.surface, in: .rect(cornerRadius: 18))
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(Palette.cardStroke, lineWidth: 1))
        .shadow(color: Palette.cardShadow, radius: 7, y: 4)
    }

    /// How long the provider has been verified: "New", "5 months", "2 years".
    static func tenure(since: Date?, now: Date = .now) -> String {
        guard let since else { return String(localized: "New") }
        let parts = CambodiaTime.calendar.dateComponents([.year, .month], from: since, to: now)
        let years = parts.year ?? 0, months = parts.month ?? 0
        if years >= 1 { return years == 1 ? String(localized: "1 year") : String(localized: "\(years) years") }
        if months >= 1 { return months == 1 ? String(localized: "1 month") : String(localized: "\(months) months") }
        return String(localized: "New")
    }

    @ViewBuilder private func reviews(_ p: ProviderProfile) -> some View {
        let shown = p.recentReviews ?? []
        HStack(alignment: .firstTextBaseline) {
            Text("Reviews").font(Fonts.app(18, .semibold, relativeTo: .title3)).foregroundStyle(Palette.ink)
            Spacer()
            if p.ratingCount > shown.count {
                NavigationLink(value: Route.reviews(providerId: p.providerId, providerName: p.businessName)) {
                    Text("See all \(p.ratingCount)").font(Fonts.app(14, .medium, relativeTo: .subheadline)).foregroundStyle(Palette.primaryDark)
                        .frame(minHeight: 44)
                }
                .buttonStyle(.plain)
            }
        }
        .padding(.top, 4)
        if shown.isEmpty {
            Text("No reviews yet. Customers can rate a job once it is finished.")
                .font(Fonts.body).foregroundStyle(Palette.muted)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(14)
                .background(Palette.surface, in: .rect(cornerRadius: 18))
        }
        ForEach(shown) { ReviewCard(review: $0) }
    }

    // MARK: Bottom bar

    private func actions(_ p: ProviderProfile) -> some View {
        HStack(spacing: 10) {
            Button { asking = true } label: {
                Label("Message", systemImage: "bubble.left")
            }
            .buttonStyle(.tinted)
            .fixedSize()
            if let main = p.services.first(where: { $0.bookingType == .fixedPrice }) ?? p.services.first {
                NavigationLink(value: Route.book(main, providerName: p.businessName, districts: p.bookingDistricts)) {
                    Text(main.bookingType == .quoteBased ? String(localized: "Ask for a price") : String(localized: "Book \(main.title)"))
                        .lineLimit(1)
                        .minimumScaleFactor(0.8)
                }
                .buttonStyle(.primary)
            }
        }
    }

    private func load() async {
        do throws(APIError) {
            let profile: ProviderProfile = try await APIClient.shared.get(
                "api/v1/providers/\(providerId.uuidString)", query: [URLQueryItem(name: "lang", value: Format.apiLanguage)])
            state = .loaded(profile)
            await CategoryDirectory.loadIfNeeded()
            categoryNames = CategoryDirectory.names
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            state = .failed(error.message)
        }
    }
}

private struct Stat: View {
    let value: String
    let label: String
    var star = false

    var body: some View {
        VStack(spacing: 1) {
            HStack(spacing: 4) {
                if star {
                    Image(systemName: "star.fill").font(.system(size: 14)).foregroundStyle(Palette.star).accessibilityHidden(true)
                }
                Text(value).font(Fonts.app(18, .semibold, relativeTo: .headline)).foregroundStyle(Palette.ink)
                    .lineLimit(1).minimumScaleFactor(0.7)
            }
            Text(label).font(Fonts.caption).foregroundStyle(Palette.muted).lineLimit(1).minimumScaleFactor(0.8)
        }
        .frame(maxWidth: .infinity)
        .accessibilityElement(children: .combine)
    }
}

private struct ServiceRow: View {
    let service: ServiceInfo
    let providerName: String
    let districts: [String]

    private var isQuote: Bool { service.bookingType == .quoteBased }

    private var subtitle: String {
        if isQuote { return String(localized: "Send a photo, get a price") }
        if let length = Format.duration(service.durationMinutes) { return String(localized: "About \(length), fixed price") }
        return String(localized: "Fixed price")
    }

    var body: some View {
        HStack(alignment: .center, spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text(service.title).font(Fonts.app(15, .semibold, relativeTo: .headline)).foregroundStyle(Palette.ink)
                Text(subtitle).font(Fonts.app(13, .regular, relativeTo: .subheadline)).foregroundStyle(Palette.muted)
                if service.instantBooking == true {
                    Label("Book instantly, no waiting", systemImage: "bolt.fill")
                        .font(Fonts.app(13, .medium, relativeTo: .subheadline)).foregroundStyle(Palette.primaryDark)
                }
                if let description = service.description, !description.isEmpty {
                    Text(description).font(Fonts.caption).foregroundStyle(Palette.muted).lineLimit(2)
                }
                if let price = service.basePrice, !isQuote {
                    Text(Format.money(price, service.currency))
                        .font(Fonts.app(16, .semibold, relativeTo: .headline)).foregroundStyle(Palette.ink)
                        .padding(.top, 2)
                }
            }
            Spacer(minLength: 8)
            NavigationLink(value: Route.book(service, providerName: providerName, districts: districts)) {
                Text(isQuote ? String(localized: "Ask for a price") : String(localized: "Book"))
                    .font(Fonts.app(14, .semibold, relativeTo: .subheadline))
                    .padding(.horizontal, isQuote ? 14 : 18)
                    .frame(minHeight: 44)
                    .foregroundStyle(isQuote ? Palette.primaryDark : Palette.onPrimary)
                    .background(isQuote ? Palette.primaryTint : Palette.primary, in: .rect(cornerRadius: Metrics.controlRadius))
            }
            .buttonStyle(.plain)
            .accessibilityLabel(isQuote ? Text("Ask for a price for \(service.title)") : Text("Book \(service.title)"))
        }
        .padding(14)
        .background(Palette.surface, in: .rect(cornerRadius: 18))
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(Palette.cardStroke, lineWidth: 1))
        .shadow(color: Palette.cardShadow, radius: 7, y: 4)
    }
}

/// One review: the short name, the stars as a number, what they wrote, and which job and when.
struct ReviewCard: View {
    let review: Review

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text(review.authorName).font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.ink)
                Spacer()
                Text(verbatim: "\(review.rating).0")
                    .font(Fonts.app(13, .medium, relativeTo: .subheadline))
                    .foregroundStyle(Palette.warning)
                    .padding(.horizontal, 8)
                    .padding(.vertical, 2)
                    .background(Palette.warningTint, in: .capsule)
                    .accessibilityLabel(Text("\(review.rating) out of 5 stars"))
            }
            ReviewReasonsRow(reasons: review.reasons)
            if let comment = review.comment, !comment.isEmpty {
                Text(comment).font(Fonts.app(14, .regular, relativeTo: .body)).foregroundStyle(Palette.ink).lineSpacing(2)
            }
            Text(verbatim: "\(review.serviceTitle), \(review.createdAt.formatted(Date.RelativeFormatStyle(presentation: .named, locale: AppLanguage.current.locale)))")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.surface, in: .rect(cornerRadius: 18))
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(Palette.cardStroke, lineWidth: 1))
        .shadow(color: Palette.cardShadow, radius: 7, y: 4)
        .accessibilityElement(children: .combine)
    }
}

/// Loading, loaded or failed: the three states of a screen that fetches one thing.
enum LoadState<Value> {
    case loading
    case loaded(Value)
    case failed(String)
}


/// What "verified" means: CamCare checked these documents before the provider could take bookings.
private struct VerifiedChecks: View {
    let documents: [String]
    let since: Date?

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Checked by CamCare").font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.ink)
            ForEach(documents.isEmpty ? ["identity"] : documents, id: \.self) { doc in
                Label { Text(Self.label(doc)) } icon: { Image(systemName: "checkmark.circle.fill").foregroundStyle(Palette.success) }
                    .font(Fonts.app(14, .regular, relativeTo: .body)).foregroundStyle(Palette.ink)
            }
            if let since {
                Text("Approved \(since.formatted(Date.FormatStyle(date: .long, time: .omitted, locale: AppLanguage.current.locale)))")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            Text("Every job is paid through CamCare, so your money is safe until the job is done.")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.successTint.opacity(0.6), in: .rect(cornerRadius: 18))
        .accessibilityElement(children: .combine)
    }

    static func label(_ doc: String) -> String {
        switch doc {
        case "national_id", "identity": String(localized: "National ID")
        case "certificate_or_reference": String(localized: "Certificate or client reference")
        case "business_license": String(localized: "Business licence")
        default: String(localized: "A document of their trade")
        }
    }
}

/// Work photos full screen, swiped through one by one, with the caption under each.
struct WorkPhotoViewer: View {
    struct Start: Identifiable { let index: Int; var id: Int { index } }

    let photos: [ProviderPhoto]
    @State private var selection: Int
    @Environment(\.dismiss) private var dismiss

    init(photos: [ProviderPhoto], start: Start) {
        self.photos = photos
        _selection = State(initialValue: start.index)
    }

    var body: some View {
        ZStack(alignment: .topTrailing) {
            Color.black.ignoresSafeArea()
            TabView(selection: $selection) {
                ForEach(Array(photos.enumerated()), id: \.element.id) { index, photo in
                    VStack(spacing: 12) {
                        AsyncImage(url: photo.url) { phase in
                            switch phase {
                            case .success(let image): image.resizable().scaledToFit()
                            case .failure: Image(systemName: "photo").font(.largeTitle).foregroundStyle(.white.opacity(0.6))
                            default: ProgressView().tint(.white)
                            }
                        }
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                        if let caption = photo.caption {
                            Text(caption).font(Fonts.body).foregroundStyle(.white).multilineTextAlignment(.center).padding(.horizontal, 24)
                        }
                    }
                    .padding(.bottom, 40)
                    .tag(index)
                    .accessibilityElement(children: .combine)
                    .accessibilityLabel(photo.caption.map { Text($0) } ?? Text("Work photo \(index + 1) of \(photos.count)"))
                }
            }
            .tabViewStyle(.page(indexDisplayMode: photos.count > 1 ? .always : .never))
            Button { dismiss() } label: {
                Image(systemName: "xmark").font(.system(size: 17, weight: .semibold)).foregroundStyle(.white)
                    .frame(width: 44, height: 44).background(.white.opacity(0.18), in: .circle)
            }
            .padding(16)
            .accessibilityLabel(Text("Close"))
        }
    }
}
