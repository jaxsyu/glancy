using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace Glancy.Files;

// This is only an eligibility check for a user-requested handoff. Do not
// instantiate archived objects, resolve a DTD or follow an external entity.
internal static class PropertyList
{
    private const int MaxNodes = 100_000, MaxDepth = 64;
    private const string DocType = "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" " +
        "\"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly UnicodeEncoding Utf16 = new(true, false, true);

    internal static bool Valid(ReadOnlySpan<byte> bytes, CancellationToken token = default)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (bytes.StartsWith("bplist00"u8))
                return new Binary(bytes, token).Validate();

            string xml = Utf8.GetString(bytes).TrimStart('\ufeff');
            if (xml.IndexOf("<?", xml.StartsWith("<?xml ", StringComparison.Ordinal) ? 5 : 0,
                    StringComparison.Ordinal) >= 0) return false;
            int dtd = xml.IndexOf("<!DOCTYPE", StringComparison.Ordinal);
            if (dtd >= 0)
            {
                var before = xml.AsSpan(0, dtd).Trim();
                if (!xml.AsSpan(dtd).StartsWith(DocType) || !before.IsEmpty &&
                    !(before.StartsWith("<?xml ") && before.IndexOf("?>") == before.Length - 2))
                    return false;
                xml = xml.Remove(dtd, DocType.Length);
            }
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
            {
                XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit,
                MaxCharactersInDocument = 4 * 1024 * 1024, IgnoreComments = true
            });
            if (!reader.Read()) return false;
            if (reader.NodeType == XmlNodeType.XmlDeclaration)
            {
                if (reader.GetAttribute("encoding") is { } encoding &&
                    !encoding.Equals("utf-8", StringComparison.OrdinalIgnoreCase)) return false;
                reader.Read();
            }
            SkipSpace(reader);
            if (reader.NodeType != XmlNodeType.Element || reader.Name != "plist" || reader.NamespaceURI.Length != 0 || reader.IsEmptyElement ||
                reader.AttributeCount > 1 || reader.HasAttributes && reader["version"] != "1.0")
                return false;
            reader.Read();
            int remaining = MaxNodes;
            if (!Value(reader, ref remaining, token)) return false;
            SkipSpace(reader);
            if (reader.NodeType != XmlNodeType.EndElement || reader.Name != "plist") return false;
            reader.Read();
            SkipSpace(reader);
            return reader.EOF;
        }
        catch (Exception error) when (error is XmlException or DecoderFallbackException or FormatException
            or InvalidDataException or OverflowException)
        {
            return false;
        }
    }

    private static void SkipSpace(XmlReader r)
    {
        while (r.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace) r.Read();
    }

    private static bool Value(XmlReader r, ref int remaining, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        SkipSpace(r);
        if (--remaining < 0 || r.Depth > MaxDepth || r.NodeType != XmlNodeType.Element ||
            r.HasAttributes || r.NamespaceURI.Length != 0) return false;
        string tag = r.Name;
        if (tag is "dict" or "array")
        {
            bool empty = r.IsEmptyElement;
            r.Read();
            if (empty) return true;
            SkipSpace(r);
            while (r.NodeType == XmlNodeType.Element)
            {
                if (tag == "dict")
                {
                    if (r.Name != "key" || r.HasAttributes) return false;
                    r.ReadElementContentAsString();
                }
                if (!Value(r, ref remaining, token)) return false;
                SkipSpace(r);
            }
            if (r.NodeType != XmlNodeType.EndElement || r.Name != tag) return false;
            r.Read();
            return true;
        }
        var content = r.ReadElementContentAsString();
        return tag switch
        {
            "string" => true,
            "data" => System.Buffers.Text.Base64.IsValid(content),
            "integer" => Int128.TryParse(content, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
            "real" => double.TryParse(content, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d),
            "date" => DateTime.TryParseExact(content, "yyyy-MM-dd'T'HH:mm:ss'Z'",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            "true" or "false" => string.IsNullOrWhiteSpace(content),
            _ => false
        };
    }

    // bplist00 consists of a graph, an offset table, and a fixed 32-byte
    // trailer. Validate object boundaries before traversing references. A
    // shared value is legal but a cycle or an unreachable payload is not.
    private ref struct Binary(ReadOnlySpan<byte> data, CancellationToken token)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int[] _offsets = [], _ends = [];
        private sbyte[] _height = [];
        private int _width;

        internal bool Validate()
        {
            if (_data.Length < 42) return false;
            var trailer = _data[^32..];
            int size = trailer[6];
            _width = trailer[7];
            if (size is < 1 or > 8 || _width is < 1 or > 8 || trailer[..5].ContainsAnyExcept((byte)0)) return false;
            int count = Number(trailer[8..16]), root = Number(trailer[16..24]), start = Number(trailer[24..]);
            if (count is < 1 or > MaxNodes || root >= count || start < 8 + count ||
                start != _data.Length - 32 - size * count) return false;
            _offsets = new int[count];
            _ends = new int[count];
            _height = new sbyte[count];
            var order = new int[count];
            for (int i = 0; i < count; i++)
            {
                int offset = Number(_data.Slice(start + i * size, size));
                if (offset < 8 || offset >= start) return false;
                _offsets[i] = offset;
                order[i] = i;
            }
            int[] offsets = _offsets;
            Array.Sort(order, (a, b) => offsets[a].CompareTo(offsets[b]));
            if (offsets[order[0]] != 8) return false;
            for (int i = 0; i < count; ++i)
                _ends[order[i]] = i + 1 < count ? offsets[order[i + 1]] : start;
            Visit(root, 1);
            return !_height.AsSpan().Contains((sbyte)0);
        }

        private static int Number(ReadOnlySpan<byte> value)
        {
            int n = 0;
            foreach (byte b in value) n = checked(n * 256 + b);
            return n;
        }

        private int Visit(int id, int depth, bool key = false)
        {
            token.ThrowIfCancellationRequested();
            if ((uint)id >= (uint)_offsets.Length || depth > MaxDepth ||
                _height[id] < 0 || _ends[id] <= _offsets[id]) throw new InvalidDataException();
            var item = _data[_offsets[id].._ends[id]];
            int type = item[0] >> 4, arg = item[0] & 15;
            if (key && type is not (5 or 6)) throw new InvalidDataException();
            if (_height[id] > 0) return _height[id];
            _height[id] = -1;
            int height = 1;
            var payload = item[1..];
            if (arg == 15 && type is (4 or 5 or 6 or 10 or 13))
            {
                if (payload.IsEmpty || payload[0] is < 0x10 or > 0x13) throw new InvalidDataException();
                int size = 1 << (payload[0] & 15);
                if (payload.Length <= size) throw new InvalidDataException();
                arg = Number(payload.Slice(1, size));
                payload = payload[(1 + size)..];
            }
            int length = type switch
            {
                0 when arg is 8 or 9 => 0,
                1 when arg <= 4 => 1 << arg,
                2 when arg is 2 or 3 => 1 << arg,
                3 when arg == 3 => 8,
                4 or 5 => arg,
                6 => checked(arg * 2),
                10 or 13 => checked(arg * _width * (type == 13 ? 2 : 1)),
                _ => throw new InvalidDataException()
            };
            if (length > payload.Length || payload[length..].ContainsAnyExcept((byte)0x0f)) throw new InvalidDataException();
            payload = payload[..length];
            if (type is 2 or 3)
            {
                double value = length == 8 ? BinaryPrimitives.ReadDoubleBigEndian(payload) :
                    BinaryPrimitives.ReadSingleBigEndian(payload);
                if (!double.IsFinite(value)) throw new InvalidDataException();
                if (type == 3)
                {
                    var epoch = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                    if (value < (DateTime.MinValue - epoch).TotalSeconds ||
                        value >= (DateTime.MaxValue - epoch).TotalSeconds) throw new InvalidDataException();
                }
            }
            if (type == 5 && payload.ContainsAnyExceptInRange((byte)0, (byte)127)) throw new InvalidDataException();
            if (type == 6) Utf16.GetCharCount(payload);
            if (type is 10 or 13)
            {
                for (int p = 0; p < length; p += _width)
                {
                    int child = Number(payload.Slice(p, _width));
                    int h = Visit(child, depth + 1, type == 13 && p / _width < arg);
                    height = Math.Max(height, h + 1);
                }
            }
            if (height > MaxDepth) throw new InvalidDataException();
            _height[id] = (sbyte)height;
            return height;
        }
    }
}
