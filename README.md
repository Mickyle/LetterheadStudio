# Letterhead Studio

A small Windows app for writing letters on your own letterheads and saving or printing them as PDFs.

## Using it

1. **Add…** a letterhead: a PDF (its first page is used, at its own page size) or a PNG/JPG (stretched over an A4 page).
2. The top and bottom **margins** are fitted to the letterhead automatically (6 mm clear of the header and footer artwork).
   Adjust them if needed, or click **Auto-detect** to fit them again. Choose the font and size.
3. Fill in the letter. The preview on the right updates as you type. Empty fields are left out.
4. **Save PDF…** or **Print…**.

Long letters flow onto more pages and get page numbers. By default the letterhead is printed on the first page only; tick
**Letterhead on every page** to repeat it. **Save draft… / Open draft…** keep a letter as a `.letter.json` file to finish later.

Letterheads and their settings are stored in `%LocalAppData%\LetterheadStudio`.

## Requirements

- Windows 10 or 11 (x64)
- Microsoft Edge WebView2 Runtime for the preview and printing. Windows 11 has it built in.

## Building

```powershell
dotnet test tests/LetterheadStudio.Tests      # renderer tests (also run in CI)
dotnet test tests/LetterheadStudio.E2E        # drives the real app; needs a desktop session
dotnet publish src/LetterheadStudio -c Release -o publish
```

`publish\LetterheadStudio.exe` is a single self-contained file. The PC it runs on does not need .NET installed.

The end-to-end tests use FlaUI (Windows UI Automation) to add a letterhead, fill in letters, save and open drafts,
and save PDFs, then check the PDFs and the live preview. They use `%LETTERHEAD_PDF%`, or `Wesmag letterhead.pdf` in your
Downloads folder. Set `LETTERHEADSTUDIO_EXE` to test a published exe instead of the latest build. They never touch your real letterheads: each run gets its own data folder through `LETTERHEADSTUDIO_DATA`.

## Licences

PDF generation uses [PDFsharp](https://www.pdfsharp.com) **6.2.4**, the last MIT-licensed version. Version 6.5 and later are
AGPL or commercial, so check the licence before upgrading.
