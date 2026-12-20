using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using PageSmith.App.Services;
using PageSmith.App.ViewModels;
using PageSmith.Core.Services;
using System.Windows.Controls;

namespace PageSmith.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    private const int DwmWindowAttributeUseImmersiveDarkMode = 20;
    private const int DwmWindowAttributeUseImmersiveDarkModeLegacy = 19;
// Add these fields to your MainWindow class
private const int MaxTableRows = 8;
private const int MaxTableCols = 10;
private Border[,] _gridCells = new Border[MaxTableRows, MaxTableCols];

    public MainWindow()
    {
        InitializeComponent();
        TranscriptionEditor.SpellingStatusChanged += HandleSpellingStatusChanged;
        InitializeTablePicker();
        _viewModel = new MainViewModel(new WorkerClient());
        _viewModel.IsDarkTheme = WindowsThemeService.IsDarkMode();
        _viewModel.OpenFilePicker = ChooseInputFiles;
        _viewModel.SaveFilePicker = ChooseOutputFile;
        _viewModel.ShowError = message =>
            MessageBox.Show(this, message, "PageSmith", MessageBoxButton.OK, MessageBoxImage.Error);
        _viewModel.ShowInfo = message =>
            MessageBox.Show(this, message, "PageSmith", MessageBoxButton.OK, MessageBoxImage.Information);
        _viewModel.ConfirmUnsaved = ConfirmUnsaved;
        _viewModel.ConfirmContinueBatch = ConfirmContinueBatch;
        _viewModel.ConfirmModelDownload = ConfirmModelDownload;
        _viewModel.PropertyChanged += ViewModel_PropertyChanged;
        DataContext = _viewModel;
        Loaded += MainWindow_Loaded;
        RegisterCommands();
        ApplyTheme();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await _viewModel.InitializeAsync();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyTitleBarTheme();
    }

    private void RegisterCommands()
    {
        InputBindings.Add(new KeyBinding(_viewModel.OpenCommand, Key.O, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(_viewModel.RecognizeCommand, Key.F5, ModifierKeys.None));
        InputBindings.Add(new KeyBinding(_viewModel.SaveCommand, Key.S, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(_viewModel.CopyCommand, Key.C, ModifierKeys.Control | ModifierKeys.Shift));
    }
    // Call InitializeTablePicker() inside your MainWindow() constructor after InitializeComponent()
private void InitializeTablePicker()
{
    _gridCells = new Border[MaxTableRows, MaxTableCols];

    for (int r = 0; r < MaxTableRows; r++)
    {
        for (int c = 0; c < MaxTableCols; c++)
        {
            var cell = new Border
            {
                Width = 16,
                Height = 16,
                Margin = new Thickness(1.5),
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1),
                Background = Brushes.Transparent,
                Tag = (Row: r + 1, Col: c + 1)
            };

            cell.MouseEnter += TableCell_MouseEnter;
            cell.MouseLeftButtonUp += TableCell_MouseLeftButtonUp;

            _gridCells[r, c] = cell;
            TablePickerGrid.Children.Add(cell);
        }
    }
}

private void TableCell_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
{
    if (sender is Border hovered && hovered.Tag is ValueTuple<int, int> pos)
    {
        TableDimensionLabel.Text = $"{pos.Item1} × {pos.Item2} Table";

        for (int r = 0; r < MaxTableRows; r++)
        {
            for (int c = 0; c < MaxTableCols; c++)
            {
                bool isHighlighted = (r < pos.Item1 && c < pos.Item2);
                _gridCells[r, c].Background = isHighlighted ? Brushes.LightSkyBlue : Brushes.Transparent;
                _gridCells[r, c].BorderBrush = isHighlighted ? Brushes.DodgerBlue : Brushes.Gray;
            }
        }
    }
}

private void TablePickerGrid_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
{
    TableDimensionLabel.Text = "Insert Table";
    for (int r = 0; r < MaxTableRows; r++)
    {
        for (int c = 0; c < MaxTableCols; c++)
        {
            _gridCells[r, c].Background = Brushes.Transparent;
            _gridCells[r, c].BorderBrush = Brushes.Gray;
        }
    }
}

private void TableCell_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
{
    if (sender is Border clicked && clicked.Tag is ValueTuple<int, int> pos)
    {
        TableDropdownButton.IsChecked = false;
        InsertTable(pos.Item1, pos.Item2);
    }
}

private void InsertTable(int rows, int cols)
{
    var table = new Table
    {
        CellSpacing = 0,
        BorderBrush = Brushes.Gray,
        BorderThickness = new Thickness(0.5)
    };

    for (int c = 0; c < cols; c++)
    {
        table.Columns.Add(new TableColumn());
    }

    var rowGroup = new TableRowGroup();
    for (int r = 0; r < rows; r++)
    {
        var row = new TableRow();
        for (int c = 0; c < cols; c++)
        {
            var cell = new TableCell(new Paragraph())
            {
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(0.5),
                Padding = new Thickness(4)
            };
            row.Cells.Add(cell);
        }
        rowGroup.Rows.Add(row);
    }
    table.RowGroups.Add(rowGroup);

    var currentBlock = TranscriptionEditor.CaretPosition.Paragraph;
    if (currentBlock != null)
    {
        TranscriptionEditor.Document.Blocks.InsertAfter(currentBlock, table);
    }
    else
    {
        TranscriptionEditor.Document.Blocks.Add(table);
    }

    TranscriptionEditor.Document.Blocks.InsertAfter(table, new Paragraph());
    TranscriptionEditor.Focus();
}

    private string[]? ChooseInputFiles()
    {
        var dialog = new OpenFileDialog
        {
            Filter =
                "Supported documents|*.pdf;*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.bmp;*.webp|All files|*.*",
            Multiselect = true,
            CheckFileExists = true
        };
        return dialog.ShowDialog(this) == true ? dialog.FileNames : null;
    }

    private string? ChooseOutputFile(string filter, string? suggestedPath)
    {
        var dialog = new SaveFileDialog
        {
            Filter = filter,
            FileName = string.IsNullOrWhiteSpace(suggestedPath)
                ? null
                : Path.GetFileName(suggestedPath),
            InitialDirectory = string.IsNullOrWhiteSpace(suggestedPath)
                ? null
                : Path.GetDirectoryName(suggestedPath),
            OverwritePrompt = true,
            AddExtension = true
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private UnsavedChoice ConfirmUnsaved()
    {
        var result = MessageBox.Show(
            this,
            "One or more documents have unsaved changes. Save them before continuing?",
            "PageSmith",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);
        return result switch
        {
            MessageBoxResult.Yes => UnsavedChoice.Save,
            MessageBoxResult.No => UnsavedChoice.Discard,
            _ => UnsavedChoice.Cancel
        };
    }

    private bool ConfirmContinueBatch(string failedFile)
    {
        return MessageBox.Show(
            this,
            $"OCR failed for {failedFile}. Continue with the remaining queued files?",
            "PageSmith",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    private bool ConfirmModelDownload()
    {
        return MessageBox.Show(
            this,
            "Download the Kraken PP-OCRv6 medium model?\n\n" +
            "Size: approximately 61 MB\n" +
            "License: Apache License 2.0\n" +
            "Source: https://zenodo.org/records/21788410\n\n" +
            "Only the model file is downloaded. Documents are never uploaded.",
            "PageSmith model download",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_viewModel.CanCloseAsync().GetAwaiter().GetResult())
        {
            e.Cancel = true;
            return;
        }

        _viewModel.Dispose();
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
        {
            return;
        }

        _ = _viewModel.OpenFiles(files);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Theme_Checked(object sender, RoutedEventArgs e) => ApplyTheme();

    private void Theme_Unchecked(object sender, RoutedEventArgs e) => ApplyTheme();

    private void InsertTable_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedPage is null)
        {
            return;
        }

        var table = new Table();
        table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        var group = new TableRowGroup();
        for (var rowIndex = 0; rowIndex < 2; rowIndex++)
        {
            var row = new TableRow();
            for (var columnIndex = 0; columnIndex < 2; columnIndex++)
            {
                row.Cells.Add(new TableCell(new Paragraph(
                    new Run(rowIndex == 0 ? $"Header {columnIndex + 1}" : "Cell"))));
            }

            group.Rows.Add(row);
        }

        table.RowGroups.Add(group);
        if (TranscriptionEditor.CaretPosition?.Paragraph is { } caretParagraph)
        {
            caretParagraph.SiblingBlocks.InsertAfter(caretParagraph, table);
        }
        else
        {
            TranscriptionEditor.Document.Blocks.Add(table);
        }
    }

    private void CheckSpelling_Click(object sender, RoutedEventArgs e) =>
        TranscriptionEditor.BeginOrAdvanceSpellingReview();

    private void PreviousSpellingError_Click(object sender, RoutedEventArgs e) =>
        TranscriptionEditor.GoToPreviousSpellingError();

    private void HandleSpellingStatusChanged(string message) =>
        _viewModel.ReportStatus(message);

    private void SourcePreviewScrollViewer_PreviewMouseWheel(
        object sender,
        MouseWheelEventArgs e)
    {
        if (_viewModel.SelectedDocument is null)
        {
            return;
        }

        _viewModel.ChangeZoom(e.Delta);
        e.Handled = true;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsDarkTheme))
        {
            ApplyTheme();
        }
    }

    private void ApplyTheme()
    {
        var isDark = _viewModel?.IsDarkTheme == true;
        Resources["PreviewBackground"] = Brush(isDark ? "#2D2D2D" : "#E8E8E8");
        Resources["RibbonBackground"] = Brush(isDark ? "#2B2B2B" : "#F7F7F7");
        Resources["RibbonBorder"] = Brush(isDark ? "#525252" : "#D0D0D0");
        Resources["ControlBackground"] = Brush(isDark ? "#333333" : "#F7F7F7");
        Resources["ControlHoverBackground"] = Brush(isDark ? "#464646" : "#E8E8E8");
        Resources["ControlPressedBackground"] = Brush(isDark ? "#555555" : "#DADADA");
        Resources["ControlBorder"] = Brush(isDark ? "#626262" : "#C8C8C8");
        Resources["ControlForeground"] = Brush(isDark ? "#F5F5F5" : "#1F1F1F");
        Resources["InputBackground"] = Brush(isDark ? "#262626" : "#FFFFFF");
        Resources["PaneBackground"] = Brush(isDark ? "#242424" : "#FFFFFF");
        Resources["PaneAlternateBackground"] = Brush(isDark ? "#1D1D1D" : "#F4F4F4");
        Resources[SystemColors.WindowBrushKey] = Brush(isDark ? "#262626" : "#FFFFFF");
        Resources[SystemColors.WindowTextBrushKey] = Brush(isDark ? "#F5F5F5" : "#1F1F1F");
        Resources[SystemColors.ControlBrushKey] = Brush(isDark ? "#333333" : "#F7F7F7");
        Resources[SystemColors.ControlTextBrushKey] = Brush(isDark ? "#F5F5F5" : "#1F1F1F");
        Resources[SystemColors.ActiveBorderBrushKey] = Brush(isDark ? "#626262" : "#C8C8C8");
        Resources[SystemColors.InactiveBorderBrushKey] = Brush(isDark ? "#4A4A4A" : "#D8D8D8");
        Background = Brush(isDark ? "#202020" : "#FFFFFF");
        Foreground = Brush(isDark ? "#F5F5F5" : "#1F1F1F");
        ApplyTitleBarTheme();
    }

    private void ApplyTitleBarTheme()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var useDarkMode = _viewModel?.IsDarkTheme == true ? 1 : 0;
        var result = DwmSetWindowAttribute(
            handle,
            DwmWindowAttributeUseImmersiveDarkMode,
            ref useDarkMode,
            sizeof(int));
        if (result != 0)
        {
            DwmSetWindowAttribute(
                handle,
                DwmWindowAttributeUseImmersiveDarkModeLegacy,
                ref useDarkMode,
                sizeof(int));
        }
    }

    private static SolidColorBrush Brush(string color) =>
        new((Color)ColorConverter.ConvertFromString(color));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr window,
        int attribute,
        ref int attributeValue,
        int attributeSize);
}
