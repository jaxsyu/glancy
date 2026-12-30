using System.Text;
using Glancy.Files;
using Xunit;
using static Glancy.Files.AttachmentAction;

namespace Glancy.Tests;

public sealed class AttachmentTests
{
    private static AttachmentAction Check(string filename, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return LocalAttachment.Evaluate(LocalAttachment.Extension(filename), bytes.Length, bytes);
    }

    [Theory]
    [InlineData("LICENSE", "MIT License")]
    [InlineData("会议 摘要.TXT", "Hello，世界")]
    [InlineData("源.swift", "import Foundation")]
    [InlineData("budget.cxx", "int main() {}")]
    [InlineData("ci.yml", "name: Test")]
    [InlineData("server.toml", "port=4000")]
    [InlineData("settings.plist", "<plist><array/></plist>")]
    [InlineData("doc.rtf", @"{\rtf1\ansi\b Hello\b0 \par}")]
    [InlineData("doc.rtf", @"{\rtf1 \u20013? \{Hi\} \\ }")]
    public void OrdinaryContents(string name, string content) => Assert.Equal(Open, Check(name, content));

    [Theory]
    [InlineData("install.msi")]
    [InlineData("image.png.exe")]
    [InlineData("text.txt.COM")]
    [InlineData("link.url")]
    [InlineData("script.ps1")]
    [InlineData("start.cmd")]
    [InlineData("run.bat")]
    [InlineData("photo.lnk")]
    [InlineData("open.scf")]
    [InlineData("untrusted.reg")]
    [InlineData("test.vbs")]
    [InlineData("runner.js")]
    [InlineData("data.zip")]
    [InlineData("build.sh")]
    [InlineData("script.py")]
    [InlineData("macro.docm")]
    [InlineData("install.msix")]
    [InlineData("odd.xyz")]
    public void UnrecognizedOrExecutableNeverInspected(string name)
    {
        Assert.False(LocalAttachment.Supports(name));
        Assert.Equal(0, LocalAttachment.InspectionSize(LocalAttachment.Extension(name), 100));
        Assert.Equal(Reject, Check(name, "plain text"));
    }

    [Theory]
    [InlineData("fake.txt", "\ufeff  #!/bin/sh")]
    [InlineData("fake.txt", "[InternetShortcut]\nURL=https://example.invalid")]
    [InlineData("hidden.ini", "   [.ShellClassInfo]\n")]
    [InlineData("config", "MZabcdefgh")]
    [InlineData("script.conf", "<script>x</script>")]
    [InlineData("url", "  <html>")]
    [InlineData("fake.swift", "\u0000")]
    [InlineData("fake.cs", " #!/usr/bin/env")]
    [InlineData("fake.csv", "@echo off")]
    [InlineData("fake.yaml", "\ufeff\t ")]
    [InlineData("fake.plist", "not a property list")]
    [InlineData("fake.html", "#!/bin/sh")]
    [InlineData("fake.png", "GIF89a-------")]
    [InlineData("fake.docx", "PK")]
    [InlineData("fake.rtf", "simple")]
    [InlineData("fake.log", @"{\rtf1\ansi fake}")]
    public void DisguisedAndInvalidContents(string name, string content) => Assert.Equal(Reject, Check(name, content));

    [Theory]
    [InlineData("a.docx", "PK\u0003\u0004")]
    [InlineData("a.html", "<script>...</script>")]
    [InlineData("a.svg", "<svg onload='bad()'/>")]
    [InlineData("a.xml", "<report/>")]
    [InlineData("a.css", "a{color:red}")]
    [InlineData("a.rtf", @"{\rtf1\ansi{\field{\fldinst DDE}}}")]
    [InlineData("a.rtf", @"{\rtf1{\object\objemb untrusted}}")]
    [InlineData("a.rtf", @"{\rtf1{\madeup unsafe}}")]
    [InlineData("a.rtf", @"{\rtf1\ansi unfinished")]
    [InlineData("a.rtf", @"{\rtf1\ansi test}second")]
    public void RevealOnly(string name, string content) => Assert.Equal(Reveal, Check(name, content));

    [Theory]
    [InlineData(".csv", "Book,Issued\r\nR-31,2026-12-30", (int)Open)]
    [InlineData(".tsv", "项目\t金额\n维护\t3200", (int)Open)]
    [InlineData(".csv", "title,amount\nA,=1+1", (int)Reveal)]
    [InlineData(".csv", "title;amount\r\nA; \"-Value\"", (int)Reveal)]
    [InlineData(".tsv", "name\t+1+1", (int)Reveal)]
    [InlineData(".tsv", "name\t\ufeff@total", (int)Reveal)]
    [InlineData(".csv", "x,y\nbook,＝1", (int)Reveal)]
    [InlineData(".csv", "sep=|\nx|y", (int)Reveal)]
    public void DelimitedTablesAreNotFormulaInputs(string extension, string content, int expected) =>
        Assert.Equal((AttachmentAction)expected, Check("grid" + extension, content));

    [Fact]
    public void IndependentImageAndAttachmentBudgets()
    {
        Assert.Equal(Reject, LocalAttachment.Evaluate(".txt", 2, [0xc1, 0xff]));
        Assert.Equal(Reveal, LocalAttachment.Evaluate(".xls", 8, [208, 207, 17, 224, 161, 177, 26, 225]));
        Assert.Equal(4 << 20, LocalAttachment.InspectionSize(".txt", 4 << 20));
        Assert.Equal(32 << 20, LocalAttachment.InspectionSize(".bmp", 32 << 20));
        Assert.Equal(4096, LocalAttachment.InspectionSize(".webp", (32 << 20) + 1));
        byte[] block = new byte[4096];
        block.AsSpan().Fill((byte)'A');
        Assert.Equal(Reveal, LocalAttachment.Evaluate(".csv", (4 << 20) + 1, block));
        Assert.Equal(Reject, LocalAttachment.Evaluate(".plist", long.MaxValue, block));
        "<plist>"u8.CopyTo(block);
        Assert.Equal(Reveal, LocalAttachment.Evaluate(".plist", long.MaxValue, block));
        "bplist00"u8.CopyTo(block);
        Assert.Equal(Reveal, LocalAttachment.Evaluate(".plist", long.MaxValue, block));
        Assert.Equal(Reject, LocalAttachment.Evaluate(".plist", block.Length, block));
        "GIF89a"u8.CopyTo(block);
        Assert.Equal(CheckImage, LocalAttachment.Evaluate(".gif", block.Length, block));
        Assert.Equal(Reveal, LocalAttachment.Evaluate(".gif", long.MaxValue, block));
        Assert.Equal(Reject, LocalAttachment.Evaluate(".gif", long.MaxValue, block[..128]));
    }
}
