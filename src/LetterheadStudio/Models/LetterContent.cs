using CommunityToolkit.Mvvm.ComponentModel;

namespace LetterheadStudio.Models;

/// <summary>The information typed onto a letterhead. Empty fields are left out of the PDF.</summary>
public partial class LetterContent : ObservableObject
{
    [ObservableProperty] private string _date = DateTime.Today.ToString("d MMMM yyyy");
    [ObservableProperty] private string _reference = "";
    [ObservableProperty] private string _recipient = "";
    [ObservableProperty] private string _salutation = "Dear Sir / Madam";
    [ObservableProperty] private string _subject = "";
    [ObservableProperty] private string _body = "";
    [ObservableProperty] private string _closing = "Yours faithfully";
    [ObservableProperty] private string _signatoryName = "";
    [ObservableProperty] private string _signatoryTitle = "";
    [ObservableProperty] private bool _justifyBody = true;
}
