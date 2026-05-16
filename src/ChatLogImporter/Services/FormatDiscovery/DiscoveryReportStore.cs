using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChatLogImporter.Configuration;
using ChatLogImporter.Models.FormatDiscovery;

namespace ChatLogImporter.Services.FormatDiscovery;

/// <summary>
/// Writes per-run format discovery reports into the manifest directory.
/// </summary>
public sealed class DiscoveryReportStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ImporterOptions _options;

    public DiscoveryReportStore(ImporterOptions options) => _options = options;

    public string BuildReportFileName(DateTime utcNow)
    {
        var stamp = utcNow.ToString("yyyy-MM-dd'T'HH-mm-ss'Z'");
        return $"format-discovery-run-{stamp}.json";
    }

    public async Task<string> SaveAsync(FormatDiscoveryRunReport report, CancellationToken cancellationToken)
    {
        var manifestDir = _options.ResolvePath(PathKey.ManifestDirectory);
        Directory.CreateDirectory(manifestDir);
        var fileName = BuildReportFileName(report.CompletedAtUtc);
        var fullPath = Path.Combine(manifestDir, fileName);
        var json = JsonSerializer.Serialize(report, SerializerOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        await AtomicFileWriter.WriteAllBytesAtomicAsync(fullPath, bytes, overwrite: true, cancellationToken);
        return fullPath;
    }
}
