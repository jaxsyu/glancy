import AppKit
import CoreText

let base = URL(fileURLWithPath: "fixtures", isDirectory: true)
try FileManager.default.createDirectory(at: base, withIntermediateDirectories: true)

func markdown(_ name: String, length: Int) throws {
    var source = """
    # 阅读实验 · Field notes

    段落 Alpha 带有 **中文重点** 和 English text。

    复制起点 Beta，下一行是宽表格。

    | Station | elevation above sea level | annual rainfall (mm) | latitude and longitude | average temperature | observation period | comments |
    | --- | --- | --- | --- | --- | --- | --- |
    | Beijing | 44 | 532.1 | 39.9042 N 116.4074 E | 13.3 | 2010 through 2020 | 表格末列值 |
    | Shanghai | 4 | 1166 | 31.2304 N 121.4737 E | 17.1 | 2010 through 2020 | 雨季 |

    复制终点 Gamma

    ~~~swift
    func read() {
        let text = "\(String(repeating: "1234567890", count: 15))代码末尾词"
        print(text)
    }
    ~~~

    > 引用内容，记录温度与降水。Weather observations.

    1. 记录时间
    2. 校验数据

    ![本地色卡](sample.png)

    - 可离线阅读
    - ![网络图片](https://example.invalid/blocked.png)

    """
    let prose = "从清晨到傍晚，观测站每隔一小时测量气温与降水量。The same instrument records wind speed and direction over an open field. "
    var section = 1
    while source.utf8.count < length - 6400 {
        source += "\n## 第\(section)节 · Notes\n\n"
        for row in 1...10 {
            let label = section == 3 && row == 6 ? "锚点段落" : "观测记录"
            source += "\(label) \(section)-\(row) · " + String(repeating: prose, count: 3) + "\n\n"
        }
        section += 1
    }
    while source.utf8.count < length - 620 { source += prose + "\n\n" }
    source += "\nEndMarker · 终点\n\n"
    precondition(source.utf8.count <= length)
    source += String(repeating: "x", count: length - source.utf8.count)
    try source.write(to: base.appendingPathComponent(name), atomically: true, encoding: .utf8)
}

var seed: UInt64 = 12
func raster(_ width: Int, _ height: Int, card: Bool = false) -> CGImage {
    var data = Data(count: width * height * 3)
    data.withUnsafeMutableBytes { (bytes: UnsafeMutableRawBufferPointer) in
        for i in bytes.indices {
            seed = seed &* 6364136223846793005 &+ 1
            bytes[i] = card ? [[32,83,95],[63,147,142],[240,186,99],[203,94,78]][i / 3 % width * 4 / width][i % 3] : UInt8(seed >> 56)
        }
    }
    return CGImage(width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 24, bytesPerRow: 3 * width,
                   space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: [], provider: CGDataProvider(data: data as CFData)!,
                   decode: nil, shouldInterpolate: false, intent: .defaultIntent)!
}

func report(_ pages: Int, name: String, side: Int) {
    var rect = CGRect(x: 0, y: 0, width: 612, height: 792)
    let pdf = CGContext(base.appendingPathComponent(name) as CFURL, mediaBox: &rect, nil)!
    for n in 1...pages {
        pdf.beginPDFPage(nil)
        func line(_ string: String, y: Int, size: CGFloat = 16) {
            let attr = NSAttributedString(string: string, attributes: [.font: NSFont.systemFont(ofSize: size)])
            pdf.textPosition = CGPoint(x: 46, y: y)
            CTLineDraw(CTLineCreateWithAttributedString(attr), pdf)
        }
        line("Observatory    /    观测站月报    \(n)", y: 710, size: 23)
        line(n == 42 ? "维护成本  72846 元" : "样本数量  \(n * 30)", y: 650, size: 19)
        line("Daily report   ·   Section \(n) of \(pages)", y: 610)
        if n == pages { line("LastPageToken", y: 550) }
        pdf.draw(raster(side, side), in: CGRect(x: 46, y: 230, width: 262, height: 262))
        pdf.endPDFPage()
    }
    pdf.closePDF()
}

try NSBitmapImageRep(cgImage: raster(220, 42, card: true)).representation(using: .png, properties: [:])!
    .write(to: base.appendingPathComponent("sample.png"))
try markdown("sample.md", length: 100 * 1024)
try markdown("second.markdown", length: 100 * 1024)
try markdown("long.md", length: 5 * 1024 * 1024)
report(50, name: "sample.pdf", side: 263)
report(500, name: "long.pdf", side: 48)
