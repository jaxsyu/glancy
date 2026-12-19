import CryptoKit
import Foundation
import ReaderCore

/// Explicit projection. Neither reader's in-memory Anchor is Codable.
struct PDFPosition: Codable {
    private let page: Int
    private let point: CGPoint?
    private let viewportOffset: CGPoint
    private let mode: Int
    private let scale: CGFloat?

    init(_ anchor: PDFReader.Anchor) {
        page = anchor.page
        point = anchor.point
        viewportOffset = anchor.viewportOffset
        mode = anchor.zoomMode.rawValue
        scale = anchor.zoomMode == .manual ? anchor.manualScale : nil
    }

    var anchor: PDFReader.Anchor? {
        guard page > 0, let zoom = PDFReader.ZoomMode(rawValue: mode),
              viewportOffset.x.isFinite, viewportOffset.y.isFinite, viewportOffset.y >= 0 else { return nil }
        if let point {
            guard (0...1).contains(point.x), (0...1).contains(point.y) else { return nil }
        } else if viewportOffset != .zero { return nil }
        if zoom == .manual {
            guard let scale, scale.isFinite, scale > 0 else { return nil }
        } else if scale != nil { return nil }
        return PDFReader.Anchor(page: page, point: point, viewportOffset: viewportOffset,
                                zoomMode: zoom, manualScale: scale)
    }
}

enum ReadingPosition: Codable {
    case markdown(ReadingDocument.Position)
    case pdf(PDFPosition)

    var isValid: Bool {
        switch self {
        case .markdown(let position): return position.isValid(digestSize: SHA256.byteCount)
        case .pdf(let position): return position.anchor != nil
        }
    }
}

/// An opened document or a new user action obtains a ticket. Bind it to the
/// captured position before handing the result to any delayed callback.
struct ReadingTicket {
    let owner: UUID
    let generation: Int64
    let id: Data
    private let key: SymmetricKey

    init(path: String, owner: UUID, generation: Int64, master: SymmetricKey) {
        self.owner = owner
        self.generation = generation
        let seed = HMAC<SHA256>.authenticationCode(for: Data(path.utf8), using: master)
        key = SymmetricKey(data: seed)
        id = Data(HMAC<SHA256>.authenticationCode(for: Data("id".utf8), using: key))
    }

    // Stable domain tags, independent of Swift's hashValue and enum descriptions.
    private func digest(_ kind: Block.Kind?, _ text: String) -> Data {
        let tag: UInt8
        switch kind {
        case nil: tag = 0
        case .heading(let level): tag = UInt8(level)
        case .paragraph: tag = 7
        case .quote: tag = 8
        case .table: tag = 9
        case .code: tag = 10
        }
        var mac = HMAC<SHA256>(key: key)
        mac.update(data: [tag])
        var text = text
        text.withUTF8 { mac.update(data: UnsafeRawBufferPointer($0)) }
        return Data(mac.finalize())
    }

    func capture(_ anchor: ReadingDocument.Anchor) -> Update {
        Update(ticket: self, position: .markdown(anchor.position(digest: digest)))
    }

    func capture(_ anchor: PDFReader.Anchor) -> Update {
        Update(ticket: self, position: .pdf(PDFPosition(anchor)))
    }

    func resolve(_ position: ReadingDocument.Position, in document: ReadingDocument) -> ReadingDocument.Destination {
        document.restore(position, digest: digest)
    }

    struct Update {
        let ticket: ReadingTicket
        let position: ReadingPosition

        fileprivate init(ticket: ReadingTicket, position: ReadingPosition) {
            self.ticket = ticket
            self.position = position
        }

        func encoded() throws -> Data {
            let payload = try JSONEncoder().encode(Record(version: 1, position: position))
            return Data(HMAC<SHA256>.authenticationCode(for: payload, using: ticket.key)) + payload
        }
    }

    private struct Record: Codable {
        let version: Int
        let position: ReadingPosition
    }

    func decode(_ data: Data) -> ReadingPosition? {
        let payload = data.dropFirst(SHA256.byteCount)
        guard HMAC<SHA256>.isValidAuthenticationCode(data.prefix(SHA256.byteCount),
                                                    authenticating: payload, using: key),
              let record = try? JSONDecoder().decode(Record.self, from: payload),
              record.version == 1, record.position.isValid else { return nil }
        return record.position
    }
}
