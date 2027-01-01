import Foundation

enum PreviewWebImages {
    static let service = "org.glancy.reader.preview.web-images"
    static let singleLimit = 20 * 1024 * 1024
}

// A single image per connection. The renderer and its input never enter this service.
@objc(GlancyPreviewFetching)
protocol PreviewFetching {
    func ready(_ reply: @escaping () -> Void)
    func fetch(_ address: String, limit: Int, reply: @escaping (Data, String) -> Void)
}
