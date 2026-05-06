namespace ChatLogImporter.Services.Splitter;

public sealed class SplitterRunRequest
{
    public bool Force { get; init; }

    /// <summary>
    /// Optional file selectors (literal names and/or glob patterns) for IncomingRaw files.
    /// If omitted in regular mode, all files are processed.
    /// If force mode is enabled, at least one selector is required.
    /// </summary>
    public List<string>? FileSelectors { get; init; }
}
