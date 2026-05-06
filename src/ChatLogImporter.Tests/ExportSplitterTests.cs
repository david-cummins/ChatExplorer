using ChatLogImporter.Configuration;
using ChatLogImporter.Models.Splitter;
using ChatLogImporter.Services;
using ChatLogImporter.Services.Splitter;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using Xunit;

namespace ChatLogImporter.Tests;

public class ExportSplitterTests
{
    private static string CreateTempDataRoot()
    {
        var d = Path.Combine(Path.GetTempPath(), "ChatGptExportSplitterTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    private static ImporterOptions OptionsFor(string root) => new()
    {
        DataRoot = root,
        IncomingRawRelative = "IncomingRaw",
        ProcessedRawRelative = "ProcessedRaw",
        SplitRawRelative = "SplitRaw",
        ManifestRelative = Path.Combine("Manifest", "splitter-manifest.json")
    };

    private static ExportSplitter CreateSplitter(ImporterOptions o) =>
        new(o, new ManifestStore(), NullLogger<ExportSplitter>.Instance);

    [Fact]
    public async Task HappyPath_splits_moves_writes_manifest()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            var json = """[{"id":"a","x":1},{"id":"b","x":2}]""";
            await File.WriteAllTextAsync(Path.Combine(incoming, "c.json"), json);

            var o = OptionsFor(root);
            var result = await CreateSplitter(o).RunAsync(new SplitterRunRequest(), CancellationToken.None);

            Assert.False(result.HadErrors);
            Assert.False(File.Exists(Path.Combine(incoming, "c.json")));
            Assert.True(File.Exists(Path.Combine(root, "ProcessedRaw", "c.json")));
            var splits = Directory.GetFiles(Path.Combine(root, "SplitRaw"));
            Assert.Equal(2, splits.Length);
            var manifest = new ManifestStore().LoadOrEmpty(o.ResolveManifestPath());
            Assert.Single(manifest.Files);
            Assert.Equal(2, manifest.Files[0].RecordCount);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Empty_array_completes_with_zero_records()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            await File.WriteAllTextAsync(Path.Combine(incoming, "e.json"), "[]");

            var o = OptionsFor(root);
            var result = await CreateSplitter(o).RunAsync(new SplitterRunRequest(), CancellationToken.None);

            Assert.False(result.HadErrors);
            Assert.Empty(Directory.GetFiles(Path.Combine(root, "SplitRaw")));
            var manifest = new ManifestStore().LoadOrEmpty(o.ResolveManifestPath());
            Assert.Equal(0, manifest.Files[0].RecordCount);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Records_without_id_use_hash_identity()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            await File.WriteAllTextAsync(Path.Combine(incoming, "noid.json"), """[{"a":1}]""");

            var o = OptionsFor(root);
            var result = await CreateSplitter(o).RunAsync(new SplitterRunRequest(), CancellationToken.None);

            Assert.False(result.HadErrors);
            var name = Directory.GetFiles(Path.Combine(root, "SplitRaw")).Single();
            Assert.Contains("hash_", Path.GetFileName(name));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Root_object_fails_validation()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            await File.WriteAllTextAsync(Path.Combine(incoming, "o.json"), """{"a":1}""");

            var o = OptionsFor(root);
            var result = await CreateSplitter(o).RunAsync(new SplitterRunRequest(), CancellationToken.None);

            Assert.True(result.HadErrors);
            Assert.True(File.Exists(Path.Combine(incoming, "o.json")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Invalid_json_fails()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            await File.WriteAllTextAsync(Path.Combine(incoming, "bad.json"), "{");

            var o = OptionsFor(root);
            var result = await CreateSplitter(o).RunAsync(new SplitterRunRequest(), CancellationToken.None);

            Assert.True(result.HadErrors);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Exact_duplicate_skips_by_default()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            var path = Path.Combine(incoming, "d.json");
            await File.WriteAllTextAsync(path, """[{"id":"x"}]""");

            var o = OptionsFor(root);
            var splitter = CreateSplitter(o);
            var r1 = await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);
            Assert.False(r1.HadErrors);

            await File.WriteAllTextAsync(path, """[{"id":"x"}]""");
            var r2 = await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);
            Assert.False(r2.HadErrors);
            Assert.True(File.Exists(path));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Same_filename_different_hash_conflicts()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            var path = Path.Combine(incoming, "d.json");
            await File.WriteAllTextAsync(path, """[{"id":"x"}]""");

            var o = OptionsFor(root);
            var splitter = CreateSplitter(o);
            await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);

            await File.WriteAllTextAsync(path, """[{"id":"y"}]""");
            var r2 = await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);
            Assert.True(r2.HadErrors);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Same_hash_different_filename_conflicts()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            var body = """[{"id":"same"}]""";
            await File.WriteAllTextAsync(Path.Combine(incoming, "one.json"), body);

            var o = OptionsFor(root);
            var splitter = CreateSplitter(o);
            await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);

            await File.WriteAllTextAsync(Path.Combine(incoming, "two.json"), body);
            var r2 = await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);
            Assert.True(r2.HadErrors);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Existing_split_identical_content_is_idempotent()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            var body = """[{"id":"z"}]""";
            await File.WriteAllTextAsync(Path.Combine(incoming, "a.json"), body);

            var o = OptionsFor(root);
            var splitter = CreateSplitter(o);
            await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);

            var manifestPath = o.ResolveManifestPath();
            var manifest = new ManifestStore().LoadOrEmpty(manifestPath);
            manifest.Files.Clear();
            new ManifestStore().SaveAtomic(manifestPath, manifest);

            await File.WriteAllTextAsync(Path.Combine(incoming, "a.json"), body);
            var r2 = await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);
            Assert.False(r2.HadErrors);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Existing_split_different_content_fails()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            await File.WriteAllTextAsync(Path.Combine(incoming, "a.json"), """[{"id":"z"}]""");

            var o = OptionsFor(root);
            var splitter = CreateSplitter(o);
            await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);

            var splitFile = Directory.GetFiles(Path.Combine(root, "SplitRaw")).Single();
            await File.WriteAllTextAsync(splitFile, "{}");

            var manifestPath = o.ResolveManifestPath();
            var manifest = new ManifestStore().LoadOrEmpty(manifestPath);
            manifest.Files.Clear();
            new ManifestStore().SaveAtomic(manifestPath, manifest);

            await File.WriteAllTextAsync(Path.Combine(incoming, "a.json"), """[{"id":"z"}]""");
            var r2 = await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);
            Assert.True(r2.HadErrors);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Force_rerun_rebuilds()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            await File.WriteAllTextAsync(Path.Combine(incoming, "a.json"), """[{"id":"1"}]""");

            var o = OptionsFor(root);
            var splitter = CreateSplitter(o);
            await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);

            await File.WriteAllTextAsync(Path.Combine(incoming, "a.json"), """[{"id":"2"}]""");
            var force = new SplitterRunRequest
            {
                Force = true,
                FileSelectors = ["a.json"]
            };
            var r2 = await splitter.RunAsync(force, CancellationToken.None);
            Assert.False(r2.HadErrors);
            var manifest = new ManifestStore().LoadOrEmpty(o.ResolveManifestPath());
            Assert.Single(manifest.Files);
            Assert.Equal("2", manifest.Files[0].Outputs[0].ConversationId);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Force_glob_selects_matching_files_only()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            await File.WriteAllTextAsync(Path.Combine(incoming, "keep-a.json"), """[{"id":"1"}]""");
            await File.WriteAllTextAsync(Path.Combine(incoming, "keep-b.json"), """[{"id":"2"}]""");

            var o = OptionsFor(root);
            var splitter = CreateSplitter(o);
            var first = await splitter.RunAsync(new SplitterRunRequest(), CancellationToken.None);
            Assert.False(first.HadErrors);

            await File.WriteAllTextAsync(Path.Combine(incoming, "keep-a.json"), """[{"id":"1b"}]""");
            await File.WriteAllTextAsync(Path.Combine(incoming, "keep-b.json"), """[{"id":"2b"}]""");

            var force = new SplitterRunRequest
            {
                Force = true,
                FileSelectors = ["keep-a.*"]
            };
            var second = await splitter.RunAsync(force, CancellationToken.None);
            Assert.False(second.HadErrors);

            var manifest = new ManifestStore().LoadOrEmpty(o.ResolveManifestPath());
            Assert.Contains(manifest.Files, f => f.SourceFileName == "keep-a.json" && f.Status == "Completed");
            Assert.Contains(manifest.Files, f => f.SourceFileName == "keep-b.json" && f.Status == "Completed");
            var latestA = manifest.Files.Last(f => f.SourceFileName == "keep-a.json");
            var latestB = manifest.Files.Last(f => f.SourceFileName == "keep-b.json");
            Assert.Equal("1b", latestA.Outputs[0].ConversationId);
            Assert.Equal("2", latestB.Outputs[0].ConversationId);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Regular_mode_file_selector_limits_processing()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            await File.WriteAllTextAsync(Path.Combine(incoming, "only-this.json"), """[{"id":"10"}]""");
            await File.WriteAllTextAsync(Path.Combine(incoming, "skip-this.json"), """[{"id":"20"}]""");

            var o = OptionsFor(root);
            var splitter = CreateSplitter(o);
            var request = new SplitterRunRequest
            {
                FileSelectors = ["only-*.json"]
            };

            var result = await splitter.RunAsync(request, CancellationToken.None);
            Assert.False(result.HadErrors);
            Assert.True(File.Exists(Path.Combine(root, "ProcessedRaw", "only-this.json")));
            Assert.True(File.Exists(Path.Combine(root, "IncomingRaw", "skip-this.json")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void Manifest_load_fails_on_duplicate_relative_paths()
    {
        var root = CreateTempDataRoot();
        try
        {
            var manifestPath = Path.Combine(root, "m.json");
            Directory.CreateDirectory(root);
            var bad = new Manifest
            {
                Version = 1,
                Files =
                [
                    new ManifestSourceFileEntry
                    {
                        SourceFileName = "a.json",
                        SourceFileHash = "aa",
                        Status = "Completed",
                        Outputs =
                        [
                            new ManifestOutputEntry { RelativePath = "x.json", ContentHash = "00" }
                        ]
                    },
                    new ManifestSourceFileEntry
                    {
                        SourceFileName = "b.json",
                        SourceFileHash = "bb",
                        Status = "Completed",
                        Outputs =
                        [
                            new ManifestOutputEntry { RelativePath = "x.json", ContentHash = "11" }
                        ]
                    }
                ]
            };
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(bad));

            Assert.Throws<InvalidDataException>(() => new ManifestStore().LoadOrEmpty(manifestPath));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Processed_destination_exists_fails_after_manifest_update()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            var processed = Path.Combine(root, "ProcessedRaw");
            Directory.CreateDirectory(incoming);
            Directory.CreateDirectory(processed);
            await File.WriteAllTextAsync(Path.Combine(processed, "block.json"), "x");
            await File.WriteAllTextAsync(Path.Combine(incoming, "block.json"), """[{"id":"q"}]""");

            var o = OptionsFor(root);
            var result = await CreateSplitter(o).RunAsync(new SplitterRunRequest(), CancellationToken.None);
            Assert.True(result.HadErrors);
            Assert.True(File.Exists(Path.Combine(incoming, "block.json")));
            var manifest = new ManifestStore().LoadOrEmpty(o.ResolveManifestPath());
            Assert.Single(manifest.Files);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Validation_failure_marks_manifest_entry_failed()
    {
        var root = CreateTempDataRoot();
        try
        {
            var incoming = Path.Combine(root, "IncomingRaw");
            Directory.CreateDirectory(incoming);
            await File.WriteAllTextAsync(Path.Combine(incoming, "badroot.json"), """{"not":"array"}""");

            var o = OptionsFor(root);
            var result = await CreateSplitter(o).RunAsync(new SplitterRunRequest(), CancellationToken.None);
            Assert.True(result.HadErrors);

            var manifest = new ManifestStore().LoadOrEmpty(o.ResolveManifestPath());
            var failed = Assert.Single(manifest.Files);
            Assert.Equal("badroot.json", failed.SourceFileName);
            Assert.Equal("Failed", failed.Status);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // temp cleanup best effort
        }
    }
}
