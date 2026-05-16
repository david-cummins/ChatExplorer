namespace ChatLogImporter.Services.FormatDiscovery;

public sealed class FormatDiscoveryRunRequest
{
    public bool Force { get; init; }

    public bool FailFast { get; init; }

    public IReadOnlyList<string>? FileSelectors { get; init; }
}
