import MapKit
import SwiftUI
import UIKit

/// Full-screen map to set the exact place of the job. It opens at the person's own location; they move the map
/// under the pin until it is on their home.
struct LocationPickerView: View {
    let start: MapPoint?
    /// When a provider is being booked: the map says whether they travel to the pin.
    let provider: (id: UUID, name: String)?
    let onPick: (MapPoint, PlaceDescription?) -> Void

    @Environment(\.dismiss) private var dismiss
    @Environment(\.openURL) private var openURL
    @State private var camera: MapCameraPosition
    @State private var centre: MapPoint
    @State private var place: PlaceDescription?
    @State private var reach: ProviderReach?
    @State private var lookingUp = false
    @State private var locating = false
    @State private var problem: Problem?
    @State private var finder = LocationFinder()

    private enum Problem { case denied, failed, outside }

    init(start: MapPoint?, provider: (id: UUID, name: String)? = nil, onPick: @escaping (MapPoint, PlaceDescription?) -> Void) {
        self.start = start
        self.provider = provider
        self.onPick = onPick
        let first = start ?? .phnomPenhCentre
        _centre = State(initialValue: first)
        _camera = State(initialValue: Self.position(first, metres: start == nil ? 6000 : 350))
    }

    private static func position(_ point: MapPoint, metres: Double) -> MapCameraPosition {
        .region(MKCoordinateRegion(center: point.coordinate, latitudinalMeters: metres, longitudinalMeters: metres))
    }

    var body: some View {
        NavigationStack {
            VStack(spacing: 0) {
                map
                panel
            }
            .background(Palette.surface)
            .navigationTitle("Job address")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
            }
        }
        .task { if start == nil { await goToMyLocation() } }
        .task(id: centre) { await lookUp() }
    }

    private var map: some View {
        Map(position: $camera) { UserAnnotation() }
            .mapControls { MapCompass() }
            .onMapCameraChange(frequency: .onEnd) { context in
                // The map can report a tiny move by itself, for example when it is laid out again. That is not a new place.
                let point = MapPoint(context.region.center)
                guard point.metres(to: centre) > 2 else { return }
                centre = point
                // They did what the message asked, so it must not look as if this place is refused.
                if problem == .outside || problem == .failed { problem = nil }
            }
            .overlay {
                // The tip of the pin is the exact middle of the map.
                Image(systemName: "mappin")
                    .font(.system(size: 44, weight: .semibold))
                    .foregroundStyle(Palette.primary)
                    .shadow(color: .black.opacity(0.25), radius: 3, y: 2)
                    .frame(height: 48)
                    .offset(y: -24)
                    .allowsHitTesting(false)
                    .accessibilityHidden(true)
            }
            .overlay(alignment: .bottomTrailing) {
                Button {
                    Task { await goToMyLocation() }
                } label: {
                    HStack(spacing: 8) {
                        Group {
                            if locating { ProgressView() } else { Image(systemName: "location.fill").font(.system(size: 16, weight: .semibold)) }
                        }
                        .frame(width: 20)
                        .accessibilityHidden(true)
                        Text("My location").font(Fonts.app(15, .semibold, relativeTo: .subheadline))
                    }
                    .foregroundStyle(Palette.primaryDark)
                    .padding(.horizontal, 16)
                    .frame(minHeight: 48)
                    .background(Palette.surface, in: .capsule)
                    .shadow(color: .black.opacity(0.18), radius: 6, y: 2)
                }
                .disabled(locating)
                .padding(16)
            }
            .overlay(alignment: .top) { warningBanner }
    }

    /// Lies over the map. Inside the panel it made the map smaller, which moved the map and started the search again.
    @ViewBuilder private var warningBanner: some View {
        if let warning {
            VStack(alignment: .leading, spacing: 0) {
                Text(warning)
                    .font(Fonts.app(13, .medium, relativeTo: .subheadline))
                    .foregroundStyle(Palette.warning)
                if problem == .denied, let settings = URL(string: UIApplication.openSettingsURLString) {
                    Button("Open Settings") { openURL(settings) }
                        .font(Fonts.app(14, .medium, relativeTo: .subheadline))
                        .foregroundStyle(Palette.primaryDark)
                        .frame(minHeight: 44)
                }
            }
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(Palette.warningTint, in: .rect(cornerRadius: Metrics.fieldRadius))
            .shadow(color: .black.opacity(0.15), radius: 6, y: 2)
            .padding(12)
        }
    }

    private var panel: some View {
        VStack(alignment: .leading, spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text(headline).font(Fonts.headline).foregroundStyle(Palette.ink).lineLimit(1)
                Text("Move the map until the pin is on your home.").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            .accessibilityElement(children: .combine)

            Button("Use this place") {
                onPick(centre, place)
                dismiss()
            }
            .buttonStyle(.primary)
            .disabled(!centre.isInPhnomPenh || lookingUp || locating)
        }
        .padding(.horizontal, Metrics.screenPadding)
        .padding(.vertical, 14)
    }

    private var headline: String {
        if lookingUp { return String(localized: "Finding the address…") }
        let parts = [place?.street, place?.district].compactMap { $0 }
        return parts.isEmpty ? String(localized: "Pin on the map") : parts.joined(separator: ", ")
    }

    private var warning: String? {
        if !centre.isInPhnomPenh { return String(localized: "This place is outside Phnom Penh. CamCare works only in Phnom Penh.") }
        if let provider, let reach, !reach.serves {
            return String(localized: "\(provider.name) doesn't travel here. You can still use this place to look for other providers.")
        }
        switch problem {
        case .denied: return String(localized: "CamCare can't see your location. Move the map yourself, or allow location in Settings.")
        case .failed: return String(localized: "Your location wasn't found. Move the map yourself, or try again.")
        case .outside: return String(localized: "CamCare works only in Phnom Penh for now. Move the map to the home that needs the job.")
        case nil: return nil
        }
    }

    private func goToMyLocation() async {
        locating = true
        defer { locating = false }
        switch await finder.find() {
        case .found(let point) where point.isInPhnomPenh:
            problem = nil
            withAnimation { camera = Self.position(point, metres: 350) }
        case .found: problem = .outside
        case .denied: problem = .denied
        case .failed: problem = .failed
        }
    }

    /// Runs again for every new place; a move meanwhile cancels the old search.
    private func lookUp() async {
        place = nil
        reach = nil
        guard centre.isInPhnomPenh else { lookingUp = false; return }
        lookingUp = true
        try? await Task.sleep(for: .milliseconds(400))
        guard !Task.isCancelled else { return }
        // The distance first: it needs only the pin, so the warning doesn't wait for the address.
        if let provider {
            let answer = await ProviderReach.check(provider.id, pin: centre, district: "")
            guard !Task.isCancelled else { return }
            reach = answer
        }
        let found = await PlaceDescription.of(centre)
        guard !Task.isCancelled else { return }
        // Without a distance, the provider works by district, and that is known only now.
        if let provider, reach?.radiusKm == nil, let district = found?.district {
            let answer = await ProviderReach.check(provider.id, pin: centre, district: district)
            guard !Task.isCancelled else { return }
            reach = answer
        }
        place = found
        lookingUp = false
    }
}
