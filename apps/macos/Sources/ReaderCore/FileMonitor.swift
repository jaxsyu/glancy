import Foundation

/// Watches only the selected path. A parent directory descriptor can require
/// a second privacy grant on macOS even when the user opened the file.
public final class FileMonitor {
    private struct Stamp: Equatable {
        let length: off_t
        let seconds: Int
        let nanoseconds: Int
        let mode: mode_t

        init?(_ fd: Int32) {
            var value = stat()
            guard fstat(fd, &value) == 0 else { return nil }
            length = value.st_size
            seconds = value.st_mtimespec.tv_sec
            nanoseconds = value.st_mtimespec.tv_nsec
            mode = value.st_mode
        }
    }

    private let url: URL
    private let invalidated: () -> Void
    private let changed: () -> Void
    private let queue = DispatchQueue(label: "org.glancy.events")
    private var file: DispatchSourceFileSystemObject?
    private var pending: DispatchWorkItem?

    public init(_ url: URL, invalidated: @escaping () -> Void = {}, changed: @escaping () -> Void) {
        self.invalidated = invalidated
        self.url = url
        self.changed = changed
        queue.async { [weak self] in self?.bind(initial: true) }
    }

    deinit {
        pending?.cancel()
        file?.cancel()
    }

    private func bind(initial: Bool = false) {
        let fd = open(url.path, O_EVTONLY | O_CLOEXEC)
        guard fd >= 0 else {
            queue.asyncAfter(deadline: .now() + .milliseconds(350)) { [weak self] in self?.bind() }
            return
        }
        var stamp = Stamp(fd)
        let replaced: DispatchSource.FileSystemEvent = [.delete, .rename, .revoke]
        let source = DispatchSource.makeFileSystemObjectSource(fileDescriptor: fd,
            eventMask: replaced.union([.write, .extend, .attrib]), queue: queue)
        source.setEventHandler { [weak self] in
            guard let self, let current = self.file else { return }
            let next = Stamp(fd)
            // A truncate can arrive as NOTE_ATTRIB alone. Ignore Finder metadata updates.
            if current.data == .attrib && next == stamp { return }
            stamp = next
            if !current.data.isDisjoint(with: replaced) {
                current.cancel()
                self.file = nil
                self.bind()
            }
            self.schedule()
        }
        source.setCancelHandler { close(fd) }
        file = source
        source.resume()
        if !initial { schedule() }
    }

    private func schedule() {
        // A prepared candidate is obsolete immediately, even while we
        // debounce the next read. Keep all session callbacks on main.
        DispatchQueue.main.async { [weak self] in self?.invalidated() }
        pending?.cancel()
        let item = DispatchWorkItem { [weak self] in self?.changed() }
        pending = item
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(135), execute: item)
    }
}
