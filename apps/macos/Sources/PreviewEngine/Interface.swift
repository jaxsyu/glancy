import Foundation

// Private, application-scoped XPC. No paths, file handles or script strings
// as commands. Both ends validate sizes before admitting any work.
enum PreviewOperation: Int {
    case diagram, syntax, math

    static let service = "org.glancy.reader.preview.render"
    var replyLimit: Int {
        switch self {
        case .diagram: return 600_000
        case .syntax: return 32_768
        case .math: return 2_800_000
        }
    }
}

@objc(GlancyPreviewRendering)
protocol PreviewRendering {
    func ready(_ reply: @escaping () -> Void)
    func render(_ operation: Int, input: Data, reply: @escaping (Data) -> Void)
}
