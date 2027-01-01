using System.IO;
using System.Text;
using System.Text.Json;
using Glancy.Files;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public class PreferencesTests
{
    [Theory]
    [InlineData("zh-CN", false)]
    [InlineData("zh-SG", false)]
    [InlineData("zh-Hans-CN", false)]
    [InlineData("zh-Hant", true)]
    [InlineData("zh-TW", true)]
    [InlineData("de-DE", true)]
    [InlineData("", true)]
    public void SystemLanguageAndExplicitOverridesKeepUserNames(string culture, bool english)
    {
        Assert.Equal(english, InterfaceText.English(LanguageChoice.System, culture));
        Assert.False(InterfaceText.English(LanguageChoice.Chinese, culture));
        Assert.True(InterfaceText.English(LanguageChoice.English, culture));
        var problem = new OpenProblem("不支持此格式.txt", "不支持此格式");
        Assert.Equal("不支持此格式.txt　Unsupported format", problem.Display(true));
        Assert.Equal("不支持此格式.txt　不支持此格式", problem.Display(false));
    }

    [Theory]
    [InlineData("１２", 12)]
    [InlineData(" ３2 ", 32)]
    [InlineData("17", 17)]
    public void AcceptsFullWidthAndMixedIntegerDigits(string input, int expected)
    {
        Assert.True(Options.TryNumber(input, 12, 32, out var number));
        Assert.Equal(expected, number);
    }

    [Theory]
    [InlineData("")]
    [InlineData("１１")]
    [InlineData("33")]
    [InlineData("17.0")]
    [InlineData("1e1")]
    [InlineData("１７．５")]
    [InlineData("١٧")]
    [InlineData("+12")]
    [InlineData("4294967313")]
    public void RequiresADecimalIntegerInRange(string text) =>
        Assert.False(Options.TryNumber(text, 12, 32, out _));

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"Version\":1}")]
    [InlineData("{\"RemoteImages\":false}")]
    [InlineData("{\"Version\":1,\"RemoteImages\":false,\"RemoteImages\":true}")]
    public void APartialOrAmbiguousFileCannotSilentlyEnableRemoteImages(string input)
    {
        Assert.Throws<JsonException>(() => Options.FromStorage(Encoding.UTF8.GetBytes(input)));
    }

    [Fact]
    public void AnExistingFileKeepsTheDecisionThroughAnUpdate()
    {
        Assert.True(new Options().RemoteImages);
        var prior = Options.FromStorage("{\"Version\":1,\"RemoteImages\":false}"u8);
        Assert.False(prior.RemoteImages);
        var changed = prior with { Width = 630, Theme = AppearanceChoice.Warm };
        Assert.Equal(changed, Options.FromStorage(JsonSerializer.SerializeToUtf8Bytes(changed)));
        Assert.Throws<JsonException>(() =>
            Options.FromStorage("{\"Version\":2,\"RemoteImages\":true}"u8));
    }

    [Fact]
    public void OnlyLayoutIsReset()
    {
        var stored = new Options { WindowWidth = 860, OutlineOpen = true, FitPage = true,
            Theme = AppearanceChoice.Warm, Language = LanguageChoice.English, RemoteImages = false };
        var changed = stored with { Face = BodyFace.Song, Size = 32, Width = 420, Spacing = 1.56 };
        Assert.Equal(stored, changed.ResetLayout());
        Assert.True(changed.Valid());
        Assert.False((changed with { Width = 419 }).Valid());
        Assert.False((changed with { Spacing = 1.8 }).Valid());
        Assert.False((changed with { WindowHeight = 319 }).Valid());
        Assert.False((changed with { Theme = (AppearanceChoice)8 }).Valid());
        Assert.False((changed with { Version = 2 }).Valid());
        Assert.Equal(65, Options.Zoom(70, -1));
        Assert.Equal(200, Options.Zoom(195, 1));
        Assert.Equal(100, Options.Zoom(160, 0));
    }

    [Fact]
    public void ResetAvailabilityIgnoresOtherPreferencesAndIncludesOnlyTheReadersOwnZoom()
    {
        var basis = new Options { FitPage = true, Theme = AppearanceChoice.Dark, RemoteImages = false };
        Assert.False(basis.CanResetLayout(100));
        Assert.True(basis.CanResetLayout(110));
        Assert.True(basis.CanResetLayout(65));
        foreach (var changed in new[] { basis with { Size = 18 }, basis with { Width = 630 },
            basis with { Spacing = 2.02 }, basis with { Face = BodyFace.Kai } })
        {
            Assert.True(changed.CanResetLayout(100));
            Assert.False(changed.ResetLayout().CanResetLayout(100));
        }
    }

    [Theory]
    [InlineData("６３０", 630)]
    [InlineData(" ４20 ", 420)]
    [InlineData("900", 900)]
    [InlineData("419", 0)]
    [InlineData("901", 0)]
    [InlineData("630.1", 0)]
    public void ReadingWidthAcceptsOnlyWholeNumbersInRange(string text, int expected)
    {
        Assert.Equal(expected != 0, Options.TryNumber(text, 420, 900, out var number));
        if (expected != 0) Assert.Equal(expected, number);
    }

    [Fact]
    public void AtomicReplacementRoundTripsAndLeavesNoIntermediateFile()
    {
        var directory = Directory.CreateTempSubdirectory("glancy-options-");
        var file = Path.Combine(directory.FullName, "app.json");
        var conflict = directory.CreateSubdirectory("target");
        try
        {
            Assert.Null(UserFile.Read(file, 128));
            UserFile.Replace(file, Encoding.UTF8.GetBytes("invalid"));
            Assert.Throws<InvalidDataException>(() => UserFile.Read(file, 4));
            var value = new Options { WindowWidth = 1168, WindowHeight = 711, RememberOutline = false };
            UserFile.Replace(file, JsonSerializer.SerializeToUtf8Bytes(value));
            Assert.Equal(value, JsonSerializer.Deserialize<Options>(UserFile.Read(file, 4096)!));
            Assert.Single(directory.GetFiles());
            var failure = Record.Exception(() => UserFile.Replace(conflict.FullName, [1]));
            Assert.True(failure is IOException or UnauthorizedAccessException);
            Assert.True(conflict.Exists);
            Assert.Single(directory.GetFiles());
        }
        finally
        {
            File.Delete(file);
            conflict.Delete();
            directory.Delete();
        }
    }
}
