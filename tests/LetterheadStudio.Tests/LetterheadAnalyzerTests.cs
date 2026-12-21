using System.IO;
using LetterheadStudio.Services;
using PdfSharp.Drawing;

namespace LetterheadStudio.Tests;

public sealed class LetterheadAnalyzerTests
{
    private const double PointsPerMm = 72.0 / 25.4;

    [Fact]
    public void Margins_sit_a_gap_below_the_header_and_above_the_footer()
    {
        // 1000 rows over 297 mm: header ink in rows 0-149, footer ink from row 900.
        var page = WhitePage(100, 1000);
        Ink(page, 100, 0, 150);
        Ink(page, 100, 900, 1000);

        var margins = LetterheadAnalyzer.Detect(page, 100, 1000, 297)!;

        Assert.Equal(150 * 0.297, margins.HeaderEndMm, 3);
        Assert.Equal(900 * 0.297, margins.FooterStartMm, 3);
        Assert.Equal(Math.Ceiling(150 * 0.297 + LetterheadAnalyzer.GapMm), margins.TopMm);
        Assert.Equal(Math.Ceiling(297 - 900 * 0.297 + LetterheadAnalyzer.GapMm), margins.BottomMm);
    }

    [Fact]
    public void A_page_with_only_a_header_gets_an_ordinary_bottom_margin()
    {
        var page = WhitePage(100, 1000);
        Ink(page, 100, 0, 200);

        var margins = LetterheadAnalyzer.Detect(page, 100, 1000, 297)!;

        Assert.Equal(Math.Ceiling(200 * 0.297 + LetterheadAnalyzer.GapMm), margins.TopMm);
        Assert.Equal(25, margins.BottomMm);
    }

    [Fact]
    public void Specks_of_dust_in_a_scan_are_not_mistaken_for_artwork()
    {
        var page = WhitePage(1000, 1000);
        Ink(page, 1000, 0, 100);
        page[(500 * 1000 + 500) * 4] = 0; // one dark pixel in the middle of the page

        var margins = LetterheadAnalyzer.Detect(page, 1000, 1000, 297)!;

        Assert.Equal(Math.Ceiling(100 * 0.297 + LetterheadAnalyzer.GapMm), margins.TopMm);
    }

    [Fact]
    public void A_full_page_watermark_gives_no_answer_rather_than_a_wrong_one()
    {
        var page = WhitePage(100, 1000);
        for (var y = 0; y < 1000; y += 50)
            Ink(page, 100, y, y + 30); // stripes down the whole page

        Assert.Null(LetterheadAnalyzer.Detect(page, 100, 1000, 297));
    }

    [Fact]
    public void Real_pdf_letterhead_is_measured_from_its_artwork()
    {
        var path = Path.Combine(Path.GetTempPath(), $"analyzer-{Guid.NewGuid():N}.pdf");
        var document = new PdfSharp.Pdf.PdfDocument();
        var pdfPage = document.AddPage(); // A4
        using (var gfx = XGraphics.FromPdfPage(pdfPage))
        {
            gfx.DrawRectangle(XBrushes.DarkBlue, 40, 30, 500, 70);   // header artwork down to 100 pt
            gfx.DrawRectangle(XBrushes.SteelBlue, 40, 780, 500, 30); // footer artwork from 780 pt
        }
        document.Save(path);

        try
        {
            var margins = RunOnStaThread(() => LetterheadAnalyzer.DetectAsync(path))!;

            Assert.Equal(100 / PointsPerMm, margins.HeaderEndMm, 0.5);
            Assert.Equal(780 / PointsPerMm, margins.FooterStartMm, 0.5);
            Assert.Equal(Math.Ceiling(100 / PointsPerMm + LetterheadAnalyzer.GapMm), margins.TopMm, 1);
            Assert.Equal(Math.Ceiling((841.89 - 780) / PointsPerMm + LetterheadAnalyzer.GapMm), margins.BottomMm, 1);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] WhitePage(int width, int height) => Enumerable.Repeat((byte)255, width * height * 4).ToArray();

    private static void Ink(byte[] page, int width, int fromRow, int toRow)
    {
        for (var y = fromRow; y < toRow; y++)
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            page[i] = page[i + 1] = page[i + 2] = 40;
        }
    }

    /// <summary>The analyzer uses WPF imaging, which needs an STA thread with a dispatcher, like the app's UI thread.</summary>
    private static T RunOnStaThread<T>(Func<Task<T>> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    result = await work();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                finally
                {
                    dispatcher.InvokeShutdown();
                }
            });
            System.Windows.Threading.Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null)
            throw new InvalidOperationException("Detection failed.", error);
        return result;
    }
}
