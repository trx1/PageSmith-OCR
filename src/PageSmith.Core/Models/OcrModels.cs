using System.Text.Json.Serialization;

namespace PageSmith.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PageStatus
{
    Pending,
    Preparing,
    Processing,
    Ready,
    Warning,
    Failed,
    Cancelled
}

public sealed class OcrWord
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("confidence")]
    public double? Confidence { get; set; }

    [JsonPropertyName("suggested_text")]
    public string? SuggestedText { get; set; }

    [JsonPropertyName("box")]
    public double[]? Box { get; set; }
}

public sealed class OcrPage
{
    [JsonPropertyName("page_number")]
    public int PageNumber { get; set; }

    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("formatted_xaml")]
    public string? FormattedXaml { get; set; }

    [JsonPropertyName("preview_path")]
    public string? PreviewPath { get; set; }

    [JsonPropertyName("width")]
    public double Width { get; set; }

    [JsonPropertyName("height")]
    public double Height { get; set; }

    [JsonPropertyName("rotation")]
    public int Rotation { get; set; }

    [JsonPropertyName("crop")]
    public double[]? Crop { get; set; }

    [JsonPropertyName("status")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PageStatus Status { get; set; } = PageStatus.Pending;

    [JsonPropertyName("words")]
    public List<OcrWord> Words { get; set; } = [];
}

public sealed class EngineInfo
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("available")]
    public bool Available { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("requires_download")]
    public bool RequiresDownload { get; set; }
}

public sealed class WorkerHealth
{
    [JsonPropertyName("python_version")]
    public string PythonVersion { get; set; } = string.Empty;

    [JsonPropertyName("engines")]
    public List<EngineInfo> Engines { get; set; } = [];
}

public sealed class ModelPreparationResult
{
    [JsonPropertyName("engine")]
    public string Engine { get; set; } = string.Empty;

    [JsonPropertyName("model_path")]
    public string ModelPath { get; set; } = string.Empty;
}

public sealed class OcrOptions
{
    [JsonPropertyName("engine")]
    public string Engine { get; set; } = "auto";

    [JsonPropertyName("profile")]
    public string Profile { get; set; } = "automatic";

    [JsonPropertyName("language")]
    public string Language { get; set; } = "en";

    [JsonPropertyName("use_gpu")]
    public bool UseGpu { get; set; } = true;

    [JsonPropertyName("dpi")]
    public int Dpi { get; set; } = 200;

    [JsonPropertyName("reflow_line_wraps")]
    public bool ReflowLineWraps { get; set; } = true;
}

public sealed class InspectResult
{
    [JsonPropertyName("file_path")]
    public string FilePath { get; set; } = string.Empty;

    [JsonPropertyName("pages")]
    public List<OcrPage> Pages { get; set; } = [];
}

public sealed class OcrResult
{
    [JsonPropertyName("file_path")]
    public string FilePath { get; set; } = string.Empty;

    [JsonPropertyName("engine")]
    public string Engine { get; set; } = string.Empty;

    [JsonPropertyName("profile")]
    public string Profile { get; set; } = string.Empty;

    [JsonPropertyName("hardware")]
    public string Hardware { get; set; } = string.Empty;

    [JsonPropertyName("elapsed_ms")]
    public long ElapsedMilliseconds { get; set; }

    [JsonPropertyName("pages")]
    public List<OcrPage> Pages { get; set; } = [];
}

public sealed class ExportResult
{
    [JsonPropertyName("output_path")]
    public string OutputPath { get; set; } = string.Empty;
}

public sealed class WorkerProgress
{
    public WorkerProgress(string message, int current, int total)
    {
        Message = message;
        Current = current;
        Total = total;
    }

    public string Message { get; }

    public int Current { get; }

    public int Total { get; }

    public double Fraction => Total <= 0 ? 0 : (double)Current / Total;
}

public sealed class WorkerException : Exception
{
    public WorkerException(string message)
        : base(message)
    {
    }

    public WorkerException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
