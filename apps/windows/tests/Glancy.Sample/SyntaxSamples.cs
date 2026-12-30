using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Glancy.Tests;

// Synthetic data shared by the native worker tests and visible-window checks.
// Keep canonical spellings and example programs in sync with macOS Scripts/syntax.py.
internal static class SyntaxSamples
{
    internal static readonly (string Names, string Source)[] Groups =
    [
        ("TypeScript ts mts cts", "interface Book { title: string; pages: number }\nconst book: Book = { title: \"夜航\", pages: 42 };\nconst label = `📖 é · ${book.title} / ${book.pages + 1}`;\n"),
        ("Python py python3 py3", "# 生成一条书签\ndef bookmark(title: str, page: int = 42) -> str:\n    return f\"《{title}》 · 第 {page + 1} 页\"\n"),
        ("Bash sh shell zsh", "mkdir -p \"reading notes\"\nprintf '%s\\n' \"A \\\"quiet\\\" night\" > \"reading notes/title.txt\"\n"),
        ("Swift", "func page(_ n: Int) -> String {\n\treturn \"第 \\(n + 1) 页\"\n}\n"),
        ("Objective-C objc objectivec obj-c", "@interface Book : NSObject\n@property NSString *title;\n@end"),
        ("C h", "int main(void) { return 42; }"),
        ("C++ cpp cxx cc hpp", "constexpr int answer = 42;"),
        ("C# csharp cs dotnet", "string title = \"星图\";"),
        ("Java", "class Book { int pages = 42; }"),
        ("Kotlin kt kts", "val title: String = \"夜航\""),
        ("Go golang", "func page() int { return 42 }"),
        ("Rust rs", "fn page() -> u32 { 42 }"),
        ("Ruby rb", "def page(n)\n  \"Page #{n + 1}\"\nend"),
        ("PHP", "<p><?php echo \"夜航\"; ?></p>"),
        ("Dart", "final page = 42;"),
        ("JavaScript js mjs cjs", "const title = \"夜航\";\nconst label = `Book · ${title}`;"),
        ("JSX react-jsx", "const name = <b>return {getTitle(42)}</b>;"),
        ("TSX react-tsx", "const name: JSX.Element = <b>return {getTitle(42)}</b>;"),
        ("HTML xml markup htm svg mathml ssml atom rss", "<book id=\"42\">夜航</book>"),
        ("CSS", ".book { color: #236b42; padding: 12px; }"),
        ("PowerShell ps1 pwsh", "Get-ChildItem -Path \"Books\" | Select-Object -First 2"),
        ("SQL", "SELECT title FROM books WHERE id = 42;"),
        ("JSON webmanifest", "{\"title\": \"夜航\", \"page\": 42, \"read\": true}"),
        ("YAML yml", "title: \"夜航\"\npage: 42"),
        ("TOML", "[book]\ntitle = \"夜航\"\npage = 42"),
        ("INI", "[book]\ntitle=夜航\npage=42"),
        ("Dockerfile docker", "FROM alpine:3.20\nWORKDIR /books"),
        ("Diff patch", "@@ -1 +1 @@\n-page = 41\n+page = 42"),
        ("Markdown md", "# 夜航\n\n**书签** · `第 42 页`"),
        ("CSV", "title,page,notes\n\"夜航\",42,\"中文, Emoji 🌙\""),
    ];

    internal static void Write(string directory)
    {
        var text = new StringBuilder("# 夜读手记 · 代码示例\n\n行内代码 `const answer = 42` 保留文字色。\n\n");
        foreach (var (names, source) in Groups)
        {
            string name = names.Split(' ')[0];
            if (name == "Swift") text.Append("## 语言一览\n\n");
            text.Append("~~~").Append(name).Append('\n').Append(source.TrimEnd('\n')).Append("\n~~~\n\n");
        }
        text.Append("## 行尾定位\n\n~~~ts\nconst shelf = \"");
        for (int i = 0; i < 9; i++) text.Append("reading-room/");
        text.Append("NIGHT-ROW-END\";\n~~~\n\n");
        text.Append("~~~unknown\nconst answer = 42;\n~~~\n\n~~~\n<img src=\"https://example.invalid/p.png\">\n~~~\n");
        var payload = Encoding.UTF8.GetBytes(text.ToString());
        using var output = new FileStream(Path.Combine(directory, "syntax.md"), FileMode.CreateNew, FileAccess.Write);
        output.Write(payload);
        Console.WriteLine($"{payload.Length} {Convert.ToHexString(SHA256.HashData(payload))}");
    }
}
