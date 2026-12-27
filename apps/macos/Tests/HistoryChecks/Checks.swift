import CryptoKit
import Foundation
import ReaderCore

struct CheckFailure: Error {
    let reason: String
    init(_ message: String) { reason = message }
}

func check(_ condition: Bool, _ message: String) throws {
    guard condition else { throw CheckFailure(message) }
    print("OK", message)
}

func require<T>(_ value: T?, line: Int = #line) throws -> T {
    guard let value else { throw CheckFailure("missing value at line \(line)") }
    return value
}

@main struct Checks {
    static func main() async {
        let args = CommandLine.arguments
        let directory = URL(fileURLWithPath: args[1], isDirectory: true)
        do {
            if args.count == 4, let id = UUID(uuidString: args[3]) {
                try await checkKeychain(args[2], id: id, directory: directory)
                print("OK Keychain", args[2])
                return
            }
            try check(ReadingHistory.namespace == args[2] + ".positions", "storage and Keychain namespace matches bundle")
            try checkSilentAccess()
            try await run(directory)
        } catch {
            print("FAIL", error)
            exit(1)
        }
    }
}

func pdf(_ page: Int = 42, mode: PDFReader.ZoomMode = .manual, scale: CGFloat? = 1.75,
         point: CGPoint? = CGPoint(x: 0.625, y: 0.25)) -> PDFReader.Anchor {
    PDFReader.Anchor(page: page, point: point, viewportOffset: point == nil ? .zero : CGPoint(x: -32, y: 158.25),
                     zoomMode: mode, manualScale: scale)
}

func page(_ position: ReadingPosition?) -> PDFReader.Anchor? {
    guard case .pdf(let value) = position else { return nil }
    return value.anchor
}

func run(_ root: URL) async throws {
    let files = FileManager.default
    let docs = root.appendingPathComponent("PrivateFolder9")
    let md = docs.appendingPathComponent("PrivatePlan9.md")
    let same = docs.appendingPathComponent("other/PrivatePlan9.md")
    let report = docs.appendingPathComponent("PrivateReport9.pdf")
    let source = "# SecretParent9\n\n## SecretTitle9\n\nBefore9\n\nSecretBody9 🙂 Query9 Selection9\n\nAfter9\n\n"
    try files.createDirectory(at: same.deletingLastPathComponent(), withIntermediateDirectories: true)
    for url in [md, same, report] { try Data(source.utf8).write(to: url) }
    let original = try [md, same, report].map { try $0.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate }

    let db = root.appendingPathComponent("history")
    let key = SymmetricKey(size: .bits256)
    func store() -> ReadingHistory { ReadingHistory(directory: db) { _ in key } }
    var requests = 0
    let history = ReadingHistory(directory: db) { _ in
        requests += 1
        return key
    }
    try check(await !history.isEnabled, "new database defaults to off")
    await history.checkAccess()
    try check(await history.ticket(for: md) == nil, "no Markdown ticket by default")
    try check(await history.ticket(for: report) == nil, "no PDF ticket by default")
    await history.retry(.requestExisting)
    try check(await history.hasRecords == false && requests == 0, "no records or key requests before opt-in")
    try await missingKey(root.appendingPathComponent("missing-key"), report, md)
    try check(await history.setEnabled(true), "opt in")
    try check(await store().isEnabled && requests == 1, "enabled survives reopen")
    try await legacySettings(root, md, key)
    let plan = try require(await history.ticket(for: md))
    let other = try require(await history.ticket(for: same))
    let book = try require(await history.ticket(for: report))
    try check(plan.id != other.id && plan.id.count == 32, "same name under different parents")
    try check(await history.ticket(for: docs.appendingPathComponent("other/../PrivatePlan9.md"))?.id == plan.id,
              "same standardized path")
    try check(await history.ticket(for: URL(string: "https://example.invalid/plan.md")!) == nil, "local files only")

    let document = ReadingDocument(markdown: source)
    let anchor = document.anchor(at: 3, localOffset: 8, viewportOffset: -7.25, fraction: 0.36)
    let saved = plan.capture(anchor)
    try check(await history.save(saved, immediately: true), "save Markdown")
    try check(await history.save(other.capture(document.anchor(at: 1, fraction: 0.12)), immediately: true), "second path")
    try check(await history.save(book.capture(pdf()), immediately: true), "save PDF")
    let reopened = store()
    try check(await !reopened.save(saved, immediately: true), "reject a ticket from another store")
    let reopenedPlan = try require(await reopened.ticket(for: md))
    let reopenedBook = try require(await reopened.ticket(for: report))
    let reopenedOther = try require(await reopened.ticket(for: same))
    guard case .markdown(let marker) = await reopened.load(reopenedPlan),
          case .markdown(let second) = await reopened.load(reopenedOther) else { throw CheckFailure("Markdown missing") }
    try check(marker.index == 3 && marker.localOffset == 8 && marker.viewportOffset == -7.25 && marker.fraction == 0.36
              && second.index == 1, "independent Markdown records and offsets")
    let east = source.replacingOccurrences(of: "SecretParent9", with: "East")
    let sibling = source.replacingOccurrences(of: "Before9", with: "New")
    let deleted = source.replacingOccurrences(of: "SecretBody9", with: "Gone")
    let cases: [(String, ReadingDocument.Destination)] = [
        (source, .block(3)), (east + source, .block(8)), (sibling + source, .block(8)),
        (east + deleted, .section(6)), ("# Other", .fraction), ("", .fraction)
    ]
    for (text, expected) in cases {
        let current = ReadingDocument(markdown: text)
        try check(reopenedPlan.resolve(marker, in: current) == expected && current.restore(anchor) == expected,
                  "D7 digest and in-memory match \(expected)")
    }
    let restored = try require(page(await reopened.load(reopenedBook)))
    try check(restored.page == 42 && restored.point == pdf().point && restored.viewportOffset == pdf().viewportOffset
              && restored.zoomMode == .manual && restored.manualScale == 1.75, "cross-instance PDF page, geometry and scale")
    try inspect(db, plan, book, key, md)
    for mode in [PDFReader.ZoomMode.width, .page] {
        try check(await history.save(book.capture(pdf(mode: mode, point: nil)), immediately: true), "page-only fallback")
        let value = try require(page(await reopened.load(reopenedBook)))
        try check(value.point == nil && value.zoomMode == mode && value.manualScale == nil, "omit automatic scale")
    }
    for invalid in [pdf(0), pdf(scale: nil), pdf(scale: .infinity), pdf(scale: -1), pdf(point: CGPoint(x: 2, y: 0))] {
        try check(await !history.save(book.capture(invalid), immediately: true), "reject invalid PDF geometry or scale")
    }
    let invalid = plan.capture(document.anchor(at: 0, viewportOffset: .nan, fraction: 0))
    try check(await !history.save(invalid), "reject non-finite Markdown geometry")
    try await failures(db, history, plan, saved, book, md, key)
    try await clearing(db, history, reopened, book, reopenedBook, report, key)
    try await inaccessible(root, docs, md, key)
    let actual = try files.subpathsOfDirectory(atPath: docs.path)
    try check(Set(actual) == ["PrivatePlan9.md", "other", "other/PrivatePlan9.md", "PrivateReport9.pdf"],
              "no document sidecars")
    for (index, url) in [md, same, report].enumerated() {
        let date = try url.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate
        try check(try Data(contentsOf: url) == Data(source.utf8) && date == original[index], "source untouched")
    }
}
