using System.Text;

namespace PageSmith.Core.Services;

public static class OutputFileService
{
    public static async Task<string> WriteUtf8Async(
        string sourcePath,
        string text,
        CancellationToken cancellationToken = default)
    {
        var outputPath = DocumentRules.GetAdjacentOutputPath(sourcePath);
        await using var stream = new FileStream(
            outputPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            4096,
            FileOptions.Asynchronous);
        await stream.WriteAsync(new UTF8Encoding(false).GetBytes(text), cancellationToken);
        return outputPath;
    }

    public static async Task WriteUtf8Async(
        string outputPath,
        string text,
        bool overwrite,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        if (!overwrite && File.Exists(outputPath))
        {
            throw new IOException("The output file already exists.");
        }

        await using var stream = new FileStream(
            outputPath,
            overwrite ? FileMode.Create : FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            4096,
            FileOptions.Asynchronous);
        await stream.WriteAsync(new UTF8Encoding(false).GetBytes(text), cancellationToken);
    }
}
