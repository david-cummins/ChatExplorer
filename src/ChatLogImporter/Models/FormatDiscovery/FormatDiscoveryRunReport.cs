using System.Text.Json.Serialization;

namespace ChatLogImporter.Models.FormatDiscovery;

public sealed class FormatDiscoveryRunReport
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("stage")]
    public string Stage { get; set; } = "FormatDiscovery";

    [JsonPropertyName("startedAtUtc")]
    public DateTime StartedAtUtc { get; set; }

    [JsonPropertyName("completedAtUtc")]
    public DateTime CompletedAtUtc { get; set; }

    [JsonPropertyName("summary")]
    public FormatDiscoverySummary Summary { get; set; } = new();

    [JsonPropertyName("templateSummaries")]
    public List<TemplateSummary> TemplateSummaries { get; set; } = [];

    [JsonPropertyName("files")]
    public List<FormatDiscoveryFileDetail> Files { get; set; } = [];
}

public sealed class FormatDiscoverySummary
{
    [JsonPropertyName("inputFileCount")]
    public int InputFileCount { get; set; }

    [JsonPropertyName("processedCount")]
    public int ProcessedCount { get; set; }

    [JsonPropertyName("errorCount")]
    public int ErrorCount { get; set; }

    [JsonPropertyName("uniqueShortTemplateCount")]
    public int UniqueShortTemplateCount { get; set; }

    [JsonPropertyName("uniqueLongTemplateCount")]
    public int UniqueLongTemplateCount { get; set; }
}

public sealed class TemplateSummary
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "";

    [JsonPropertyName("contentHash")]
    public string ContentHash { get; set; } = "";

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = "";

    [JsonPropertyName("matchCount")]
    public int MatchCount { get; set; }
}

public sealed class FormatDiscoveryFileDetail
{
    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = "";

    [JsonPropertyName("shortTemplateHash")]
    public string? ShortTemplateHash { get; set; }

    [JsonPropertyName("longTemplateHash")]
    public string? LongTemplateHash { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}
