import AppKit
import ReaderCore

struct PreviewJob {
    enum Kind {
        case picture(String, Int?), dimensions(String), diagram(String), syntax(SyntaxInput), formula(MathRun)
    }
    let offset: Int
    let kind: Kind

    enum Output {
        case picture(Result<DecodedPicture, ImageFailure>)
        case dimensions(CGSize)
        case diagram(DiagramSVG)
        case syntax([SyntaxRun])
        case formula(MathDrawing)
        case failed
    }
}

/// Used only on the serial request queue. Bound retained results separately
/// from compressed input, image pixels and the service's per-call limits.
final class PreviewResources {
    let images: PreviewImages
    private let task: Operation
    private var bytesLeft = 24 * 1024 * 1024
    private var math: [MathRequest: MathDrawing] = [:]

    init(_ url: URL, task: Operation) {
        self.task = task
        images = PreviewImages(url, task: task)
    }

    func prepare(_ job: PreviewJob, scale: CGFloat, dark: Bool, contrast: Bool) -> PreviewJob.Output {
        do {
            switch job.kind {
            case let .dimensions(relative):
                return .dimensions(try images.dimensions(relative))
            case let .picture(path, _):
                do { return .picture(.success(try images.picture(.local(path), scale: scale))) }
                catch { return .picture(.failure(error as? ImageFailure ?? .unreadable)) }
            case let .diagram(source):
                guard source.utf8.count <= 16384, bytesLeft > 0 else { return .failed }
                let reply = try PreviewWorker(kind: .diagram, task: task).request(source)
                let svg = try JSONDecoder().decode(String.self, from: reply)
                guard let drawing = DiagramSVG(svg), drawing.cost <= bytesLeft,
                      drawing.image(dark: dark, contrast: contrast) != nil else { return .failed }
                bytesLeft -= drawing.cost
                return .diagram(drawing)
            case let .syntax(input):
                guard bytesLeft > 0 else { return .failed }
                let reply = try PreviewWorker(kind: .syntax, task: task).request([input.language, input.source])
                let runs = input.runs(reply)
                let cost = runs.count * MemoryLayout<SyntaxRun>.stride
                guard cost <= bytesLeft else { return .failed }
                bytesLeft -= cost
                return .syntax(runs)
            case let .formula(run):
                if let value = math[run.request] { return .formula(value) }
                guard bytesLeft > 0 else { return .failed }
                let reply = try PreviewWorker(kind: .math, task: task).request(run.request)
                guard let value = MathDrawing(try JSONDecoder().decode(MathRaster.self, from: reply)),
                      value.bytes <= bytesLeft else { return .failed }
                bytesLeft -= value.bytes
                if math.count < 512 { math[run.request] = value }
                return .formula(value)
            }
        } catch { return .failed }
    }
}
