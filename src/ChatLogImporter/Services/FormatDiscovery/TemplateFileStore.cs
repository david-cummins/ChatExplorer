using System.Text;
using ChatLogImporter.Configuration;

namespace ChatLogImporter.Services.FormatDiscovery;

public enum TemplateKind
{
    Short,
    Long
}

public enum TemplateStoreOutcome
{
    Created,
    Reused,
    Conflict
}

public sealed class TemplateStoreResult
{
    public TemplateStoreOutcome Outcome { get; init; }

    public string FileName { get; init; } = "";

    public string? ConflictMessage { get; init; }
}

/// <summary>
/// Writes unique template files under DiscoveredFormats using content-hash filenames.
/// </summary>
public sealed class TemplateFileStore
{
    private readonly string _discoveredFormatsDir;

    public TemplateFileStore(ImporterOptions options)
    {
        _discoveredFormatsDir = options.ResolveDiscoveredFormats();
    }

    public string BuildFileName(TemplateKind kind, string contentHash) =>
        kind == TemplateKind.Short
            ? $"short_{contentHash}.json"
            : $"long_{contentHash}.json";

    public string BuildFullPath(TemplateKind kind, string contentHash) =>
        Path.Combine(_discoveredFormatsDir, BuildFileName(kind, contentHash));

    public async Task<TemplateStoreResult> EnsureAsync(
        TemplateKind kind,
        string contentHash,
        byte[] content,
        bool force,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_discoveredFormatsDir);
        var fileName = BuildFileName(kind, contentHash);
        var fullPath = Path.Combine(_discoveredFormatsDir, fileName);

        if (!File.Exists(fullPath))
        {
            await AtomicFileWriter.WriteAllBytesAtomicAsync(fullPath, content, cancellationToken);
            return new TemplateStoreResult
            {
                Outcome = TemplateStoreOutcome.Created,
                FileName = fileName
            };
        }

        var existingBytes = await File.ReadAllBytesAsync(fullPath, cancellationToken);
        var existingHash = ContentHash.HexSha256(existingBytes);
        if (string.Equals(existingHash, contentHash, StringComparison.OrdinalIgnoreCase))
        {
            return new TemplateStoreResult
            {
                Outcome = TemplateStoreOutcome.Reused,
                FileName = fileName
            };
        }

        if (force)
        {
            await AtomicFileWriter.WriteAllBytesAtomicAsync(
                fullPath,
                content,
                overwrite: true,
                cancellationToken);
            return new TemplateStoreResult
            {
                Outcome = TemplateStoreOutcome.Created,
                FileName = fileName
            };
        }

        var expectedPreview = contentHash.Length >= 8 ? contentHash[..8] : contentHash;
        var actualPreview = existingHash.Length >= 8 ? existingHash[..8] : existingHash;
        return new TemplateStoreResult
        {
            Outcome = TemplateStoreOutcome.Conflict,
            FileName = fileName,
            ConflictMessage =
                $"Template conflict for '{fileName}': existing content hash '{actualPreview}…' does not match expected '{expectedPreview}…'."
        };
    }
}
