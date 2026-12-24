import CoreImage
import Foundation
import Vision

/// Finds the KHQR in a photo or screenshot. Only the code's text leaves the phone, never the photo.
enum KhqrPhoto {
    /// The text of the QR code in the picture: a KHQR if there is one, otherwise any QR code found.
    nonisolated static func text(in data: Data) -> String? {
        let request = VNDetectBarcodesRequest()
        request.symbologies = [.qr]
        try? VNImageRequestHandler(data: data, options: [:]).perform([request])
        var found = (request.results ?? []).compactMap(\.payloadStringValue)
        if found.isEmpty, let image = CIImage(data: data) {
            let detector = CIDetector(ofType: CIDetectorTypeQRCode, context: nil, options: [CIDetectorAccuracy: CIDetectorAccuracyHigh])
            found = (detector?.features(in: image) ?? []).compactMap { ($0 as? CIQRCodeFeature)?.messageString }
        }
        return found.first { $0.hasPrefix("000201") } ?? found.first
    }
}

/// The name and bank inside a KHQR, so the customer can check the code is theirs. The server checks the code itself.
struct KhqrOwner: Equatable {
    let name: String
    let bank: String

    init?(khqr: String) {
        guard khqr.hasPrefix("000201") else { return nil }
        let fields = Self.fields(khqr)
        guard let name = fields["59"], !name.isEmpty, let account = fields["29"] ?? fields["30"] else { return nil }
        self.name = name
        let inner = Self.fields(account)
        bank = inner["02"] ?? inner["00"] ?? ""
    }

    /// Each field is a 2-digit tag, a 2-digit length and the value.
    private static func fields(_ text: String) -> [String: String] {
        let characters = Array(text)
        var fields: [String: String] = [:]
        var i = 0
        while i + 4 <= characters.count, let length = Int(String(characters[(i + 2)..<(i + 4)])), length >= 0, i + 4 + length <= characters.count {
            fields[String(characters[i..<(i + 2)])] = String(characters[(i + 4)..<(i + 4 + length)])
            i += 4 + length
        }
        return fields
    }
}
