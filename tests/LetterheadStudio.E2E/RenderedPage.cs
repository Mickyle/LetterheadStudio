using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace LetterheadStudio.E2E;

/// <summary>
/// A PDF page rendered to pixels with Windows' own PDF renderer, so tests can check what actually prints
/// (the letterhead artwork is an image, so it has no text to search for).
/// </summary>
public sealed class RenderedPage
{
    private readonly byte[] _bgra;

    public int Width { get; }
    public int Height { get; }
    public double PointWidth { get; }
    public double PointHeight { get; }

    private RenderedPage(byte[] bgra, int width, int height, double pointWidth, double pointHeight)
    {
        _bgra = bgra;
        Width = width;
        Height = height;
        PointWidth = pointWidth;
        PointHeight = pointHeight;
    }

    public static async Task<RenderedPage> RenderAsync(string pdfPath, int pageIndex)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(pdfPath));
        var document = await PdfDocument.LoadFromFileAsync(file);
        using var page = document.GetPage((uint)pageIndex);

        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
            new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);

        const double dipPerPoint = 96.0 / 72.0;
        return new RenderedPage(pixels.DetachPixelData(), (int)decoder.PixelWidth, (int)decoder.PixelHeight,
            page.Size.Width / dipPerPoint, page.Size.Height / dipPerPoint);
    }

    /// <summary>Share of pixels in the band (in points from the top of the page) that are not near-white.</summary>
    public double InkCoverage(double topPt, double bottomPt)
    {
        var y0 = (int)(topPt / PointHeight * Height);
        var y1 = Math.Min(Height, (int)(bottomPt / PointHeight * Height));
        long inked = 0, total = 0;
        for (var y = y0; y < y1; y++)
        for (var x = 0; x < Width; x++)
        {
            var i = (y * Width + x) * 4;
            total++;
            if (_bgra[i] < 230 || _bgra[i + 1] < 230 || _bgra[i + 2] < 230)
                inked++;
        }
        return total == 0 ? 0 : (double)inked / total;
    }

    /// <summary>Whether the band contains noticeably blue pixels (the Wesmag rule is blue).</summary>
    public bool HasBlue(double topPt, double bottomPt)
    {
        var y0 = (int)(topPt / PointHeight * Height);
        var y1 = Math.Min(Height, (int)(bottomPt / PointHeight * Height));
        for (var y = y0; y < y1; y++)
        for (var x = 0; x < Width; x++)
        {
            var i = (y * Width + x) * 4;
            int b = _bgra[i], g = _bgra[i + 1], r = _bgra[i + 2];
            if (b > 120 && b - r > 60)
                return true;
        }
        return false;
    }
}
