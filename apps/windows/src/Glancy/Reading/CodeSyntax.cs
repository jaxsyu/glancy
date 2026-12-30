using System.Text;
using System.Text.Json;

namespace Glancy.Reading;

internal enum SyntaxInk { Keyword = 1, Function, String, Number, Comment }
internal readonly record struct SyntaxRun(int Offset, int Length, SyntaxInk Ink);

internal static class CodeSyntax
{
    private static readonly Dictionary<string, string> Names = Languages();

    private static Dictionary<string, string> Languages()
    {
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Each first name is a Prism grammar AND hook name. In particular,
        // XML must not acquire the embedded JavaScript and CSS rules of HTML.
        foreach (var group in new[]
        {
            "swift", "objectivec objc objective-c obj-c", "c h", "cpp c++ cxx cc hpp", "csharp c# cs dotnet",
            "java", "kotlin kt kts", "go golang", "rust rs", "python py python3 py3", "ruby rb", "php", "dart",
            "javascript js mjs cjs", "typescript ts mts cts", "jsx react-jsx", "tsx react-tsx",
            "markup html htm svg mathml", "xml ssml atom rss", "css", "bash sh shell zsh", "powershell ps1 pwsh",
            "sql", "json webmanifest", "yaml yml", "toml", "ini", "docker dockerfile", "diff patch", "markdown md", "csv"
        })
        {
            var words = group.Split(' ');
            foreach (string name in words) ids.Add(name, words[0]);
        }
        return ids;
    }

    internal static string? Language(string? label, string source)
    {
        if (label is not { Length: > 0 and <= 24 } || Encoding.UTF8.GetByteCount(label) > 24 ||
            !Names.TryGetValue(label, out var grammar) || source.Length is 0 or > 16384 ||
            Encoding.UTF8.GetByteCount(source) > 16384) return null;
        foreach (var line in source.AsSpan().SplitAny("\r\n"))
            if (Encoding.UTF8.GetByteCount(source.AsSpan(line)) > 512) return null;
        return grammar;
    }

    // The tokenizer returns flat UTF-16 triples. Reject the entire response
    // if any part is malformed, overlapping, or splits a surrogate pair.
    internal static SyntaxRun[] Parse(ReadOnlySpan<byte> json, string source)
    {
        if (json.Length is 0 or > 32768) return [];
        try
        {
            var reader = new Utf8JsonReader(json);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) return [];
            var result = new List<SyntaxRun>();
            int previous = 0;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray) return reader.Read() ? [] : result.ToArray();
                if (result.Count >= 1536 || !Number(ref reader, out int start) ||
                    !reader.Read() || !Number(ref reader, out int length) ||
                    !reader.Read() || !Number(ref reader, out int ink) ||
                    start < previous || start >= source.Length || length <= 0 || length > source.Length - start ||
                    ink is < 1 or > 5 || char.IsLowSurrogate(source[start]) ||
                    char.IsHighSurrogate(source[start + length - 1])) return [];
                result.Add(new(start, length, (SyntaxInk)ink));
                previous = start + length;
            }
        }
        catch (JsonException) { }
        return [];

        static bool Number(ref Utf8JsonReader reader, out int value)
        {
            value = 0;
            return reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out value);
        }
    }
}
