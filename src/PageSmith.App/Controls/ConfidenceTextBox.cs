using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Markup;
using System.IO;
using System.Windows.Input;
using PageSmith.Core.Models;

namespace PageSmith.App.Controls;

public sealed class ConfidenceTextBox : RichTextBox
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(
            nameof(Text),
            typeof(string),
            typeof(ConfidenceTextBox),
            new FrameworkPropertyMetadata(
                string.Empty,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnTextPropertyChanged));

    public static readonly DependencyProperty WordsProperty =
        DependencyProperty.Register(
            nameof(Words),
            typeof(IEnumerable),
            typeof(ConfidenceTextBox),
            new PropertyMetadata(null, OnHighlightPropertyChanged));

    public static readonly DependencyProperty ConfidenceThresholdProperty =
        DependencyProperty.Register(
            nameof(ConfidenceThreshold),
            typeof(double),
            typeof(ConfidenceTextBox),
            new PropertyMetadata(0.75, OnHighlightPropertyChanged));

    public static readonly DependencyProperty FormattedXamlProperty =
        DependencyProperty.Register(
            nameof(FormattedXaml),
            typeof(string),
            typeof(ConfidenceTextBox),
            new FrameworkPropertyMetadata(
                null,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnFormattedXamlPropertyChanged));

    private bool _updatingDocument;
    private bool _spellingReviewActive;
    private TextPointer? _nextSpellingSearchPosition;
    private TextPointer? _currentSpellingPosition;
    private SpellingWordHighlightAdorner? _spellingHighlightAdorner;

    public ConfidenceTextBox()
    {
        AcceptsReturn = true;
        AcceptsTab = true;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        IsUndoEnabled = true;
        SelectionBrush = new SolidColorBrush(Color.FromRgb(0x26, 0x7F, 0xCE));
        Resources[SystemColors.InactiveSelectionHighlightBrushKey] =
            new SolidColorBrush(Color.FromRgb(0x26, 0x7F, 0xCE));
        Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = Brushes.White;
        SelectionTextBrush = Brushes.White;
        SelectionOpacity = 1;
        ContextMenu = new ContextMenu();
        ContextMenu.SetResourceReference(Control.BackgroundProperty, "InputBackground");
        ContextMenu.SetResourceReference(Control.ForegroundProperty, "ControlForeground");
        ContextMenu.SetResourceReference(Control.BorderBrushProperty, "ControlBorder");
        TextChanged += HandleTextChanged;
        AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(
            (_, _) => _spellingHighlightAdorner?.InvalidateVisual()));
        PreviewMouseRightButtonDown += HandlePreviewMouseRightButtonDown;
        ContextMenuOpening += HandleContextMenuOpening;
        PreviewKeyDown += HandlePreviewKeyDown;
    }

    public event Action<string>? SpellingStatusChanged;

    public bool BeginOrAdvanceSpellingReview()
    {
        if (!SpellCheck.IsEnabled)
        {
            SpellingStatusChanged?.Invoke("Turn on Spell check before reviewing spelling.");
            return false;
        }

        _spellingReviewActive = true;
        var searchFrom = _nextSpellingSearchPosition ?? Document.ContentStart;
        return ReviewSpellingErrorAt(
            GetNextSpellingErrorPosition(searchFrom, LogicalDirection.Forward),
            LogicalDirection.Forward);
    }

    public bool GoToPreviousSpellingError()
    {
        if (!SpellCheck.IsEnabled)
        {
            SpellingStatusChanged?.Invoke("Turn on Spell check before reviewing spelling.");
            return false;
        }

        _spellingReviewActive = true;
        var searchFrom = _currentSpellingPosition?
            .GetNextInsertionPosition(LogicalDirection.Backward) ?? Document.ContentEnd;
        return ReviewSpellingErrorAt(
            GetNextSpellingErrorPosition(searchFrom, LogicalDirection.Backward),
            LogicalDirection.Backward);
    }

    private bool ReviewSpellingErrorAt(
        TextPointer? errorPosition,
        LogicalDirection direction)
    {
        ClearSpellingHighlight();
        if (errorPosition is null)
        {
            var wrapPosition = direction == LogicalDirection.Forward
                ? Document.ContentStart
                : Document.ContentEnd;
            errorPosition = GetNextSpellingErrorPosition(wrapPosition, direction);
        }

        if (errorPosition is null)
        {
            CancelSpellingReview(
                direction == LogicalDirection.Forward
                    ? "Spelling check complete. No more errors were found."
                    : "No previous spelling errors were found.");
            return false;
        }

        var spellingError = GetSpellingError(errorPosition);
        var spellingRange = GetSpellingErrorRange(errorPosition);
        if (spellingError is null || spellingRange is null)
        {
            var nextPosition = errorPosition.GetNextInsertionPosition(direction);
            return ReviewSpellingErrorAt(
                nextPosition is null
                    ? null
                    : GetNextSpellingErrorPosition(nextPosition, direction),
                direction);
        }

        var rangeStart = spellingRange.Start;
        var rangeEnd = spellingRange.End;
        Focus();
        CaretPosition = rangeEnd;
        Selection.Select(rangeStart, rangeEnd);
        _nextSpellingSearchPosition = rangeEnd;
        _currentSpellingPosition = rangeStart;
        rangeStart.Paragraph?.BringIntoView();
        UpdateLayout();
        ShowSpellingHighlight(rangeStart, rangeEnd);
        SpellingStatusChanged?.Invoke(
            $"Reviewing “{new TextRange(rangeStart, rangeEnd).Text.Trim()}”. Choose a suggestion, Skip, or Stop.");
        ShowSpellingContextMenu(spellingError, rangeStart);
        return true;
    }

    public void CancelSpellingReview(string? message = null)
    {
        _spellingReviewActive = false;
        _nextSpellingSearchPosition = null;
        _currentSpellingPosition = null;
        ClearSpellingHighlight();
        ContextMenu?.IsOpen = false;
        SpellingStatusChanged?.Invoke(
            message ?? "Spelling review stopped. Press Check spelling to start again.");
    }

    private void HandlePreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var position = GetPositionFromPoint(e.GetPosition(this), snapToText: true);
        if (position is not null)
        {
            CaretPosition = position;
        }
    }

    private void HandleContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var spellingError = SpellCheck.IsEnabled
            ? GetSpellingError(CaretPosition)
            : null;
        ContextMenu = BuildSpellingContextMenu(spellingError);
    }

    private ContextMenu BuildSpellingContextMenu(SpellingError? spellingError)
    {
        var menu = new ContextMenu();
        menu.SetResourceReference(Control.BackgroundProperty, "InputBackground");
        menu.SetResourceReference(Control.ForegroundProperty, "ControlForeground");
        menu.SetResourceReference(Control.BorderBrushProperty, "ControlBorder");

        var suggestions = spellingError?.Suggestions.Take(5).ToList() ?? [];
        if (suggestions.Count > 0)
        {
            foreach (var suggestion in suggestions)
            {
                var item = CreateMenuItem(suggestion);
                item.FontWeight = FontWeights.SemiBold;
                item.Click += (_, _) =>
                {
                    spellingError?.Correct(suggestion);
                    AdvanceAfterMenuChoice();
                };
                menu.Items.Add(item);
            }

            var ignore = CreateMenuItem("Ignore All");
            ignore.Click += (_, _) =>
            {
                spellingError?.IgnoreAll();
                AdvanceAfterMenuChoice();
            };
            menu.Items.Add(ignore);
            menu.Items.Add(new Separator());
        }

        if (_spellingReviewActive)
        {
            var previous = CreateMenuItem("Previous misspelled word");
            previous.Click += (_, _) => Dispatcher.BeginInvoke(GoToPreviousSpellingError);
            menu.Items.Add(previous);

            var skip = CreateMenuItem("Skip this error");
            skip.Click += (_, _) => AdvanceAfterMenuChoice();
            menu.Items.Add(skip);

            var stop = CreateMenuItem("Stop spelling check (Esc)");
            stop.Click += (_, _) => CancelSpellingReview();
            menu.Items.Add(stop);
            menu.Items.Add(new Separator());
        }

        menu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _spellingReviewActive)
            {
                CancelSpellingReview();
                e.Handled = true;
            }
        };

        menu.Items.Add(CreateCommandItem("Cut", ApplicationCommands.Cut));
        menu.Items.Add(CreateCommandItem("Copy", ApplicationCommands.Copy));
        menu.Items.Add(CreateCommandItem("Paste", ApplicationCommands.Paste));
        menu.Items.Add(new Separator());
        menu.Items.Add(CreateCommandItem("Select All", ApplicationCommands.SelectAll));
        return menu;
    }

    private void ShowSpellingContextMenu(
        SpellingError spellingError,
        TextPointer placementPosition)
    {
        var menu = BuildSpellingContextMenu(spellingError);
        var caret = placementPosition.GetCharacterRect(LogicalDirection.Forward);
        menu.PlacementTarget = this;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
        menu.HorizontalOffset = caret.Left;
        menu.VerticalOffset = caret.Bottom;
        ContextMenu = menu;
        Dispatcher.BeginInvoke(() => menu.IsOpen = true);
    }

    private void AdvanceAfterMenuChoice()
    {
        if (_spellingReviewActive)
        {
            Dispatcher.BeginInvoke(BeginOrAdvanceSpellingReview);
        }
    }

    private void HandlePreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _spellingReviewActive)
        {
            CancelSpellingReview();
            e.Handled = true;
        }
    }

    private MenuItem CreateCommandItem(string header, ICommand command)
    {
        var item = CreateMenuItem(header);
        item.Command = command;
        item.CommandTarget = this;
        return item;
    }

    private static MenuItem CreateMenuItem(string header)
    {
        var item = new MenuItem { Header = header};
        item.SetResourceReference(Control.BackgroundProperty, "InputBackground");
        item.SetResourceReference(Control.ForegroundProperty, "ControlForeground");
        item.SetResourceReference(Control.BorderBrushProperty, "ControlBorder");
        return item;
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public IEnumerable? Words
    {
        get => (IEnumerable?)GetValue(WordsProperty);
        set => SetValue(WordsProperty, value);
    }

    public double ConfidenceThreshold
    {
        get => (double)GetValue(ConfidenceThresholdProperty);
        set => SetValue(ConfidenceThresholdProperty, value);
    }

    public string? FormattedXaml
    {
        get => (string?)GetValue(FormattedXamlProperty);
        set => SetValue(FormattedXamlProperty, value);
    }

    private static void OnTextPropertyChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args)
    {
        var control = (ConfidenceTextBox)dependencyObject;
        if (control._updatingDocument)
        {
            return;
        }

        control.RebuildDocument();
    }

    private static void OnHighlightPropertyChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args)
    {
        var control = (ConfidenceTextBox)dependencyObject;
        control.RebuildDocument();
    }

    private static void OnFormattedXamlPropertyChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args)
    {
        var control = (ConfidenceTextBox)dependencyObject;
        if (control._updatingDocument || args.NewValue is not string xaml || string.IsNullOrWhiteSpace(xaml))
        {
            return;
        }

        try
        {
            if (XamlReader.Parse(xaml) is FlowDocument document)
            {
                control._updatingDocument = true;
                control.Document = document;
                control._updatingDocument = false;
            }
        }
        catch (XamlParseException)
        {
            control._updatingDocument = false;
        }
    }

    private void HandleTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingDocument)
        {
            return;
        }

        ClearSpellingHighlight();
        _updatingDocument = true;
        try
        {
            Text = new TextRange(Document.ContentStart, Document.ContentEnd)
                .Text
                .TrimEnd('\r', '\n');
            FormattedXaml = XamlWriter.Save(Document);
        }
        finally
        {
            _updatingDocument = false;
        }
    }

    private void RebuildDocument()
    {
        ClearSpellingHighlight();
        _updatingDocument = true;
        try
        {
            Document.Blocks.Clear();
            var paragraph = new Paragraph
            {
                Margin = new Thickness(0)
            };
            AppendTextWithHighlights(paragraph, Text ?? string.Empty);
            Document.Blocks.Add(paragraph);
            Document.PagePadding = new Thickness(0);
        }
        finally
        {
            _updatingDocument = false;
        }
    }

    private void AppendTextWithHighlights(Paragraph paragraph, string text)
    {
        var segments = (Words ?? Array.Empty<OcrWord>())
            .OfType<OcrWord>()
            .Where(word => !string.IsNullOrEmpty(word.Text))
            .OrderBy(word => text.IndexOf(word.Text, StringComparison.Ordinal))
            .Where(word => text.Contains(word.Text, StringComparison.Ordinal))
            .ToList();

        var position = 0;
        foreach (var word in segments)
        {
            var start = text.IndexOf(word.Text, position, StringComparison.Ordinal);
            if (start < position)
            {
                continue;
            }

            if (start > position)
            {
                paragraph.Inlines.Add(new Run(text[position..start]));
            }

            var run = new Run(text.Substring(start, word.Text.Length));
            var lowConfidence =
                !word.Confidence.HasValue || word.Confidence.Value < ConfidenceThreshold;
            if (lowConfidence || !string.IsNullOrWhiteSpace(word.SuggestedText))
            {
                run.Background = !string.IsNullOrWhiteSpace(word.SuggestedText)
                    ? Brushes.LightSkyBlue
                    : Brushes.LightGoldenrodYellow;
                var confidence = word.Confidence.HasValue
                    ? $"Confidence: {word.Confidence.Value:P0}"
                    : "Confidence unavailable";
                run.ToolTip = !string.IsNullOrWhiteSpace(word.SuggestedText)
                    ? $"{confidence}\nPossible joined words: {word.SuggestedText}"
                    : confidence;
                run.TextDecorations = TextDecorations.Underline;
            }

            paragraph.Inlines.Add(run);
            position = start + word.Text.Length;
        }

        if (position < text.Length)
        {
            paragraph.Inlines.Add(new Run(text[position..]));
        }
    }

    private void ShowSpellingHighlight(TextPointer start, TextPointer end)
    {
        var layer = AdornerLayer.GetAdornerLayer(this);
        if (layer is null)
        {
            return;
        }

        _spellingHighlightAdorner = new SpellingWordHighlightAdorner(this, start, end);
        layer.Add(_spellingHighlightAdorner);
    }

    private void ClearSpellingHighlight()
    {
        if (_spellingHighlightAdorner is null)
        {
            return;
        }

        AdornerLayer.GetAdornerLayer(this)?.Remove(_spellingHighlightAdorner);
        _spellingHighlightAdorner = null;
    }

    private sealed class SpellingWordHighlightAdorner : Adorner
    {
        private readonly TextPointer _end;
        private readonly TextPointer _start;
        private static readonly Brush Fill =
            new SolidColorBrush(Color.FromArgb(96, 0x26, 0x7F, 0xCE));
        private static readonly Pen Outline = new(
            new SolidColorBrush(Color.FromRgb(0x26, 0x7F, 0xCE)),
            2);

        static SpellingWordHighlightAdorner()
        {
            Fill.Freeze();
            Outline.Freeze();
        }

        public SpellingWordHighlightAdorner(
            UIElement adornedElement,
            TextPointer start,
            TextPointer end)
            : base(adornedElement)
        {
            _start = start;
            _end = end;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            var bounds = Rect.Empty;
            TextPointer? position = _start;
            while (position is not null && position.CompareTo(_end) < 0)
            {
                var characterBounds = position.GetCharacterRect(LogicalDirection.Forward);
                if (!characterBounds.IsEmpty)
                {
                    bounds = bounds.IsEmpty
                        ? characterBounds
                        : Rect.Union(bounds, characterBounds);
                }

                position = position.GetNextInsertionPosition(LogicalDirection.Forward);
            }

            if (bounds.IsEmpty)
            {
                return;
            }

            bounds.Inflate(2, 1);
            drawingContext.DrawRoundedRectangle(Fill, Outline, bounds, 2, 2);
        }
    }
}
