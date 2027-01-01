using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Glancy.View;

internal enum AppearanceChoice { System, Light, Warm, Dark }
internal enum BodyFace { System, Song, Kai }
internal enum LanguageChoice { System, Chinese, English }

internal sealed record Options
{
    [JsonRequired]
    public int Version { get; init; } = 1;
    public AppearanceChoice Theme { get; init; }
    public LanguageChoice Language { get; init; }
    public BodyFace Face { get; init; }
    public int Size { get; init; } = 17;
    public double Spacing { get; init; } = 1.79;
    public int Width { get; init; } = 704;
    public int WindowWidth { get; init; } = 920;
    public int WindowHeight { get; init; } = 710;
    public bool RememberOutline { get; init; } = true;
    public bool OutlineOpen { get; init; }
    public bool FitPage { get; init; }
    [JsonRequired]
    public bool RemoteImages { get; init; } = true;
    public string? MarkdownHandler { get; init; }
    public string? PdfHandler { get; init; }

    // The default for first use must not become consent when an existing
    // preference file is incomplete or contains two conflicting decisions.
    private static readonly JsonSerializerOptions Storage = new() { AllowDuplicateProperties = false };

    internal static Options FromStorage(ReadOnlySpan<byte> bytes) =>
        JsonSerializer.Deserialize<Options>(bytes, Storage) is { } value && value.Valid()
            ? value : throw new JsonException("Invalid preferences.");

    internal bool Valid() => Version == 1 && Enum.IsDefined(Theme) && Enum.IsDefined(Language) &&
        Enum.IsDefined(Face) && Size is >= 12 and <= 32 && Spacing is 1.56 or 1.79 or 2.02 &&
        Width is >= 420 and <= 900 && WindowWidth is >= 360 and <= 32768 &&
        WindowHeight is >= 320 and <= 32768 && MarkdownHandler is not { Length: > 32767 } &&
        PdfHandler is not { Length: > 32767 };

    // An installation or another session may have changed a different
    // preference since our last write. Apply only this session's edits.
    internal Options MergeEdits(Options previous, Options edited)
    {
        if (previous == this) return edited;
        return this with
        {
            Theme = edited.Theme != previous.Theme ? edited.Theme : Theme,
            Language = edited.Language != previous.Language ? edited.Language : Language,
            Face = edited.Face != previous.Face ? edited.Face : Face,
            Size = edited.Size != previous.Size ? edited.Size : Size,
            Spacing = edited.Spacing != previous.Spacing ? edited.Spacing : Spacing,
            Width = edited.Width != previous.Width ? edited.Width : Width,
            WindowWidth = edited.WindowWidth != previous.WindowWidth ? edited.WindowWidth : WindowWidth,
            WindowHeight = edited.WindowHeight != previous.WindowHeight ? edited.WindowHeight : WindowHeight,
            RememberOutline = edited.RememberOutline != previous.RememberOutline ? edited.RememberOutline : RememberOutline,
            OutlineOpen = edited.OutlineOpen != previous.OutlineOpen ? edited.OutlineOpen : OutlineOpen,
            FitPage = edited.FitPage != previous.FitPage ? edited.FitPage : FitPage,
            RemoteImages = edited.RemoteImages != previous.RemoteImages ? edited.RemoteImages : RemoteImages,
            MarkdownHandler = edited.MarkdownHandler != previous.MarkdownHandler ? edited.MarkdownHandler : MarkdownHandler,
            PdfHandler = edited.PdfHandler != previous.PdfHandler ? edited.PdfHandler : PdfHandler,
        };
    }

    internal bool CanResetLayout(int zoom) => zoom != 100 || this != ResetLayout();

    internal Options ResetLayout() => this with
    {
        Face = BodyFace.System, Size = 17, Spacing = 1.79, Width = 704
    };

    internal static bool TryNumber(string value, int min, int max, out int number)
    {
        number = 0;
        var digits = value.Trim().AsSpan();
        if (digits.Length is 0 or > 10)
            return false;
        Span<char> ascii = stackalloc char[digits.Length];
        for (var i = 0; i < digits.Length; i++)
        {
            var c = digits[i];
            if (c is >= '０' and <= '９')
                c = (char)('0' + c - '０');
            if (!char.IsAsciiDigit(c))
                return false;
            ascii[i] = c;
        }
        return int.TryParse(ascii, NumberStyles.None, CultureInfo.InvariantCulture, out number)
            && number >= min && number <= max;
    }

    internal static int Zoom(int current, int step) =>
        step == 0 ? 100 : Math.Clamp(current + 10 * step, 65, 200);
}
