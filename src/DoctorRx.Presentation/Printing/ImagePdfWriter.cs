using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DoctorRx.Presentation.Printing;

public class CapturedPagePixels : IDisposable
{
    public int PixelWidth { get; }
    public int PixelHeight { get; }
    public int Stride { get; }
    public double PageWidthPoints { get; }
    public double PageHeightPoints { get; }
    public byte[] PbgraPixels { get; }
    private readonly bool _rentedFromPool;
    private bool _disposed;

    public CapturedPagePixels(int pixelWidth, int pixelHeight, int stride, double pageWidthPoints, double pageHeightPoints, byte[] pbgraPixels, bool rentedFromPool = false)
    {
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        Stride = stride;
        PageWidthPoints = pageWidthPoints;
        PageHeightPoints = pageHeightPoints;
        PbgraPixels = pbgraPixels;
        _rentedFromPool = rentedFromPool;
    }

    public void Dispose()
    {
        if (!_disposed && _rentedFromPool)
        {
            _disposed = true;
            ArrayPool<byte>.Shared.Return(PbgraPixels);
        }
    }
}

public class PdfPageImage
{
    public int PixelWidth { get; }
    public int PixelHeight { get; }
    public double PageWidthPoints { get; }
    public double PageHeightPoints { get; }
    public byte[] CompressedRgbData { get; }

    public PdfPageImage(int pixelWidth, int pixelHeight, double pageWidthPoints, double pageHeightPoints, byte[] compressedRgbData)
    {
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        PageWidthPoints = pageWidthPoints;
        PageHeightPoints = pageHeightPoints;
        CompressedRgbData = compressedRgbData;
    }
}

public static class ImagePdfWriter
{
    private const double StandardPdfDpi = 72.0;

    /// <summary>
    /// Captures a WPF Visual at the target DPI on the UI/STA thread as raw PBGRA32 pixels.
    /// </summary>
    public static CapturedPagePixels CaptureVisual(Visual visual, double widthPoints, double heightPoints, double targetDpi = 300.0)
    {
        int pixelWidth = Math.Max(1, (int)Math.Round((widthPoints / StandardPdfDpi) * targetDpi));
        int pixelHeight = Math.Max(1, (int)Math.Round((heightPoints / StandardPdfDpi) * targetDpi));

        var rtb = new RenderTargetBitmap(pixelWidth, pixelHeight, targetDpi, targetDpi, PixelFormats.Pbgra32);
        rtb.Render(visual);

        int stride = pixelWidth * 4;
        int pbgraLength = pixelHeight * stride;
        byte[] pbgra = ArrayPool<byte>.Shared.Rent(pbgraLength);
        rtb.CopyPixels(pbgra, stride, 0);
        rtb.Clear();

        return new CapturedPagePixels(pixelWidth, pixelHeight, stride, widthPoints, heightPoints, pbgra, rentedFromPool: true);
    }

    /// <summary>
    /// Converts raw PBGRA32 pixels to 24-bit RGB and compresses losslessly with ZLib (FlateDecode).
    /// Safe to run on a background thread.
    /// </summary>
    public static PdfPageImage CompressCapturedPage(CapturedPagePixels captured)
    {
        int pixelWidth = captured.PixelWidth;
        int pixelHeight = captured.PixelHeight;
        int stride = captured.Stride;
        byte[] pbgra = captured.PbgraPixels;

        int rgbLength = pixelWidth * pixelHeight * 3;
        byte[] rgb = ArrayPool<byte>.Shared.Rent(rgbLength);
        try
        {
            int rgbIdx = 0;

            for (int y = 0; y < pixelHeight; y++)
            {
                int rowStart = y * stride;
                for (int x = 0; x < pixelWidth; x++)
                {
                    int pIdx = rowStart + (x * 4);
                    byte b = pbgra[pIdx];
                    byte g = pbgra[pIdx + 1];
                    byte r = pbgra[pIdx + 2];
                    byte a = pbgra[pIdx + 3];

                    if (a == 255)
                    {
                        rgb[rgbIdx++] = r;
                        rgb[rgbIdx++] = g;
                        rgb[rgbIdx++] = b;
                    }
                    else if (a == 0)
                    {
                        rgb[rgbIdx++] = 255;
                        rgb[rgbIdx++] = 255;
                        rgb[rgbIdx++] = 255;
                    }
                    else
                    {
                        int invA = 255 - a;
                        rgb[rgbIdx++] = (byte)Math.Clamp(r + invA, 0, 255);
                        rgb[rgbIdx++] = (byte)Math.Clamp(g + invA, 0, 255);
                        rgb[rgbIdx++] = (byte)Math.Clamp(b + invA, 0, 255);
                    }
                }
            }

            using var ms = new MemoryStream();
            using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(rgb, 0, rgbLength);
            }

            return new PdfPageImage(pixelWidth, pixelHeight, captured.PageWidthPoints, captured.PageHeightPoints, ms.ToArray());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rgb);
        }
    }

    /// <summary>
    /// Rasterizes a WPF Visual (e.g. a FixedPage) at the specified DPI (default 300 DPI) and returns lossless compressed RGB data.
    /// </summary>
    public static PdfPageImage RasterizePage(Visual visual, double widthPoints, double heightPoints, double targetDpi = 300.0)
    {
        using var captured = CaptureVisual(visual, widthPoints, heightPoints, targetDpi);
        return CompressCapturedPage(captured);
    }

    /// <summary>
    /// Assembles an image-based PDF document from pre-compressed page images.
    /// Follows the PDF 1.4 specification with exact xref offsets, catalog, pages tree, and safe metadata.
    /// </summary>
    public static void WritePdf(Stream stream, IReadOnlyList<PdfPageImage> pages, string documentTitle)
    {
        if (pages == null || pages.Count == 0)
        {
            throw new ArgumentException("At least one page is required to generate a PDF.", nameof(pages));
        }

        string sanitizedTitle = SanitizePdfString(documentTitle);

        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        var objectOffsets = new List<long>();

        // 1. PDF Header
        byte[] header = Encoding.ASCII.GetBytes("%PDF-1.4\r\n%\xE2\xE3\xCF\xD3\r\n");
        writer.Write(header);

        int pageCount = pages.Count;
        int infoObjId = 3 + (pageCount * 3);
        int totalObjects = infoObjId + 1;

        objectOffsets.Add(0);

        // Object 1: Catalog
        objectOffsets.Add(stream.Position);
        WriteString(writer, "1 0 obj\r\n<<\r\n  /Type /Catalog\r\n  /Pages 2 0 R\r\n>>\r\nendobj\r\n");

        // Object 2: Pages
        objectOffsets.Add(stream.Position);
        var kidsBuilder = new StringBuilder();
        for (int i = 0; i < pageCount; i++)
        {
            int pageObjId = 3 + (i * 3);
            kidsBuilder.Append(pageObjId).Append(" 0 R ");
        }

        WriteString(writer, $"2 0 obj\r\n<<\r\n  /Type /Pages\r\n  /Kids [ {kidsBuilder} ]\r\n  /Count {pageCount}\r\n>>\r\nendobj\r\n");

        for (int i = 0; i < pageCount; i++)
        {
            var page = pages[i];
            int pageObjId = 3 + (i * 3);
            int contentsObjId = 4 + (i * 3);
            int imageObjId = 5 + (i * 3);

            string widthStr = page.PageWidthPoints.ToString("F2", CultureInfo.InvariantCulture);
            string heightStr = page.PageHeightPoints.ToString("F2", CultureInfo.InvariantCulture);

            // Object: Page
            objectOffsets.Add(stream.Position);
            WriteString(writer,
                $"{pageObjId} 0 obj\r\n" +
                "<<\r\n" +
                "  /Type /Page\r\n" +
                "  /Parent 2 0 R\r\n" +
                $"  /MediaBox [ 0 0 {widthStr} {heightStr} ]\r\n" +
                "  /Resources <<\r\n" +
                $"    /XObject << /Im1 {imageObjId} 0 R >>\r\n" +
                "  >>\r\n" +
                $"  /Contents {contentsObjId} 0 R\r\n" +
                ">>\r\n" +
                "endobj\r\n");

            // Content stream
            string contentStream = $"q\r\n{widthStr} 0 0 {heightStr} 0 0 cm\r\n/Im1 Do\r\nQ\r\n";
            byte[] contentBytes = Encoding.ASCII.GetBytes(contentStream);

            // Object: Contents
            objectOffsets.Add(stream.Position);
            WriteString(writer,
                $"{contentsObjId} 0 obj\r\n" +
                $"<< /Length {contentBytes.Length} >>\r\n" +
                "stream\r\n");
            writer.Write(contentBytes);
            WriteString(writer, "endstream\r\nendobj\r\n");

            // Object: Image XObject
            objectOffsets.Add(stream.Position);
            WriteString(writer,
                $"{imageObjId} 0 obj\r\n" +
                "<<\r\n" +
                "  /Type /XObject\r\n" +
                "  /Subtype /Image\r\n" +
                $"  /Width {page.PixelWidth}\r\n" +
                $"  /Height {page.PixelHeight}\r\n" +
                "  /ColorSpace /DeviceRGB\r\n" +
                "  /BitsPerComponent 8\r\n" +
                "  /Filter /FlateDecode\r\n" +
                $"  /Length {page.CompressedRgbData.Length}\r\n" +
                ">>\r\n" +
                "stream\r\n");
            writer.Write(page.CompressedRgbData);
            WriteString(writer, "\r\nendstream\r\nendobj\r\n");
        }

        // Object: Info (Generic title + document number only, zero patient data)
        string nowUtc = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z";
        objectOffsets.Add(stream.Position);
        WriteString(writer,
            $"{infoObjId} 0 obj\r\n" +
            "<<\r\n" +
            $"  /Title ({sanitizedTitle})\r\n" +
            "  /Creator (DoctorRx)\r\n" +
            "  /Producer (DoctorRx PDF Engine)\r\n" +
            $"  /CreationDate (D:{nowUtc})\r\n" +
            ">>\r\n" +
            "endobj\r\n");

        // Cross-Reference Table (xref)
        long xrefOffset = stream.Position;
        WriteString(writer, $"xref\r\n0 {totalObjects}\r\n");
        WriteString(writer, "0000000000 65535 f \r\n");

        for (int i = 1; i < totalObjects; i++)
        {
            long offset = objectOffsets[i];
            WriteString(writer, $"{offset:D10} 00000 n \r\n");
        }

        // Trailer
        WriteString(writer,
            "trailer\r\n" +
            "<<\r\n" +
            $"  /Size {totalObjects}\r\n" +
            "  /Root 1 0 R\r\n" +
            $"  /Info {infoObjId} 0 R\r\n" +
            ">>\r\n" +
            "startxref\r\n" +
            $"{xrefOffset}\r\n" +
            "%%EOF\r\n");
    }

    /// <summary>
    /// Renders all pages of a FixedDocument to PDF asynchronously with background compression and progress reporting.
    /// Captures visual pixels on the calling UI/STA thread and runs RGB conversion, ZLib compression, and file I/O on background threads.
    /// </summary>
    public static async Task ExportFixedDocumentToPdfAsync(
        FixedDocument document,
        string destinationPath,
        string documentTitle,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (document == null) throw new ArgumentNullException(nameof(document));
        if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path is required.", nameof(destinationPath));

        int pageCount = document.Pages.Count;
        var renderedPages = new List<PdfPageImage>(pageCount);

        for (int i = 0; i < pageCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var pageContent = document.Pages[i];
            var fixedPage = pageContent.Child ?? (FixedPage)pageContent.GetPageRoot(false);

            double widthPoints = fixedPage.Width * 0.75;
            double heightPoints = fixedPage.Height * 0.75;

            using var captured = CaptureVisual(fixedPage, widthPoints, heightPoints, targetDpi: 300.0);
            await Task.Yield();

            var compressed = await Task.Run(() => CompressCapturedPage(captured), cancellationToken);
            renderedPages.Add(compressed);

            progress?.Report((int)(((i + 1) / (double)pageCount) * 95));
        }

        await Task.Run(() =>
        {
            using var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
            WritePdf(fileStream, renderedPages, documentTitle);
        }, cancellationToken);

        progress?.Report(100);
    }

    private static void WriteString(BinaryWriter writer, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        writer.Write(bytes);
    }

    private static string SanitizePdfString(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new StringBuilder();
        foreach (char c in text)
        {
            if (c == '(' || c == ')' || c == '\\')
            {
                sb.Append('\\').Append(c);
            }
            else if (c >= 32 && c <= 126)
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }
}
