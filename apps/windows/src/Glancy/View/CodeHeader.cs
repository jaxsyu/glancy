using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Glancy.Reading;
using static Glancy.View.Ui;

namespace Glancy.View;

// One native button per visible header. Never put a UI element into the
// source paragraph or move the button with horizontally scrolled text.
internal sealed class CodeHeader : DockPanel
{
    internal ReadingBlock Block { get; }
    internal int Index { get; }
    private readonly Button _copy;
    private readonly TextBlock _language;
    private int _feedback;

    internal CodeHeader(ReadingBlock block, int index, Action<CodeHeader> copy)
    {
        Block = block;
        Index = index;
        Height = 28;
        _copy = Icon("copy", "", () => copy(this), 15);
        _copy.Tag = this;
        SetDock(_copy, Dock.Right);
        Children.Add(_copy);
        _language = Label("", 12, "MutedBrush");
        _language.IsHitTestVisible = false;
        _language.TextTrimming = TextTrimming.CharacterEllipsis;
        Children.Add(_language);
        RefreshLanguage();
    }

    internal static string Caption(string? info, string fallback)
    {
        if (string.IsNullOrWhiteSpace(info)) return fallback;
        int end = Math.Min(32, info.Length);
        for (int i = 0; i < end; ++i)
            if (char.IsControl(info[i]) || info[i] is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')
            {
                end = i;
                break;
            }
        if (end > 0 && char.IsHighSurrogate(info[end - 1])) --end;
        return end == 0 ? fallback : info[..end];
    }

    internal void RefreshLanguage()
    {
        _language.Text = Caption(Block.Language, T("代码", "Code"));
        var name = T("复制代码", "Copy code");
        AutomationProperties.SetName(_copy, name + " · " + _language.Text);
        _copy.ToolTip = name;
        _copy.IsEnabled = !string.IsNullOrEmpty(Block.Literal);
    }

    internal void Place(Rect box)
    {
        Width = Math.Max(28, box.Width - 25);
        Canvas.SetLeft(this, box.X + 17);
        Canvas.SetTop(this, box.Y + 4);
    }

    internal void Copied()
    {
        ((Glyph)_copy.Content).Symbol = "check";
        Restore(new(this), ++_feedback);

        static async void Restore(WeakReference<CodeHeader> target, int id)
        {
            await Task.Delay(1750);
            if (target.TryGetTarget(out var header) && header._feedback == id)
                ((Glyph)header._copy.Content).Symbol = "copy";
        }
    }
}
