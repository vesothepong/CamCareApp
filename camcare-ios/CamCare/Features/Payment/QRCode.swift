import CoreImage
import CoreImage.CIFilterBuiltins
import UIKit

/// Draws a KHQR text as a crisp QR code image on a white background, ready to scan or to save to Photos.
enum QRCode {
    /// - Parameters:
    ///   - text: The KHQR payload from the backend.
    ///   - side: Width and height of the result in points.
    static func image(for text: String, side: CGFloat = 280) -> UIImage? {
        let filter = CIFilter.qrCodeGenerator()
        filter.message = Data(text.utf8)
        filter.correctionLevel = "Q" // readable with a quarter hidden, so a small mark fits in the centre
        guard let output = filter.outputImage, output.extent.width > 0 else { return nil }

        // Scale by a whole number so every module stays sharp (no blurry edges for the camera).
        let scale = max(1, (side * 3 / output.extent.width).rounded(.down))
        let scaled = output.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
        guard let cgImage = CIContext().createCGImage(scaled, from: scaled.extent) else { return nil }

        // A white quiet zone around the code, so it scans even from a screenshot on a dark wallpaper.
        let margin = scaled.extent.width * 0.06
        let size = CGSize(width: scaled.extent.width + margin * 2, height: scaled.extent.height + margin * 2)
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        let renderer = UIGraphicsImageRenderer(size: size, format: format)
        return renderer.image { context in
            UIColor.white.setFill()
            context.fill(CGRect(origin: .zero, size: size))
            context.cgContext.interpolationQuality = .none
            UIImage(cgImage: cgImage).draw(in: CGRect(x: margin, y: margin, width: scaled.extent.width, height: scaled.extent.height))
        }
    }
}
