import Foundation
import PDFKit
import ReaderCore

// One tree per displayed revision, built only when navigation is requested.
final class NavigationTree {
    final class Item: NSObject {
        let revision: Int
        private let originalTitle: String
        var title: String { originalTitle.isEmpty && bookmark != nil ? L10n.text("sidebar.untitled") : originalTitle }
        let level: Int
        let heading: MarkdownOutline.Entry?
        let bookmark: PDFOutline?
        let page: Int?
        var depth = 0
        weak var parent: Item?
        var children: [Item] = []

        init(_ revision: Int, title: String, level: Int, heading: MarkdownOutline.Entry? = nil,
             bookmark: PDFOutline? = nil, page: Int? = nil) {
            self.revision = revision
            originalTitle = title
            self.level = level
            self.heading = heading
            self.bookmark = bookmark
            self.page = page
        }
    }

    let revision: Int
    private(set) var roots: [Item] = []
    private(set) var items: [Item] = []
    private var byBlock: [Int: Item] = [:]
    private var pages: [(Int, Item)] = []

    init(_ reader: ReaderWindow) {
        revision = reader.session.revision
        if let pdf = reader.pdf {
            var ancestors: [Item] = []
            pdf.forEachBookmark { bookmark, depth in
                let name = bookmark.label?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                let item = Item(revision, title: name, level: depth + 1,
                                bookmark: bookmark, page: pdf.pageNumber(for: bookmark))
                ancestors.removeLast(ancestors.count - depth)
                append(item, parent: ancestors.last)
                ancestors.append(item)
                if let page = item.page { pages.append((page, item)) }
            }
            pages.sort { $0.0 < $1.0 }
        } else if let outline = reader.markdown?.outline {
            for entry in outline.entries {
                let item = Item(revision, title: entry.title, level: entry.level, heading: entry)
                append(item, parent: entry.parentIndex.map { items[$0] })
                byBlock[entry.block] = item
            }
        }
    }

    private func append(_ item: Item, parent: Item?) {
        item.parent = parent
        if let parent {
            item.depth = parent.depth + 1
            parent.children.append(item)
        } else { roots.append(item) }
        items.append(item)
    }

    func current(in reader: ReaderWindow) -> Item? {
        guard revision == reader.session.revision else { return nil }
        if let md = reader.markdown, let block = md.chapterBlock,
           let entry = md.outline?.currentSection(atBlock: block) { return byBlock[entry.block] }
        guard let page = reader.pdf?.pageNumber else { return nil }
        var low = 0, high = pages.count
        while low < high {
            let mid = (low + high) / 2
            if pages[mid].0 <= page { low = mid + 1 } else { high = mid }
        }
        return low == 0 ? nil : pages[low - 1].1
    }
}
