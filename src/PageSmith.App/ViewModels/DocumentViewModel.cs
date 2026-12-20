using System.Collections.ObjectModel;
using System.IO;
using PageSmith.Core.Models;

namespace PageSmith.App.ViewModels;

public sealed class DocumentViewModel : ObservableObject, IDisposable
{
    private PageStatus _status = PageStatus.Pending;
    private string? _engine;
    private long _elapsedMilliseconds;
    private bool _isDirty;
    private double _confidenceThreshold = 0.75;

    public DocumentViewModel(string filePath, string temporaryDirectory, InspectResult inspection)
    {
        FilePath = filePath;
        TemporaryDirectory = temporaryDirectory;
        Pages = new ObservableCollection<PageViewModel>(
            inspection.Pages.Select(page => new PageViewModel(this, page)));
    }

    public string FilePath { get; }

    public string FileName => Path.GetFileName(FilePath);

    public string TemporaryDirectory { get; }

    public ObservableCollection<PageViewModel> Pages { get; }

    public PageStatus Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public string? Engine
    {
        get => _engine;
        set => SetProperty(ref _engine, value);
    }

    public long ElapsedMilliseconds
    {
        get => _elapsedMilliseconds;
        set => SetProperty(ref _elapsedMilliseconds, value);
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set => SetProperty(ref _isDirty, value);
    }

    public double ConfidenceThreshold
    {
        get => _confidenceThreshold;
        set
        {
            if (SetProperty(ref _confidenceThreshold, value))
            {
                foreach (var page in Pages)
                {
                    page.NotifyConfidenceThresholdChanged();
                }
            }
        }
    }

    public string DisplayStatus =>
        $"{Status}{(IsDirty ? " • unsaved" : string.Empty)}";

    public void MarkDirty()
    {
        IsDirty = true;
        OnPropertyChanged(nameof(DisplayStatus));
    }

    public void MarkSaved()
    {
        IsDirty = false;
        OnPropertyChanged(nameof(DisplayStatus));
    }

    public void Apply(OcrResult result)
    {
        Engine = result.Engine;
        ElapsedMilliseconds = result.ElapsedMilliseconds;
        Status = PageStatus.Ready;
        foreach (var resultPage in result.Pages)
        {
            var page = Pages.FirstOrDefault(
                candidate => candidate.PageNumber == resultPage.PageNumber);
            page?.Apply(resultPage);
        }

        MarkDirty();
    }

    public void Dispose()
    {
        if (!Directory.Exists(TemporaryDirectory))
        {
            return;
        }

        try
        {
            Directory.Delete(TemporaryDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
