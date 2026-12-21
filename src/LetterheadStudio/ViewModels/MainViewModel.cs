using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LetterheadStudio.Models;
using LetterheadStudio.Services;
using Microsoft.Win32;

namespace LetterheadStudio.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private const string DraftFilter = "Letter drafts (*.letter.json)|*.letter.json";

    private readonly TemplateStore _store = new();
    private readonly LetterPdfRenderer _renderer = new();
    private readonly DispatcherTimer _previewTimer;
    private readonly string _previewFolder = Path.Combine(Path.GetTempPath(), "LetterheadStudio");
    private int _previewCounter;

    public ObservableCollection<LetterheadTemplate> Templates { get; } = [];

    public IReadOnlyList<string> FontFamilies { get; } =
        System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).Order().ToList();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveTemplateCommand), nameof(SavePdfCommand), nameof(DetectMarginsCommand))]
    [NotifyPropertyChangedFor(nameof(HasTemplate))]
    private LetterheadTemplate? _selectedTemplate;

    [ObservableProperty] private LetterContent _letter = new();

    /// <summary>Path of the most recent preview PDF; the window shows it.</summary>
    [ObservableProperty] private string? _previewPath;

    [ObservableProperty] private string _status = "Add a letterhead to get started.";

    public bool HasTemplate => SelectedTemplate != null;

    public MainViewModel()
    {
        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            RefreshPreview();
        };

        try
        {
            foreach (var template in _store.Load())
            {
                template.PropertyChanged += OnTemplateChanged;
                Templates.Add(template);
            }
        }
        catch (Exception ex)
        {
            Status = "Could not load saved letterheads: " + ex.Message;
        }

        Letter.PropertyChanged += OnLetterChanged;
        SelectedTemplate = Templates.FirstOrDefault();
        if (SelectedTemplate != null)
            Status = "Ready.";
    }

    partial void OnSelectedTemplateChanged(LetterheadTemplate? value) => SchedulePreview();

    partial void OnLetterChanged(LetterContent? oldValue, LetterContent newValue)
    {
        if (oldValue != null)
            oldValue.PropertyChanged -= OnLetterChanged;
        newValue.PropertyChanged += OnLetterChanged;
        SchedulePreview();
    }

    private void OnLetterChanged(object? sender, PropertyChangedEventArgs e) => SchedulePreview();

    private void OnTemplateChanged(object? sender, PropertyChangedEventArgs e)
    {
        SaveTemplates();
        if (sender == SelectedTemplate)
            SchedulePreview();
    }

    private void SchedulePreview()
    {
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private void SaveTemplates()
    {
        try
        {
            _store.Save(Templates);
        }
        catch (Exception ex)
        {
            Status = "Could not save letterhead settings: " + ex.Message;
        }
    }

    [RelayCommand]
    private async Task AddTemplate()
    {
        var dialog = new OpenFileDialog { Title = "Choose a letterhead", Filter = TemplateStore.OpenFileFilter };
        if (dialog.ShowDialog() != true)
            return;

        LetterheadTemplate template;
        try
        {
            template = _store.Import(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Could not add letterhead", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Fit the margins to the artwork before the first preview, so text never starts on top of the header.
        var detected = await DetectMarginsAsync(template);

        template.PropertyChanged += OnTemplateChanged;
        Templates.Add(template);
        SaveTemplates();
        SelectedTemplate = template;
        Status = $"Added \"{template.Name}\". " + MarginMessage(detected);
    }

    [RelayCommand(CanExecute = nameof(HasTemplate))]
    private async Task DetectMargins()
    {
        var detected = await DetectMarginsAsync(SelectedTemplate!);
        Status = MarginMessage(detected);
    }

    private async Task<DetectedMargins?> DetectMarginsAsync(LetterheadTemplate template)
    {
        try
        {
            var detected = await LetterheadAnalyzer.DetectAsync(_store.GetFilePath(template));
            if (detected != null)
            {
                template.TopMarginMm = detected.TopMm;
                template.BottomMarginMm = detected.BottomMm;
            }
            return detected;
        }
        catch (Exception)
        {
            return null; // detection is a convenience; the user can still set margins by hand
        }
    }

    private static string MarginMessage(DetectedMargins? detected) => detected == null
        ? "Could not find the header and footer; set the margins so the text stays clear of them."
        : $"Margins fitted to the letterhead: top {detected.TopMm:0} mm, bottom {detected.BottomMm:0} mm. Adjust them if needed.";

    [RelayCommand(CanExecute = nameof(HasTemplate))]
    private void RemoveTemplate()
    {
        var template = SelectedTemplate!;
        var answer = MessageBox.Show($"Remove the letterhead \"{template.Name}\"?", "Remove letterhead",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;

        template.PropertyChanged -= OnTemplateChanged;
        Templates.Remove(template);
        SaveTemplates();
        try
        {
            _store.DeleteFile(template);
        }
        catch (IOException)
        {
            // The file may still be open in the preview; it is no longer listed, so leaving it is harmless.
        }

        SelectedTemplate = Templates.FirstOrDefault();
        if (SelectedTemplate == null)
            PreviewPath = null;
        Status = $"Removed \"{template.Name}\".";
    }

    [RelayCommand]
    private void RefreshPreview()
    {
        if (SelectedTemplate == null)
            return;

        try
        {
            Directory.CreateDirectory(_previewFolder);
            // A new file each time, so the viewer never shows a cached copy.
            var path = Path.Combine(_previewFolder, $"preview-{Environment.ProcessId}-{++_previewCounter}.pdf");
            var pages = _renderer.Render(SelectedTemplate, _store.GetFilePath(SelectedTemplate), Letter, path);
            var previous = PreviewPath;
            PreviewPath = path;
            Status = pages == 1 ? "Preview: 1 page." : $"Preview: {pages} pages.";
            TryDelete(previous);
        }
        catch (Exception ex)
        {
            Status = "Preview failed: " + ex.Message;
        }
    }

    [RelayCommand(CanExecute = nameof(HasTemplate))]
    private void SavePdf()
    {
        var suggested = string.IsNullOrWhiteSpace(Letter.Subject) ? "Letter" : Letter.Subject.Trim();
        foreach (var bad in Path.GetInvalidFileNameChars())
            suggested = suggested.Replace(bad, '_');

        var dialog = new SaveFileDialog
        {
            Title = "Save letter as PDF",
            Filter = "PDF document (*.pdf)|*.pdf",
            FileName = suggested + ".pdf",
        };
        if (dialog.ShowDialog() != true)
            return;

        try
        {
            _renderer.Render(SelectedTemplate!, _store.GetFilePath(SelectedTemplate!), Letter, dialog.FileName);
            Status = "Saved " + dialog.FileName;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Could not save PDF", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void NewLetter()
    {
        var answer = MessageBox.Show("Clear the letter and start a new one?", "New letter",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;

        // Keep who signs, since that rarely changes between letters.
        Letter = new LetterContent
        {
            Closing = Letter.Closing,
            SignatoryName = Letter.SignatoryName,
            SignatoryTitle = Letter.SignatoryTitle,
            JustifyBody = Letter.JustifyBody,
        };
        Status = "New letter.";
    }

    [RelayCommand]
    private void SaveDraft()
    {
        var dialog = new SaveFileDialog { Title = "Save draft", Filter = DraftFilter, FileName = "draft.letter.json" };
        if (dialog.ShowDialog() != true)
            return;

        try
        {
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(Letter, new JsonSerializerOptions { WriteIndented = true }));
            Status = "Draft saved.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Could not save draft", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void OpenDraft()
    {
        var dialog = new OpenFileDialog { Title = "Open draft", Filter = DraftFilter };
        if (dialog.ShowDialog() != true)
            return;

        try
        {
            Letter = JsonSerializer.Deserialize<LetterContent>(File.ReadAllText(dialog.FileName))
                     ?? throw new InvalidOperationException("The draft is empty.");
            Status = "Draft opened.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Could not open draft", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Removes preview files left behind by this run.</summary>
    public void CleanUpPreviews()
    {
        if (!Directory.Exists(_previewFolder))
            return;
        foreach (var file in Directory.GetFiles(_previewFolder, $"preview-{Environment.ProcessId}-*.pdf"))
            TryDelete(file);
    }

    private static void TryDelete(string? path)
    {
        if (path == null)
            return;
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Still open in the viewer; removed on exit instead.
        }
    }
}
