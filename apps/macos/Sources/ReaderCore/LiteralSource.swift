import Foundation
import Markdown

/// Swift Markdown interprets escapes and emphasis inside math and
/// inline HTML. Recover those runs from the original UTF-8 columns, before
/// calculating any TextKit offsets. Never reparse the document.
final class LiteralSource {
    private let bytes: String.UTF8View
    private lazy var lines = bytes.split(separator: 10, omittingEmptySubsequences: false)
    private let hasMath: Bool
    private let hasLiterals: Bool
    let hasHTML: Bool
    private var extraBlankLines: [Int: UInt32] = [:]

    init(_ markdown: String) {
        bytes = markdown.utf8
        hasMath = bytes.contains(UInt8(ascii: "$")) || bytes.contains(UInt8(ascii: "\\"))
        hasHTML = bytes.contains(UInt8(ascii: "<"))
        hasLiterals = hasMath || hasHTML

        // cmark can include trailing blank lines in a list's source range.
        // Index only extra gaps by the next nonblank line, without splitting
        // long documents into lines or keeping whitespace in the text model.
        var source = markdown
        source.withUTF8 { buffer in
            var line = 1, lastContent = 0
            var previous: UInt8 = 0
            for byte in buffer {
                if byte == 10 || byte == 13 {
                    if byte != 10 || previous != 13 { line += 1 }
                } else if line != lastContent && byte != 32 && byte != 9 {
                    if lastContent > 0 && line - lastContent > 2 {
                        extraBlankLines[line] = UInt32(clamping: line - lastContent - 2)
                    }
                    lastContent = line
                }
                previous = byte
            }
        }
    }

    // Containers and their first children often start on the same line.
    func takeExtraBlankLines(before node: Markup) -> UInt32? {
        guard !extraBlankLines.isEmpty, let line = node.range?.lowerBound.line else { return nil }
        return extraBlankLines.removeValue(forKey: line)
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

    // Preserve CRLF, spelling and entities for the source popover. The AST
    // normalizes line endings and adds a synthetic final newline to HTMLBlock.
    func original(_ first: Markup, through last: Markup) -> String? {
        guard let from = first.range?.lowerBound, let to = last.range?.upperBound,
              let start = index(from), let end = index(to), start <= end else { return nil }
        return String(bytes: bytes[start..<end], encoding: .utf8)
    }

    // If cmark did not supply usable columns (e.g. a malformed last
    // token), keep the original lines inert. Never reconstruct HTML from text.
    func originalLines(_ first: Markup, through last: Markup) -> String {
        guard let start = first.range?.lowerBound.line, let end = last.range?.upperBound.line,
              lines.indices.contains(start - 1), lines.indices.contains(end - 1), start <= end else {
            return (first as? InlineHTML)?.rawHTML ?? (first as? HTMLBlock)?.rawHTML ?? ""
        }
        return String(decoding: bytes[lines[start - 1].startIndex..<lines[end - 1].endIndex], as: UTF8.self)
    }

    func original(_ node: HTMLBlock) -> String {
        var raw = node.rawHTML
        if raw.last == "\n" { raw.removeLast() }
        if let exact = original(node, through: node),
           exact.replacingOccurrences(of: "\r\n", with: "\n") == raw { return exact }
        return raw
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

    struct Run {
        let end: Int
        let text: String
        var formulas: [Block.Formula] = []
    }

    // A blank line, list or heading inside display math can split it into
    // separate Markdown blocks. Only accept standalone paragraph delimiters.
    func displays(in document: Document) -> [Int: Run] {
        guard hasMath else { return [:] }
        var result: [Int: Run] = [:]
        var open: (index: Int, position: SourceLocation, close: String)?
        for (i, child) in document.children.enumerated() {
            guard child is Paragraph, let range = child.range else { continue }
            let start = range.lowerBound, end = range.upperBound
            if let a = index(start), a < lines[start.line - 1].endIndex,
               bytes[a] == UInt8(ascii: "$") || bytes[a] == UInt8(ascii: "\\") {
                let rest = bytes[a..<lines[start.line - 1].endIndex]
                let marker = String(decoding: rest, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
                if let close = marker.hasPrefix("$$") ? "$$" : (marker.hasPrefix(#"\["#) ? #"\]"# : nil),
                   let text = raw(start, end), text.hasSuffix(close), text.utf8.count > 4,
                   !text.hasPrefix("$$$"), !text.hasSuffix("$$$"),
                   !text.dropFirst(2).dropLast(2).contains(close) {
                    // A complete independent paragraph takes precedence over
                    // an earlier unmatched delimiter. Never swallow its prefix.
                    open = nil
                    result[i] = Run(end: i + 1, text: text)
                    continue
                }
                if open == nil, marker == "$$" || marker == #"\["# {
                    open = (i, start, marker == "$$" ? "$$" : #"\]"#)
                }
            }
            if let first = open, end.line > first.position.line, let b = index(end) {
                let line = lines[end.line - 1]
                guard String(decoding: bytes[line.startIndex..<b], as: UTF8.self)
                    .trimmingCharacters(in: .whitespaces) == first.close,
                      let text = raw(first.position, end) else { continue }
                result[first.index] = Run(end: i + 1, text: text)
                open = nil
            }
        }
        return result
    }

    // Match delimiters in text nodes only. Code, link destinations and HTML
    // attributes cannot start a formula. A pair can enclose other inline nodes.
    private static let delimiter = try! NSRegularExpression(pattern: #"\\[\\$()\[\]]|\$+"#)

    func runs(in node: Markup) -> [Int: Run] {
        guard hasLiterals, let bounds = node.range, let a = index(bounds.lowerBound), let b = index(bounds.upperBound),
              a < b else { return [:] }
        let part = bytes[a..<b]
        guard part.contains(UInt8(ascii: "<")) || part.contains(UInt8(ascii: "$")) ||
              part.contains(UInt8(ascii: "\\")) else { return [:] }
        align(node, bounds, part)
        typealias Start = (index: Int, position: SourceLocation)
        var intervals: [(start: Start, last: Int, end: SourceLocation)] = []
        var math: (start: Start, close: String, offset: String.Index)?
        var formulas: [(start: String.Index, end: String.Index, delimiter: Int)] = []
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
            if child is InlineHTML { math = nil }
            guard hasMath, child is Text, let text = raw(range.lowerBound, range.upperBound),
                  text.utf8.contains(UInt8(ascii: "$")) || text.utf8.contains(UInt8(ascii: "\\")) else { continue }
            guard let base = index(range.lowerBound) else { continue }
            let string = text as NSString
            for match in Self.delimiter.matches(in: text, range: NSRange(location: 0, length: string.length)) {
                let token = string.substring(with: match.range)
                guard let r = Range(match.range, in: text) else { continue }
                let left = bytes.index(base, offsetBy: text.utf8.distance(from: text.startIndex, to: r.lowerBound))
                let right = bytes.index(left, offsetBy: token.utf8.count)
                let before = text[..<r.lowerBound].last
                let after = text[r.upperBound...].first
                // A double dollar between two inline expressions closes the
                // first and immediately starts the second. Longer runs are literal.
                let adjacent = token == "$$" && math?.close == "$" && before?.isWhitespace != true
                    && after?.isWhitespace == false
                if token.first == "$", token.count > 2 { math = nil; continue }
                if let opened = math, opened.close == token || adjacent {
                    if token == "$", before?.isWhitespace == true || after?.isNumber == true {
                        math = nil
                    } else {
                        preserve(opened.start)
                        let end = adjacent ? bytes.index(after: left) : right
                        if opened.start.position.line == range.lowerBound.line,
                           opened.close == "$" || opened.close == #"\)"# {
                            formulas.append((opened.offset, end, opened.close.utf8.count))
                        }
                        math = nil
                        if adjacent { math = (start, "$", end) }
                        continue
                    }
                }
                if math == nil {
                    switch token {
                    case "$" where after?.isWhitespace != true: math = (start, token, left)
                    case "$$": math = (start, token, left)
                    case #"\("#: math = (start, #"\)"#, left)
                    case #"\["#: math = (start, #"\]"#, left)
                    default: break
                    }
                }
            }
        }
        var result: [Int: Run] = [:]
        var cursor = 0
        for span in intervals {
            guard let text = raw(span.start.position, span.end), var from = index(span.start.position),
                  let end = index(span.end) else { continue }
            var run = Run(end: span.last + 1, text: text)
            let literal = text as NSString
            var offset = 0
            while cursor < formulas.count, formulas[cursor].end <= end {
                let formula = formulas[cursor]
                cursor += 1
                guard from <= formula.start else { continue }
                let prefix = String(decoding: bytes[from..<formula.start], as: UTF8.self)
                offset += prefix.replacingOccurrences(of: "\r\n", with: "\n").utf16.count
                let length = String(decoding: bytes[formula.start..<formula.end], as: UTF8.self).utf16.count
                if length > 2 * formula.delimiter,
                   literal.length >= offset + length,
                   !literal.substring(with: NSRange(location: offset + formula.delimiter,
                       length: length - 2 * formula.delimiter)).allSatisfy({ $0.isWhitespace }) {
                    run.formulas.append(.init(range: NSRange(location: offset, length: length),
                                              delimiter: formula.delimiter))
                }
                offset += length
                from = formula.end
            }
            result[span.start.index] = run
        }
        return result
    }
}
