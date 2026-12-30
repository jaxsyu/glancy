using System.IO;
using System.IO.Compression;

namespace Glancy.Pdf;

// The public PDFium API does not expose arbitrary catalog/page dictionary keys.
// Inspect only the live cross-reference chain and reachable structural objects.
// A byte search would miss escaped names and object streams, and mistake literal
// text, images or a prior revision for document actions.
internal sealed partial class PdfStructure
{
    private readonly record struct Entry(int Kind, int Offset, int Extra);
    private readonly record struct ObjectStream(byte[] Bytes, (int Id, int Offset)[] Entries);
    private readonly Dictionary<int, Entry> _index = [];
    private readonly Dictionary<int, ObjectStream> _compressed = [];
    private readonly Dictionary<PdfRef, object> _resolved = [];
    private readonly byte[] _data;
    private readonly PdfBudget _budget;
    private readonly PdfMap _catalog;
    private bool _encrypted;

    private static PdfException Unknown() => new(PdfIssue.Unsupported);

    internal PdfStructure(byte[] data, CancellationToken token)
    {
        _data = data;
        _budget = new(token);
        int start = data.AsSpan().LastIndexOf("startxref"u8);
        if (start < 0) throw Unknown();
        int offset = new PdfLex(data, start + 9, _budget).Natural();
        var chain = new HashSet<int>();
        PdfRef? root = null;
        while (offset > 0)
        {
            if (!chain.Add(offset) || chain.Count > 128) throw Unknown();
            var input = new PdfLex(data, offset, _budget);
            PdfMap trailer;
            if (input.Take("xref"u8))
            {
                var table = new Dictionary<int, Entry>();
                while (!input.Take("trailer"u8))
                {
                    int first = input.Natural(), count = input.Natural();
                    CheckRange(first, count);
                    for (int i = 0; i < count; i++)
                    {
                        _budget.Consume();
                        int at = input.Natural(), generation = input.Natural();
                        int type = input.Take("n"u8) ? 1 : input.Take("f"u8) ? 0 : throw Unknown();
                        if (!table.TryAdd(first + i, new(type, at, generation))) throw Unknown();
                    }
                }
                trailer = input.Read() as PdfMap ?? throw Unknown();
                if (trailer.Int("XRefStm") is > 0 and var more)
                    ReadIndex(new PdfLex(data, more, _budget));
                foreach (var (id, entry) in table) _index.TryAdd(id, entry);
            }
            else trailer = ReadIndex(input);
            if (root == null && trailer.TryGetValue("Root", out var r))
                root = r is PdfRef reference ? reference : throw Unknown();
            _encrypted |= trailer.ContainsKey("Encrypt");
            offset = trailer.Int("Prev");
        }
        _catalog = Map(root);
    }

    private static void CheckRange(int first, int count)
    {
        if (count > 1_000_000 || first > int.MaxValue - count) throw Unknown();
    }

    private PdfMap ReadIndex(PdfLex input)
    {
        input.Natural();
        input.Natural();
        input.Expect("obj"u8);
        if (input.Read() is not PdfMap stream || !stream.Is("Type", "XRef") ||
            stream.GetValueOrDefault("W") is not List<object> { Count: 3 } widths) throw Unknown();
        var sizes = widths.Select(PdfLex.Integer).ToArray();
        if (sizes.Any(s => s > 8) || sizes[1] == 0) throw Unknown();
        var data = Decode(stream, input.StreamStart(), 16 << 20);
        int pos = 0;
        int Read(int n, int fallback = 0)
        {
            if (n == 0) return fallback;
            if (pos > data.Length - n) throw Unknown();
            ulong result = 0;
            for (int i = 0; i < n; i++) result = (result << 8) | data[pos++];
            return result <= int.MaxValue ? (int)result : throw Unknown();
        }
        var ranges = stream.GetValueOrDefault("Index") as List<object> ?? [0d, (double)stream.Int("Size")];
        if (ranges.Count % 2 != 0) throw Unknown();
        for (int i = 0; i < ranges.Count; i += 2)
        {
            int first = PdfLex.Integer(ranges[i]), count = PdfLex.Integer(ranges[i + 1]);
            CheckRange(first, count);
            for (int j = 0; j < count; j++)
            {
                _budget.Consume();
                _index.TryAdd(first + j, new(Read(sizes[0], 1), Read(sizes[1]), Read(sizes[2])));
            }
        }
        if (pos != data.Length) throw Unknown();
        return stream;
    }

    private PdfLex Source(PdfRef reference)
    {
        if (!_index.TryGetValue(reference.Id, out var entry)) throw Unknown();
        if (entry.Kind == 1 && entry.Extra == reference.Generation)
        {
            var input = new PdfLex(_data, entry.Offset, _budget);
            if (input.Natural() != reference.Id || input.Natural() != reference.Generation) throw Unknown();
            input.Expect("obj"u8);
            return input;
        }
        if (entry.Kind != 2 || reference.Generation != 0 || _encrypted) throw Unknown();
        if (!_compressed.TryGetValue(entry.Offset, out var bundle))
        {
            if (!_index.TryGetValue(entry.Offset, out var parent) || parent.Kind != 1) throw Unknown();
            var input = Source(new(entry.Offset, 0));
            if (input.Read() is not PdfMap stream || !stream.Is("Type", "ObjStm")) throw Unknown();
            int count = stream.Int("N"), first = stream.Int("First");
            if (count is < 1 or > 65536 || first < 0) throw Unknown();
            var bytes = Decode(stream, input.StreamStart(), 8 << 20);
            var header = new PdfLex(bytes, 0, _budget);
            var entries = new (int, int)[count];
            for (int i = 0; i < count; i++)
            {
                _budget.Consume();
                int id = header.Natural(), offset = header.Natural();
                if (first >= bytes.Length - offset || header.Position > first) throw Unknown();
                entries[i] = (id, first + offset);
            }
            _compressed.Add(entry.Offset, bundle = new(bytes, entries));
        }
        if ((uint)entry.Extra >= (uint)bundle.Entries.Length || bundle.Entries[entry.Extra].Id != reference.Id)
            throw Unknown();
        return new PdfLex(bundle.Bytes, bundle.Entries[entry.Extra].Offset, _budget);
    }

    private object? Resolve(object? value)
    {
        if (value is not PdfRef reference) return value;
        if (!_resolved.TryGetValue(reference, out var result))
        {
            result = Source(reference).Read();
            if (result is PdfRef) throw Unknown();
            _resolved.Add(reference, result);
        }
        return result;
    }

    private PdfMap Map(object? value) => Resolve(value) as PdfMap ?? throw Unknown();
    private List<object> ArrayOf(object? value) => Resolve(value) as List<object> ?? throw Unknown();
    private object? Get(PdfMap dict, string key) => Resolve(dict.GetValueOrDefault(key));

    private byte[] Decode(PdfMap stream, int start, int limit)
    {
        int length = stream.Int("Length");
        if (length < 1 || length > limit || start > _data.Length - length) throw Unknown();
        new PdfLex(_data, start + length, _budget).Expect("endstream"u8);
        _budget.Consume(length);
        if (!stream.ContainsKey("Filter")) return _data.AsSpan(start, length).ToArray();
        if (!stream.Is("Filter", "FlateDecode") && (stream.GetValueOrDefault("Filter") is not List<object> filters ||
            filters is not [PdfName { Value: "FlateDecode" }])) throw Unknown();
        using var input = new MemoryStream(_data, start, length, false);
        using var inflater = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        Span<byte> buffer = stackalloc byte[8192];
        try
        {
            int n;
            while ((n = inflater.Read(buffer)) > 0)
            {
                _budget.Consume(n);
                if (output.Length + n > limit) throw Unknown();
                output.Write(buffer[..n]);
            }
        }
        catch (InvalidDataException) { throw Unknown(); }
        var result = output.ToArray();
        if (!stream.TryGetValue("DecodeParms", out var parms)) return result;
        if (parms is List<object> { Count: 1 } args) parms = args[0];
        if (parms is DBNull) return result;
        if (parms is not PdfMap predict) throw Unknown();
        int predictor = predict.Int("Predictor", 1);
        if (predictor == 1) return result;
        if (predictor is < 10 or > 15 || predict.Int("Colors", 1) != 1 ||
            predict.Int("BitsPerComponent", 8) != 8) throw Unknown();
        return UndoPrediction(result, predict.Int("Columns", 1));
    }

    private static byte[] UndoPrediction(byte[] bytes, int cols)
    {
        if (cols is < 1 or > 65536 || bytes.Length % (cols + 1) != 0) throw Unknown();
        int dest = 0;
        for (int i = 0; i < bytes.Length;)
        {
            int kind = bytes[i++];
            for (int col = 0; col < cols; col++)
            {
                int left = col == 0 ? 0 : bytes[dest - 1], up = dest < cols ? 0 : bytes[dest - cols];
                int diag = col == 0 || dest < cols ? 0 : bytes[dest - cols - 1];
                int p = left + up - diag, a = Math.Abs(p - left), b = Math.Abs(p - up), c = Math.Abs(p - diag);
                var prediction = kind switch
                {
                    0 => 0, 1 => left, 2 => up, 3 => (left + up) / 2,
                    4 => a <= b && a <= c ? left : b <= c ? up : diag,
                    _ => throw Unknown()
                };
                bytes[dest++] = (byte)(bytes[i++] + prediction);
            }
        }
        return bytes[..dest];
    }
}
