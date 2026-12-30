using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public class HandoffTests
{
    [Theory]
    [InlineData(@"C:\Windows\notepad.exe", "Notepad", true)]
    [InlineData("Reader.Example_abc123!App", "Reader", true)]
    [InlineData(@"C:\Tools\reader.exe", "Spoof\u202epng", false)]
    [InlineData(@"C:\Tools\python3.exe", "Python", false)]
    [InlineData(@"C:\Tools\java.exe", "Java", false)]
    [InlineData(@"C:\Tools\node.exe", "Node", false)]
    [InlineData(@"C:\Tools\cmd.exe", "Command", false)]
    [InlineData(@"C:\Tools\regsvr32.exe", "Command", false)]
    [InlineData("Microsoft.WindowsTerminal_abc123!App", "Terminal", false)]
    public void AttachmentsExcludeInterpretersAndMisleadingNames(string id, string label, bool expected) =>
        Assert.Equal(expected, Handoff.AttachmentApplication(id, label));

    [Fact]
    public void SuccessfulLaunchesHonorLaterChoicesClearsAndIndependentFormats()
    {
        var order = new HandlerOrder();
        var first = order.Begin();
        var second = order.Begin();
        Assert.True(order.Accept(false, first));
        Assert.True(order.Accept(false, second));
        Assert.False(order.Accept(false, first));
        var pending = order.Begin();
        var otherFormat = order.Begin();
        var clear = order.Begin();
        Assert.True(order.Accept(false, clear));
        Assert.True(order.Accept(true, otherFormat));
        Assert.False(order.Accept(false, pending));
        Assert.Equal(clear, order.Current(false));
        Assert.Equal(otherFormat, order.Current(true));
    }

    [Theory]
    [InlineData(@"C:\Windows\notepad.exe", "Notepad", true)]
    [InlineData(@"C:\Readers\read.exe", "Glancy", false)]
    [InlineData(@"C:\Readers\Glancy.Diag.exe", "Preview", false)]
    [InlineData("Glancy.Reader_123456!Open", "Read", false)]
    [InlineData("Reader.Example_abc123!App", "Reader", true)]
    [InlineData(@"\\example\x.exe", "Example", false)]
    [InlineData(@"C:\tools\cmd.exe", "Command", false)]
    [InlineData(@"C:\tools\viewer.exe %1", "Viewer", false)]
    [InlineData(@"C:\link.lnk", "Reader", false)]
    [InlineData(@"C:\app.exe:run.exe", "Reader", false)]
    [InlineData(@"C:\app.exe", "Reader\nSpoof", false)]
    [InlineData(@"C:\app.exe", "Reader\u202Etxt", false)]
    [InlineData("C:\\\u2066Reader\u2069\\app.exe", "Reader", false)]
    [InlineData(@"C:\local\app.exe", "قارئ · 阅读", true)]
    public void OnlyIdentifiedShellApplicationsMayReceiveDocuments(string id, string label, bool allowed) =>
        Assert.Equal(allowed, Handoff.IsApplication(id, label));

    [Theory]
    [InlineData(@"C:\资料\夜读 (1).MARKDOWN", true)]
    [InlineData(@"D:\样本\报告.PdF", true)]
    [InlineData(@"D:\样本\目录\..\报告.PdF", false)]
    [InlineData(@"C:\bad.exe", false)]
    [InlineData(@"C:\bad.md.exe", false)]
    [InlineData(@"C:\bad.pdf:other.md", false)]
    [InlineData(@"\\server\share\ok.md", false)]
    public void ExternalDocumentButtonDoesNotAcceptAttachmentsAndCommands(string file, bool allowed) =>
        Assert.Equal(allowed, Handoff.Document(file));
}
