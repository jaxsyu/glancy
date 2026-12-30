using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using Glancy.Reading;

namespace Glancy.View;

internal sealed class DisclosureButton : Button
{
    private bool _open;
    internal Disclosure Group { get; }

    internal DisclosureButton(Disclosure group, string label, bool open)
    {
        Group = group;
        if (Application.Current?.TryFindResource("QuietButton") is Style style) Style = style;
        Height = Width = 22;
        Margin = new Thickness(0, 0, 3, 0);
        Cursor = Cursors.Hand;
        AutomationProperties.SetName(this, label);
        Update(open);
    }

    internal void Update(bool open)
    {
        ToolTip = open ? Ui.T("收起", "Collapse") : Ui.T("展开", "Expand");
        if (_open == open && Content != null) return;
        _open = open;
        Content = new Glyph(open ? "down" : "next", 16);
        if (UIElementAutomationPeer.FromElement(this) is Peer peer)
            peer.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
                State(!open), State(open));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static ExpandCollapseState State(bool open) =>
        open ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    private sealed class Peer(DisclosureButton button) : ButtonAutomationPeer(button), IExpandCollapseProvider
    {
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPattern(patternInterface);
        public ExpandCollapseState ExpandCollapseState => State(button._open);
        public void Collapse() => Set(false);
        public void Expand() => Set(true);
        private void Set(bool open)
        {
            if (!button.IsEnabled) throw new ElementNotEnabledException();
            if (button._open != open) button.OnClick();
        }
    }
}
