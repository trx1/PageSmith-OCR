namespace PageSmith.Core.Services;

public static class DocumentRules
{
    public static readonly HashSet<string> SupportedExtensions = new(
        [".pdf", ".jpg", ".jpeg", ".png", ".tiff", ".tif", ".bmp", ".webp"],
        StringComparer.OrdinalIgnoreCase);

    public static bool IsSupported(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return SupportedExtensions.Contains(Path.GetExtension(path));
    }

    public static string GetAdjacentOutputPath(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        var directory = Path.GetDirectoryName(sourcePath)
            ?? throw new InvalidOperationException("The source path does not have a directory.");
        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        var candidate = Path.Combine(directory, $"{baseName}.ocr.txt");
        for (var suffix = 2; File.Exists(candidate); suffix++)
        {
            candidate = Path.Combine(directory, $"{baseName}.ocr-{suffix}.txt");
        }

        return candidate;
    }

    public static string CombinePageText(IReadOnlyList<Models.OcrPage> pages, bool includeHeadings)
    {
        var sections = pages.OrderBy(page => page.PageNumber).Select(page =>
        {
            var text = NormalizeLineEndings(page.Text).TrimEnd();
            if (!includeHeadings)
            {
                return text;
            }

            return $"--- Page {page.PageNumber} ---{Environment.NewLine}{Environment.NewLine}{text}";
        });

        return string.Join(Environment.NewLine + Environment.NewLine, sections) + Environment.NewLine;
    }

    private static string NormalizeLineEndings(string text) =>
        string.Join(
            Environment.NewLine,
            text.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n'));
}
