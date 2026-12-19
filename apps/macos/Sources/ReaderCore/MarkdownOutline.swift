import Foundation

/// Build on demand and reuse for queries against the same document version.
public struct MarkdownOutline {
    public struct Entry: Equatable {
        public let title: String
        public let level: Int
        /// Index in entries of the nearest enclosing heading, even across skipped levels.
        public let parentIndex: Int?
        /// One-based occurrence of this title across all levels in reading order.
        public let occurrence: Int
        /// Index in ReadingDocument.blocks and the heading's logical UTF-16 range.
        public let block: Int
        public let range: NSRange
    }

    public let entries: [Entry]
    private let anchors: [String: Int]
    private let blockCount: Int
    private let textLength: Int

    public init(_ document: ReadingDocument) {
        blockCount = document.blocks.count
        // Each block is followed by a newline, including the last one.
        textLength = document.blocks.last.map { NSMaxRange($0.range) + 1 } ?? 0
        var entries: [Entry] = []
        var occurrences: [String: Int] = [:]
        for (index, block) in document.blocks.enumerated() {
            guard case .heading(let level) = block.kind else { continue }
            var parent = entries.indices.last
            while let i = parent, entries[i].level >= level {
                parent = entries[i].parentIndex
            }
            let occurrence = occurrences[block.text, default: 0] + 1
            occurrences[block.text] = occurrence
            entries.append(Entry(title: block.text, level: level, parentIndex: parent,
                                 occurrence: occurrence, block: index, range: block.range))
        }
        self.entries = entries

        // Disambiguate after normalization, including literal names like "cost-1".
        var anchors: [String: Int] = [:]
        var suffixes: [String: Int] = [:]
        for (i, entry) in entries.enumerated() {
            let base = Self.slug(entry.title)
            var name = base
            while anchors[name] != nil {
                suffixes[base, default: 0] += 1
                name = base + "-" + String(suffixes[base]!)
            }
            anchors[name] = i
        }
        self.anchors = anchors
    }

    public func heading(for fragment: String) -> Entry? {
        guard !fragment.isEmpty else { return nil }
        if let i = anchors[fragment.lowercased()] { return entries[i] }
        if let exact = entries.first(where: { $0.title == fragment }) { return exact }
        let slug = Self.slug(fragment)
        guard !slug.isEmpty, let i = anchors[slug] else { return nil }
        return entries[i]
    }

    private static func slug(_ title: String) -> String {
        var result = ""
        for scalar in title.lowercased().unicodeScalars {
            if scalar.properties.isWhitespace { result.append("-") }
            else if scalar == "-" || scalar == "_" || CharacterSet.alphanumerics.contains(scalar) {
                result.unicodeScalars.append(scalar)
            }
        }
        return result
    }

    public func currentSection(atBlock index: Int) -> Entry? {
        guard (0..<blockCount).contains(index) else { return nil }
        return section(at: index) { $0.block }
    }

    public func currentSection(atUTF16Offset offset: Int) -> Entry? {
        guard (0..<textLength).contains(offset) else { return nil }
        return section(at: offset) { $0.range.location }
    }

    /// Find the last heading at or before the position. A preamble has no section.
    private func section(at position: Int, start: (Entry) -> Int) -> Entry? {
        var low = 0, high = entries.count
        while low < high {
            let mid = (low + high) / 2
            if start(entries[mid]) <= position { low = mid + 1 } else { high = mid }
        }
        return low == 0 ? nil : entries[low - 1]
    }
}
