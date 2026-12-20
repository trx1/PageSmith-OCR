using PageSmith.Core.Models;
using PageSmith.Core.Services;

namespace PageSmith.Tests;

public sealed class DocumentRulesTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "PageSmith.Tests",
        Guid.NewGuid().ToString("N"));

    public DocumentRulesTests() => Directory.CreateDirectory(_directory);

    [Theory]
    [InlineData("scan.pdf")]
    [InlineData("scan.JPG")]
    [InlineData("scan.WebP")]
    public void Supported_extensions_are_case_insensitive(string fileName) =>
        Assert.True(DocumentRules.IsSupported(fileName));

    [Theory]
    [InlineData("scan.docx")]
    [InlineData("scan")]
    public void Unsupported_extensions_are_rejected(string fileName) =>
        Assert.False(DocumentRules.IsSupported(fileName));

    [Fact]
    public void Output_name_uses_exclusive_numbering()
    {
        var source = Path.Combine(_directory, "example.pdf");
        File.WriteAllText(source, "source");
        var first = DocumentRules.GetAdjacentOutputPath(source);
        Assert.Equal(Path.Combine(_directory, "example.ocr.txt"), first);

        File.WriteAllText(first, "existing");
        File.WriteAllText(Path.Combine(_directory, "example.ocr-2.txt"), "existing");

        Assert.Equal(
            Path.Combine(_directory, "example.ocr-3.txt"),
            DocumentRules.GetAdjacentOutputPath(source));
    }

    [Fact]
    public async Task Exclusive_write_never_overwrites_existing_output()
    {
        var source = Path.Combine(_directory, "example.png");
        var existing = Path.Combine(_directory, "example.ocr.txt");
        File.WriteAllText(existing, "keep");

        var output = await OutputFileService.WriteUtf8Async(source, "new text\n");

        Assert.Equal("keep", await File.ReadAllTextAsync(existing));
        Assert.Equal("new text\n", await File.ReadAllTextAsync(output));
        Assert.Equal(Path.Combine(_directory, "example.ocr-2.txt"), output);
    }

    [Fact]
    public void Pdf_text_keeps_page_headings_and_order()
    {
        var pages = new[]
        {
            new OcrPage { PageNumber = 2, Text = "Second\r\nline" },
            new OcrPage { PageNumber = 1, Text = "First" }
        };

        var text = DocumentRules.CombinePageText(pages, includeHeadings: true);

        Assert.Equal(
            "--- Page 1 ---\n\nFirst\n\n--- Page 2 ---\n\nSecond\nline\n"
                .Replace("\n", Environment.NewLine, StringComparison.Ordinal),
            text);
    }

    [Fact]
    public async Task Worker_cancellation_terminates_the_python_process()
    {
        var python = WorkerClient.FindPython();
        if (!File.Exists(python))
        {
            return;
        }

        var worker = Path.Combine(_directory, "sleeping-worker.py");
        await File.WriteAllTextAsync(worker, "import time\ntime.sleep(60)\n");
        var client = new WorkerClient(python, worker);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        var started = DateTime.UtcNow;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.RunAsync<object>(
                new { action = "cancel-test" },
                cancellationToken: cancellation.Token));

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Worker_ignores_non_json_stdout_before_the_result()
    {
        var python = WorkerClient.FindPython();
        if (!File.Exists(python))
        {
            return;
        }

        var worker = Path.Combine(_directory, "noisy-worker.py");
        await File.WriteAllTextAsync(
            worker,
            "print('warning text')\n"
            + "print('{\\\"type\\\":\\\"result\\\",\\\"data\\\":{\\\"ok\\\":true}}')\n");
        var client = new WorkerClient(python, worker);

        var result = await client.RunAsync<Dictionary<string, bool>>(
            new { action = "test" });

        Assert.True(result["ok"]);
    }

    [Theory]
    [InlineData(1.0, 120, 1.1)]
    [InlineData(1.0, -120, 0.9)]
    [InlineData(0.25, -120, 0.25)]
    [InlineData(4.0, 120, 4.0)]
    [InlineData(1.0, 0, 1.0)]
    public void Wheel_zoom_changes_by_a_clamped_step(
        double current,
        int wheelDelta,
        double expected) =>
        Assert.Equal(expected, ZoomRules.Change(current, wheelDelta));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
