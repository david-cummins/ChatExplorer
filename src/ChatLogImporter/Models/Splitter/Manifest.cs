using System.Text.Json.Serialization;

namespace ChatLogImporter.Models.Splitter;

/// <summary>
/// Root manifest document tracking source files and their generated split outputs.
/// </summary>
public sealed class Manifest
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("files")]
    public List<ManifestSourceFileEntry> Files { get; set; } = [];
}

/// <summary>
/// Provenance record for one observed source file identity (name + content hash).
/// </summary>
public sealed class ManifestSourceFileEntry
{
    [JsonPropertyName("sourceFileName")]
    public string SourceFileName { get; set; } = "";

    [JsonPropertyName("sourceFileHash")]
    public string SourceFileHash { get; set; } = "";

    [JsonPropertyName("sourceFileSizeBytes")]
    public long SourceFileSizeBytes { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "Completed";

    [JsonPropertyName("processedAtUtc")]
    public DateTime ProcessedAtUtc { get; set; }

    [JsonPropertyName("recordCount")]
    public int RecordCount { get; set; }

    [JsonPropertyName("splitOutputs")]
    public List<ManifestOutputEntry> Outputs { get; set; } = [];
}

/// <summary>
/// Metadata for one split output file derived from a source array element.
/// </summary>
public sealed class ManifestOutputEntry
{
    [JsonPropertyName("recordIndex")]
    public int RecordIndex { get; set; }

    [JsonPropertyName("relativePath")]
    public string RelativePath { get; set; } = "";

    [JsonPropertyName("conversationId")]
    public string? ConversationId { get; set; }

    [JsonPropertyName("contentHash")]
    public string ContentHash { get; set; } = "";
}
