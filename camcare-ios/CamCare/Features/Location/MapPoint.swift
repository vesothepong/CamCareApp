import CoreLocation
import MapKit
import SwiftUI

/// The exact place of a job. Sent with a booking, and shown to the provider once they accept.
struct MapPoint: Hashable, Sendable {
    let latitude: Double
    let longitude: Double

    init(latitude: Double, longitude: Double) {
        self.latitude = latitude
        self.longitude = longitude
    }

    init(_ coordinate: CLLocationCoordinate2D) {
        self.init(latitude: coordinate.latitude, longitude: coordinate.longitude)
    }

    var coordinate: CLLocationCoordinate2D { CLLocationCoordinate2D(latitude: latitude, longitude: longitude) }

    /// The same area the server accepts (MapPin on the backend).
    var isInPhnomPenh: Bool { (11.30...11.85).contains(latitude) && (104.60...105.20).contains(longitude) }

    func metres(to other: MapPoint) -> Double {
        CLLocation(latitude: latitude, longitude: longitude).distance(from: CLLocation(latitude: other.latitude, longitude: other.longitude))
    }

    static let phnomPenhCentre = MapPoint(latitude: 11.5564, longitude: 104.9282)
}

extension PhnomPenh {
    /// Maps spell the districts in several ways. Each spelling is written without spaces, in small letters.
    private static let spellings: [(district: String, names: [String])] = [
        ("Boeng Keng Kang", ["boengkengkang", "boeungkengkang", "beoungkengkang", "bengkengkang"]),
        ("Chamkar Mon", ["chamkarmon", "chamkamon", "chamcarmon"]),
        ("Chbar Ampov", ["chbarampov", "chbarampeou", "chhbarampov"]),
        ("Chroy Changvar", ["chroychangvar", "chrouychangvar", "chroychangva", "chraoychongvar"]),
        ("Dangkao", ["dangkao", "dangkor", "dongkor"]),
        ("Daun Penh", ["daunpenh", "dounpenh", "donpenh"]),
        ("Kambol", ["kambol", "kamboul"]),
        ("Mean Chey", ["meanchey"]),
        ("Pou Senchey", ["pousenchey", "posenchey", "porsenchey", "porsenchhey", "pursenchey"]),
        ("Prampir Makara", ["prampirmakara", "prampimakara", "7makara", "makara"]),
        ("Prek Pnov", ["prekpnov", "praekpnov", "prekphnov"]),
        ("Russey Keo", ["russeykeo", "russeikeo", "ruesseikaev", "russeykeo", "reusseykeo"]),
        ("Sen Sok", ["sensok", "saensokh", "saensok"]),
        ("Toul Kork", ["toulkork", "tuolkouk", "toulkouk", "tuolkork", "tuolkok", "toulkok"]),
    ]

    /// The district named in the parts of a map address, or nil when the map doesn't say.
    static func district(in parts: [String?]) -> String? {
        for part in parts.compactMap({ $0 }) {
            let plain = String(part.lowercased().filter { $0.isLetter || $0.isNumber })
            if let match = spellings.first(where: { $0.names.contains(where: plain.contains) }) { return match.district }
        }
        return nil
    }
}

/// What the map knows about a point.
struct PlaceDescription: Equatable, Sendable {
    /// "240 Street 63", when the map has it.
    let street: String?
    let district: String?

    /// Asks Apple Maps, for 6 seconds at most. Nil when there is no answer: the pin still works without it.
    static func of(_ point: MapPoint) async -> PlaceDescription? {
        let location = CLLocation(latitude: point.latitude, longitude: point.longitude)
        let geocoder = CLGeocoder()
        let limit = Task {
            try? await Task.sleep(for: .seconds(6))
            if !Task.isCancelled { geocoder.cancelGeocode() }
        }
        defer { limit.cancel() }
        guard let place = try? await geocoder.reverseGeocodeLocation(location, preferredLocale: Locale(identifier: "en_US")).first else { return nil }
        let street = [place.subThoroughfare, place.thoroughfare].compactMap { $0 }.joined(separator: " ")
        return PlaceDescription(
            street: street.isEmpty ? nil : street,
            district: PhnomPenh.district(in: [place.subAdministrativeArea, place.locality, place.subLocality]))
    }
}

/// Asks the iPhone where it is, once each time, and asks for permission the first time.
final class LocationFinder: NSObject, CLLocationManagerDelegate {
    enum Outcome: Sendable {
        case found(MapPoint)
        case denied
        case failed
    }

    private let manager = CLLocationManager()
    private var waiting: CheckedContinuation<Outcome, Never>?

    override init() {
        super.init()
        manager.delegate = self
        manager.desiredAccuracy = kCLLocationAccuracyNearestTenMeters
    }

    func find() async -> Outcome {
        guard waiting == nil else { return .failed }
        return await withCheckedContinuation { continuation in
            waiting = continuation
            switch manager.authorizationStatus {
            case .notDetermined: manager.requestWhenInUseAuthorization() // the answer arrives in authorizationChanged
            case .denied, .restricted: finish(.denied)
            default: manager.requestLocation()
            }
        }
    }

    private func finish(_ outcome: Outcome) {
        waiting?.resume(returning: outcome)
        waiting = nil
    }

    private func authorizationChanged(_ status: CLAuthorizationStatus) {
        guard waiting != nil else { return }
        switch status {
        case .notDetermined: break
        case .denied, .restricted: finish(.denied)
        default: manager.requestLocation()
        }
    }

    nonisolated func locationManagerDidChangeAuthorization(_ manager: CLLocationManager) {
        let status = manager.authorizationStatus
        Task { @MainActor in self.authorizationChanged(status) }
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didUpdateLocations locations: [CLLocation]) {
        guard let coordinate = locations.last?.coordinate else { return }
        let latitude = coordinate.latitude, longitude = coordinate.longitude
        Task { @MainActor in self.finish(.found(MapPoint(latitude: latitude, longitude: longitude))) }
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didFailWithError error: any Error) {
        Task { @MainActor in self.finish(.failed) }
    }
}

/// A small map with the pin, to look at. It doesn't move.
struct PinPreview: View {
    let point: MapPoint
    var height: CGFloat = 130

    var body: some View {
        Map(initialPosition: .region(MKCoordinateRegion(center: point.coordinate, latitudinalMeters: 350, longitudinalMeters: 350)), interactionModes: []) {
            Marker("Job address", systemImage: "house.fill", coordinate: point.coordinate).tint(Palette.primary)
        }
        .id(point) // a new place: draw a new map there
        .frame(height: height)
        .clipShape(.rect(cornerRadius: 14))
        .overlay(RoundedRectangle(cornerRadius: 14).stroke(Palette.border, lineWidth: 1))
        .allowsHitTesting(false)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text("Map with the job address"))
    }
}
