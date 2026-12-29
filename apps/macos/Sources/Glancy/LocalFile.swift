import Foundation

/// Validate the same local, downloaded regular file before and after opening.
/// Never follow a symlink, including in a parent component.
enum LocalFile {
    enum Failure: Error {
        case access(Int32), unsafe, offline
    }

    static func readOnly(_ path: String, validate: (stat) throws -> Void = { _ in }) throws -> (stat, FileHandle) {
        var before = stat()
        guard fstatat(AT_FDCWD, path, &before, AT_SYMLINK_NOFOLLOW_ANY) == 0 else {
            throw Failure.access(errno)
        }
        guard before.st_mode & S_IFMT == S_IFREG else { throw Failure.unsafe }
        guard before.st_flags & UInt32(SF_DATALESS) == 0 else { throw Failure.offline }
        try validate(before)
        let fd = Darwin.open(path, O_RDONLY | O_NOFOLLOW_ANY | O_NONBLOCK | O_CLOEXEC)
        guard fd >= 0 else { throw Failure.access(errno) }
        let handle = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        var info = stat()
        var volume = statfs()
        guard fstat(fd, &info) == 0, info.st_mode & S_IFMT == S_IFREG,
              info.st_dev == before.st_dev, info.st_ino == before.st_ino,
              fstatfs(fd, &volume) == 0, volume.f_flags & UInt32(MNT_LOCAL | MNT_AUTOMOUNTED) == UInt32(MNT_LOCAL) else {
            throw Failure.unsafe
        }
        guard info.st_flags & UInt32(SF_DATALESS) == 0 else { throw Failure.offline }
        try validate(info)
        return (info, handle)
    }
}
