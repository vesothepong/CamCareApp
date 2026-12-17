import SwiftUI

/// A provider's public page: who they are, where they work, and their services with prices.
struct ProviderProfileView: View {
    let providerId: UUID

    @State private var state: LoadState<ProviderProfile> = .loading
    @State private var asking = false

    var body: some View {
        ScrollView {
            switch state {
            case .loading:
                SkeletonGroup {
                    VStack(alignment: .leading, spacing: 16) {
                        HStack(spacing: 14) {
                            SkeletonBlock(width: 72, height: 72, radius: 36)
                            VStack(alignment: .leading, spacing: 8) {
                                SkeletonBlock(width: 170, height: 20)
                                SkeletonBlock(width: 110)
                            }
                        }
                        SkeletonBlock(height: 60, radius: 12)
                        ForEach(0..<2, id: \.self) { _ in SkeletonRow() }
                    }
                    .padding(Metrics.screenPadding)
                }
            case .failed(let message):
                ErrorStateView(message: message) { Task { await load() } }.frame(maxWidth: .infinity)
            case .loaded(let profile):
                profileContent(profile)
            }
        }
        .background(Palette.page)
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            if case .loaded = state {
                ToolbarItem(placement: .primaryAction) {
                    Button { asking = true } label: {
                        Label("Ask a question", systemImage: "bubble.left")
                    }
                }
            }
        }
        .navigationDestination(isPresented: $asking) {
            if case .loaded(let profile) = state {
                ChatView(opener: .provider(providerId, title: profile.businessName))
            }
        }
        .task { if case .loading = state { await load() } }
        .refreshable { await load() }
    }

    private func profileContent(_ p: ProviderProfile) -> some View {
        VStack(alignment: .leading, spacing: 20) {
            HStack(spacing: 16) {
                Avatar(name: p.businessName, size: 72)
                VStack(alignment: .leading, spacing: 6) {
                    HStack(spacing: 6) {
                        Text(p.businessName).font(Fonts.title).foregroundStyle(Palette.ink)
                        VerifiedBadge()
                    }
                    RatingLine(average: p.ratingAvg, count: p.ratingCount)
                    Text(p.type == .company ? "Company" : "Individual provider").font(Fonts.caption).foregroundStyle(Palette.muted)
                }
            }

            HStack(spacing: 12) {
                Fact(icon: "checkmark.seal", text: p.verifiedSince.map { String(localized: "Verified since \($0.formatted(Date.FormatStyle(locale: AppLanguage.current.locale).month(.abbreviated).year()))") } ?? String(localized: "Verified"))
                if let reply = Format.response(p.avgResponseMinutes) {
                    Fact(icon: "clock", text: reply)
                }
            }

            if let bio = p.bio, !bio.isEmpty {
                Text(bio).font(Fonts.body).foregroundStyle(Palette.ink)
            }

            if !p.districts.isEmpty {
                VStack(alignment: .leading, spacing: 8) {
                    Text("Works in").font(Fonts.headline).foregroundStyle(Palette.ink)
                    FlowLayout(spacing: 8) {
                        ForEach(p.districts, id: \.self) { district in
                            Text(district)
                                .font(Fonts.label)
                                .padding(.horizontal, 12)
                                .padding(.vertical, 6)
                                .background(Palette.primaryTint, in: .capsule)
                                .foregroundStyle(Palette.primaryDark)
                        }
                    }
                }
            }

            VStack(alignment: .leading, spacing: 12) {
                Text("Services").font(Fonts.title).foregroundStyle(Palette.ink)
                if p.services.isEmpty {
                    Text("No services listed yet.").font(Fonts.body).foregroundStyle(Palette.muted)
                }
                ForEach(p.services) { service in
                    ServiceRow(service: service, providerName: p.businessName, districts: p.districts)
                }
            }
        }
        .padding(Metrics.screenPadding)
    }

    private func load() async {
        do throws(APIError) {
            let profile: ProviderProfile = try await APIClient.shared.get(
                "api/v1/providers/\(providerId.uuidString)", query: [URLQueryItem(name: "lang", value: Format.apiLanguage)])
            state = .loaded(profile)
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            state = .failed(error.message)
        }
    }
}

private struct ServiceRow: View {
    let service: ServiceInfo
    let providerName: String
    let districts: [String]

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline) {
                Text(service.title).font(Fonts.headline).foregroundStyle(Palette.ink)
                Spacer()
                Text(service.basePrice.map { Format.money($0, service.currency) } ?? String(localized: "Quote"))
                    .font(Fonts.app(15, .semibold, relativeTo: .headline))
                    .foregroundStyle(Palette.primaryDark)
            }
            if let description = service.description, !description.isEmpty {
                Text(description).font(Fonts.body).foregroundStyle(Palette.muted).lineLimit(3)
            }
            HStack(spacing: 8) {
                Text(service.bookingType == .quoteBased ? "Price after inspection" : "Fixed price")
                if let length = Format.duration(service.durationMinutes) {
                    Text("·")
                    Text(length)
                }
            }
            .font(Fonts.caption)
            .foregroundStyle(Palette.muted)
            NavigationLink(value: Route.book(service, providerName: providerName, districts: districts)) {
                Text(service.bookingType == .quoteBased ? "Request a visit" : "Book now")
            }
            .buttonStyle(.primary)
        }
        .padding(16)
        .card()
    }
}

private struct Fact: View {
    let icon: String
    let text: String

    var body: some View {
        Label(text, systemImage: icon)
            .font(Fonts.caption)
            .foregroundStyle(Palette.muted)
            .labelStyle(.titleAndIcon)
    }
}

/// Loading, loaded or failed: the three states of a screen that fetches one thing.
enum LoadState<Value> {
    case loading
    case loaded(Value)
    case failed(String)
}
