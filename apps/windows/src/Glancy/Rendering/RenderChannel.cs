using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace Glancy.Rendering;

// Layout matches Request in Glancy.Render/engine.h. No named kernel
// objects, temporary files, process arguments or logs contain the input.
internal sealed class RenderChannel : IDisposable
{
    private const int MaxResult = 262144, Header = 36;
    private readonly MemoryMappedFile _memory;
    private readonly MemoryMappedViewAccessor _view;
    private readonly AutoResetEvent _input;
    private readonly AutoResetEvent _output;
    private readonly RenderProcess _child;

    internal RenderChannel()
    {
        _memory = MemoryMappedFile.CreateNew(null, Header + MaxResult);
        try
        {
            _view = _memory.CreateViewAccessor(0, Header + MaxResult);
            _input = new(false);
            _output = new(false);
            _child = new(_memory.SafeMemoryMappedFileHandle, _input.SafeWaitHandle, _output.SafeWaitHandle);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal bool Exited => _child.WaitOne(0);

    internal byte[] Send(string? language, string text, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!RenderWorker.Valid(language, text)) throw new ArgumentOutOfRangeException(nameof(text));
        byte[] name = language == null ? [] : Encoding.UTF8.GetBytes(language);
        var data = Encoding.UTF8.GetBytes(text);
        _view.Write(0, language == null ? 2 : 1);
        _view.Write(4, name.Length);
        _view.Write(8, data.Length);
        if (name.Length != 0) _view.WriteArray(12, name, 0, name.Length);
        _view.WriteArray(Header, data, 0, data.Length);
        if (!_input.Set()) throw new IOException();

        int signal = WaitHandle.WaitAny([_output, _child, token.WaitHandle], 3500);
        token.ThrowIfCancellationRequested();
        if (signal != 0) throw new IOException();
        int size = _view.ReadInt32(8);
        if (size < 0 || size > (language == null ? MaxResult : 32768)) throw new InvalidDataException();
        if (size == 0) return [];
        var result = new byte[size];
        if (_view.ReadArray(Header, result, 0, size) != size) throw new IOException();
        return result;
    }

    public void Dispose()
    {
        _child?.Dispose();
        _output?.Dispose();
        _input?.Dispose();
        _view?.Dispose();
        _memory.Dispose();
    }
}
