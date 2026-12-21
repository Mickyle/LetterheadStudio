using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace LetterheadStudio.Services;

/// <summary>Top and bottom margins (mm) that keep text clear of a letterhead's header and footer artwork.</summary>
public sealed record DetectedMargins(double TopMm, double BottomMm, double HeaderEndMm, double FooterStartMm);

/// <summary>
/// Finds where a letterhead's header artwork ends and its footer begins, by rendering the page and looking for the
/// largest empty band down the middle. The margins leave a gap below the header and above the footer.
/// </summary>
public static class LetterheadAnalyzer
{
    /// <summary>Space kept between the artwork and the text.</summary>
    public const double GapMm = 6;

    private const double FallbackMm = 25;
    private const double A4HeightMm = 297;
    private const int RenderWidth = 1000;
    private const byte InkThreshold = 235;

    /// <returns>The margins, or null when the page has no clear empty writing area (for example a full-page watermark).</returns>
    public static async Task<DetectedMargins?> DetectAsync(string path)
    {
        var (pixels, width, height, pageHeightMm) = path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
            ? await RenderPdfAsync(path)
            : LoadImage(path);
        return Detect(pixels, width, height, pageHeightMm);
    }

    /// <summary>Works on BGRA pixels of the whole page; exposed for tests.</summary>
    public static DetectedMargins? Detect(byte[] bgra, int width, int height, double pageHeightMm)
    {
        // A row counts as inked when more than a speck of it is not near-white.
        var minimumInk = Math.Max(2, width / 500);
        var inked = new bool[height];
        for (var y = 0; y < height; y++)
        {
            var count = 0;
            for (var x = 0; x < width && count < minimumInk; x++)
            {
                var i = (y * width + x) * 4;
                if (bgra[i] < InkThreshold || bgra[i + 1] < InkThreshold || bgra[i + 2] < InkThreshold)
                    count++;
            }
            inked[y] = count >= minimumInk;
        }

        // The writing area is the longest run of empty rows.
        int bestStart = 0, bestLength = 0, runStart = -1;
        for (var y = 0; y <= height; y++)
        {
            var empty = y < height && !inked[y];
            if (empty && runStart < 0)
                runStart = y;
            else if (!empty && runStart >= 0)
            {
                if (y - runStart > bestLength)
                    (bestStart, bestLength) = (runStart, y - runStart);
                runStart = -1;
            }
        }

        // Too little empty space to be a writing area: leave the margins to the user.
        if (bestLength < height * 0.3)
            return null;

        var mmPerRow = pageHeightMm / height;
        var headerEndMm = bestStart * mmPerRow;
        var footerStartMm = (bestStart + bestLength) * mmPerRow;

        var top = bestStart == 0 ? FallbackMm : Math.Ceiling(headerEndMm + GapMm);
        var bottom = bestStart + bestLength >= height ? FallbackMm : Math.Ceiling(pageHeightMm - footerStartMm + GapMm);
        return new DetectedMargins(top, bottom, headerEndMm, footerStartMm);
    }

    private static async Task<(byte[] Pixels, int Width, int Height, double PageHeightMm)> RenderPdfAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
        var document = await PdfDocument.LoadFromFileAsync(file);
        using var page = document.GetPage(0);

        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = RenderWidth });
        stream.Seek(0);
        using var managed = stream.AsStreamForRead();
        var frame = BitmapDecoder.Create(managed, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var (pixels, width, height) = ToBgra(frame);

        // page.Size is in DIPs (1/96 inch).
        return (pixels, width, height, page.Size.Height / 96.0 * 25.4);
    }

    private static (byte[] Pixels, int Width, int Height, double PageHeightMm) LoadImage(string path)
    {
        using var file = File.OpenRead(path);
        var frame = BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var (pixels, width, height) = ToBgra(frame);
        return (pixels, width, height, A4HeightMm); // images are stretched over an A4 page
    }

    private static (byte[] Pixels, int Width, int Height) ToBgra(BitmapSource source)
    {
        // Transparent areas count as paper, so flatten onto white first.
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var rect = new System.Windows.Rect(0, 0, source.PixelWidth, source.PixelHeight);
            context.DrawRectangle(Brushes.White, null, rect);
            context.DrawImage(source, rect);
        }
        var target = new RenderTargetBitmap(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);

        var stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        target.CopyPixels(pixels, stride, 0);
        return (pixels, source.PixelWidth, source.PixelHeight);
    }
}
