using FlaUI.Core.AutomationElements;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace LetterheadStudio.E2E;

/// <summary>
/// Drives the real app with the Wesmag letterhead: add it, set margins, write letters, save PDFs, and check what
/// the PDFs contain. Geometry of the letterhead, in points from the top of the A4 page: the blue header rule sits
/// at about 142-150 and the grey band under it ends at about 160; the blue footer rule is at about 792-800.
/// </summary>
public sealed class WesmagLetterheadTests : IDisposable
{
    private const double PointsPerMm = 72.0 / 25.4;
    private const double A4Width = 595.3, A4Height = 841.9;

    // Where the Wesmag artwork is, in points from the top of the page: header (logo, details, blue rule and grey band)
    // ends at about 160; the footer (grey band and blue rule) starts at about 774.
    private const double HeaderArtworkEndPt = 161, FooterArtworkStartPt = 773;

    // Top and bottom are detected by the app when the letterhead is added; left and right are typed in.
    private const double LeftMm = 13, RightMm = 13;
    private double _topMm, _bottomMm;

    private readonly string _work = Path.Combine(Path.GetTempPath(), "LetterheadStudioE2E", Guid.NewGuid().ToString("N"));
    private readonly string _dataFolder;
    private readonly string _letterhead;

    public WesmagLetterheadTests()
    {
        _dataFolder = Path.Combine(_work, "data");
        Directory.CreateDirectory(_dataFolder);

        _letterhead = Environment.GetEnvironmentVariable("LETTERHEAD_PDF") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Wesmag letterhead.pdf");
        if (!File.Exists(_letterhead))
            throw new FileNotFoundException("Set LETTERHEAD_PDF to the Wesmag letterhead PDF.", _letterhead);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_work, recursive: true);
        }
        catch (IOException)
        {
            // A just-closed app can hold a file for a moment; the temp folder is cleaned up by Windows later.
        }
    }

    [Fact]
    public async Task One_page_letter_on_the_Wesmag_letterhead_keeps_text_clear_of_the_header_and_footer()
    {
        using var app = new AppSession(_dataFolder);
        Assert.False(app.Button("SavePdf").IsEnabled, "Save PDF should be disabled before a letterhead is added.");

        AddWesmagLetterhead(app);

        // The very first preview, before anything is typed, already keeps clear of the header and footer.
        var firstPreview = app.WaitForPreview(_work, _ => true, "anything");
        using (var firstDoc = PdfDocument.Open(firstPreview))
            AssertClearOfArtwork(firstDoc.GetPage(1));

        FillLetter(app, Body);

        // The preview pane catches up with the typing: the whole letter, inside the Wesmag margins.
        var preview = app.WaitForPreview(_work, path =>
        {
            using var doc = PdfDocument.Open(path);
            var previewPage = doc.GetPage(1);
            var previewText = string.Join(" ", previewPage.GetWords().Select(w => w.Text));
            return previewText.Contains("DELIVERY OF WORKSHOP MACHINERY") && previewText.Contains("Members")
                   && WordsInsideMargins(previewPage);
        }, "the finished letter inside the margins");
        using (var previewDoc = PdfDocument.Open(preview))
            AssertWordsInsideMargins(previewDoc.GetPage(1));
        Assert.Equal("Preview: 1 page.", app.Status);
        Thread.Sleep(1500); // let the viewer finish drawing before the screenshot
        app.Screenshot(Path.Combine(Path.GetTempPath(), "LetterheadStudioE2E-onepage.png"));

        var pdf = SavePdf(app, "one-page.pdf");

        using var document = PdfDocument.Open(pdf);
        Assert.Equal(1, document.NumberOfPages);
        var page = document.GetPage(1);
        Assert.Equal(A4Width, page.Width, 0);
        Assert.Equal(A4Height, page.Height, 0);

        var text = string.Join(" ", page.GetWords().Select(w => w.Text));
        foreach (var expected in new[] { "Ref: WM-2026-0042", "21 December 2026", "Eastcape Midlands TVET College",
                     "Dear Sir / Madam", "DELIVERY OF WORKSHOP MACHINERY", "phased deliveries", "Yours sincerely",
                     "M.V. SWAIN & C.D. SWAIN", "Members" })
            Assert.Contains(expected, text);
        Assert.DoesNotContain("Page 1 of", text);

        AssertWordsInsideMargins(page);

        var rendered = await RenderedPage.RenderAsync(pdf, 0);
        Assert.True(rendered.InkCoverage(0, 140) > 0.03, "The Wesmag logo and company details should be printed.");
        Assert.True(rendered.HasBlue(140, 152), "The blue header rule should be printed.");
        Assert.True(rendered.HasBlue(790, 802), "The blue footer rule should be printed.");
    }

    [Fact]
    public async Task Long_letter_continues_on_plain_pages_unless_the_letterhead_repeats()
    {
        using var app = new AppSession(_dataFolder);
        AddWesmagLetterhead(app);
        var longBody = string.Join("\r\n\r\n", Enumerable.Range(1, 14).Select(i =>
            $"Section {i}. " + string.Concat(Enumerable.Repeat(
                "Equipment will be delivered, installed, commissioned and handed over with training for the workshop staff. ", 4))));
        FillLetter(app, longBody);
        app.WaitForStatus(s => s.StartsWith("Preview: ") && s != "Preview: 1 page.", "multi-page preview");

        var firstOnly = SavePdf(app, "first-page-only.pdf");
        int pageCount;
        using (var document = PdfDocument.Open(firstOnly))
        {
            pageCount = document.NumberOfPages;
            Assert.True(pageCount >= 2);
            var allText = new List<string>();
            foreach (var page in document.GetPages())
            {
                var text = string.Join(" ", page.GetWords().Select(w => w.Text));
                Assert.Contains($"Page {page.Number} of {pageCount}", text);
                allText.Add(text);
                if (page.Number == 1)
                    AssertWordsInsideMargins(page);
            }

            var joined = string.Join(" ", allText);
            Assert.All(Enumerable.Range(1, 14), i => Assert.Contains($"Section {i}.", joined));
            Assert.Contains("M.V. SWAIN & C.D. SWAIN", joined);
        }

        var page1 = await RenderedPage.RenderAsync(firstOnly, 0);
        var page2 = await RenderedPage.RenderAsync(firstOnly, 1);
        Assert.True(page1.HasBlue(140, 152), "Page 1 should carry the letterhead.");
        Assert.False(page2.HasBlue(140, 152), "Page 2 should be plain by default.");
        Assert.False(page2.HasBlue(790, 802), "Page 2 should have no footer artwork by default.");

        app.Find("AllPages").AsCheckBox().IsChecked = true;
        var everyPage = SavePdf(app, "every-page.pdf");
        using (var document = PdfDocument.Open(everyPage))
        {
            foreach (var page in document.GetPages())
                AssertWordsInsideMargins(page);
        }
        for (var i = 0; i < pageCount; i++)
        {
            var rendered = await RenderedPage.RenderAsync(everyPage, i);
            Assert.True(rendered.HasBlue(140, 152), $"Page {i + 1} should carry the header.");
            Assert.True(rendered.HasBlue(790, 802), $"Page {i + 1} should carry the footer.");
        }
    }

    [Fact]
    public void Letterhead_and_its_margins_are_remembered_and_can_be_removed()
    {
        using (var app = new AppSession(_dataFolder))
        {
            AddWesmagLetterhead(app);
            app.Type("TemplateName", "Wesmag");
            Thread.Sleep(800);
        }

        using (var app = new AppSession(_dataFolder))
        {
            Assert.Equal(["Wesmag"], app.TemplateNames);
            Assert.Equal(_topMm.ToString(), app.TextBox("TopMargin").Text);
            Assert.Equal(_bottomMm.ToString(), app.TextBox("BottomMargin").Text);
            Assert.Equal("13", app.TextBox("LeftMargin").Text);
            Assert.Equal("13", app.TextBox("RightMargin").Text);
            app.WaitForStatus(s => s.StartsWith("Preview: "), "preview of the remembered letterhead");

            app.Click("RemoveTemplate");
            app.AnswerMessageBox("Remove letterhead", "Yes");

            Assert.Empty(app.TemplateNames);
            Assert.False(app.Button("SavePdf").IsEnabled);
            Assert.False(app.Find("PreviewPlaceholder").IsOffscreen, "The empty-preview hint should show again.");
        }

        using (var app = new AppSession(_dataFolder))
            Assert.Empty(app.TemplateNames);
    }

    [Fact]
    public void Draft_can_be_saved_cleared_and_opened_again()
    {
        using var app = new AppSession(_dataFolder);
        AddWesmagLetterhead(app);
        FillLetter(app, Body);
        var draft = Path.Combine(_work, "tender.letter.json");

        app.Click("SaveDraft");
        app.CompleteFileDialog("Save draft", draft);
        app.WaitForStatus(s => s == "Draft saved.", "draft saved");
        Assert.True(File.Exists(draft));

        app.Click("NewLetter");
        app.AnswerMessageBox("New letter", "Yes");
        Assert.Equal("", app.TextBox("Subject").Text);
        Assert.Equal("", app.TextBox("Body").Text);
        Assert.Equal("M.V. SWAIN & C.D. SWAIN", app.TextBox("SignatoryName").Text); // signer is kept

        app.Click("OpenDraft");
        app.CompleteFileDialog("Open draft", draft);
        app.WaitForStatus(s => s == "Draft opened.", "draft opened");
        Assert.Equal("DELIVERY OF WORKSHOP MACHINERY", app.TextBox("Subject").Text);
        Assert.StartsWith("Thank you for the opportunity", app.TextBox("Body").Text);
    }

    [Fact]
    public void A_file_that_is_not_a_letterhead_is_refused()
    {
        using var app = new AppSession(_dataFolder);
        var fake = Path.Combine(_work, "not-a-letterhead.pdf");
        File.WriteAllText(fake, "this is not a PDF");

        app.Click("AddTemplate");
        app.CompleteFileDialog("Choose a letterhead", fake);
        var message = app.AnswerMessageBox("Could not add letterhead", "OK");

        Assert.Contains("could not be read as a letterhead", message);
        Assert.Empty(app.TemplateNames);
    }

    [Fact]
    public void Margins_that_leave_no_room_are_reported_instead_of_producing_a_broken_pdf()
    {
        using var app = new AppSession(_dataFolder);
        AddWesmagLetterhead(app);
        app.Type("LeftMargin", "110");
        app.Type("RightMargin", "100");
        app.WaitForStatus(s => s.StartsWith("Preview failed:"), "preview error");

        var output = Path.Combine(_work, "broken.pdf");
        app.Click("SavePdf");
        app.CompleteFileDialog("Save letter as PDF", output);
        var message = app.AnswerMessageBox("Could not save PDF", "OK");

        Assert.Contains("margins", message);
        Assert.False(File.Exists(output));
    }

    private const string Body =
        "Thank you for the opportunity to tender for the supply of machinery for the Brickfield Campus workshop. " +
        "We propose phased deliveries according to the item-specific lead times in our pricing schedule.\r\n\r\n" +
        "Installation, commissioning and training will be scheduled with the College for each applicable item.";

    private void AddWesmagLetterhead(AppSession app)
    {
        app.Click("AddTemplate");
        app.CompleteFileDialog("Choose a letterhead", _letterhead);
        Assert.Contains(Path.GetFileNameWithoutExtension(_letterhead), app.TemplateNames);

        // The app fits the top and bottom margins to the artwork by itself.
        _topMm = double.Parse(app.TextBox("TopMargin").Text);
        _bottomMm = double.Parse(app.TextBox("BottomMargin").Text);
        Assert.InRange(_topMm, 60, 66);
        Assert.InRange(_bottomMm, 26, 34);
        Assert.StartsWith("Added \"Wesmag letterhead\". Margins fitted to the letterhead", app.Status);

        app.Type("LeftMargin", LeftMm.ToString());
        app.Type("RightMargin", RightMm.ToString());
        Thread.Sleep(800); // margin boxes apply after a short typing delay
    }

    private static void FillLetter(AppSession app, string body)
    {
        app.Type("Date", "21 December 2026");
        app.Type("Reference", "WM-2026-0042");
        app.Type("Recipient", "The Supply Chain Manager\r\nEastcape Midlands TVET College\r\nUitenhage");
        app.Type("Salutation", "Dear Sir / Madam");
        app.Type("Subject", "DELIVERY OF WORKSHOP MACHINERY");
        app.Type("Body", body);
        app.Type("Closing", "Yours sincerely");
        app.Type("SignatoryName", "M.V. SWAIN & C.D. SWAIN");
        app.Type("SignatoryTitle", "Members");
    }

    private string SavePdf(AppSession app, string fileName)
    {
        var path = Path.Combine(_work, fileName);
        app.Click("SavePdf");
        app.CompleteFileDialog("Save letter as PDF", path);
        app.WaitForStatus(s => s == "Saved " + path, "PDF saved");
        Assert.True(File.Exists(path));
        return path;
    }

    private bool WordsInsideMargins(Page page)
    {
        try
        {
            AssertWordsInsideMargins(page);
            return true;
        }
        catch (Xunit.Sdk.XunitException)
        {
            return false;
        }
    }

    /// <summary>No word touches the Wesmag header or footer artwork, whatever the margins are set to.</summary>
    private static void AssertClearOfArtwork(Page page)
    {
        var words = page.GetWords().ToList();
        Assert.NotEmpty(words);
        Assert.All(words, w =>
        {
            var topFromTop = page.Height - w.BoundingBox.Top;
            var bottomFromTop = page.Height - w.BoundingBox.Bottom;
            Assert.True(topFromTop >= HeaderArtworkEndPt, $"'{w.Text}' overlaps the header artwork (top {topFromTop:F0} pt).");
            Assert.True(bottomFromTop <= FooterArtworkStartPt, $"'{w.Text}' overlaps the footer artwork (bottom {bottomFromTop:F0} pt).");
        });
    }

    /// <summary>Every word of the letter lies inside the writable area and clear of the letterhead artwork.</summary>
    private void AssertWordsInsideMargins(Page page)
    {
        AssertClearOfArtwork(page);
        var top = page.Height - _topMm * PointsPerMm;
        var bottom = _bottomMm * PointsPerMm;
        var left = LeftMm * PointsPerMm;
        var right = page.Width - RightMm * PointsPerMm;
        var words = page.GetWords().ToList();
        Assert.NotEmpty(words);
        Assert.All(words, w =>
        {
            Assert.True(w.BoundingBox.Top <= top + 0.5, $"'{w.Text}' reaches into the header (top {page.Height - w.BoundingBox.Top:F0} pt).");
            Assert.True(w.BoundingBox.Bottom >= bottom - 0.5, $"'{w.Text}' reaches into the footer.");
            Assert.True(w.BoundingBox.Left >= left - 0.5, $"'{w.Text}' is outside the left margin.");
            Assert.True(w.BoundingBox.Right <= right + 0.5, $"'{w.Text}' is outside the right margin.");
        });
    }
}
