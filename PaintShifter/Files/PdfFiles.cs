using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using PaintShifter.Drawing;

namespace PaintShifter.Files;

// Reads PDF pages as pictures with PDFium (the PDF engine from Chrome, BSD/Apache licence).
// Writing PDF is done by Magick.NET in ImageFiles.
public static class PdfFiles
{
    public record PageInfo(double WidthPt, double HeightPt)
    {
        // 72 points = 1 inch
        public int PixelWidth(int dpi) => Math.Max(1, (int)Math.Round(WidthPt / 72.0 * dpi));
        public int PixelHeight(int dpi) => Math.Max(1, (int)Math.Round(HeightPt / 72.0 * dpi));
    }

    public const int MaxPixels = 16384; // biggest side we render

    private static readonly object Gate = new(); // PDFium can only do one thing at a time
    private static bool _initialized;

    // Page sizes of every page in the PDF
    public static List<PageInfo> GetPages(byte[] pdf)
    {
        lock (Gate)
        {
            return WithDocument(pdf, doc =>
            {
                var pages = new List<PageInfo>();
                int count = Native.FPDF_GetPageCount(doc);
                for (int i = 0; i < count; i++)
                {
                    var page = Native.FPDF_LoadPage(doc, i);
                    if (page == IntPtr.Zero) continue;
                    pages.Add(new PageInfo(Native.FPDF_GetPageWidthF(page), Native.FPDF_GetPageHeightF(page)));
                    Native.FPDF_ClosePage(page);
                }
                return pages;
            });
        }
    }

    // Draws one page (0 = first) as a picture. transparent = no white paper behind the content
    public static PixelDocument RenderPage(byte[] pdf, int pageIndex, int dpi, bool transparent)
    {
        lock (Gate)
        {
            return WithDocument(pdf, doc =>
            {
                var page = Native.FPDF_LoadPage(doc, pageIndex);
                if (page == IntPtr.Zero) throw new InvalidDataException($"Page {pageIndex + 1} could not be read.");
                try
                {
                    var info = new PageInfo(Native.FPDF_GetPageWidthF(page), Native.FPDF_GetPageHeightF(page));
                    int w = info.PixelWidth(dpi), h = info.PixelHeight(dpi);
                    if (w > MaxPixels || h > MaxPixels)
                        throw new InvalidDataException($"The page would be {w} × {h} px – too big. Choose a lower DPI.");

                    var bitmap = Native.FPDFBitmap_Create(w, h, 1);
                    if (bitmap == IntPtr.Zero) throw new OutOfMemoryException("Not enough memory for this page.");
                    try
                    {
                        Native.FPDFBitmap_FillRect(bitmap, 0, 0, w, h, transparent ? 0x00000000u : 0xFFFFFFFFu);
                        Native.FPDF_RenderPageBitmap(bitmap, page, 0, 0, w, h, 0, RenderAnnotations | ReverseByteOrder);

                        // With ReverseByteOrder the bytes come as R,G,B,A - same as our documents
                        var doc2 = new PixelDocument(w, h) { Dpi = dpi };
                        var buffer = Native.FPDFBitmap_GetBuffer(bitmap);
                        int stride = Native.FPDFBitmap_GetStride(bitmap);
                        for (int y = 0; y < h; y++)
                            Marshal.Copy(buffer + y * stride, doc2.Pixels, y * w * 4, w * 4);
                        UnPremultiply(doc2.Pixels);
                        return doc2;
                    }
                    finally
                    {
                        Native.FPDFBitmap_Destroy(bitmap);
                    }
                }
                finally
                {
                    Native.FPDF_ClosePage(page);
                }
            });
        }
    }

    // PDFium gives colours multiplied by alpha; our documents store them "straight"
    private static void UnPremultiply(byte[] px)
    {
        for (int i = 0; i < px.Length; i += 4)
        {
            int a = px[i + 3];
            if (a == 0 || a == 255) continue;
            px[i] = (byte)Math.Min(255, px[i] * 255 / a);
            px[i + 1] = (byte)Math.Min(255, px[i + 1] * 255 / a);
            px[i + 2] = (byte)Math.Min(255, px[i + 2] * 255 / a);
        }
    }

    private static T WithDocument<T>(byte[] pdf, Func<IntPtr, T> work)
    {
        if (!_initialized)
        {
            Native.FPDF_InitLibrary();
            _initialized = true;
        }

        var handle = GCHandle.Alloc(pdf, GCHandleType.Pinned);
        try
        {
            var doc = Native.FPDF_LoadMemDocument(handle.AddrOfPinnedObject(), pdf.Length, null);
            if (doc == IntPtr.Zero)
            {
                throw new InvalidDataException(Native.FPDF_GetLastError() switch
                {
                    3 => "This is not a valid PDF file.",
                    4 => "This PDF is protected with a password.",
                    5 => "This PDF uses security that is not supported.",
                    _ => "The PDF could not be opened."
                });
            }

            try { return work(doc); }
            finally { Native.FPDF_CloseDocument(doc); }
        }
        finally
        {
            handle.Free();
        }
    }

    private const int RenderAnnotations = 0x01; // also draw form fields, stamps, notes
    private const int ReverseByteOrder = 0x10;  // R,G,B,A instead of B,G,R,A

    // The few PDFium functions we need (pdfium.dll comes from the bblanchon.PDFium package)
    private static class Native
    {
        private const string Lib = "pdfium";

        [DllImport(Lib)] public static extern void FPDF_InitLibrary();
        [DllImport(Lib)] public static extern IntPtr FPDF_LoadMemDocument(IntPtr data, int size, string? password);
        [DllImport(Lib)] public static extern uint FPDF_GetLastError();
        [DllImport(Lib)] public static extern int FPDF_GetPageCount(IntPtr doc);
        [DllImport(Lib)] public static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
        [DllImport(Lib)] public static extern float FPDF_GetPageWidthF(IntPtr page);
        [DllImport(Lib)] public static extern float FPDF_GetPageHeightF(IntPtr page);
        [DllImport(Lib)] public static extern IntPtr FPDFBitmap_Create(int width, int height, int alpha);
        [DllImport(Lib)] public static extern void FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);
        [DllImport(Lib)] public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int x, int y, int w, int h, int rotate, int flags);
        [DllImport(Lib)] public static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);
        [DllImport(Lib)] public static extern int FPDFBitmap_GetStride(IntPtr bitmap);
        [DllImport(Lib)] public static extern void FPDFBitmap_Destroy(IntPtr bitmap);
        [DllImport(Lib)] public static extern void FPDF_ClosePage(IntPtr page);
        [DllImport(Lib)] public static extern void FPDF_CloseDocument(IntPtr doc);
    }
}
