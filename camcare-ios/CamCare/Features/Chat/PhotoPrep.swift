import UIKit

/// Gets a picked photo ready to send: at most 1600 px on its long side, as JPEG, and under the backend's 5 MB limit.
enum PhotoPrep {
    static let maxBytes = 5 * 1024 * 1024
    static let maxSide: CGFloat = 1600

    static func jpeg(from data: Data) -> Data? {
        guard let image = UIImage(data: data) else { return nil }
        return jpeg(from: image)
    }

    static func jpeg(from image: UIImage) -> Data? {
        let longest = max(image.size.width, image.size.height)
        let factor = longest > maxSide ? maxSide / longest : 1
        let size = CGSize(width: (image.size.width * factor).rounded(), height: (image.size.height * factor).rounded())
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        // Drawing also turns the photo upright, so it never arrives sideways.
        let resized = UIGraphicsImageRenderer(size: size, format: format).image { _ in
            image.draw(in: CGRect(origin: .zero, size: size))
        }

        for quality in [0.8, 0.65, 0.5, 0.35] {
            if let data = resized.jpegData(compressionQuality: quality), data.count <= maxBytes {
                return data
            }
        }
        return nil
    }
}
