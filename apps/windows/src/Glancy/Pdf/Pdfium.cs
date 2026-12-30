using System.Runtime.InteropServices;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]

namespace Glancy.Pdf;

// Public C API from PDFium 162.0.8244.0. No form-fill environment, script or
// event callbacks. All native handles stay inside PdfWorker.
internal static partial class Pdfium
{
    private const string Library = "pdfium";
    private static bool _ready;

    internal static void EnsureReady()
    {
        if (_ready)
            return;
        FPDF_InitLibrary();
        FPDF_SetSandBoxPolicy(default, 0);
        _ready = true;
    }

    internal static void Shutdown()
    {
        if (!_ready)
            return;
        FPDF_DestroyLibrary();
        _ready = false;
    }

    [DllImport(Library)] private static extern void FPDF_InitLibrary();
    [DllImport(Library)] private static extern void FPDF_DestroyLibrary();
    [DllImport(Library)] private static extern void FPDF_SetSandBoxPolicy(CULong policy, int enabled);
    [DllImport(Library)] internal static extern nint FPDF_LoadMemDocument64(nint data, nuint size, nint password);
    [DllImport(Library)] internal static extern CULong FPDF_GetLastError();
    [DllImport(Library)] internal static extern void FPDF_CloseDocument(nint doc);
    [DllImport(Library)] internal static extern int FPDF_GetPageCount(nint doc);
    [DllImport(Library)] internal static extern CULong FPDF_GetDocUserPermissions(nint doc);
    [DllImport(Library)] internal static extern int FPDF_GetSecurityHandlerRevision(nint doc);
    [DllImport(Library)] internal static extern int FPDF_GetFormType(nint doc);
    [DllImport(Library)] internal static extern int FPDFDoc_GetAttachmentCount(nint doc);
    [DllImport(Library)] internal static extern int FPDF_GetPageSizeByIndexF(nint doc, int page, out PageSize size);
    [DllImport(Library)] internal static extern nint FPDF_LoadPage(nint doc, int page);
    [DllImport(Library)] internal static extern void FPDF_ClosePage(nint page);
    [DllImport(Library)] internal static extern int FPDF_PageToDevice(nint page, int x, int y, int width, int height,
        int rotation, double px, double py, out int deviceX, out int deviceY);
    [DllImport(Library)] internal static extern nint FPDFBitmap_CreateEx(int width, int height, int format,
        nint bytes, int stride);
    [DllImport(Library)] internal static extern int FPDFBitmap_FillRect(nint bitmap, int x, int y,
        int width, int height, CULong color);
    [DllImport(Library)] internal static extern void FPDF_RenderPageBitmap(nint bitmap, nint page,
        int x, int y, int width, int height, int rotation, int flags);
    [DllImport(Library)] internal static extern void FPDFBitmap_Destroy(nint bitmap);
}
