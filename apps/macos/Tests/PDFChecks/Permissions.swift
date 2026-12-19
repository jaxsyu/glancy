import AppKit
import CoreText

// Test-only passwords. An empty user password permits viewing without copying.
let folder = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
for name in ["restricted", "locked"] {
    let file = folder.appendingPathComponent(name + ".pdf")
    let options: [CFString: Any] = [
        kCGPDFContextOwnerPassword: "fixture-owner",
        kCGPDFContextUserPassword: name == "locked" ? "fixture-reader" : "",
        kCGPDFContextAllowsCopying: false
    ]
    var rect = CGRect(x: 0, y: 0, width: 612, height: 792)
    let pdf = CGContext(file as CFURL, mediaBox: &rect, options as CFDictionary)!
    pdf.beginPDFPage(nil)
    pdf.textPosition = CGPoint(x: 60, y: 620)
    let text = NSAttributedString(string: "Budget 72846", attributes: [.font: NSFont.systemFont(ofSize: 24)])
    CTLineDraw(CTLineCreateWithAttributedString(text), pdf)
    pdf.endPDFPage()
    pdf.closePDF()
}
