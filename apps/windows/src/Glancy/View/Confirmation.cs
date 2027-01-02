using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using static Glancy.View.Ui;

namespace Glancy.View;

// Keep the question inside its originating window. Other readers, the file
// monitor and any pending store operations can proceed without a modal loop.
internal sealed class Confirmation : Grid
{
    private Action<bool>? _finish;
    internal bool Showing => _finish != null;
    internal void Cancel() => _finish?.Invoke(false);

    internal bool Handle(KeyEventArgs e)
    {
        if (!Showing) return false;
        if (e.Key == Key.Escape || e.Key == Key.W && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Cancel();
        }
        return true;
    }

    internal Task<bool> RestartRecent() => Ask(
        T("保留原记录并重新开始？", "Keep the original and start over?"),
        T("旧记录会原样备份在本机。新列表为空，记录功能关闭。可在隐私设置中重新开启。阅读位置不变。",
            "The original file is backed up unchanged on this device. The new list starts empty and off. Enable it in Privacy. Reading positions stay unchanged."),
        T("备份并重新开始", "Back up and restart"), destructive: true);

    internal Task<bool> ClearRecent() => Ask(
        T("清除最近文档？", "Clear recent documents?"),
        T("将清空 Glancy 和任务栏中本应用的最近文档。原文件、固定项、阅读位置和系统全局记录会保留。",
            "This clears recents in Glancy and its Jump List. Files, pins, reading positions and global history will stay."),
        T("清除记录", "Clear recents"), destructive: true);

    internal Task<bool> ClearPositions(bool disable) => disable
        ? Ask(T("关闭位置记忆并清除记录？", "Turn off and clear saved positions?"),
            T("将清除已保存的位置并停止记录。当前文档和最近文档列表会保留。",
                "Saved positions will be removed and new positions will no longer be saved. Open documents and recents are unaffected."),
            T("关闭并清除", "Turn off and clear"), destructive: true)
        : Ask(T("清除所有阅读位置？", "Clear all reading positions?"),
            T("清除后仍会记住新的阅读位置。当前阅读进度和最近文档列表会保留。",
                "New positions will still be saved. Your current view and recent documents will stay as they are."),
            T("清除记录", "Clear positions"), destructive: true);

    internal Task<bool> Ask(string title, string detail, string action, string? target = null, bool destructive = false)
    {
        if (Showing || Window.GetWindow(this) is not { IsActive: true } owner)
            return Task.FromResult(false);

        var prior = Keyboard.FocusedElement;
        var body = Children[0];
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancel = Choice(T("取消", "Cancel"), "CancelButton");
        var accept = Choice(action, destructive ? "DestructiveButton" : "OpenFileButton");
        AutomationProperties.SetHelpText(cancel, title + " " + detail);
        var content = new StackPanel { Margin = new Thickness(22) };
        content.Children.Add(Paragraph(title, 17, 24, 0, "InkBrush", true));
        content.Children.Add(Paragraph(detail, 13.5, 22, 12, "MutedBrush"));
        if (target != null)
        {
            var address = new TextBox
            {
                IsReadOnly = true, Text = target, TextWrapping = TextWrapping.Wrap,
                FontSize = 12, Margin = new Thickness(0, 7, 0, 0), Padding = new Thickness(2),
                BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                MaxHeight = 88, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                IsUndoEnabled = false, FlowDirection = FlowDirection.LeftToRight
            };
            address.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
            AutomationProperties.SetName(address, T("目标地址", "Destination"));
            content.Children.Add(address);
        }
        content.Children.Add(new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(-8, 12, -3, -3),
            Children = { cancel, accept }
        });
        var card = new Card(title)
        {
            MaxWidth = 390, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(10),
            Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Opacity = .16 },
            Child = new ScrollViewer
            {
                Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly
            }
        };
        card.SetResourceReference(Border.BackgroundProperty, "SettingsTileBrush");
        var shade = new Border
        {
            Padding = new Thickness(16), Background = new SolidColorBrush(Color.FromArgb(0x45, 13, 24, 41)),
            CornerRadius = new CornerRadius(owner.AllowsTransparency ? 11 : 0), Child = card
        };
        WindowChrome.SetIsHitTestVisibleInChrome(shade, true);
        KeyboardNavigation.SetTabNavigation(shade, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(shade, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(shade, KeyboardNavigationMode.Cycle);
        cancel.Click += (_, _) => Finish(false);
        accept.Click += (_, _) => Finish(true);
        _finish = Finish;
        owner.Closed += Closed;
        // The ScrollViewer creates its visual children during layout.
        // Until Loaded, Cancel cannot take keyboard focus.
        cancel.Loaded += FocusCancel;
        owner.Activated += FocusCancel;
        Children.Add(shade);
        body.IsEnabled = false;
        return result.Task;

        void FocusCancel(object? sender, EventArgs args)
        {
            if (_finish == Finish && owner.IsActive && cancel.IsLoaded && !shade.IsKeyboardFocusWithin)
                cancel.Focus();
        }

        void Closed(object? sender, EventArgs args) => Finish(false);

        void Finish(bool accepted)
        {
            if (_finish != Finish) return;
            _finish = null;
            owner.Closed -= Closed;
            owner.Activated -= FocusCancel;
            cancel.Loaded -= FocusCancel;
            Children.Remove(shade);
            body.ClearValue(IsEnabledProperty);
            if (owner.IsActive && owner.IsVisible &&
                (prior is not DependencyObject element || Window.GetWindow(element) != owner || Keyboard.Focus(prior) != prior))
                FocusFirst(body);
            result.SetResult(accepted);
        }

        static Button Choice(string text, string style)
        {
            var button = Ui.Button(text, text, style: style);
            button.Margin = new Thickness(9, 9, 0, 0);
            button.MinWidth = 86;
            button.Height = 30;
            button.FontSize = 13;
            button.Padding = new Thickness(12, 0, 12, 0);
            return button;
        }
    }

    internal sealed class Card : Border
    {
        internal Card(string title)
        {
            AutomationProperties.SetName(this, title);
            AutomationProperties.SetIsDialog(this, true);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new DialogPeer(this);

        private sealed class DialogPeer(Card owner) : FrameworkElementAutomationPeer(owner)
        {
            protected override string GetClassNameCore() => "Confirmation";
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        }
    }

    private static TextBlock Paragraph(string text, double size, double height, double top, string ink, bool bold = false)
    {
        var label = Label(text, size, ink, bold);
        label.TextWrapping = TextWrapping.Wrap;
        label.LineHeight = height;
        label.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        label.Margin = new Thickness(0, top, 0, 0);
        return label;
    }
}
