namespace ChatLogImporter.Configuration;

/// <summary>
/// Logical path keys used by the splitter for data-root-relative resolution.
/// </summary>
public enum PathKey
{
    IncomingRaw,
    ProcessedRaw,
    SplitRaw,
    DiscoveredFormats,
    ManifestFile,
    ManifestDirectory
}

/// <summary>
/// Runtime options for folder layout and splitter behavior, with data-root-aware path resolution.
/// </summary>
public sealed class ImporterOptions
{
    public string DataRoot { get; set; } = ".";

    public string IncomingRawRelative { get; set; } = "IncomingRaw";

    public string ProcessedRawRelative { get; set; } = "ProcessedRaw";

    public string SplitRawRelative { get; set; } = "SplitRaw";

    public string DiscoveredFormatsRelative { get; set; } = "DiscoveredFormats";

    public string ManifestRelative { get; set; } = Path.Combine("Manifest", "splitter-manifest.json");

    public bool MoveExactDuplicateToProcessed { get; set; }

    public string ResolveIncomingRaw() => ResolvePath(PathKey.IncomingRaw);

    public string ResolveProcessedRaw() => ResolvePath(PathKey.ProcessedRaw);

    public string ResolveSplitRaw() => ResolvePath(PathKey.SplitRaw);

    public string ResolveDiscoveredFormats() => ResolvePath(PathKey.DiscoveredFormats);

    public string ResolveManifestPath() => ResolvePath(PathKey.ManifestFile);

    /// <summary>
    /// Resolves a configured logical path to an absolute path anchored at <see cref="DataRoot"/>.
    /// </summary>
    public string ResolvePath(PathKey key)
    {
        return key switch
        {
            PathKey.IncomingRaw => ResolveFromDataRoot(IncomingRawRelative),
            PathKey.ProcessedRaw => ResolveFromDataRoot(ProcessedRawRelative),
            PathKey.SplitRaw => ResolveFromDataRoot(SplitRawRelative),
            PathKey.DiscoveredFormats => ResolveFromDataRoot(DiscoveredFormatsRelative),
            PathKey.ManifestFile => ResolveFromDataRoot(ManifestRelative),
            PathKey.ManifestDirectory => Path.GetDirectoryName(ResolveFromDataRoot(ManifestRelative))
                                                 ?? ResolveDataRoot(),
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown path key.")
        };
    }

    public IReadOnlyList<string> ResolveRequiredDirectories() =>
    [
        ResolvePath(PathKey.IncomingRaw),
        ResolvePath(PathKey.ProcessedRaw),
        ResolvePath(PathKey.SplitRaw),
        ResolvePath(PathKey.ManifestDirectory)
    ];

    public IReadOnlyList<string> ResolveFormatDiscoveryDirectories() =>
    [
        ResolvePath(PathKey.SplitRaw),
        ResolvePath(PathKey.DiscoveredFormats),
        ResolvePath(PathKey.ManifestDirectory)
    ];

    public string ResolveDataRoot() => Path.GetFullPath(DataRoot);

    private string ResolveFromDataRoot(string relativeOrAbsolutePath) =>
        Path.GetFullPath(Path.Combine(DataRoot, relativeOrAbsolutePath));
}
