using System.Text.Json;
using ChatLogImporter.Configuration;
using ChatLogImporter.Models.FormatDiscovery;
using Microsoft.Extensions.Logging;

namespace ChatLogImporter.Services.FormatDiscovery;

/// <summary>
/// Stage 2 format discovery: derives short/long templates from SplitRaw records.
/// </summary>
public sealed class FormatDiscoveryRunner
{
    private readonly ImporterOptions _options;
    private readonly TemplateFileStore _templateStore;
    private readonly DiscoveryReportStore _reportStore;
    private readonly FormatTemplateBuilder _templateBuilder;
    private readonly ILogger<FormatDiscoveryRunner> _logger;

    public FormatDiscoveryRunner(
        ImporterOptions options,
        ILogger<FormatDiscoveryRunner> logger)
        : this(options, new TemplateFileStore(options), new DiscoveryReportStore(options), new FormatTemplateBuilder(), logger)
    {
    }

    internal FormatDiscoveryRunner(
        ImporterOptions options,
        TemplateFileStore templateStore,
        DiscoveryReportStore reportStore,
        FormatTemplateBuilder templateBuilder,
        ILogger<FormatDiscoveryRunner> logger)
    {
        _options = options;
        _templateStore = templateStore;
        _reportStore = reportStore;
        _templateBuilder = templateBuilder;
        _logger = logger;
    }

    public async Task<RunResult> RunAsync(FormatDiscoveryRunRequest request, CancellationToken cancellationToken)
    {
        var result = new RunResult();
        var splitDir = _options.ResolvePath(PathKey.SplitRaw);
        Directory.CreateDirectory(_options.ResolveDiscoveredFormats());

        var hasSelectors = request.FileSelectors is { Count: > 0 };
        if (request.Force && !hasSelectors)
        {
            result.HadErrors = true;
            result.Messages.Add(new RunMessage(RunMessageLevel.Error,
                "Force mode requires at least one --file selector."));
            return result;
        }

        var nameComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var inputFiles = Directory.Exists(splitDir)
            ? Directory.EnumerateFiles(splitDir)
                .Select(Path.GetFileName)
                .Where(n => n is not null)
                .Cast<string>()
                .OrderBy(n => n, nameComparer)
                .ToList()
            : [];

        HashSet<string>? selectedFiles = null;
        if (hasSelectors)
        {
            var selection = FileSelection.Resolve(inputFiles, request.FileSelectors!, nameComparer);
            foreach (var err in selection.Errors)
            {
                result.HadErrors = true;
                result.Messages.Add(new RunMessage(RunMessageLevel.Error,
                    err.Replace("did not match any file.", "did not match any file in SplitRaw.")));
            }

            selectedFiles = selection.SelectedFileNames;
            if (selectedFiles.Count == 0)
            {
                result.HadErrors = true;
                result.Messages.Add(new RunMessage(RunMessageLevel.Error,
                    "No files matched the provided --file selector(s)."));
            }

            if (result.HadErrors)
                return result;
        }

        var startedAt = DateTime.UtcNow;
        var report = new FormatDiscoveryRunReport
        {
            StartedAtUtc = startedAt,
            Summary = new FormatDiscoverySummary { InputFileCount = inputFiles.Count }
        };

        var templateCounts = new Dictionary<(TemplateKind Kind, string Hash), int>();
        var stopRun = false;

        foreach (var fileName in inputFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (selectedFiles is not null && !selectedFiles.Contains(fileName))
                continue;

            if (stopRun)
                break;

            var path = Path.Combine(splitDir, fileName);
            var detail = new FormatDiscoveryFileDetail { FileName = fileName };

            try
            {
                await using var stream = File.OpenRead(path);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                var root = doc.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    detail.Error = "Root element is not a JSON object.";
                    report.Summary.ErrorCount++;
                    report.Files.Add(detail);
                    result.HadErrors = true;
                    _logger.LogWarning("Format discovery skipped {File}: {Error}", fileName, detail.Error);
                    if (request.FailFast)
                    {
                        stopRun = true;
                        break;
                    }

                    continue;
                }

                var shortTemplate = _templateBuilder.BuildShortTemplate(root);
                var longTemplate = _templateBuilder.BuildLongTemplate(root);

                var shortStore = await _templateStore.EnsureAsync(
                    TemplateKind.Short,
                    shortTemplate.ContentHash,
                    shortTemplate.Utf8Bytes,
                    request.Force,
                    cancellationToken);

                if (shortStore.Outcome == TemplateStoreOutcome.Conflict)
                {
                    detail.Error = shortStore.ConflictMessage;
                    report.Summary.ErrorCount++;
                    report.Files.Add(detail);
                    result.HadErrors = true;
                    result.Messages.Add(new RunMessage(RunMessageLevel.Error, shortStore.ConflictMessage!));
                    stopRun = true;
                    break;
                }

                var longStore = await _templateStore.EnsureAsync(
                    TemplateKind.Long,
                    longTemplate.ContentHash,
                    longTemplate.Utf8Bytes,
                    request.Force,
                    cancellationToken);

                if (longStore.Outcome == TemplateStoreOutcome.Conflict)
                {
                    detail.Error = longStore.ConflictMessage;
                    report.Summary.ErrorCount++;
                    report.Files.Add(detail);
                    result.HadErrors = true;
                    result.Messages.Add(new RunMessage(RunMessageLevel.Error, longStore.ConflictMessage!));
                    stopRun = true;
                    break;
                }

                detail.ShortTemplateHash = shortTemplate.ContentHash;
                detail.LongTemplateHash = longTemplate.ContentHash;
                report.Files.Add(detail);
                report.Summary.ProcessedCount++;

                IncrementTemplateCount(templateCounts, TemplateKind.Short, shortTemplate.ContentHash);
                IncrementTemplateCount(templateCounts, TemplateKind.Long, longTemplate.ContentHash);
            }
            catch (JsonException ex)
            {
                detail.Error = $"Invalid JSON: {ex.Message}";
                report.Summary.ErrorCount++;
                report.Files.Add(detail);
                result.HadErrors = true;
                _logger.LogWarning(ex, "Invalid JSON in {File}", fileName);
                if (request.FailFast)
                {
                    stopRun = true;
                    break;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                detail.Error = $"File cannot be read: {ex.Message}";
                report.Summary.ErrorCount++;
                report.Files.Add(detail);
                result.HadErrors = true;
                _logger.LogWarning(ex, "Unreadable file {File}", fileName);
                if (request.FailFast)
                {
                    stopRun = true;
                    break;
                }
            }
            catch (Exception ex)
            {
                detail.Error = $"Template generation failed: {ex.Message}";
                report.Summary.ErrorCount++;
                report.Files.Add(detail);
                result.HadErrors = true;
                _logger.LogError(ex, "Template generation failed for {File}", fileName);
                if (request.FailFast)
                {
                    stopRun = true;
                    break;
                }
            }
        }

        report.CompletedAtUtc = DateTime.UtcNow;
        report.TemplateSummaries = templateCounts
            .OrderBy(kv => kv.Key.Kind)
            .ThenBy(kv => kv.Key.Hash, StringComparer.Ordinal)
            .Select(kv => new TemplateSummary
            {
                Kind = kv.Key.Kind == TemplateKind.Short ? "short" : "long",
                ContentHash = kv.Key.Hash,
                FileName = _templateStore.BuildFileName(kv.Key.Kind, kv.Key.Hash),
                MatchCount = kv.Value
            })
            .ToList();

        var uniqueShort = report.TemplateSummaries.Count(t => t.Kind == "short");
        var uniqueLong = report.TemplateSummaries.Count(t => t.Kind == "long");
        report.Summary.UniqueShortTemplateCount = uniqueShort;
        report.Summary.UniqueLongTemplateCount = uniqueLong;

        string reportPath;
        try
        {
            reportPath = await _reportStore.SaveAsync(report, cancellationToken);
        }
        catch (Exception ex)
        {
            result.HadErrors = true;
            result.Messages.Add(new RunMessage(RunMessageLevel.Error, $"Report write failed: {ex.Message}"));
            _logger.LogError(ex, "Failed to write format discovery report");
            return result;
        }

        result.Messages.Add(new RunMessage(RunMessageLevel.Information, "Format discovery complete."));
        result.Messages.Add(new RunMessage(RunMessageLevel.Information,
            $"Input files: {report.Summary.InputFileCount}"));
        result.Messages.Add(new RunMessage(RunMessageLevel.Information,
            $"Processed: {report.Summary.ProcessedCount}"));
        result.Messages.Add(new RunMessage(RunMessageLevel.Information,
            $"Errors: {report.Summary.ErrorCount}"));
        result.Messages.Add(new RunMessage(RunMessageLevel.Information,
            $"Unique short templates: {report.Summary.UniqueShortTemplateCount}"));
        result.Messages.Add(new RunMessage(RunMessageLevel.Information,
            $"Unique long templates: {report.Summary.UniqueLongTemplateCount}"));
        result.Messages.Add(new RunMessage(RunMessageLevel.Information, $"Report: {reportPath}"));

        return result;
    }

    private static void IncrementTemplateCount(
        Dictionary<(TemplateKind Kind, string Hash), int> counts,
        TemplateKind kind,
        string hash)
    {
        var key = (kind, hash);
        counts.TryGetValue(key, out var count);
        counts[key] = count + 1;
    }
}
