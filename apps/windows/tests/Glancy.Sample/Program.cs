using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Security.Cryptography;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const string end = "文末独句仅此一次ζ-W20-END-NEVER-REPEAT", image = "![山间小路](trail.png)";
const string hash = "AE21E6734F399A1A77EA976F6867ECEBDBAC74DC85CF72BE937BF2F57420B393";
if (args is ["--syntax", var syntax] && Directory.Exists(syntax))
{
    Glancy.Tests.SyntaxSamples.Write(syntax);
    return;
}
if (args is ["--pdf", var folder] && Directory.Exists(folder))
{
    Glancy.Tests.PdfSamples.Write(folder);
    return;
}
if (args.Length != 1 || !Directory.Exists(args[0])) throw new ArgumentException("Pass a fresh directory");
using var buf = new MemoryStream();
void Block(string text) => buf.Write(Encoding.UTF8.GetBytes(text + "\r\n\r\n"));
Block("# Glancy W2.0 阅读样本");
Block("> 【前缀不可复制 PREFIX_NOCOPY_W20】");
Block("## 开篇同屏");
Block("甲起 朝露未晞，石径生苔。Alpha e\u0301 🌿 邻句可辨：北窗短笺一。甲止");
Block("乙起 暮色将至，檐雨初歇。Beta e\u0301 🌿 邻句可辨：南阶残叶二。乙止");
Block("## 五块混排");
Block("中文开始 Alpha e\u0301 🌿");
Block("```\r\nif (ok) {\n\treturn 42;\n}\r\n```");
Block("| 项目 | 状态 |\r\n| --- | --- |\r\n| NB-2049 | 已读 |");
Block(image);
Block("Beta 中文结束");
Block("> 【后缀不可复制 SUFFIX_NOCOPY_W20】");
Block("## 正文");
var rng = new Random(20261228);
string[] stems = { "江流石不转，遗迹尚可寻。", "The quick bronze fox paced the quiet yard.",
    "重复句会再次出现：石桥西望见渔灯。", "邻文可区分：左岸芦花、右岸枫叶，不可互换。", "组合校对：cafe e\u0301 与草木 🌿 同现。" };
for (int n = 1; buf.Length < 5 * 1024 * 1024; n++)
{
    int k = rng.Next(40);
    if (k == 0) { Block($"## 节 {n}"); continue; }
    if (k == 1) { Block($"```\r\nvoid probe({n}) {{\r\n\tvar x = {n};\r\n}}\r\n```"); continue; }
    if (k == 2) { Block($"| 键 | 值 |\r\n| --- | --- |\r\n| R-{n} | 开 |"); continue; }
    if (k == 3 && n % 80 == 0) { Block(image); continue; }
    int len = rng.Next(40, 420);
    var p = new StringBuilder($"「{n:D5}」");
    while (p.Length < len)
    {
        p.Append(stems[rng.Next(stems.Length)]);
        if (rng.Next(3) == 0) p.Append($" 英文夹注 look-{rng.Next(1000)}。");
        if (rng.Next(8) == 0) p.Append(" 重复句会再次出现：石桥西望见渔灯。");
    }
    if (n % 17 == 0) p.Append(" 可辨邻文：前有青石后有竹。");
    Block(p.ToString());
}
Block(end);
var bytes = buf.ToArray();
var actual = Convert.ToHexString(SHA256.HashData(bytes));
Console.WriteLine($"{bytes.Length} {actual}");
if (bytes.Length != 5242948 || actual != hash) throw new InvalidDataException("Unexpected Markdown baseline");
using var file = new FileStream(Path.Combine(args[0], "sample.md"), FileMode.CreateNew, FileAccess.Write);
file.Write(bytes);
