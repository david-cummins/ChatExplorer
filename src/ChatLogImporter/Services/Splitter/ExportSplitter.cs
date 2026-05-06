using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChatLogImporter.Configuration;
using ChatLogImporter.Models.Splitter;
using Microsoft.Extensions.Logging;

namespace ChatLogImporter.Services.Splitter;

/// <summary>
/// Stage 1 splitter that turns each root-array element from an export file into a standalone raw JSON file.
/// This implementation favors restart safety over convenience: no overwrite of split outputs, conservative
/// duplicate detection, and manifest-first provenance tracking.
/// </summary>
public sealed class ExportSplitter
{
    private static readonly JsonSerializerOptions DeserializeEnumerableOptions = new()
    {
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private readonly ImporterOptions _options;
    private readonly ManifestStore _manifestStore;
    private readonly ILogger<ExportSplitter> _logger;

    public ExportSplitter(ImporterOptions options, ManifestStore manifestStore, ILogger<ExportSplitter> logger)
    {
        _options = options;
        _manifestStore = manifestStore;
        _logger = logger;
    }

    /// <summary>
    /// Executes one splitter run over eligible files in <c>IncomingRaw</c>.
    /// The method validates selectors, applies optional force semantics per selected file, and reloads the
    /// manifest after each file so every iteration observes the last durable state on disk.
    /// </summary>
    public async Task<RunResult> RunAsync(SplitterRunRequest request, CancellationToken cancellationToken)
    {
        var result = new RunResult();
        var incomingDir = _options.ResolvePath(PathKey.IncomingRaw);
        var processedDir = _options.ResolvePath(PathKey.ProcessedRaw);
        var splitDir = _options.ResolvePath(PathKey.SplitRaw);
        var manifestPath = _options.ResolvePath(PathKey.ManifestFile);

        Directory.CreateDirectory(incomingDir);
        Directory.CreateDirectory(processedDir);
        Directory.CreateDirectory(splitDir);

        var hasSelectors = request.FileSelectors is { Count: > 0 };
        if (request.Force && !hasSelectors)
        {
            result.HadErrors = true;
            result.Messages.Add(new RunMessage(RunMessageLevel.Error,
                "Force mode requires at least one --file selector."));
            return result;
        }

        var manifest = _manifestStore.LoadOrEmpty(manifestPath);
        var nameComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var incomingFiles = Directory.EnumerateFiles(incomingDir)
            .Select(Path.GetFileName)
            .Where(n => n is not null)
            .Cast<string>()
            .OrderBy(n => n, nameComparer)
            .ToList();

        HashSet<string>? selectedFiles = null;
        if (hasSelectors)
        {
            selectedFiles = new HashSet<string>(nameComparer);
            foreach (var selector in request.FileSelectors!)
            {
                if (IsGlobPattern(selector))
                {
                    var matcher = BuildGlobRegex(selector);
                    foreach (var incoming in incomingFiles.Where(f => matcher.IsMatch(f)))
                        selectedFiles.Add(incoming);
                    continue;
                }

                if (!incomingFiles.Any(f => nameComparer.Equals(f, selector)))
                {
                    result.HadErrors = true;
                    result.Messages.Add(new RunMessage(RunMessageLevel.Error,
                        $"Selector '{selector}' did not match any file in IncomingRaw."));
                    continue;
                }

                selectedFiles.Add(selector);
            }

            if (selectedFiles.Count == 0)
            {
                result.HadErrors = true;
                result.Messages.Add(new RunMessage(RunMessageLevel.Error,
                    "No files matched the provided --file selector(s)."));
            }

            if (result.HadErrors)
                return result;
        }

        foreach (var fileName in incomingFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (selectedFiles is not null && !selectedFiles.Contains(fileName))
                continue;

            var path = Path.Combine(incomingDir, fileName);
            try
            {
                await ProcessOneSourceAsync(
                    path,
                    fileName,
                    splitDir,
                    processedDir,
                    manifest,
                    manifestPath,
                    request.Force && selectedFiles is not null && selectedFiles.Contains(fileName),
                    result,
                    cancellationToken);
            }
            catch (Exception ex)
            {
                result.HadErrors = true;
                _logger.LogError(ex, "Failed processing {File}", fileName);
                result.Messages.Add(new RunMessage(RunMessageLevel.Error, ex.Message));
            }

            manifest = _manifestStore.LoadOrEmpty(manifestPath);
        }

        return result;
    }

    /// <summary>
    /// Processes a single source export file from hash computation through split generation, manifest update,
    /// and archive move to <c>ProcessedRaw</c>. This method intentionally records state transitions
    /// (<c>Started</c>, <c>Failed</c>, <c>Completed</c>) so partial failures can be diagnosed and recovered.
    /// </summary>
    private async Task ProcessOneSourceAsync(
        string sourcePath,
        string fileName,
        string splitDir,
        string processedDir,
        Manifest manifest,
        string manifestPath,
        bool isForceForThisFile,
        RunResult result,
        CancellationToken cancellationToken)
    {
        var nameComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var sourceHash = await ContentHash.HexSha256FileAsync(sourcePath, cancellationToken);
        var sourceSize = new FileInfo(sourcePath).Length;

        if (isForceForThisFile)
        {
            // Force mode is scoped to filename/hash-related manifest entries for this source only.
            // Cleanup is constrained to split paths already owned by those entries.
            var targets = manifest.Files
                .Where(IsCompletedEntry)
                .Where(e =>
                    nameComparer.Equals(e.SourceFileName, fileName)
                    || string.Equals(e.SourceFileHash, sourceHash, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var splitPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in targets)
            {
                foreach (var o in t.Outputs)
                {
                    if (!splitPaths.Add(o.RelativePath))
                    {
                        throw new InvalidDataException(
                            $"Ambiguous force: split output '{o.RelativePath}' appears multiple times among removal targets.");
                    }
                }
            }

            var totalOutputs = targets.Sum(t => t.Outputs.Count);
            _logger.LogWarning(
                "Force mode enabled. Removing {EntryCount} manifest entries and {OutputCount} associated split files for source '{File}' before reprocessing.",
                targets.Count, totalOutputs, fileName);
            result.Messages.Add(new RunMessage(RunMessageLevel.Warning,
                $"Force mode enabled. Removing prior manifest entries ({targets.Count}) and {totalOutputs} associated split files for source '{fileName}' before reprocessing."));

            foreach (var t in targets)
            {
                foreach (var o in t.Outputs)
                {
                    var full = Path.Combine(splitDir, o.RelativePath);
                    if (File.Exists(full))
                    {
                        File.Delete(full);
                    }
                    else
                    {
                        var msg = $"Expected split output missing during force cleanup: '{o.RelativePath}'. Continuing.";
                        _logger.LogWarning(msg);
                        result.Messages.Add(new RunMessage(RunMessageLevel.Warning, msg));
                    }
                }
            }

            manifest.Files.RemoveAll(e => targets.Exists(t => ReferenceEquals(t, e)));
            _manifestStore.SaveAtomic(manifestPath, manifest);
            manifest = _manifestStore.LoadOrEmpty(manifestPath);
        }

        var completed = manifest.Files.Where(IsCompletedEntry).ToList();

        var sameName = completed.FirstOrDefault(e => nameComparer.Equals(e.SourceFileName, fileName));
        var sameHash = completed.FirstOrDefault(e =>
            string.Equals(e.SourceFileHash, sourceHash, StringComparison.OrdinalIgnoreCase));

        if (!isForceForThisFile)
        {
            if (sameName is not null
                && string.Equals(sameName.SourceFileHash, sourceHash, StringComparison.OrdinalIgnoreCase))
            {
                var msg =
                    $"File '{fileName}' with hash '{ContentHash.ShortHashPrefix(sourceHash)}…' has already been processed. No action taken.";
                _logger.LogInformation(msg);
                result.Messages.Add(new RunMessage(RunMessageLevel.Information,
                    $"File '{fileName}': already-processed (exact match)."));

                if (_options.MoveExactDuplicateToProcessed)
                {
                    var dest = Path.Combine(processedDir, fileName);
                    if (File.Exists(dest))
                    {
                        var err =
                            $"File '{fileName}': already-processed, but could not move duplicate to ProcessedRaw because destination already exists.";
                        result.HadErrors = true;
                        result.Messages.Add(new RunMessage(RunMessageLevel.Error, err));
                        return;
                    }

                    File.Move(sourcePath, dest);
                    result.Messages.Add(new RunMessage(RunMessageLevel.Information,
                        $"File '{fileName}': already-processed and moved duplicate to ProcessedRaw per configuration."));
                }

                return;
            }

            if (sameName is not null
                && !string.Equals(sameName.SourceFileHash, sourceHash, StringComparison.OrdinalIgnoreCase))
            {
                var msg =
                    $"File '{fileName}': conflict (filename already exists in manifest with different content hash).";
                result.HadErrors = true;
                result.Messages.Add(new RunMessage(RunMessageLevel.Error, msg));
                return;
            }

            if (sameHash is not null && !nameComparer.Equals(sameHash.SourceFileName, fileName))
            {
                var msg =
                    $"File '{fileName}': conflict (content hash '{ContentHash.ShortHashPrefix(sourceHash)}…' already processed under '{sameHash.SourceFileName}').";
                result.HadErrors = true;
                result.Messages.Add(new RunMessage(RunMessageLevel.Error, msg));
                return;
            }
        }

        // Persist a Started marker before validation/streaming so operator logs and manifest reflect in-flight work.
        var startedEntry = new ManifestSourceFileEntry
        {
            SourceFileName = fileName,
            SourceFileHash = sourceHash,
            SourceFileSizeBytes = sourceSize,
            Status = "Started",
            ProcessedAtUtc = DateTime.UtcNow,
            RecordCount = 0,
            Outputs = []
        };
        UpsertBySourceIdentity(manifest, startedEntry, nameComparer);
        _manifestStore.SaveAtomic(manifestPath, manifest);
        manifest = _manifestStore.LoadOrEmpty(manifestPath);

        try
        {
            await JsonRootArrayValidator.ValidateRootIsJsonArrayAsync(sourcePath, cancellationToken);
        }
        catch
        {
            MarkFailed(manifest, manifestPath, fileName, sourceHash, sourceSize, nameComparer);
            throw;
        }

        var splitOutputs = new List<ManifestOutputEntry>();
        var sourceStem = Path.GetFileNameWithoutExtension(fileName);
        var utf8Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        await using (var stream = File.OpenRead(sourcePath))
        {
            var recordIndex = 0;
            // Streaming enumeration avoids loading the entire source array into memory.
            await foreach (var element in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(
                               stream,
                               DeserializeEnumerableOptions,
                               cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                recordIndex++;
                var rawJson = element.GetRawText();
                var utf8 = utf8Encoding.GetBytes(rawJson);
                var contentHashFull = ContentHash.HexSha256(utf8);
                var identitySegment = SplitOutputNaming.BuildIdentitySegment(rawJson, contentHashFull);
                var relativeName = $"{sourceStem}_{recordIndex:D6}_{identitySegment}.json";
                var finalPath = Path.Combine(splitDir, relativeName);

                string? conversationId = null;
                if (SplitOutputNaming.TryGetConversationIdString(rawJson, out var cid))
                    conversationId = cid;

                if (File.Exists(finalPath))
                {
                    // Recovery/idempotency rule: existing outputs are acceptable only when content is byte-equivalent.
                    var existingHash = await ContentHash.HexSha256FileAsync(finalPath, cancellationToken);
                    if (!string.Equals(existingHash, contentHashFull, StringComparison.OrdinalIgnoreCase))
                    {
                        var msg =
                            $"File '{fileName}': conflict (split output '{relativeName}' already exists with different content).";
                        result.HadErrors = true;
                        result.Messages.Add(new RunMessage(RunMessageLevel.Error, msg));
                        MarkFailed(manifest, manifestPath, fileName, sourceHash, sourceSize, nameComparer);
                        return;
                    }
                }
                else
                {
                    await AtomicFileWriter.WriteAllBytesAtomicAsync(finalPath, utf8, cancellationToken);
                }

                splitOutputs.Add(new ManifestOutputEntry
                {
                    RecordIndex = recordIndex,
                    RelativePath = relativeName,
                    ConversationId = conversationId,
                    ContentHash = contentHashFull
                });
            }

            if (recordIndex == 0)
            {
                // Empty array: validator already confirmed root is array; zero elements is valid.
            }
        }

        var entry = new ManifestSourceFileEntry
        {
            SourceFileName = fileName,
            SourceFileHash = sourceHash,
            SourceFileSizeBytes = sourceSize,
            Status = "Completed",
            ProcessedAtUtc = DateTime.UtcNow,
            RecordCount = splitOutputs.Count,
            Outputs = splitOutputs
        };

        UpsertBySourceIdentity(manifest, entry, nameComparer);
        try
        {
            _manifestStore.SaveAtomic(manifestPath, manifest);
        }
        catch (Exception ex)
        {
            result.HadErrors = true;
            result.Messages.Add(new RunMessage(RunMessageLevel.Error, $"Manifest write failed: {ex.Message}"));
            throw;
        }

        var destProcessed = Path.Combine(processedDir, fileName);
        if (File.Exists(destProcessed))
        {
            var destinationHash = await ContentHash.HexSha256FileAsync(destProcessed, cancellationToken);
            var destinationMatchesSource = string.Equals(destinationHash, sourceHash, StringComparison.OrdinalIgnoreCase);

            if (isForceForThisFile)
            {
                File.Delete(destProcessed);
                result.Messages.Add(new RunMessage(
                    RunMessageLevel.Warning,
                    $"File '{fileName}': force mode replaced existing ProcessedRaw destination before final move."));
            }
            else if (destinationMatchesSource)
            {
                // Counter-intuitive on first read: when archive already contains identical content, treat this as
                // reconciled completion and remove the duplicate source still in IncomingRaw.
                File.Delete(sourcePath);
                result.Messages.Add(new RunMessage(
                    RunMessageLevel.Information,
                    $"File '{fileName}': split completed; duplicate in IncomingRaw matched existing ProcessedRaw content and was removed."));
                result.Messages.Add(new RunMessage(RunMessageLevel.Information,
                    $"File '{fileName}': success ({splitOutputs.Count} record(s) split and archive state reconciled)."));
                return;
            }
            else
            {
            var msg =
                $"File '{fileName}': split completed, but final move failed because ProcessedRaw already contains this filename. Source left in IncomingRaw.";
            result.HadErrors = true;
            _logger.LogError(msg);
            result.Messages.Add(new RunMessage(RunMessageLevel.Error, msg));
            return;
            }
        }

        try
        {
            File.Move(sourcePath, destProcessed);
        }
        catch (Exception ex)
        {
            var msg =
                $"File '{fileName}': split completed, but move to ProcessedRaw failed ({ex.Message}). Source remains in IncomingRaw.";
            _logger.LogError(ex, msg);
            result.Messages.Add(new RunMessage(RunMessageLevel.Error, msg));
            result.HadErrors = true;
        }

        result.Messages.Add(new RunMessage(RunMessageLevel.Information,
            $"File '{fileName}': success ({splitOutputs.Count} record(s) split and moved to ProcessedRaw)."));
    }

    /// <summary>
    /// Treats blank status as completed for backward compatibility with early manifests that omitted status.
    /// </summary>
    private static bool IsCompletedEntry(ManifestSourceFileEntry e) =>
        string.IsNullOrWhiteSpace(e.Status)
        || string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Upserts by the source identity pair (<c>SourceFileName</c> + <c>SourceFileHash</c>) instead of filename only.
    /// This preserves history across conflicting filename reuse while keeping exact duplicates idempotent.
    /// </summary>
    private static void UpsertBySourceIdentity(
        Manifest manifest,
        ManifestSourceFileEntry entry,
        StringComparer nameComparer)
    {
        var existingIndex = manifest.Files.FindIndex(e =>
            nameComparer.Equals(e.SourceFileName, entry.SourceFileName)
            && string.Equals(e.SourceFileHash, entry.SourceFileHash, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
            manifest.Files[existingIndex] = entry;
        else
            manifest.Files.Add(entry);
    }

    /// <summary>
    /// Persists a durable <c>Failed</c> manifest entry for the current source identity.
    /// Failures still preserve any already-written split outputs for safe manual recovery or force rerun.
    /// </summary>
    private void MarkFailed(
        Manifest manifest,
        string manifestPath,
        string fileName,
        string sourceHash,
        long sourceSize,
        StringComparer nameComparer)
    {
        var failedEntry = new ManifestSourceFileEntry
        {
            SourceFileName = fileName,
            SourceFileHash = sourceHash,
            SourceFileSizeBytes = sourceSize,
            Status = "Failed",
            ProcessedAtUtc = DateTime.UtcNow,
            RecordCount = 0,
            Outputs = []
        };
        UpsertBySourceIdentity(manifest, failedEntry, nameComparer);
        _manifestStore.SaveAtomic(manifestPath, manifest);
    }

    /// <summary>
    /// Converts simple CLI glob selectors (<c>*</c>, <c>?</c>) to a regex for matching incoming file names.
    /// </summary>
    private static Regex BuildGlobRegex(string glob)
    {
        var escaped = Regex.Escape(glob)
            .Replace("\\*", ".*")
            .Replace("\\?", ".");
        return new Regex($"^{escaped}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    }

    private static bool IsGlobPattern(string selector) =>
        selector.Contains('*') || selector.Contains('?');
}
