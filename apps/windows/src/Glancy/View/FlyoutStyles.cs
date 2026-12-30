using System.Windows;
using System.Windows.Controls;

namespace Glancy.View;

// WPF also passes separators to the item container style selector.
internal sealed class FlyoutStyles : StyleSelector
{
    public Style? ItemStyle { get; set; }

    public override Style? SelectStyle(object item, DependencyObject container) =>
        container is MenuItem ? ItemStyle : null;
}
