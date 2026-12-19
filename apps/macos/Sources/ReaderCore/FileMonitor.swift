import Foundation

/// Watches only the selected path. A parent directory descriptor can require
/// a second privacy grant on macOS even when the user opened the file.
public final class FileMonitor {
    public struct Stamp: Equatable {
        private let device: dev_t
        private let inode: ino_t
        public let length: off_t
        private let seconds: Int
        private let nanoseconds: Int
        private let mode: mode_t

        public init(at url: URL, noFollow: Bool = false) throws {
            var value = stat()
            guard fstatat(AT_FDCWD, url.path, &value, noFollow ? AT_SYMLINK_NOFOLLOW_ANY : 0) == 0 else {
                throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
            }
            guard value.st_mode & S_IFMT == S_IFREG else { throw POSIXError(.EINVAL) }
            self.init(value)
        }

        fileprivate init(_ value: stat) {
            device = value.st_dev
            inode = value.st_ino
            length = value.st_size
            seconds = value.st_mtimespec.tv_sec
            nanoseconds = value.st_mtimespec.tv_nsec
            mode = value.st_mode
        }

        fileprivate func sameFile(as other: Stamp?) -> Bool {
            device == other?.device && inode == other?.inode
        }
    }

    private let url: URL
    private let noFollow: Bool
    private let invalidated: () -> Void
    private let changed: () -> Void
    private let queue = DispatchQueue(label: "org.glancy.events")
    private var file: DispatchSourceFileSystemObject?
    private var observed: Stamp?
    private var pending: DispatchWorkItem?
    private var retry: DispatchWorkItem?

    public init(_ url: URL, noFollow: Bool = false, invalidated: @escaping () -> Void = {}, changed: @escaping () -> Void) {
        self.invalidated = invalidated
        self.url = url
        self.noFollow = noFollow
        self.changed = changed
        queue.async { [weak self] in self?.check(initial: true) }
    }

    deinit {
        retry?.cancel()
        pending?.cancel()
        file?.cancel()
    }

    public func recheck(force: Bool = false) {
        queue.async { [weak self] in self?.check(force: force) }
    }

    // All descriptor and retry state lives on the monitor queue. A rename may
    // already have installed a new file, even with identical size and mtime.
    private func check(initial: Bool = false, force: Bool = false, attempt: Int = 0) {
        retry?.cancel()
        retry = nil
        let previous = observed
        observed = try? Stamp(at: url, noFollow: noFollow)
        if observed?.sameFile(as: previous) != true {
            file?.cancel()
            file = nil
        }
        if file == nil, observed != nil { bind() }
        if force || (!initial && observed != previous) { schedule() }

        // Stop probing a missing path. A retry or window activation can resume.
        let delays = [250, 750, 2000, 4000]
        if file == nil, attempt < delays.count {
            let item = DispatchWorkItem { [weak self] in self?.check(attempt: attempt + 1) }
            retry = item
            queue.asyncAfter(deadline: .now() + .milliseconds(delays[attempt]), execute: item)
        }
    }

    private func bind() {
        let fd = open(url.path, O_EVTONLY | O_CLOEXEC | (noFollow ? O_NOFOLLOW_ANY : 0))
        guard fd >= 0 else { return }
        var info = stat()
        guard fstat(fd, &info) == 0, Stamp(info).sameFile(as: observed) else {
            close(fd)
            return
        }
        let replaced: DispatchSource.FileSystemEvent = [.delete, .rename, .revoke]
        let source = DispatchSource.makeFileSystemObjectSource(fileDescriptor: fd,
            eventMask: replaced.union([.write, .extend, .attrib]), queue: queue)
        // Registration is asynchronous. Recheck only after the kernel watch
        // is active so a save between stat, open and registration isn't lost.
        source.setRegistrationHandler { [weak self] in
            guard let self, self.file?.handle == UInt(fd) else { return }
            self.check()
        }
        source.setEventHandler { [weak self] in
            guard let self, let current = self.file, current.handle == UInt(fd) else { return }
            let events = current.data
            if !events.isDisjoint(with: replaced) {
                current.cancel()
                self.file = nil
            }
            // A truncate can arrive as NOTE_ATTRIB alone. Ignore Finder metadata updates.
            self.check(force: events != .attrib)
        }
        source.setCancelHandler { close(fd) }
        file = source
        source.resume()
    }

    private func schedule() {
        DispatchQueue.main.async { [weak self] in self?.invalidated() }
        pending?.cancel()
        let item = DispatchWorkItem { [weak self] in self?.changed() }
        pending = item
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(220), execute: item)
    }
}
