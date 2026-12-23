import CoreLocation
import SwiftUI

/// Where the job is: the address as the person writes it, its district, and the pin on the map.
struct JobPlace: Hashable, Sendable {
    var address: String
    var district: String
    var pin: MapPoint

    /// "House 13, Toul Kork"
    var line: String {
        let parts = [address, district].filter { !$0.isEmpty }
        return parts.isEmpty ? String(localized: "Pin on the map") : parts.joined(separator: ", ")
    }
}

/// An address being typed, maybe without a pin yet.
struct JobPlaceDraft {
    let address: String
    let district: String
    let pin: MapPoint?
}

/// The job address for the whole app, kept on this iPhone. Home, search and booking all use it, so the customer
/// sets it once and sees only providers who travel there.
@Observable
final class JobPlaceStore {
    static let shared = JobPlaceStore()

    private(set) var place: JobPlace?
    private let defaults: UserDefaults

    // The names the booking form used before, so an address saved by an earlier version is still there.
    private enum Key {
        static let address = "lastAddressLine", district = "lastDistrict", latitude = "lastLatitude", longitude = "lastLongitude"
    }

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        let pin = MapPoint(latitude: defaults.double(forKey: Key.latitude), longitude: defaults.double(forKey: Key.longitude))
        if pin.isInPhnomPenh {
            place = JobPlace(address: defaults.string(forKey: Key.address) ?? "", district: defaults.string(forKey: Key.district) ?? "", pin: pin)
        }
    }

    func save(_ new: JobPlace) {
        place = new
        defaults.set(new.address, forKey: Key.address)
        defaults.set(new.district, forKey: Key.district)
        defaults.set(new.pin.latitude, forKey: Key.latitude)
        defaults.set(new.pin.longitude, forKey: Key.longitude)
    }

    /// A new pin from the map. What the person wrote (house number, floor) stays when the pin only moved a little.
    /// `written` is what is typed in a form right now, which may be newer than what is kept.
    func move(to pin: MapPoint, described found: PlaceDescription?, written: JobPlaceDraft? = nil) {
        let earlier = written.map { JobPlace(address: $0.address, district: $0.district, pin: $0.pin ?? pin) } ?? place
        let movedALittle = earlier.map { !$0.address.isEmpty && $0.pin.metres(to: pin) < 100 } ?? false
        save(JobPlace(
            address: movedALittle ? (earlier?.address ?? "") : (found?.street ?? ""),
            district: found?.district ?? (movedALittle ? earlier?.district ?? "" : ""),
            pin: pin))
    }

    /// After signing out, the next person on this iPhone starts without this address.
    func clear() {
        place = nil
        [Key.address, Key.district, Key.latitude, Key.longitude].forEach { defaults.removeObject(forKey: $0) }
    }
}

extension JobPlace {
    /// For searching: rounded to about 100 m, because the exact place is only needed for the booking itself.
    var searchQuery: [URLQueryItem] {
        var items = [
            URLQueryItem(name: "latitude", value: String(format: "%.3f", locale: Locale(identifier: "en_US_POSIX"), pin.latitude)),
            URLQueryItem(name: "longitude", value: String(format: "%.3f", locale: Locale(identifier: "en_US_POSIX"), pin.longitude)),
        ]
        if !district.isEmpty { items.append(URLQueryItem(name: "district", value: district)) }
        return items
    }
}

/// Whether a provider travels to a place (GET /providers/{id}/reach).
struct ProviderReach: Codable, Hashable, Sendable {
    let serves: Bool
    let distanceKm: Int?
    let radiusKm: Int?

    /// Why this address can be booked: "About 5 km away · Travels up to 8 km". Nil when the distance didn't decide.
    var reason: String? {
        guard serves, let away = Format.distance(distanceKm), let radiusKm else { return nil }
        return "\(away) · \(String(localized: "Travels up to \(radiusKm) km"))"
    }

    /// Nil when there is no answer: the server checks again when the booking is sent.
    static func check(_ providerId: UUID, pin: MapPoint, district: String) async -> ProviderReach? {
        try? await APIClient.shared.get("api/v1/providers/\(providerId.uuidString)/reach", query: [
            URLQueryItem(name: "latitude", value: String(pin.latitude)),
            URLQueryItem(name: "longitude", value: String(pin.longitude)),
            URLQueryItem(name: "district", value: district),
        ])
    }
}

/// The row that shows the job address and opens the map to change it. On Home and above the provider list.
struct JobPlaceButton: View {
    @State private var store = JobPlaceStore.shared
    @State private var choosing = false

    var body: some View {
        Button { choosing = true } label: {
            HStack(spacing: 12) {
                Image(systemName: store.place == nil ? "location.fill" : "mappin.and.ellipse")
                    .font(.system(size: 16, weight: .semibold))
                    .foregroundStyle(Palette.primaryDark)
                    .frame(width: 36, height: 36)
                    .background(Palette.primaryTint, in: .rect(cornerRadius: 12))
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 0) {
                    if let place = store.place {
                        Text("Job address").font(Fonts.caption).foregroundStyle(Palette.muted)
                        Text(place.line).font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.ink).lineLimit(1)
                    } else {
                        Text("Where is the job?").font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.ink)
                        Text("See providers near you").font(Fonts.caption).foregroundStyle(Palette.muted)
                    }
                }
                Spacer(minLength: 8)
                Image(systemName: "chevron.right").font(.system(size: 13, weight: .semibold)).foregroundStyle(Palette.muted).accessibilityHidden(true)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
            .frame(minHeight: 56)
            .background(Palette.surface, in: .rect(cornerRadius: 16))
            .overlay(RoundedRectangle(cornerRadius: 16).stroke(store.place == nil ? Palette.primaryBorder : Palette.cardStroke, lineWidth: store.place == nil ? 1.5 : 1))
            .contentShape(.rect)
        }
        .buttonStyle(.plain)
        .accessibilityHint(Text("Opens the map"))
        .fullScreenCover(isPresented: $choosing) {
            LocationPickerView(start: store.place?.pin) { pin, found in store.move(to: pin, described: found) }
        }
    }
}
