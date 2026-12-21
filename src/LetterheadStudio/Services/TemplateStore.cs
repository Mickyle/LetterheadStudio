using System.IO;
using System.Text.Json;
using LetterheadStudio.Models;
using PdfSharp.Drawing;

namespace LetterheadStudio.Services;

/// <summary>
/// Keeps letterhead templates in %LocalAppData%\LetterheadStudio: the uploaded files are copied
/// into a "templates" folder and their settings are kept in templates.json.
/// </summary>
public sealed class TemplateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg"];

    /// <summary>
    /// %LocalAppData%\LetterheadStudio, or the folder in the LETTERHEADSTUDIO_DATA environment variable
    /// (used by the end-to-end tests so they never touch real data).
    /// </summary>
    public static string AppDataRoot { get; } =
        Environment.GetEnvironmentVariable("LETTERHEADSTUDIO_DATA") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LetterheadStudio");

    private readonly string _filesFolder = Path.Combine(AppDataRoot, "templates");
    private readonly string _indexPath = Path.Combine(AppDataRoot, "templates.json");

    public const string OpenFileFilter = "Letterheads (*.pdf;*.png;*.jpg;*.jpeg)|*.pdf;*.png;*.jpg;*.jpeg";

    public string GetFilePath(LetterheadTemplate template) => Path.Combine(_filesFolder, template.FileName);

    public List<LetterheadTemplate> Load()
    {
        if (!File.Exists(_indexPath))
            return [];

        var templates = JsonSerializer.Deserialize<List<LetterheadTemplate>>(File.ReadAllText(_indexPath), JsonOptions) ?? [];
        return templates.Where(t => File.Exists(GetFilePath(t))).ToList();
    }

    public void Save(IEnumerable<LetterheadTemplate> templates)
    {
        Directory.CreateDirectory(AppDataRoot);
        var temp = _indexPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(templates, JsonOptions));
        File.Move(temp, _indexPath, overwrite: true);
    }

    /// <summary>Copies the file into the store after checking that it can be read as a letterhead.</summary>
    public LetterheadTemplate Import(string sourcePath)
    {
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (extension != ".pdf" && !ImageExtensions.Contains(extension))
            throw new InvalidOperationException("Only PDF, PNG and JPG letterheads are supported.");

        EnsureReadable(sourcePath, extension);

        Directory.CreateDirectory(_filesFolder);
        var template = new LetterheadTemplate { Name = Path.GetFileNameWithoutExtension(sourcePath) };
        template.FileName = template.Id + extension;
        File.Copy(sourcePath, GetFilePath(template));
        return template;
    }

    public void DeleteFile(LetterheadTemplate template)
    {
        var path = GetFilePath(template);
        if (File.Exists(path))
            File.Delete(path);
    }

    private static void EnsureReadable(string path, string extension)
    {
        try
        {
            if (extension == ".pdf")
            {
                using var form = XPdfForm.FromFile(path);
                if (form.PageCount < 1)
                    throw new InvalidOperationException("The PDF has no pages.");
            }
            else
            {
                using var image = XImage.FromFile(path);
            }
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException(
                $"This file could not be read as a letterhead ({ex.Message}). Password-protected PDFs are not supported.", ex);
        }
    }
}
