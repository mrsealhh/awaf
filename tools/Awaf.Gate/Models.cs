using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace Awaf.Gate;

public sealed record MeasuredMetric(string Name, double Value, string Unit, string Category, string Description);

public sealed class PreviewMetrics
{
    public string Scene { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public int LargeCount { get; set; }
    public string MeasurementScope { get; set; } = "";
    public double ElapsedMs { get; set; }
    public double FirstRenderMs { get; set; }
    public double AttachFrameMs { get; set; }
    public int AttachFrames { get; set; }
    public double FirstFrameMs { get; set; }
    public double NavigationMs { get; set; }
    public double NavigationFrameMs { get; set; }
    public double NavigationFirstFrameMs { get; set; }
    public int FrameCount { get; set; }
    public int MeasuredFrames { get; set; }
    public int NodeCount { get; set; }
    public int Warnings { get; set; }
    public int Errors { get; set; }
    public int TotalRows { get; set; }
    public int VisibleRows { get; set; }
    public int WindowStart { get; set; }
    public int WindowColumns { get; set; }
    public bool Virtualized { get; set; }
    public double RowStride { get; set; }
    public double ViewportHeight { get; set; }
    public int ScrollSteps { get; set; }
    public int ScrollWindowChanges { get; set; }
    public double ScrollP50Ms { get; set; }
    public double ScrollP95Ms { get; set; }
    public int ScrollMaxNodes { get; set; }
    public int ScrollMinWindowStart { get; set; }
    public int ScrollMaxWindowStart { get; set; }
}

public sealed class BaselineFile
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("profile")]
    public string Profile { get; set; } = "";

    [JsonPropertyName("measuredAtUtc")]
    public string MeasuredAtUtc { get; set; } = "";

    [JsonPropertyName("machine")]
    public Dictionary<string, object?> Machine { get; set; } = [];

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = "";

    [JsonPropertyName("metrics")]
    public Dictionary<string, BaselineMetric> Metrics { get; set; } = [];
}

public sealed class BaselineMetric
{
    [JsonPropertyName("value")]
    public double Value { get; set; }

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = "";

    [JsonPropertyName("category")]
    public string Category { get; set; } = "";

    [JsonPropertyName("maxRatio")]
    public double MaxRatio { get; set; } = 1.5;

    [JsonPropertyName("slack")]
    public double Slack { get; set; }

    [JsonPropertyName("max")]
    public double Max { get; set; }

    [JsonPropertyName("rationale")]
    public string Rationale { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonIgnore]
    public double Threshold => Math.Min(Max, Value * MaxRatio + Slack);
}

public sealed class GateReport
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("timestampUtc")]
    public string TimestampUtc { get; set; } = "";

    [JsonPropertyName("passed")]
    public bool Passed { get; set; }

    [JsonPropertyName("failures")]
    public List<string> Failures { get; set; } = [];

    [JsonPropertyName("skippedExe")]
    public bool SkippedExe { get; set; }

    [JsonPropertyName("exePath")]
    public string? ExePath { get; set; }

    [JsonPropertyName("exeExists")]
    public bool ExeExists { get; set; }

    [JsonPropertyName("skippedPreview")]
    public bool SkippedPreview { get; set; }

    [JsonPropertyName("previewPath")]
    public string? PreviewPath { get; set; }

    [JsonPropertyName("previewExists")]
    public bool PreviewExists { get; set; }

    [JsonPropertyName("rgPath")]
    public string? RgPath { get; set; }

    [JsonPropertyName("rgSource")]
    public string? RgSource { get; set; }

    [JsonPropertyName("baselinePath")]
    public string? BaselinePath { get; set; }

    [JsonPropertyName("reportPath")]
    public string? ReportPath { get; set; }

    [JsonPropertyName("updatedBaseline")]
    public bool UpdatedBaseline { get; set; }

    [JsonPropertyName("machine")]
    public MachineInfo Machine { get; set; } = new();

    [JsonPropertyName("info")]
    public Dictionary<string, object?> Info { get; set; } = [];

    [JsonPropertyName("metrics")]
    public List<MetricResult> Metrics { get; set; } = [];
}

public sealed class MetricResult
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("value")]
    public double? Value { get; set; }

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = "";

    [JsonPropertyName("category")]
    public string Category { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("baseline")]
    public double? Baseline { get; set; }

    [JsonPropertyName("threshold")]
    public double? Threshold { get; set; }

    [JsonPropertyName("ratio")]
    public double? Ratio { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    [JsonPropertyName("rationale")]
    public string? Rationale { get; set; }
}

public sealed class MachineInfo
{
    [JsonPropertyName("os")]
    public string Os { get; set; } = "";

    [JsonPropertyName("architecture")]
    public string Architecture { get; set; } = "";

    [JsonPropertyName("processorCount")]
    public int ProcessorCount { get; set; }

    [JsonPropertyName("runtime")]
    public string Runtime { get; set; } = "";

    public static MachineInfo Collect() => new()
    {
        Os = RuntimeInformation.OSDescription,
        Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
        ProcessorCount = Environment.ProcessorCount,
        Runtime = RuntimeInformation.FrameworkDescription,
    };

    public Dictionary<string, object?> ToDictionary() => new()
    {
        ["os"] = Os,
        ["architecture"] = Architecture,
        ["processorCount"] = ProcessorCount,
        ["runtime"] = Runtime,
    };
}
