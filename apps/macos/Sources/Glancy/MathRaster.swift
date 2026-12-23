import Foundation

// Shared wire format. Only raw, bounded 8-bit coverage crosses the pipe.
struct MathRequest: Codable, Hashable {
    let tex: String
    let display: Bool
    static let maxBytes = 4096
}

struct MathRaster: Codable {
    static let pixelsPerEm: CGFloat = 72
    static let maxPixels = 2_000_000
    let width: Int
    let height: Int
    let descent: Int
    let pixels: Data

    static func fits(_ width: Int, _ height: Int) -> Bool {
        (1...16384).contains(width) && (1...4096).contains(height) && width * height <= maxPixels
    }
}
