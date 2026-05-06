using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChatLogImporter.Models.Splitter;

namespace ChatLogImporter.Services;

/// <summary>
/// Loads and persists splitter manifest state with durability and invariant checks.
/// </summary>
public sealed class ManifestStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>
    /// Loads an existing manifest or returns an initialized empty manifest when none exists.
    /// Always validates that split output paths are uniquely owned by one source entry.
    /// </summary>
    public Manifest LoadOrEmpty(string manifestPath)
    {
        if (!File.Exists(manifestPath))
            return new Manifest { Version = 1 };

        var json = File.ReadAllText(manifestPath);
        var manifest = JsonSerializer.Deserialize<Manifest>(json, SerializerOptions)
                       ?? new Manifest { Version = 1 };
        manifest.Version = manifest.Version == 0 ? 1 : manifest.Version;
        manifest.Files ??= [];
        ValidateUniqueRelativePaths(manifest);
        return manifest;
    }

    /// <summary>
    /// Enforces manifest invariant: each split output relative path may belong to at most one source entry.
    /// </summary>
    public static void ValidateUniqueRelativePaths(Manifest manifest)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            foreach (var o in file.Outputs)
            {
                var p = o.RelativePath;
                if (string.IsNullOrWhiteSpace(p))
                    continue;
                if (map.TryGetValue(p, out var other))
                {
                    throw new InvalidDataException(
                        $"Manifest invariant violated: split output '{p}' is referenced by both '{other}' and '{file.SourceFileName}'.");
                }

                map[p] = file.SourceFileName;
            }
        }
    }

    /// <summary>
    /// Atomically saves the manifest by writing and flushing a temp file, then replacing the live file.
    /// This avoids partially written manifests during crashes or interrupted writes.
    /// </summary>
    public void SaveAtomic(string manifestPath, Manifest manifest)
    {
        var dir = Path.GetDirectoryName(manifestPath)
                  ?? throw new InvalidOperationException("Invalid manifest path.");
        Directory.CreateDirectory(dir);
        ValidateUniqueRelativePaths(manifest);

        var json = JsonSerializer.Serialize(manifest, SerializerOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        AtomicFileWriter
            .WriteAllBytesAtomicAsync(manifestPath, bytes, overwrite: true, CancellationToken.None)
            .GetAwaiter()
            .GetResult();
    }
}
