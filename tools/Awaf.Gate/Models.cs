using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace Awaf.Gate;

public sealed record MeasuredMetric(string Name, double Value, string Unit, string Category, string Description);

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
