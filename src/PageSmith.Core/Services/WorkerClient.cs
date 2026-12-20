using System.Diagnostics;
using System.Text;
using System.Text.Json;
using PageSmith.Core.Models;

namespace PageSmith.Core.Services;

public sealed class WorkerClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string _pythonPath;
    private readonly string _workerPath;

    public WorkerClient(string? pythonPath = null, string? workerPath = null)
    {
        _pythonPath = pythonPath ?? FindPython();
        _workerPath = workerPath ?? FindWorker();
    }

    public string PythonPath => _pythonPath;

    public string WorkerPath => _workerPath;

    public async Task<WorkerHealth> GetHealthAsync(
        IProgress<WorkerProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var health = await RunAsync<WorkerHealth>(
            new
            {
                action = "health"
            },
            progress,
            cancellationToken);
        var paddlePython = FindPaddlePython();
        if (paddlePython == _pythonPath || !File.Exists(paddlePython))
        {
            return health;
        }

        var paddleHealth = await RunAsync<WorkerHealth>(
            new { action = "health" },
            progress,
            cancellationToken,
            paddlePython);
        var paddle = paddleHealth.Engines.FirstOrDefault(
            engine => string.Equals(engine.Id, "paddle", StringComparison.Ordinal));
        if (paddle is not null)
        {
            health.Engines.RemoveAll(
                engine => string.Equals(engine.Id, "paddle", StringComparison.Ordinal));
            health.Engines.Add(paddle);
        }

        return health;
    }

    public Task<ModelPreparationResult> PrepareKrakenModelAsync(
        IProgress<WorkerProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        RunAsync<ModelPreparationResult>(
            new
            {
                action = "prepare-model",
                engine = "kraken"
            },
            progress,
            cancellationToken);

    public Task<InspectResult> InspectAsync(
        string filePath,
        string previewDirectory,
        int dpi = 200,
        CancellationToken cancellationToken = default,
        IProgress<WorkerProgress>? progress = null) =>
        RunAsync<InspectResult>(
            new
            {
                action = "inspect",
                file_path = Path.GetFullPath(filePath),
                preview_directory = Path.GetFullPath(previewDirectory),
                dpi
            },
            progress,
            cancellationToken);

    public Task<OcrResult> RecognizeAsync(
        string filePath,
        string previewDirectory,
        OcrOptions options,
        IReadOnlyList<OcrPage> pages,
        IProgress<WorkerProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        RunAsync<OcrResult>(
            new
            {
                action = "ocr",
                file_path = Path.GetFullPath(filePath),
                preview_directory = Path.GetFullPath(previewDirectory),
                options,
                pages
            },
            progress,
            cancellationToken,
            ShouldUsePaddleWorker(options)
                ? FindPaddlePython()
                : _pythonPath);

    public Task<ExportResult> ExportAsync(
        string format,
        string sourcePath,
        string outputPath,
        IReadOnlyList<OcrPage> pages,
        bool overwrite,
        IProgress<WorkerProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        RunAsync<ExportResult>(
            new
            {
                action = "export",
                format,
                source_path = Path.GetFullPath(sourcePath),
                output_path = Path.GetFullPath(outputPath),
                pages,
                overwrite
            },
            progress,
            cancellationToken);

    public async Task<T> RunAsync<T>(
        object request,
        IProgress<WorkerProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string? pythonPath = null)
    {
        pythonPath ??= _pythonPath;
        if (!File.Exists(pythonPath))
        {
            throw new WorkerException(
                $"Python was not found at '{pythonPath}'. Install Python 3.12 or set PAGESMITH_PYTHON.");
        }

        if (!File.Exists(_workerPath))
        {
            throw new WorkerException($"The OCR worker was not found at '{_workerPath}'.");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = pythonPath,
            Arguments = $"-u \"{_workerPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };
        startInfo.Environment["PYTHONUTF8"] = "1";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new WorkerException("The OCR worker process could not be started.");
        }

        using var cancellationRegistration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }
        });

        var requestJson = JsonSerializer.Serialize(request);
        await process.StandardInput.WriteLineAsync(requestJson.AsMemory(), cancellationToken);
        await process.StandardInput.FlushAsync(cancellationToken);
        process.StandardInput.Close();

        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        string? resultJson = null;
        while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
        {
            JsonDocument message;
            try
            {
                message = JsonDocument.Parse(line);
            }
            catch (JsonException)
            {
                continue;
            }

            using (message)
            {
                if (!message.RootElement.TryGetProperty("type", out var typeElement))
                {
                    continue;
                }

                var type = typeElement.GetString();
                if (string.Equals(type, "progress", StringComparison.Ordinal))
                {
                    progress?.Report(new WorkerProgress(
                        message.RootElement.GetProperty("message").GetString() ?? "Working...",
                        message.RootElement.TryGetProperty("current", out var current) ? current.GetInt32() : 0,
                        message.RootElement.TryGetProperty("total", out var total) ? total.GetInt32() : 0));
                }
                else if (string.Equals(type, "result", StringComparison.Ordinal)
                         && message.RootElement.TryGetProperty("data", out var dataElement))
                {
                    resultJson = dataElement.GetRawText();
                }
                else if (string.Equals(type, "error", StringComparison.Ordinal))
                {
                    throw new WorkerException(
                        message.RootElement.GetProperty("message").GetString() ?? "The OCR worker failed.");
                }
            }
        }

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            throw;
        }

        var stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new WorkerException(
                string.IsNullOrWhiteSpace(stderr)
                    ? $"The OCR worker exited with code {process.ExitCode}."
                    : $"The OCR worker failed: {stderr.Trim()}");
        }

        if (resultJson is null)
        {
            throw new WorkerException("The OCR worker exited without returning a result.");
        }

        return JsonSerializer.Deserialize<T>(resultJson, JsonOptions)
            ?? throw new WorkerException("The OCR worker returned an invalid result.");
    }

    public static string FindPython()
    {
        var configured = Environment.GetEnvironmentVariable("PAGESMITH_PYTHON");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var bundled = Path.Combine(AppContext.BaseDirectory, "python", "python.exe");
        if (File.Exists(bundled))
        {
            return bundled;
        }

        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var virtualEnvironment = Path.Combine(
                current.FullName,
                ".venv",
                "Scripts",
                "python.exe");
            if (File.Exists(virtualEnvironment))
            {
                return virtualEnvironment;
            }

            current = current.Parent;
        }

        var userLocal = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "Python",
            "Python312",
            "python.exe");
        return File.Exists(userLocal) ? userLocal : bundled;
    }

    public static string FindPaddlePython()
    {
        var configured = Environment.GetEnvironmentVariable("PAGESMITH_PADDLE_PYTHON");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var bundled = Path.Combine(AppContext.BaseDirectory, "python-paddle", "python.exe");
        if (File.Exists(bundled))
        {
            return bundled;
        }

        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var virtualEnvironment = Path.Combine(
                current.FullName,
                ".venv-paddle",
                "Scripts",
                "python.exe");
            if (File.Exists(virtualEnvironment))
            {
                return virtualEnvironment;
            }

            current = current.Parent;
        }

        return FindPython();
    }

    public static string FindWorker()
    {
        var configured = Environment.GetEnvironmentVariable("PAGESMITH_WORKER");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var deployed = Path.Combine(AppContext.BaseDirectory, "worker", "main.py");
        if (File.Exists(deployed))
        {
            return deployed;
        }

        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "worker", "main.py");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return deployed;
    }

    private static bool ShouldUsePaddleWorker(OcrOptions options)
    {
        if (string.Equals(options.Engine, "paddle", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.Equals(options.Engine, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return options.Profile is "newspaper" or "forms" or "book"
               && File.Exists(FindPaddlePython());
    }
}
