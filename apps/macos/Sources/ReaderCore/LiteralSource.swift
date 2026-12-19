import Foundation
import Markdown

/// Swift Markdown interprets escapes and emphasis inside unsupported math and
/// inline HTML. Recover those runs from the original UTF-8 columns, before
/// calculating any TextKit offsets. Never reparse the document.
final class LiteralSource {
    private let bytes: String.UTF8View
    private lazy var lines = bytes.split(separator: 10, omittingEmptySubsequences: false)
    private let hasMath: Bool
    private let hasLiterals: Bool

    init(_ markdown: String) {
        bytes = markdown.utf8
        hasMath = bytes.contains(UInt8(ascii: "$")) || bytes.contains(UInt8(ascii: "\\"))
        hasLiterals = hasMath || bytes.contains(UInt8(ascii: "<"))
    }

    // cmark reports inline columns after stripping continuation indentation
    // and unescaping table pipes. Keep only the current container's corrections
    // for its descendants. Block ranges themselves already use source columns.
    private var shifts: [Int: Int] = [:]
    private var cell: (start: SourceLocation, columns: [Int])?

    private func align(line: Int, column: Int) {
        let indent = lines[line - 1].prefix { $0 == 32 || $0 == 9 || $0 == UInt8(ascii: ">") }.count
        shifts[line] = indent + 1 - column
    }

    func alignTableRow(_ row: Markup) {
        guard hasLiterals, let start = row.range?.lowerBound, lines.indices.contains(start.line - 1) else { return }
        shifts.removeAll(keepingCapacity: true)
        align(line: start.line, column: start.column)
    }

    private func align(_ node: Markup, _ bounds: SourceRange, _ part: Substring.UTF8View) {
        let start = bounds.lowerBound
        if node is Paragraph, start.line < bounds.upperBound.line {
            shifts.removeAll(keepingCapacity: true)
            for line in (start.line + 1)...bounds.upperBound.line { align(line: line, column: start.column) }
        } else if node is Table.Cell, part.contains(UInt8(ascii: "|")), part.contains(UInt8(ascii: "\\")) {
            var columns: [Int] = []
            var previous: UInt8?
            for (i, byte) in part.enumerated() {
                if byte == UInt8(ascii: "|"), previous == UInt8(ascii: "\\") { columns.removeLast() }
                columns.append(start.column + i)
                previous = byte
            }
            columns.append(bounds.upperBound.column)
            cell = (start, columns)
        }
    }

    private func index(_ location: SourceLocation) -> String.Index? {
        guard lines.indices.contains(location.line - 1), location.column > 0 else { return nil }
        let line = lines[location.line - 1]
        var offset = location.column - 1
        if let cell, cell.start.line == location.line, cell.columns.indices.contains(location.column - cell.start.column) {
            offset = cell.columns[location.column - cell.start.column] - 1
        }
        offset += shifts[location.line] ?? 0
        guard offset >= 0 else { return nil }
        return line.index(line.startIndex, offsetBy: offset, limitedBy: line.endIndex)
    }

    private func raw(_ start: SourceLocation, _ end: SourceLocation) -> String? {
        guard let a = index(start), let b = index(end), a <= b,
              let text = String(bytes: bytes[a..<b], encoding: .utf8) else { return nil }
        return start.line == end.line ? text : text.replacingOccurrences(of: "\r\n", with: "\n")
    }

    // swift-cmark 0.3 misses quoted tasks and can treat a later "[x]"
    // as the state of an unchecked item. Only inspect the actual marker.
    func task(_ item: ListItem, first: Markup?) -> (box: Checkbox?, skip: Int) {
        let box = item.checkbox
        guard let first = first as? Paragraph else { return (box, 0) }
        if let box {
            if box == .checked, let start = item.range?.lowerBound, let end = first.range?.lowerBound,
               start.line == end.line, raw(start, end)?.contains("[ ]") == true { return (.unchecked, 0) }
            return (box, 0)
        }
        guard let text = first.child(at: 0) as? Text, text.string.hasPrefix("["),
              let range = text.range, let original = raw(range.lowerBound, range.upperBound),
              let token = ["[ ]", "[x]", "[X]"].first(where: { original.hasPrefix($0) }),
              (original.utf8.count == 3 && first.childCount == 1) || original.dropFirst(3).first?.isWhitespace == true else { return (nil, 0) }
        return (token == "[ ]" ? .unchecked : .checked, original.utf8.count == 3 ? 3 : 4)
    }

    typealias Run = (end: Int, text: String)

    // A blank line, list or heading inside display math can split it into
    // separate Markdown blocks. Only accept standalone paragraph delimiters.
    func displays(in document: Document) -> [Int: Run] {
        guard hasMath else { return [:] }
        var result: [Int: Run] = [:]
        var open: (index: Int, position: SourceLocation, close: String)?
        for (i, child) in document.children.enumerated() {
            guard child is Paragraph, let range = child.range else { continue }
            let start = range.lowerBound, end = range.upperBound
            if open == nil, let a = index(start) {
                let rest = bytes[a..<lines[start.line - 1].endIndex]
                guard rest.first == UInt8(ascii: "$") || rest.first == UInt8(ascii: "\\") else { continue }
                let marker = String(decoding: rest, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
                guard marker == "$$" || marker == #"\["# else { continue }
                open = (i, start, marker == "$$" ? "$$" : #"\]"#)
            }
            if let first = open, end.line > first.position.line, let b = index(end) {
                let line = lines[end.line - 1]
                guard String(decoding: bytes[line.startIndex..<b], as: UTF8.self)
                    .trimmingCharacters(in: .whitespaces) == first.close,
                      let text = raw(first.position, end) else { continue }
                result[first.index] = (i + 1, text)
                open = nil
            }
        }
        return result
    }

    // Match delimiters in text nodes only. Code, link destinations and HTML
    // attributes cannot start a formula. A pair can enclose other inline nodes.
    private static let delimiter = try! NSRegularExpression(pattern: #"\\[\\$()\[\]]|\${1,2}"#)

    func runs(in node: Markup) -> [Int: Run] {
        guard hasLiterals, let bounds = node.range, let a = index(bounds.lowerBound), let b = index(bounds.upperBound),
              a < b else { return [:] }
        let part = bytes[a..<b]
        guard part.contains(UInt8(ascii: "<")) || part.contains(UInt8(ascii: "$")) ||
              part.contains(UInt8(ascii: "\\")) else { return [:] }
        align(node, bounds, part)
        typealias Start = (index: Int, position: SourceLocation)
        var intervals: [(start: Start, last: Int, end: SourceLocation)] = []
        var math: (start: Start, close: String)?
        var tag: (start: Start, name: String, depth: Int)?
        var previousHTML: (start: Start, end: SourceLocation)?

        for (i, child) in node.children.enumerated() {
            guard let range = child.range else { continue }
            let start: Start = (i, range.lowerBound)
            func preserve(_ first: Start) {
                if let prior = intervals.last, prior.last >= first.index {
                    intervals[intervals.count - 1] = (prior.start, i, range.upperBound)
                } else {
                    intervals.append((first, i, range.upperBound))
                }
            }
            if let html = child as? InlineHTML, math == nil {
                let token = html.rawHTML.lowercased()
                let closing = token.hasPrefix("</")
                let name = String(token.dropFirst(closing ? 2 : 1).prefix { $0.isLetter || $0.isNumber || $0 == "-" })
                if let opened = tag {
                    if name == opened.name {
                        if closing && opened.depth == 1 {
                            preserve(opened.start)
                            tag = nil
                        } else if !token.hasSuffix("/>") {
                            tag = (opened.start, name, opened.depth + (closing ? -1 : 1))
                        }
                    }
                } else if !closing && !name.isEmpty && !["img", "br", "hr", "input"].contains(name)
                            && !token.hasSuffix("/>") {
                    tag = (start, name, 1)
                } else if let previous = previousHTML,
                          raw(previous.end, range.lowerBound)?.allSatisfy({ $0.isWhitespace }) == true {
                    preserve(previous.start)
                }
                previousHTML = (start, range.upperBound)
            }
            guard hasMath, tag == nil, child is Text, let text = raw(range.lowerBound, range.upperBound),
                  text.utf8.contains(UInt8(ascii: "$")) || text.utf8.contains(UInt8(ascii: "\\")) else { continue }
            let string = text as NSString
            Self.delimiter.enumerateMatches(in: text, range: NSRange(location: 0, length: string.length)) { match, _, _ in
                guard let match else { return }
                let token = string.substring(with: match.range)
                // Two prices such as "$5 **and** $10" are not a formula.
                if token == "$", NSMaxRange(match.range) < string.length,
                   (48...57).contains(string.character(at: NSMaxRange(match.range))),
                   match.range.location > 0, string.character(at: match.range.location - 1) == 32 {
                    math = nil
                }
                if let opened = math {
                    if token == opened.close {
                        preserve(opened.start)
                        math = nil
                    }
                } else {
                    switch token {
                    case "$", "$$": math = (start, token)
                    case #"\("#: math = (start, #"\)"#)
                    case #"\["#: math = (start, #"\]"#)
                    default: break
                    }
                }
            }
        }
        var result: [Int: Run] = [:]
        for span in intervals {
            if let text = raw(span.start.position, span.end) { result[span.start.index] = (span.last + 1, text) }
        }
        return result
    }
}
