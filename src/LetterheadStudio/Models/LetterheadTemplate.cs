using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace LetterheadStudio.Models;

/// <summary>
/// An uploaded letterhead (PDF page or image) plus the layout settings used to write on it.
/// Margins are in millimetres and mark the writable area that avoids the header and footer artwork.
/// </summary>
public partial class LetterheadTemplate : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>File name of the stored letterhead inside the app's template folder.</summary>
    public string FileName { get; set; } = "";

    [ObservableProperty] private string _name = "New letterhead";
    [ObservableProperty] private double _topMarginMm = 50;
    [ObservableProperty] private double _bottomMarginMm = 30;
    [ObservableProperty] private double _leftMarginMm = 25;
    [ObservableProperty] private double _rightMarginMm = 20;

    /// <summary>When false, pages after the first are blank and use <see cref="ContinuationTopMarginMm"/>.</summary>
    [ObservableProperty] private bool _letterheadOnAllPages;
    [ObservableProperty] private double _continuationTopMarginMm = 25;

    [ObservableProperty] private string _fontFamily = "Arial";
    [ObservableProperty] private double _fontSize = 11;

    [JsonIgnore]
    public bool IsPdf => FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
}
