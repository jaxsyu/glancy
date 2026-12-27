using System.IO;
using System.Text;
using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public sealed class Utf8DocumentReaderTests
{
    [Fact]
    public void ReadsUtf8WithBomAndCrlf()
    {
        var path = WriteTemp("第一行\r\n第二行");
        try
        {
            var result = Utf8DocumentReader.ReadText(path);
            Assert.Equal(DocumentReadStatus.Read, result.Status);
            Assert.True(result.HasUtf8Bom);
            Assert.Equal("第一行\r\n第二行", result.Text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EmptyFileIsDistinctFromDecodeFailure()
    {
        var emptyPath = WriteBytes([]);
        var invalidPath = WriteBytes([0xFF, 0xFE, 0x00]);
        try
        {
            var empty = Utf8DocumentReader.ReadText(emptyPath);
            var invalid = Utf8DocumentReader.ReadText(invalidPath);
            Assert.Equal(DocumentReadStatus.Empty, empty.Status);
            Assert.Equal(DocumentReadStatus.DecodeFailed, invalid.Status);
        }
        finally
        {
            File.Delete(emptyPath);
            File.Delete(invalidPath);
        }
    }

    [Fact]
    public void CancelsBetweenChunksWithoutDecoding()
    {
        using var cts = new CancellationTokenSource();
        using var stream = new OneByteStream([0x61, 0x62, 0x63, 0x64], cts);
        Assert.Throws<OperationCanceledException>(() =>
            Utf8DocumentReader.ReadSnapshot(stream, cts.Token));
        Assert.True(stream.WasCanceledDuringRead);
        Assert.True(stream.CanRead);
    }

    [Fact]
    public void ReleasesFileAfterRead()
    {
        var path = WriteTemp("正文");
        try
        {
            _ = Utf8DocumentReader.ReadText(path);
            using var again = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(again.Length > 0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string WriteTemp(string text)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return path;
    }

    private static string WriteBytes(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private sealed class OneByteStream : Stream
    {
        private readonly byte[] _data;
        private readonly CancellationTokenSource _cts;
        private int _position;

        public OneByteStream(byte[] data, CancellationTokenSource cts)
        {
            _data = data;
            _cts = cts;
        }

        public bool WasCanceledDuringRead { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _data.Length;
        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= _data.Length)
            {
                return 0;
            }

            buffer[offset] = _data[_position++];
            if (_position == 1)
            {
                _cts.Cancel();
                WasCanceledDuringRead = true;
            }

            return 1;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
