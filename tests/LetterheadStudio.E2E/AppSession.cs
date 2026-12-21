using System.Diagnostics;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace LetterheadStudio.E2E;

/// <summary>
/// One run of the real LetterheadStudio.exe with its own data folder, driven through UI Automation.
/// </summary>
public sealed class AppSession : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly Application _app;
    private readonly UIA3Automation _automation = new();

    public Window Window { get; }
    public string DataFolder { get; }

    public AppSession(string dataFolder)
    {
        DataFolder = dataFolder;
        var start = new ProcessStartInfo(FindAppExe()) { UseShellExecute = false };
        start.Environment["LETTERHEADSTUDIO_DATA"] = dataFolder;
        _app = Application.Launch(start);
        Window = _app.GetMainWindow(_automation, Timeout) ?? throw new InvalidOperationException("The app window did not open.");
    }

    /// <summary>The exe in LETTERHEADSTUDIO_EXE (e.g. the published single file), else the latest build of the app.</summary>
    public static string FindAppExe()
    {
        if (Environment.GetEnvironmentVariable("LETTERHEADSTUDIO_EXE") is { Length: > 0 } exe)
            return File.Exists(exe) ? exe : throw new FileNotFoundException("LETTERHEADSTUDIO_EXE does not exist.", exe);

        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "LetterheadStudio.slnx")))
            folder = folder.Parent;
        if (folder == null)
            throw new InvalidOperationException("Could not find the repository root.");

#if DEBUG
        const string configuration = "Debug";
#else
        const string configuration = "Release";
#endif
        var bin = Path.Combine(folder.FullName, "src", "LetterheadStudio", "bin", configuration);
        return Directory.GetFiles(bin, "LetterheadStudio.exe", SearchOption.AllDirectories)
                   .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
               ?? throw new InvalidOperationException($"LetterheadStudio.exe not found under {bin}. Build the app first.");
    }

    public AutomationElement Find(string automationId) =>
        Retry.WhileNull(() => Window.FindFirstDescendant(cf => cf.ByAutomationId(automationId)), Timeout).Result
        ?? throw new InvalidOperationException($"Control '{automationId}' not found.");

    public TextBox TextBox(string automationId) => Find(automationId).AsTextBox();

    public Button Button(string automationId) => Find(automationId).AsButton();

    public string Status => Find("Status").Name;

    public void Type(string automationId, string text) => TextBox(automationId).Text = text;

    public void Click(string automationId)
    {
        var button = Button(automationId);
        Assert.True(button.IsEnabled, $"Button '{automationId}' is disabled.");
        button.Invoke();
    }

    public string[] TemplateNames =>
        Find("Templates").AsListBox().Items
            .Select(item => item.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text))?.Name ?? item.Name)
            .ToArray();

    public void WaitForStatus(Func<string, bool> condition, string description)
    {
        var result = Retry.WhileFalse(() => condition(Status), Timeout);
        Assert.True(result.Result, $"Timed out waiting for status: {description}. Status is \"{Status}\".");
    }

    /// <summary>Waits for a dialog owned by the main window, such as a file dialog or a message box.</summary>
    public Window WaitForDialog(string title)
    {
        var dialog = Retry.WhileNull(
            () => Window.ModalWindows.FirstOrDefault(w => w.Title == title),
            Timeout).Result;
        return dialog ?? throw new InvalidOperationException($"Dialog \"{title}\" did not open.");
    }

    /// <summary>Fills in the file name of an Open or Save dialog and confirms it.</summary>
    public void CompleteFileDialog(string title, string path)
    {
        var dialog = WaitForDialog(title);
        var fileName = Retry.WhileNull(
            () => dialog.FindFirstDescendant(cf => cf.ByControlType(ControlType.Edit).And(cf.ByName("File name:"))),
            Timeout).Result ?? throw new InvalidOperationException("File name box not found.");
        fileName.AsTextBox().Text = path;
        fileName.Focus();
        Keyboard.Type(VirtualKeyShort.ENTER);
        Retry.WhileTrue(() => Window.ModalWindows.Any(w => w.Title == title), Timeout);
    }

    /// <summary>Answers a message box by clicking the named button, and returns its text.</summary>
    public string AnswerMessageBox(string title, string buttonName)
    {
        var box = WaitForDialog(title);
        var text = string.Join(" ", box.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(t => t.Name));
        var button = box.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button).And(cf.ByName(buttonName)))
                     ?? throw new InvalidOperationException($"No \"{buttonName}\" button in \"{title}\". It says: {text}");
        button.AsButton().Invoke();
        Retry.WhileTrue(() => Window.ModalWindows.Any(w => w.Title == title), Timeout);
        return text;
    }

    /// <summary>
    /// The newest preview PDF this app run has written (the file the preview pane shows), copied so the app
    /// can replace it while the test reads it.
    /// </summary>
    public string? LatestPreviewCopy(string copyFolder)
    {
        var folder = Path.Combine(Path.GetTempPath(), "LetterheadStudio");
        if (!Directory.Exists(folder))
            return null;
        var latest = Directory.GetFiles(folder, $"preview-{_app.ProcessId}-*.pdf")
            .OrderByDescending(f => int.Parse(Path.GetFileNameWithoutExtension(f).Split('-')[^1]))
            .FirstOrDefault();
        if (latest == null)
            return null;
        try
        {
            var copy = Path.Combine(copyFolder, $"preview-copy-{Guid.NewGuid():N}.pdf");
            File.Copy(latest, copy);
            return copy;
        }
        catch (IOException)
        {
            return null; // replaced or still being written; try again
        }
    }

    /// <summary>Waits until the preview pane's PDF satisfies the check (it updates shortly after typing stops).</summary>
    public string WaitForPreview(string copyFolder, Func<string, bool> check, string description)
    {
        string? matching = null;
        var result = Retry.WhileFalse(() =>
        {
            var copy = LatestPreviewCopy(copyFolder);
            if (copy == null)
                return false;
            try
            {
                if (check(copy))
                {
                    matching = copy;
                    return true;
                }
            }
            catch (Exception)
            {
                // A half-written file; try again.
            }
            return false;
        }, Timeout, TimeSpan.FromMilliseconds(250));
        Assert.True(result.Result && matching != null, $"The preview never showed {description}.");
        return matching!;
    }

    public void Screenshot(string path) => FlaUI.Core.Capturing.Capture.Element(Window).ToFile(path);

    public void Close()
    {
        if (_app.HasExited)
            return;
        _app.Close();
        Retry.WhileFalse(() => _app.HasExited, Timeout);
    }

    public void Dispose()
    {
        try
        {
            Close();
        }
        finally
        {
            if (!_app.HasExited)
                _app.Kill();
            _app.Dispose();
            _automation.Dispose();
        }
    }
}
