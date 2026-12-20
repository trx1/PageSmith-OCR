using PageSmith.Core.Models;

namespace PageSmith.App.ViewModels;

public sealed class PageViewModel : ObservableObject
{
    private readonly DocumentViewModel _document;
    private string _text;
    private PageStatus _status;
    private int _rotation;
    private double[]? _crop;
    private string? _formattedXaml;

    public PageViewModel(DocumentViewModel document, OcrPage page)
    {
        _document = document;
        PageNumber = page.PageNumber;
        PreviewPath = page.PreviewPath;
        Width = page.Width;
        Height = page.Height;
        _text = page.Text;
        _status = page.Status;
        _rotation = page.Rotation;
        _crop = page.Crop;
        _formattedXaml = page.FormattedXaml;
        Words = page.Words;
    }

    public int PageNumber { get; }

    public string? PreviewPath { get; }

    public double Width { get; }

    public double Height { get; }

    public IReadOnlyList<OcrWord> Words { get; private set; }

    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value))
            {
                _document.MarkDirty();
                OnPropertyChanged(nameof(ReviewWords));
            }
        }
    }

    public PageStatus Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public int Rotation
    {
        get => _rotation;
        set
        {
            if (SetProperty(ref _rotation, ((value % 360) + 360) % 360))
            {
                _document.MarkDirty();
            }
        }
    }

    public double[]? Crop
    {
        get => _crop;
        set
        {
            if (SetProperty(ref _crop, value))
            {
                _document.MarkDirty();
            }
        }
    }

    public string? FormattedXaml
    {
        get => _formattedXaml;
        set
        {
            if (SetProperty(ref _formattedXaml, value))
            {
                _document.MarkDirty();
            }
        }
    }

    public string CropDescription =>
        Crop is null
            ? "Full page"
            : $"{Crop[0]:0}, {Crop[1]:0}, {Crop[2]:0} × {Crop[3]:0}";

    public IReadOnlyList<OcrWord> ReviewWords =>
        Words.Where(word =>
                !word.Confidence.HasValue ||
                word.Confidence.Value < _document.ConfidenceThreshold ||
                !string.IsNullOrWhiteSpace(word.SuggestedText))
            .ToList();

    public void Apply(OcrPage page)
    {
        Text = page.Text;
        Words = page.Words;
        Status = page.Status;
        Rotation = page.Rotation;
        Crop = page.Crop;
        FormattedXaml = page.FormattedXaml;
        OnPropertyChanged(nameof(Words));
        OnPropertyChanged(nameof(ReviewWords));
    }

    public void NotifyConfidenceThresholdChanged() =>
        OnPropertyChanged(nameof(ReviewWords));

    public void ApplySuggestion(OcrWord word)
    {
        if (string.IsNullOrWhiteSpace(word.SuggestedText))
        {
            return;
        }

        var start = Text.IndexOf(word.Text, StringComparison.Ordinal);
        if (start < 0)
        {
            return;
        }

        Text = string.Concat(
            Text.AsSpan(0, start),
            word.SuggestedText,
            Text.AsSpan(start + word.Text.Length));
        word.Text = word.SuggestedText;
        word.Confidence = null;
        word.SuggestedText = null;
        OnPropertyChanged(nameof(Words));
        OnPropertyChanged(nameof(ReviewWords));
    }

    public OcrPage ToModel() =>
        new()
        {
            PageNumber = PageNumber,
            Text = Text,
            FormattedXaml = FormattedXaml,
            PreviewPath = PreviewPath,
            Width = Width,
            Height = Height,
            Rotation = Rotation,
            Crop = Crop,
            Status = Status,
            Words = Words.ToList()
        };
}
