using Glancy.Files;

namespace Glancy.Reading;

internal sealed class SessionDocument
{
    public required string Path { get; init; }
    public required string DisplayName { get; init; }
    public required ReadingDocument Document { get; init; }
    internal FirstPicture? Ahead { get; init; }
    public required DocumentReadStatus Status { get; init; }
    public FileRevision? Revision { get; init; }
}

internal sealed class LoadResult
{
    public required int LoadId { get; init; }
    public required bool Succeeded { get; init; }
    public required string Feedback { get; init; }
    public SessionDocument? Document { get; init; }
    public DocumentReadStatus Status { get; init; } = DocumentReadStatus.Failed;
}

internal sealed class ReadingSession : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource _cts = new();
    private int _loadId;
    private bool _disposed;
    private (string Path, FileRevision? Expected, Task<LoadResult> Result)? _initial;

    public ReadingSession() { }

    // A primary launch with one local Markdown path has no window or
    // duplicate to resolve first. Keep normal handle validation on the worker.
    internal static ReadingSession? PrepareFirst(LaunchBatch batch) =>
        batch is { Rejected: 0, Paths: [var path] } && LocalFile.ValidPath(path) &&
            MarkdownPath.IsMarkdownFile(path) ? new(path, null) : null;

    // Only for a new window after path dispatch and deduplication. The view
    // still checks identity, version and the latest reading intent at commit.
    internal ReadingSession(string? initialPath, FileRevision? expected)
    {
        if (initialPath == null || !MarkdownPath.IsMarkdownFile(initialPath)) return;
        int id = BeginLoad();
        var token = Token;
        _initial = (initialPath, expected, Task.Run(() =>
            LoadMarkdown(initialPath, id, token, expected: expected), token));
    }

    public int CurrentLoadId
    {
        get
        {
            lock (_gate)
            {
                return _loadId;
            }
        }
    }

    public bool IsAlive
    {
        get
        {
            lock (_gate)
            {
                return !_disposed;
            }
        }
    }

    public int BeginLoad() => BeginLoad(null, null, out _);

    internal int BeginLoad(string? path, FileRevision? expected, out Task<LoadResult>? first)
    {
        first = null;
        CancellationTokenSource previous;
        int loadId;
        lock (_gate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(ReadingSession));
            }

            if (_initial is { } initial)
            {
                _initial = null;
                if (path == initial.Path && expected == initial.Expected)
                {
                    first = initial.Result;
                    return _loadId;
                }
            }
            previous = _cts;
            _cts = new CancellationTokenSource();
            loadId = ++_loadId;
        }

        previous.Cancel();
        previous.Dispose();
        return loadId;
    }

    public CancellationToken Token
    {
        get
        {
            lock (_gate)
            {
                return _cts.Token;
            }
        }
    }

    public bool IsCurrent(int loadId)
    {
        lock (_gate)
        {
            return !_disposed && _loadId == loadId;
        }
    }

    public static LoadResult LoadMarkdown(string path, int loadId, CancellationToken token, ReadingDocument? previous = null,
        FileRevision? expected = null)
    {
        token.ThrowIfCancellationRequested();
        if (!MarkdownPath.IsMarkdownFile(path))
        {
            return Fail(loadId, "请选择 Markdown 文件。");
        }

        if (MarkdownPath.IsNetworkSharePath(path))
        {
            return Fail(loadId, "不能打开网络共享上的文件。");
        }

        var decoded = Utf8DocumentReader.ReadText(path, token, expected);
        token.ThrowIfCancellationRequested();
        if (previous != null && decoded.Status is DocumentReadStatus.Read or DocumentReadStatus.Empty
            && previous.SourceText == decoded.Text)
            return Complete(path, loadId, previous, decoded.Status, decoded.Revision);
        return decoded.Status switch
        {
            DocumentReadStatus.Read => ParseOrFail(path, loadId, decoded.Text, decoded.Status, decoded.Revision),
            DocumentReadStatus.Empty => ParseOrFail(path, loadId, string.Empty, decoded.Status, decoded.Revision),
            _ => ReadError(decoded.Status, loadId)
        };
    }

    internal static LoadResult ReadError(DocumentReadStatus status, int loadId) =>
        status switch
        {
            DocumentReadStatus.NotLocal => Fail(loadId, "只能读取已经下载到本机的普通文件。", status),
            DocumentReadStatus.Changed => Changed(loadId),
            DocumentReadStatus.DecodeFailed => Fail(loadId, "无法按 UTF-8 读取这份文件。", status),
            DocumentReadStatus.Missing => Fail(loadId, "找不到这份文件。", status),
            DocumentReadStatus.NotAFile => Fail(loadId, "这不是一份文件。", status),
            DocumentReadStatus.AccessDenied => Fail(loadId, "没有读取这份文件的权限。", status),
            _ => Fail(loadId, "无法打开这份文件。"),
        };

    private static LoadResult ParseOrFail(string path, int loadId, string text, DocumentReadStatus status, FileRevision? revision)
    {
        try
        {
            return Complete(path, loadId, MarkdownReader.Parse(text), status, revision);
        }
        catch (ArgumentException)
        {
            return Fail(loadId, "无法解析这份 Markdown。");
        }
    }

    private static LoadResult Complete(string path, int loadId, ReadingDocument document, DocumentReadStatus status, FileRevision? revision) =>
        new()
        {
            LoadId = loadId,
            Succeeded = true,
            Status = status,
            Feedback = status == DocumentReadStatus.Empty ? "这份文件是空的。" : string.Empty,
            Document = new SessionDocument
            {
                Path = path,
                DisplayName = MarkdownPath.DisplayName(path),
                Document = document,
                Ahead = FirstPicture.Find(document),
                Revision = revision,
                Status = status,
            },
        };

    internal static LoadResult Changed(int loadId) =>
        Fail(loadId, "文件正在更新，请稍后重试。", DocumentReadStatus.Changed);

    private static LoadResult Fail(int loadId, string feedback, DocumentReadStatus status = DocumentReadStatus.Failed) =>
        new()
        {
            LoadId = loadId,
            Succeeded = false,
            Status = status,
            Feedback = feedback,
        };

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _initial = null;
            _loadId++;
            _cts.Cancel();
            _cts.Dispose();
        }
    }
}
