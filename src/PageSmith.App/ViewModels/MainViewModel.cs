using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using PageSmith.App.Services;
using PageSmith.Core.Models;
using PageSmith.Core.Services;

namespace PageSmith.App.ViewModels;

public enum UnsavedChoice
{
    Save,
    Discard,
    Cancel
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly WorkerClient _worker;
    private readonly Stopwatch _busyStopwatch = new();
    private readonly DispatcherTimer _busyTimer;
    private CancellationTokenSource? _runCancellation;
    private DocumentViewModel? _selectedDocument;
    private PageViewModel? _selectedPage;
    private OcrWord? _selectedReviewWord;
    private bool _isBusy;
    private string _statusMessage = "Open an image or PDF to begin.";
    private double _progress;
    private string _selectedProfile = "automatic";
    private string _selectedEngine = "auto";
    private bool _useGpu = true;
    private bool _reflowLineWraps = true;
    private bool _spellCheckEnabled = true;
    private bool _isDarkTheme = WindowsThemeService.IsDarkMode();
    private double _zoom = 1.0;
    private double _fontScale = 1.0;
    private double _cropLeft;
    private double _cropTop;
    private double _cropWidth = 200;
    private double _cropHeight = 200;
    private TimeSpan _busyElapsed;

    public MainViewModel(WorkerClient worker)
    {
        _worker = worker;
        _busyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _busyTimer.Tick += (_, _) =>
        {
            BusyElapsed = _busyStopwatch.Elapsed;
        };
        OpenCommand = new AsyncRelayCommand(OpenAsync, () => !IsBusy);
        RecognizeCommand = new AsyncRelayCommand(RecognizeSelectedAsync, () => CanRecognize);
        RecognizeAllCommand = new AsyncRelayCommand(RecognizeAllAsync, () => CanRecognizeQueue);
        CancelCommand = new RelayCommand(Cancel, () => IsBusy);
        SaveCommand = new AsyncRelayCommand(SaveAsAsync, () => SelectedDocument?.IsDirty == true && !IsBusy);
        CopyCommand = new RelayCommand(CopyText, () => SelectedDocument is not null);
        ApplyReviewSuggestionCommand = new RelayCommand(
            ApplyReviewSuggestion,
            () => SelectedPage is not null &&
                  !string.IsNullOrWhiteSpace(SelectedReviewWord?.SuggestedText));
        ExportDocxCommand = new AsyncRelayCommand(
            () => ExportAsync("docx"),
            () => SelectedDocument is not null && !IsBusy);
        ExportPdfCommand = new AsyncRelayCommand(
            () => ExportAsync("pdf"),
            () => SelectedDocument is not null && !IsBusy);
        ExportLayeredPdfCommand = new AsyncRelayCommand(
            () => ExportAsync("layered-pdf"),
            () => SelectedDocument is not null && !IsBusy);
        PreviousPageCommand = new RelayCommand(
            () => MovePage(-1),
            () => SelectedDocument is not null && SelectedPage?.PageNumber > 1);
        NextPageCommand = new RelayCommand(
            () => MovePage(1),
            () => SelectedDocument is not null &&
                  SelectedPage?.PageNumber < SelectedDocument.Pages.Count);
        RotateLeftCommand = new RelayCommand(() => Rotate(-90), () => SelectedPage is not null && !IsBusy);
        RotateRightCommand = new RelayCommand(() => Rotate(90), () => SelectedPage is not null && !IsBusy);
        ApplyCropCommand = new RelayCommand(ApplyCrop, () => SelectedPage is not null && !IsBusy);
        ClearCropCommand = new RelayCommand(ClearCrop, () => SelectedPage?.Crop is not null && !IsBusy);
        RefreshHealthCommand = new AsyncRelayCommand(RefreshHealthAsync, () => !IsBusy);
        PrepareModelCommand = new AsyncRelayCommand(PrepareKrakenModelAsync, () => !IsBusy);
    }

    public ObservableCollection<DocumentViewModel> Documents { get; } = [];

    public ObservableCollection<EngineInfo> Engines { get; } = [];

    public AsyncRelayCommand OpenCommand { get; }

    public AsyncRelayCommand RecognizeCommand { get; }

    public AsyncRelayCommand RecognizeAllCommand { get; }

    public RelayCommand CancelCommand { get; }

    public AsyncRelayCommand SaveCommand { get; }

    public RelayCommand CopyCommand { get; }

    public RelayCommand ApplyReviewSuggestionCommand { get; }

    public AsyncRelayCommand ExportDocxCommand { get; }

    public AsyncRelayCommand ExportPdfCommand { get; }

    public AsyncRelayCommand ExportLayeredPdfCommand { get; }

    public RelayCommand PreviousPageCommand { get; }

    public RelayCommand NextPageCommand { get; }

    public RelayCommand RotateLeftCommand { get; }

    public RelayCommand RotateRightCommand { get; }

    public RelayCommand ApplyCropCommand { get; }

    public RelayCommand ClearCropCommand { get; }

    public AsyncRelayCommand RefreshHealthCommand { get; }

    public AsyncRelayCommand PrepareModelCommand { get; }

    public DocumentViewModel? SelectedDocument
    {
        get => _selectedDocument;
        set
        {
            if (!SetProperty(ref _selectedDocument, value))
            {
                return;
            }

            SelectedPage = value?.Pages.FirstOrDefault();
            SelectedReviewWord = null;
            OnPropertyChanged(nameof(PageDisplay));
            RaiseCommandStates();
        }
    }

    public PageViewModel? SelectedPage
    {
        get => _selectedPage;
        set
        {
            if (SetProperty(ref _selectedPage, value))
            {
                SelectedReviewWord = null;
                OnPropertyChanged(nameof(PageDisplay));
                if (value is not null)
                {
                    CropWidth = Math.Min(value.Width, CropWidth);
                    CropHeight = Math.Min(value.Height, CropHeight);
                }

                RaiseCommandStates();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                if (value)
                {
                    _busyStopwatch.Restart();
                    BusyElapsed = TimeSpan.Zero;
                    _busyTimer.Start();
                }
                else
                {
                    _busyStopwatch.Stop();
                    _busyTimer.Stop();
                    BusyElapsed = TimeSpan.Zero;
                }

                RaiseCommandStates();
            }
        }
    }

    public OcrWord? SelectedReviewWord
    {
        get => _selectedReviewWord;
        set
        {
            if (SetProperty(ref _selectedReviewWord, value))
            {
                ApplyReviewSuggestionCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public TimeSpan BusyElapsed
    {
        get => _busyElapsed;
        private set => SetProperty(ref _busyElapsed, value);
    }

    public string PageDisplay =>
        SelectedDocument is null || SelectedPage is null
            ? "No page"
            : $"Page {SelectedPage.PageNumber} of {SelectedDocument.Pages.Count}";

    public string SelectedProfile
    {
        get => _selectedProfile;
        set => SetProperty(ref _selectedProfile, value);
    }

    public string SelectedEngine
    {
        get => _selectedEngine;
        set => SetProperty(ref _selectedEngine, value);
    }

    public bool UseGpu
    {
        get => _useGpu;
        set => SetProperty(ref _useGpu, value);
    }

    public bool ReflowLineWraps
    {
        get => _reflowLineWraps;
        set => SetProperty(ref _reflowLineWraps, value);
    }

    public bool SpellCheckEnabled
    {
        get => _spellCheckEnabled;
        set => SetProperty(ref _spellCheckEnabled, value);
    }

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set => SetProperty(ref _isDarkTheme, value);
    }

    public double Zoom
    {
        get => _zoom;
        set => SetProperty(ref _zoom, Math.Clamp(value, 0.25, 4.0));
    }

    public void ChangeZoom(int wheelDelta)
    {
        Zoom = ZoomRules.Change(Zoom, wheelDelta);
    }

    public double FontScale
    {
        get => _fontScale;
        set => SetProperty(ref _fontScale, Math.Clamp(value, 0.75, 2.5));
    }

    public double CropLeft
    {
        get => _cropLeft;
        set => SetProperty(ref _cropLeft, value);
    }

    public double CropTop
    {
        get => _cropTop;
        set => SetProperty(ref _cropTop, value);
    }

    public double CropWidth
    {
        get => _cropWidth;
        set => SetProperty(ref _cropWidth, value);
    }

    public double CropHeight
    {
        get => _cropHeight;
        set => SetProperty(ref _cropHeight, value);
    }

    public Func<string[]?>? OpenFilePicker { get; set; }

    public Func<string, string?, string?>? SaveFilePicker { get; set; }

    public Action<string>? ShowError { get; set; }

    public Action<string>? ShowInfo { get; set; }

    public Func<UnsavedChoice>? ConfirmUnsaved { get; set; }

    public Func<string, bool>? ConfirmContinueBatch { get; set; }

    public Func<bool>? ConfirmModelDownload { get; set; }

    public void ReportStatus(string message) => StatusMessage = message;

    public bool CanRecognize =>
        SelectedDocument is not null && !IsBusy;

    public bool CanRecognizeQueue =>
        Documents.Count > 0 && !IsBusy;

    public async Task InitializeAsync()
    {
        await RefreshHealthAsync();
    }

    public Task<bool> CanCloseAsync() => ResolveUnsavedChangesAsync();

    private async Task<bool> ResolveUnsavedChangesAsync()
    {
        if (!Documents.Any(document => document.IsDirty))
        {
            return true;
        }

        var choice = ConfirmUnsaved?.Invoke() ?? UnsavedChoice.Cancel;
        if (choice == UnsavedChoice.Cancel)
        {
            return false;
        }

        if (choice == UnsavedChoice.Discard)
        {
            return true;
        }

        foreach (var document in Documents.Where(document => document.IsDirty).ToList())
        {
            SelectedDocument = document;
            if (!await SaveDocumentAsync(document))
            {
                return false;
            }
        }

        return true;
    }

    private Task OpenAsync()
    {
        var files = OpenFilePicker?.Invoke();
        return OpenFilesAsync(files);
    }

    public Task OpenFiles(string[] files) => OpenFilesAsync(files);

    private async Task OpenFilesAsync(string[]? files)
    {
        if (!await ResolveUnsavedChangesAsync())
        {
            return;
        }

        if (files is null || files.Length == 0)
        {
            return;
        }

        DisposeDocuments();
        IsBusy = true;
        StatusMessage = "Opening documents...";
        Progress = 0;
        using var cancellation = new CancellationTokenSource();
        _runCancellation = cancellation;
        var failures = 0;
        try
        {
            for (var index = 0; index < files.Length; index++)
            {
                var file = files[index];
                var temporaryDirectory = Path.Combine(
                    Path.GetTempPath(),
                    "PageSmith",
                    Guid.NewGuid().ToString("N"));
                try
                {
                    if (!DocumentRules.IsSupported(file))
                    {
                        throw new InvalidOperationException(
                            $"Unsupported input format: {Path.GetExtension(file)}.");
                    }

                    Directory.CreateDirectory(temporaryDirectory);
                    StatusMessage = $"Opening {Path.GetFileName(file)}";
                    var inspection = await _worker.InspectAsync(
                        file,
                        temporaryDirectory,
                        progress: CreateProgress(index, files.Length),
                        cancellationToken: cancellation.Token);
                    Documents.Add(new DocumentViewModel(file, temporaryDirectory, inspection));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception) when (
                    exception is WorkerException
                        or IOException
                        or InvalidOperationException
                        or UnauthorizedAccessException)
                {
                    failures++;
                    if (Directory.Exists(temporaryDirectory))
                    {
                        Directory.Delete(temporaryDirectory, recursive: true);
                    }

                    ShowError?.Invoke($"{Path.GetFileName(file)}: {exception.Message}");
                }
            }

            SelectedDocument = Documents.FirstOrDefault();
            StatusMessage = failures == 0
                ? $"Opened {Documents.Count} document(s)."
                : $"Opened {Documents.Count} document(s); {failures} file(s) failed.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Opening cancelled.";
        }
        catch (Exception exception) when (
            exception is IOException or InvalidOperationException)
        {
            DisposeDocuments();
            ShowError?.Invoke(exception.Message);
            StatusMessage = "The document could not be opened.";
        }
        finally
        {
            _runCancellation = null;
            IsBusy = false;
            Progress = 0;
        }
    }

    private async Task RefreshHealthAsync()
    {
        IsBusy = true;
        StatusMessage = "Checking OCR engines...";
        try
        {
            var health = await _worker.GetHealthAsync();
            Engines.Clear();
            foreach (var engine in health.Engines)
            {
                Engines.Add(engine);
            }

            StatusMessage = $"{Engines.Count(engine => engine.Available)} OCR engine(s) available.";
        }
        catch (WorkerException exception)
        {
            ShowError?.Invoke(exception.Message);
            StatusMessage = "OCR engine health check failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task PrepareKrakenModelAsync()
    {
        if (ConfirmModelDownload?.Invoke() != true)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Downloading the Kraken recognition model...";
        using var cancellation = new CancellationTokenSource();
        _runCancellation = cancellation;
        try
        {
            var result = await _worker.PrepareKrakenModelAsync(
                CreateProgress(0, 1),
                cancellation.Token);
            ShowInfo?.Invoke(
                $"Downloaded {result.Engine} model to:\n{result.ModelPath}\n\n" +
                "Document contents were not uploaded.");
            await RefreshHealthAsync();
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Model download cancelled.";
        }
        catch (Exception exception) when (
            exception is WorkerException or IOException or InvalidOperationException)
        {
            ShowError?.Invoke($"The model could not be downloaded: {exception.Message}");
        }
        finally
        {
            _runCancellation = null;
            IsBusy = false;
            Progress = 0;
        }
    }

    private Task RecognizeSelectedAsync() =>
        SelectedDocument is null
            ? Task.CompletedTask
            : RecognizeDocumentsAsync([SelectedDocument], promptAfterFailure: false);

    private async Task RecognizeAllAsync()
    {
        await RecognizeDocumentsAsync(Documents.ToList(), promptAfterFailure: true);
    }

    private async Task RecognizeDocumentsAsync(
        IReadOnlyList<DocumentViewModel> documents,
        bool promptAfterFailure)
    {
        IsBusy = true;
        using var cancellation = new CancellationTokenSource();
        _runCancellation = cancellation;
        try
        {
            for (var index = 0; index < documents.Count; index++)
            {
                if (cancellation.IsCancellationRequested)
                {
                    break;
                }

                var document = documents[index];
                SelectedDocument = document;
                document.Status = PageStatus.Processing;
                foreach (var page in document.Pages)
                {
                    page.Status = PageStatus.Processing;
                }

                StatusMessage = $"Recognizing {document.FileName}";
                var options = new OcrOptions
                {
                    Engine = SelectedEngine,
                    Profile = SelectedProfile,
                    UseGpu = UseGpu,
                    ReflowLineWraps = ReflowLineWraps
                };
                try
                {
                    var result = await _worker.RecognizeAsync(
                        document.FilePath,
                        document.TemporaryDirectory,
                        options,
                        document.Pages.Select(page => page.ToModel()).ToList(),
                        CreateProgress(index, documents.Count),
                        cancellation.Token);
                    document.Apply(result);
                    StatusMessage = $"{document.FileName} is ready ({result.Engine}).";
                }
                catch (OperationCanceledException)
                {
                    document.Status = PageStatus.Cancelled;
                    foreach (var page in document.Pages)
                    {
                        page.Status = PageStatus.Cancelled;
                    }

                    throw;
                }
                catch (Exception exception) when (
                    exception is WorkerException or InvalidOperationException or IOException)
                {
                    document.Status = PageStatus.Failed;
                    foreach (var page in document.Pages)
                    {
                        page.Status = PageStatus.Failed;
                    }

                    ShowError?.Invoke($"{document.FileName}: {exception.Message}");
                    if (promptAfterFailure &&
                        index + 1 < documents.Count &&
                        ConfirmContinueBatch?.Invoke(document.FileName) != true)
                    {
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "OCR cancelled.";
        }
        finally
        {
            _runCancellation = null;
            IsBusy = false;
            Progress = 0;
            RaiseCommandStates();
        }
    }

    private async Task SaveAsAsync()
    {
        var document = SelectedDocument;
        if (document is null)
        {
            return;
        }

        await SaveDocumentAsync(document);
    }

    private async Task<bool> SaveDocumentAsync(DocumentViewModel document)
    {
        var suggested = DocumentRules.GetAdjacentOutputPath(document.FilePath);
        var output = SaveFilePicker?.Invoke("PageSmith text|*.txt", suggested);
        if (string.IsNullOrWhiteSpace(output))
        {
            return false;
        }

        try
        {
            var overwrite = File.Exists(output);
            var text = DocumentRules.CombinePageText(
                document.Pages.Select(page => page.ToModel()).ToList(),
                document.Pages.Count > 1);
            await OutputFileService.WriteUtf8Async(output, text, overwrite);
            document.MarkSaved();
            StatusMessage = $"Saved {output}.";
            ShowInfo?.Invoke($"Saved text to {output}.");
            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowError?.Invoke($"The text file could not be saved: {exception.Message}");
            return false;
        }
    }

    private async Task ExportAsync(string format)
    {
        var document = SelectedDocument;
        if (document is null)
        {
            return;
        }

        var extension = format == "docx" ? "docx" : "pdf";
        var suggested = Path.Combine(
            Path.GetDirectoryName(document.FilePath) ?? Environment.CurrentDirectory,
            $"{Path.GetFileNameWithoutExtension(document.FilePath)}.ocr.{extension}");
        var output = SaveFilePicker?.Invoke(
            $"{extension.ToUpperInvariant()} files|*.{extension}",
            suggested);
        if (string.IsNullOrWhiteSpace(output))
        {
            return;
        }

        IsBusy = true;
        using var cancellation = new CancellationTokenSource();
        _runCancellation = cancellation;
        try
        {
            var result = await _worker.ExportAsync(
                format,
                document.FilePath,
                output,
                document.Pages.Select(page => page.ToModel()).ToList(),
                File.Exists(output),
                CreateProgress(0, 1),
                cancellation.Token);
            document.MarkSaved();
            StatusMessage = $"Exported {result.OutputPath}.";
            ShowInfo?.Invoke($"Exported to {result.OutputPath}.");
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Export cancelled.";
        }
        catch (Exception exception) when (
            exception is WorkerException or IOException or UnauthorizedAccessException)
        {
            ShowError?.Invoke($"The export failed: {exception.Message}");
        }
        finally
        {
            IsBusy = false;
            _runCancellation = null;
            Progress = 0;
        }
    }

    private void CopyText()
    {
        var document = SelectedDocument;
        if (document is null)
        {
            return;
        }

        Clipboard.SetText(DocumentRules.CombinePageText(
            document.Pages.Select(page => page.ToModel()).ToList(),
            document.Pages.Count > 1));
        StatusMessage = "OCR text copied to the clipboard.";
    }

    private void ApplyCrop()
    {
        var page = SelectedPage;
        if (page is null)
        {
            return;
        }

        if (
            CropLeft < 0 ||
            CropTop < 0 ||
            CropWidth <= 0 ||
            CropHeight <= 0 ||
            CropLeft + CropWidth > page.Width ||
            CropTop + CropHeight > page.Height)
        {
            ShowError?.Invoke("The crop rectangle is outside the page bounds.");
            return;
        }

        page.Crop = [CropLeft, CropTop, CropWidth, CropHeight];
        StatusMessage = "Crop applied to OCR processing and will not modify the source.";
    }

    private void ApplyReviewSuggestion()
    {
        if (SelectedPage is null || SelectedReviewWord is null)
        {
            return;
        }

        SelectedPage.ApplySuggestion(SelectedReviewWord);
        SelectedReviewWord = null;
        StatusMessage = "Joined-word suggestion applied.";
    }

    private void ClearCrop()
    {
        if (SelectedPage is not null)
        {
            SelectedPage.Crop = null;
        }
    }

    private void Rotate(int degrees)
    {
        if (SelectedPage is not null)
        {
            SelectedPage.Rotation += degrees;
        }
    }

    private void MovePage(int delta)
    {
        var document = SelectedDocument;
        if (document is null || SelectedPage is null)
        {
            return;
        }

        var index = document.Pages.IndexOf(SelectedPage) + delta;
        if (index >= 0 && index < document.Pages.Count)
        {
            SelectedPage = document.Pages[index];
        }
    }

    private void Cancel() => _runCancellation?.Cancel();

    private IProgress<WorkerProgress> CreateProgress(int itemIndex, int itemCount) =>
        new Progress<WorkerProgress>(progress =>
        {
            var itemFraction = progress.Fraction;
            Progress = itemCount <= 0
                ? itemFraction
                : (itemIndex + itemFraction) / itemCount;
            StatusMessage = progress.Message;
        });

    private void RaiseCommandStates()
    {
        OpenCommand?.RaiseCanExecuteChanged();
        RecognizeCommand?.RaiseCanExecuteChanged();
        RecognizeAllCommand?.RaiseCanExecuteChanged();
        PrepareModelCommand?.RaiseCanExecuteChanged();
        CancelCommand?.RaiseCanExecuteChanged();
        SaveCommand?.RaiseCanExecuteChanged();
        CopyCommand?.RaiseCanExecuteChanged();
        ApplyReviewSuggestionCommand?.RaiseCanExecuteChanged();
        ExportDocxCommand?.RaiseCanExecuteChanged();
        ExportPdfCommand?.RaiseCanExecuteChanged();
        ExportLayeredPdfCommand?.RaiseCanExecuteChanged();
        PreviousPageCommand?.RaiseCanExecuteChanged();
        NextPageCommand?.RaiseCanExecuteChanged();
        RotateLeftCommand?.RaiseCanExecuteChanged();
        RotateRightCommand?.RaiseCanExecuteChanged();
        ApplyCropCommand?.RaiseCanExecuteChanged();
        ClearCropCommand?.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanRecognize));
        OnPropertyChanged(nameof(CanRecognizeQueue));
    }

    private void DisposeDocuments()
    {
        foreach (var document in Documents)
        {
            document.Dispose();
        }

        Documents.Clear();
        SelectedDocument = null;
    }

    public void Dispose()
    {
        _runCancellation?.Cancel();
        _busyTimer.Stop();
        DisposeDocuments();
    }
}
