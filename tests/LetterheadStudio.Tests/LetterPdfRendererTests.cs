using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LetterheadStudio.Models;
using LetterheadStudio.Services;
using PdfSharp.Drawing;
using UglyToad.PdfPig;
using PdfDocument = UglyToad.PdfPig.PdfDocument;
using UglyToad.PdfPig.Content;

namespace LetterheadStudio.Tests;

public sealed class LetterPdfRendererTests : IDisposable
{
    private const double PointsPerMm = 72.0 / 25.4;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "LetterheadStudioTests", Guid.NewGuid().ToString("N"));
    private readonly LetterPdfRenderer _renderer = new();

    public LetterPdfRendererTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Pdf_letterhead_keeps_its_page_size_and_artwork_and_text_stays_inside_the_margins()
    {
        // US Letter, so a fall-back to A4 would be caught.
        var letterhead = CreatePdfLetterhead(612, 792);
        var template = new LetterheadTemplate { FileName = "x.pdf", TopMarginMm = 50, BottomMarginMm = 30, LeftMarginMm = 25, RightMarginMm = 20 };
        var letter = SampleLetter();

        var output = Render(template, letterhead, letter, out var pageCount);

        Assert.Equal(1, pageCount);
        using var pdf = PdfDocument.Open(output);
        var page = pdf.GetPage(1);
        Assert.Equal(612, page.Width, 1);
        Assert.Equal(792, page.Height, 1);

        var words = page.GetWords().ToList();
        Assert.Contains(words, w => w.Text == "ACMEHEADER");
        Assert.Contains(words, w => w.Text == "Ref:");
        Assert.Contains(words, w => w.Text == "Smith");

        var letterWords = words.Where(w => w.Text != "ACMEHEADER" && w.Text != "ACMEFOOTER").ToList();
        var top = 792 - 50 * PointsPerMm;
        var bottom = 30 * PointsPerMm;
        var left = 25 * PointsPerMm;
        var right = 612 - 20 * PointsPerMm;
        Assert.All(letterWords, w =>
        {
            Assert.True(w.BoundingBox.Top <= top + 0.5, $"'{w.Text}' is above the top margin");
            Assert.True(w.BoundingBox.Bottom >= bottom - 0.5, $"'{w.Text}' is below the bottom margin");
            Assert.True(w.BoundingBox.Left >= left - 0.5, $"'{w.Text}' is left of the left margin");
            Assert.True(w.BoundingBox.Right <= right + 0.5, $"'{w.Text}' is right of the right margin");
        });
    }

    [Fact]
    public void Blocks_appear_in_letter_order()
    {
        var letterhead = CreatePdfLetterhead(595, 842);
        var output = Render(new LetterheadTemplate { FileName = "x.pdf" }, letterhead, SampleLetter(), out _);

        using var pdf = PdfDocument.Open(output);
        var text = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));
        string[] expectedOrder = ["Ref:", "Mr", "Dear", "QUOTATION", "Thank", "Yours", "Jane", "Director"];
        var positions = expectedOrder.Select(word => text.IndexOf(word, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
    }

    [Fact]
    public void Line_breaks_in_any_field_start_new_lines()
    {
        var letterhead = CreatePdfLetterhead(595, 842);
        var letter = new LetterContent
        {
            Date = "", Reference = "", Salutation = "", Body = "",
            Closing = "Kind regards,\r\nThe team",
            SignatoryName = "Jane Doe\r\nJohn Doe",
            SignatoryTitle = "Director\r\nNorthwind",
        };

        var output = Render(new LetterheadTemplate { FileName = "x.pdf" }, letterhead, letter, out _);

        using var pdf = PdfDocument.Open(output);
        var words = pdf.GetPage(1).GetWords().ToList();
        double LineOf(string text) => words.Single(w => w.Text == text).BoundingBox.Bottom;
        // Each pair sits on separate lines, the second below the first.
        Assert.True(LineOf("Kind") > LineOf("The"));
        Assert.True(LineOf("Jane") > LineOf("John"));
        Assert.True(LineOf("Director") > LineOf("Northwind"));
        Assert.DoesNotContain(words, w => w.Text.Contains('\n') || w.Text.Contains('\r'));
    }

    [Fact]
    public void Empty_fields_are_left_out()
    {
        var letterhead = CreatePdfLetterhead(595, 842);
        var letter = new LetterContent { Reference = "", Salutation = "", Closing = "", Subject = "", Body = "Only this." };

        var output = Render(new LetterheadTemplate { FileName = "x.pdf" }, letterhead, letter, out _);

        using var pdf = PdfDocument.Open(output);
        var words = pdf.GetPage(1).GetWords().Select(w => w.Text).ToList();
        Assert.DoesNotContain("Ref:", words);
        Assert.DoesNotContain("Dear", words);
        Assert.Contains("Only", words);
    }

    [Fact]
    public void Long_letter_flows_onto_numbered_pages_with_letterhead_only_on_the_first_by_default()
    {
        var letterhead = CreatePdfLetterhead(595, 842);
        var letter = SampleLetter();
        letter.Body = string.Join("\n\n", Enumerable.Range(1, 40).Select(i => $"Paragraph{i} " + string.Concat(Enumerable.Repeat("lorem ipsum dolor sit amet ", 8))));

        var output = Render(new LetterheadTemplate { FileName = "x.pdf" }, letterhead, letter, out var pageCount);

        Assert.True(pageCount > 1);
        using var pdf = PdfDocument.Open(output);
        Assert.Equal(pageCount, pdf.NumberOfPages);
        var allText = new List<string>();
        for (var n = 1; n <= pageCount; n++)
        {
            var page = pdf.GetPage(n);
            var text = string.Join(" ", page.GetWords().Select(w => w.Text));
            Assert.Contains($"Page {n} of {pageCount}", text);
            Assert.Equal(n == 1, text.Contains("ACMEHEADER"));
            allText.Add(text);
        }

        // Nothing is lost between pages.
        var joined = string.Join(" ", allText);
        Assert.All(Enumerable.Range(1, 40), i => Assert.Contains($"Paragraph{i} ", joined));
        Assert.Contains("Director", joined);
    }

    [Fact]
    public void Letterhead_can_repeat_on_every_page()
    {
        var letterhead = CreatePdfLetterhead(595, 842);
        var letter = SampleLetter();
        letter.Body = string.Concat(Enumerable.Repeat("word ", 2000));

        var output = Render(new LetterheadTemplate { FileName = "x.pdf", LetterheadOnAllPages = true }, letterhead, letter, out var pageCount);

        Assert.True(pageCount > 1);
        using var pdf = PdfDocument.Open(output);
        foreach (var page in pdf.GetPages())
            Assert.Contains(page.GetWords(), w => w.Text == "ACMEHEADER");
    }

    [Fact]
    public void Justified_lines_reach_the_right_margin_and_the_last_line_does_not()
    {
        var letterhead = CreatePdfLetterhead(595, 842);
        var letter = new LetterContent
        {
            Reference = "", Salutation = "", Closing = "", Date = "",
            Body = string.Concat(Enumerable.Repeat("alpha beta gamma delta ", 30)) + "END",
            JustifyBody = true,
        };
        var template = new LetterheadTemplate { FileName = "x.pdf", RightMarginMm = 20 };

        var output = Render(template, letterhead, letter, out _);

        using var pdf = PdfDocument.Open(output);
        var lines = pdf.GetPage(1).GetWords()
            .Where(w => w.Text != "ACMEHEADER" && w.Text != "ACMEFOOTER")
            .GroupBy(w => Math.Round(w.BoundingBox.Bottom))
            .OrderByDescending(g => g.Key)
            .Select(g => g.Max(w => w.BoundingBox.Right))
            .ToList();
        var rightEdge = 595 - 20 * PointsPerMm;
        Assert.True(lines.Count > 2);
        Assert.All(lines.SkipLast(1), right => Assert.InRange(right, rightEdge - 1.5, rightEdge + 0.5));
        Assert.True(lines[^1] < rightEdge - 50);
    }

    [Fact]
    public void Image_letterhead_is_drawn_on_an_a4_page()
    {
        var png = Path.Combine(_folder, "letterhead.png");
        var pixels = Enumerable.Repeat((byte)200, 100 * 141 * 3).ToArray();
        var bitmap = BitmapSource.Create(100, 141, 96, 96, PixelFormats.Rgb24, null, pixels, 100 * 3);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(png))
            encoder.Save(stream);

        var output = Render(new LetterheadTemplate { FileName = "x.png" }, png, SampleLetter(), out _);

        using var pdf = PdfDocument.Open(output);
        var page = pdf.GetPage(1);
        Assert.Equal(595.3, page.Width, 0);
        Assert.Equal(841.9, page.Height, 0);
        Assert.Single(page.GetImages());
        Assert.Contains(page.GetWords(), w => w.Text == "QUOTATION");
    }

    [Fact]
    public void Margins_that_leave_no_room_are_rejected()
    {
        var letterhead = CreatePdfLetterhead(595, 842);
        var template = new LetterheadTemplate { FileName = "x.pdf", LeftMarginMm = 110, RightMarginMm = 100 };

        Assert.Throws<InvalidOperationException>(() => Render(template, letterhead, SampleLetter(), out _));
    }

    [Fact]
    public void Template_store_rejects_files_that_are_not_letterheads()
    {
        var bogus = Path.Combine(_folder, "fake.pdf");
        File.WriteAllText(bogus, "not a pdf");

        Assert.Throws<InvalidOperationException>(() => new TemplateStore().Import(bogus));
        Assert.Throws<InvalidOperationException>(() => new TemplateStore().Import(Path.Combine(_folder, "letter.docx")));
    }

    private static LetterContent SampleLetter() => new()
    {
        Date = "21 December 2026",
        Reference = "Q-1001",
        Recipient = "Mr J Smith\nSmith Holdings\n12 Long Street\nCape Town 8001",
        Salutation = "Dear Mr Smith",
        Subject = "QUOTATION FOR SERVICES",
        Body = "Thank you for your enquiry. We are pleased to quote as follows.\n\nPlease let us know if you have any questions.",
        Closing = "Yours sincerely",
        SignatoryName = "Jane Doe",
        SignatoryTitle = "Director",
    };

    private string Render(LetterheadTemplate template, string letterheadPath, LetterContent letter, out int pageCount)
    {
        var output = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".pdf");
        pageCount = _renderer.Render(template, letterheadPath, letter, output);
        return output;
    }

    private string CreatePdfLetterhead(double width, double height)
    {
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".pdf");
        var document = new PdfSharp.Pdf.PdfDocument();
        var page = document.AddPage();
        page.Width = XUnit.FromPoint(width);
        page.Height = XUnit.FromPoint(height);
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var font = new XFont("Arial", 20, XFontStyleEx.Bold);
            gfx.DrawString("ACMEHEADER", font, XBrushes.DarkBlue, new XPoint(40, 60));
            gfx.DrawString("ACMEFOOTER", font, XBrushes.DarkBlue, new XPoint(40, height - 30));
        }
        document.Save(path);
        return path;
    }
}
