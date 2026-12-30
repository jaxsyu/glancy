#if !GLANCY_DIAG
using Glancy.Files;

namespace Glancy;

// The common secondary process has no windows of its own. Decide ownership
// before loading the WPF application, styles, image network or user settings.
internal static partial class ReaderLaunch
{
    static partial void TraceStartup(string phase);

    [STAThread]
    private static int Main(string[] args)
    {
        TraceStartup("main");
        using var delivery = new OpenDelivery();
        var paths = DocumentPaths.Arguments(args);
        var status = delivery.Start(paths).GetAwaiter().GetResult();
        TraceStartup("delivery");
        if (status == DeliveryStatus.Delivered) return 0;
        return Show(delivery, status, paths);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Show(OpenDelivery delivery, DeliveryStatus status, string[] paths) =>
        App.RunReader(delivery, status, paths);
}
#endif
