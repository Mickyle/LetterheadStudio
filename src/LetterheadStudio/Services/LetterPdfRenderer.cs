using LetterheadStudio.Models;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace LetterheadStudio.Services;

/// <summary>
/// Writes a letter onto a letterhead and saves it as a PDF. A PDF letterhead keeps its own page size
/// (its first page is used); an image letterhead is stretched over an A4 page. Text that does not fit
/// flows onto more pages.
/// </summary>
public sealed class LetterPdfRenderer
{
    private const double A4Width = 595.276;
    private const double A4Height = 841.89;
    private const double LineSpacing = 1.2;

    private sealed record Line(string Text, XFont Font, bool Justify);

    private sealed record PlacedLine(Line Line, double Y);

    /// <returns>The number of pages written.</returns>
    public int Render(LetterheadTemplate template, string letterheadPath, LetterContent content, string outputPath)
    {
        using var form = template.IsPdf ? XPdfForm.FromFile(letterheadPath) : null;
        using var image = template.IsPdf ? null : XImage.FromFile(letterheadPath);

        var pageWidth = form?.PointWidth ?? A4Width;
        var pageHeight = form?.PointHeight ?? A4Height;

        var regular = new XFont(template.FontFamily, template.FontSize, XFontStyleEx.Regular);
        var bold = new XFont(template.FontFamily, template.FontSize, XFontStyleEx.Bold);
        var small = new XFont(template.FontFamily, Math.Max(6, template.FontSize - 2), XFontStyleEx.Regular);
        var lineHeight = regular.GetHeight() * LineSpacing;

        var left = Mm(template.LeftMarginMm);
        var textWidth = pageWidth - left - Mm(template.RightMarginMm);
        if (textWidth < 50)
            throw new InvalidOperationException("The left and right margins leave no room for text.");

        var measure = XGraphics.CreateMeasureContext(new XSize(pageWidth, pageHeight), XGraphicsUnit.Point, XPageDirection.Downwards);
        var lines = BuildLines(measure, content, regular, bold, textWidth);

        // Lay out once; if the letter runs over one page, lay out again with room kept for page numbers.
        var pages = Paginate(template, lines, lineHeight, pageHeight, reserveForPageNumber: 0);
        if (pages.Count > 1)
            pages = Paginate(template, lines, lineHeight, pageHeight, reserveForPageNumber: lineHeight * 1.5);

        var document = new PdfDocument();
        document.Info.Title = string.IsNullOrWhiteSpace(content.Subject) ? "Letter" : content.Subject.Trim();
        document.Info.Creator = "Letterhead Studio";

        for (var index = 0; index < pages.Count; index++)
        {
            var page = document.AddPage();
            page.Width = XUnit.FromPoint(pageWidth);
            page.Height = XUnit.FromPoint(pageHeight);

            using var gfx = XGraphics.FromPdfPage(page);

            if (index == 0 || template.LetterheadOnAllPages)
            {
                if (form != null)
                {
                    form.PageNumber = 1;
                    gfx.DrawImage(form, 0, 0, pageWidth, pageHeight);
                }
                else
                {
                    gfx.DrawImage(image!, 0, 0, pageWidth, pageHeight);
                }
            }

            foreach (var placed in pages[index])
                DrawLine(gfx, placed.Line, left, placed.Y, textWidth);

            if (pages.Count > 1)
            {
                var label = $"Page {index + 1} of {pages.Count}";
                var y = pageHeight - Mm(template.BottomMarginMm) - small.GetHeight();
                gfx.DrawString(label, small, XBrushes.Gray,
                    new XRect(left, y, textWidth, small.GetHeight()), XStringFormats.TopRight);
            }
        }

        document.Save(outputPath);
        return pages.Count;
    }

    private static double Mm(double millimetres) => millimetres * 72.0 / 25.4;

    private static List<Line> BuildLines(XGraphics measure, LetterContent c, XFont regular, XFont bold, double width)
    {
        var blocks = new List<List<Line>>();

        // Every field may hold several lines; each line is wrapped on its own.
        List<Line> WrapText(string text, XFont font, bool justify = false) =>
            SplitLines(text.Trim()).SelectMany(paragraph => Wrap(measure, paragraph, font, width, justify)).ToList();

        void AddBlock(string? text, XFont font, bool justify = false)
        {
            if (!string.IsNullOrWhiteSpace(text))
                blocks.Add(WrapText(text, font, justify));
        }

        // Reference and date share the first block.
        var header = new List<Line>();
        if (!string.IsNullOrWhiteSpace(c.Reference))
            header.AddRange(WrapText("Ref: " + c.Reference.Trim(), regular));
        if (!string.IsNullOrWhiteSpace(c.Date))
            header.AddRange(WrapText(c.Date, regular));
        if (header.Count > 0)
            blocks.Add(header);

        AddBlock(c.Recipient, regular);
        AddBlock(c.Salutation, regular);
        AddBlock(c.Subject, bold);
        AddBlock(c.Body, regular, c.JustifyBody);

        // Closing, room for a handwritten signature, then name and title.
        var signature = new List<Line>();
        if (!string.IsNullOrWhiteSpace(c.Closing))
        {
            signature.AddRange(WrapText(c.Closing, regular));
            signature.AddRange(Enumerable.Repeat(new Line("", regular, false), 3));
        }
        if (!string.IsNullOrWhiteSpace(c.SignatoryName))
            signature.AddRange(WrapText(c.SignatoryName, bold));
        if (!string.IsNullOrWhiteSpace(c.SignatoryTitle))
            signature.AddRange(WrapText(c.SignatoryTitle, regular));
        if (signature.Count > 0)
            blocks.Add(signature);

        var lines = new List<Line>();
        foreach (var block in blocks)
        {
            if (lines.Count > 0)
                lines.Add(new Line("", regular, false));
            lines.AddRange(block);
        }
        return lines;
    }

    private static string[] SplitLines(string text) => text.Replace("\r\n", "\n").Split('\n');

    /// <summary>Word-wraps one paragraph. Every line but the last is marked for justification when asked.</summary>
    private static List<Line> Wrap(XGraphics measure, string paragraph, XFont font, double width, bool justify)
    {
        var result = new List<Line>();
        var words = paragraph.Replace('\t', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            result.Add(new Line("", font, false));
            return result;
        }

        var current = "";
        foreach (var rawWord in words)
        {
            var word = rawWord;
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (measure.MeasureString(candidate, font).Width <= width)
            {
                current = candidate;
                continue;
            }

            if (current.Length > 0)
            {
                result.Add(new Line(current, font, justify));
                current = "";
            }

            // A single word wider than the line is broken across lines.
            while (measure.MeasureString(word, font).Width > width && word.Length > 1)
            {
                var take = word.Length - 1;
                while (take > 1 && measure.MeasureString(word[..take], font).Width > width)
                    take--;
                result.Add(new Line(word[..take], font, false));
                word = word[take..];
            }
            current = word;
        }

        result.Add(new Line(current, font, false));
        return result;
    }

    private static List<List<PlacedLine>> Paginate(
        LetterheadTemplate template, List<Line> lines, double lineHeight, double pageHeight, double reserveForPageNumber)
    {
        var pages = new List<List<PlacedLine>>();
        var bottom = pageHeight - Mm(template.BottomMarginMm) - reserveForPageNumber;
        if (bottom - Mm(template.TopMarginMm) < lineHeight)
            throw new InvalidOperationException("The top and bottom margins leave no room for text.");


        List<PlacedLine> page = [];
        var y = Mm(template.TopMarginMm);
        pages.Add(page);

        foreach (var line in lines)
        {
            if (y + lineHeight > bottom && page.Count > 0)
            {
                page = [];
                pages.Add(page);
                y = Mm(template.LetterheadOnAllPages ? template.TopMarginMm : template.ContinuationTopMarginMm);
            }

            // Do not start a page with blank lines.
            if (page.Count == 0 && line.Text.Length == 0 && pages.Count > 1)
                continue;

            page.Add(new PlacedLine(line, y));
            y += lineHeight;
        }

        return pages;
    }

    private static void DrawLine(XGraphics gfx, Line line, double left, double y, double width)
    {
        if (line.Text.Length == 0)
            return;

        var words = line.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!line.Justify || words.Length < 2)
        {
            gfx.DrawString(line.Text, line.Font, XBrushes.Black, new XRect(left, y, width, line.Font.GetHeight()), XStringFormats.TopLeft);
            return;
        }

        var wordWidths = words.Select(w => gfx.MeasureString(w, line.Font).Width).ToArray();
        var gap = (width - wordWidths.Sum()) / (words.Length - 1);
        var x = left;
        for (var i = 0; i < words.Length; i++)
        {
            gfx.DrawString(words[i], line.Font, XBrushes.Black, new XRect(x, y, wordWidths[i], line.Font.GetHeight()), XStringFormats.TopLeft);
            x += wordWidths[i] + gap;
        }
    }
}
