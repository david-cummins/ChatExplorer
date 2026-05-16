using System.Text.Json;
using ChatLogImporter.Configuration;
using ChatLogImporter.Models.FormatDiscovery;
using ChatLogImporter.Services.FormatDiscovery;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ChatLogImporter.Tests;

public class FormatDiscoveryTests
{
    private static readonly FormatTemplateBuilder Builder = new();

    private static JsonElement ParseRoot(string json) => JsonDocument.Parse(json).RootElement;

    private static string LongTemplateJson(string json) =>
        Builder.BuildLongTemplate(ParseRoot(json)).Json;

    private static ImporterOptions OptionsFor(string root) => new()
    {
        DataRoot = root,
        SplitRawRelative = "SplitRaw",
        DiscoveredFormatsRelative = "DiscoveredFormats",
        ManifestRelative = Path.Combine("Manifest", "splitter-manifest.json")
    };

    private static string CreateTempDataRoot()
    {
        var d = Path.Combine(Path.GetTempPath(), "ChatFormatDiscoveryTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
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
            // best effort
        }
    }

    [Fact]
    public void ShortTemplate_extracts_top_level_keys_in_order()
    {
        var json = """{"title":"Example","create_time":123,"mapping":{}}""";
        var result = Builder.BuildShortTemplate(ParseRoot(json));
        var keys = JsonSerializer.Deserialize<string[]>(result.Json);
        Assert.NotNull(keys);
        Assert.Equal(["title", "create_time", "mapping"], keys);
    }

    [Fact]
    public void ShortTemplate_empty_object()
    {
        var result = Builder.BuildShortTemplate(ParseRoot("{}"));
        Assert.Equal("[]", result.Json.Trim());
    }

    [Fact]
    public void LongTemplate_sorts_object_keys_alphabetically_within_parent()
    {
        var json = """{"zebra":"z","alpha":1,"middle":true}""";
        var normalized = LongTemplateJson(json);
        var jsonText = normalized.Replace("\r\n", "\n", StringComparison.Ordinal);
        var alphaIndex = jsonText.IndexOf("\"alpha\"", StringComparison.Ordinal);
        var middleIndex = jsonText.IndexOf("\"middle\"", StringComparison.Ordinal);
        var zebraIndex = jsonText.IndexOf("\"zebra\"", StringComparison.Ordinal);
        Assert.True(alphaIndex >= 0);
        Assert.True(middleIndex > alphaIndex);
        Assert.True(zebraIndex > middleIndex);
    }

    [Fact]
    public void LongTemplate_sorts_chatgpt_like_root_keys()
    {
        var json = """
            {
              "title": "Example",
              "create_time": 123,
              "update_time": 456,
              "mapping": {}
            }
            """;
        var normalized = LongTemplateJson(json);
        var jsonText = normalized.Replace("\r\n", "\n", StringComparison.Ordinal);
        var createTimeIndex = jsonText.IndexOf("\"create_time\"", StringComparison.Ordinal);
        var mappingIndex = jsonText.IndexOf("\"mapping\"", StringComparison.Ordinal);
        var titleIndex = jsonText.IndexOf("\"title\"", StringComparison.Ordinal);
        var updateTimeIndex = jsonText.IndexOf("\"update_time\"", StringComparison.Ordinal);
        Assert.True(createTimeIndex >= 0);
        Assert.True(mappingIndex > createTimeIndex);
        Assert.True(titleIndex > mappingIndex);
        Assert.True(updateTimeIndex > titleIndex);
    }

    [Fact]
    public void LongTemplate_simple_values_become_value()
    {
        var json = """
            {
              "title": "Hello",
              "create_time": 123,
              "archived": false,
              "update_time": null
            }
            """;
        var normalized = LongTemplateJson(json);
        using var doc = JsonDocument.Parse(normalized);
        var root = doc.RootElement;
        Assert.Equal("value", root.GetProperty("title").GetString());
        Assert.Equal("value", root.GetProperty("create_time").GetString());
        Assert.Equal("value", root.GetProperty("archived").GetString());
        Assert.Equal("value", root.GetProperty("update_time").GetString());
    }

    [Fact]
    public void LongTemplate_empty_array_remains_empty()
    {
        var normalized = LongTemplateJson("""{"items":[]}""");
        Assert.Equal(0, ParseRoot(normalized).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public void LongTemplate_array_keeps_longest_element()
    {
        var json = """
            {
              "items": [
                { "id": "a" },
                { "id": "b", "extra": "larger" }
              ]
            }
            """;
        var normalized = LongTemplateJson(json);
        var items = ParseRoot(normalized).GetProperty("items");
        Assert.Equal(1, items.GetArrayLength());
        Assert.True(items[0].TryGetProperty("extra", out _));
    }

    [Fact]
    public void LongTemplate_array_equal_length_keeps_first()
    {
        var json = """
            {
              "items": [
                { "a": 1 },
                { "b": 2 }
              ]
            }
            """;
        var normalized = LongTemplateJson(json);
        var items = ParseRoot(normalized).GetProperty("items");
        Assert.True(items[0].TryGetProperty("a", out _));
        Assert.False(items[0].TryGetProperty("b", out _));
    }

    [Fact]
    public void DictionaryLikeKeyDetector_numeric_guid_hash_dash_and_long_keys()
    {
        Assert.True(DictionaryLikeKeyDetector.IsDictionaryLikeKey("12345"));
        Assert.True(DictionaryLikeKeyDetector.IsDictionaryLikeKey("abc-123"));
        Assert.True(DictionaryLikeKeyDetector.IsDictionaryLikeKey("a1b2c3d4e5f6789012345678901234ab"));
        Assert.True(DictionaryLikeKeyDetector.IsDictionaryLikeKey(
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"));
        Assert.True(DictionaryLikeKeyDetector.IsDictionaryLikeKey(
            "550e8400-e29b-41d4-a716-446655440000"));
    }

    [Fact]
    public void DictionaryLikeKeyDetector_normal_property_not_dictionary_like_alone()
    {
        Assert.False(DictionaryLikeKeyDetector.IsDictionaryLikeKey("title"));
        Assert.False(DictionaryLikeKeyDetector.IsDictionaryLikeKey("create_time"));
    }

    [Fact]
    public void DictionaryLikeObject_mixed_keys_not_collapsed()
    {
        var json = """
            {
              "mapping": {
                "title": { "x": 1 },
                "abc-123": { "y": 2 }
              }
            }
            """;
        var normalized = LongTemplateJson(json);
        var mapping = ParseRoot(normalized).GetProperty("mapping");
        Assert.True(mapping.TryGetProperty("title", out _));
        Assert.True(mapping.TryGetProperty("abc-123", out _));
    }

    [Fact]
    public void DictionaryLikeObject_collapses_dynamic_keys()
    {
        var json = """
            {
              "mapping": {
                "abc-123": { "id": "abc-123" },
                "def-456": {
                  "id": "def-456",
                  "message": { "author": "user" }
                }
              }
            }
            """;
        var normalized = LongTemplateJson(json);
        var mapping = ParseRoot(normalized).GetProperty("mapping");
        Assert.True(mapping.TryGetProperty("__key__", out var keyVal));
        Assert.True(keyVal.TryGetProperty("message", out _));
    }

    [Fact]
    public async Task TemplateFileStore_writes_new_template()
    {
        var root = CreateTempDataRoot();
        try
        {
            var o = OptionsFor(root);
            var store = new TemplateFileStore(o);
            var content = """["a","b"]"""u8.ToArray();
            var hash = Services.ContentHash.HexSha256(content);
            var result = await store.EnsureAsync(TemplateKind.Short, hash, content, force: false, CancellationToken.None);
            Assert.Equal(TemplateStoreOutcome.Created, result.Outcome);
            Assert.True(File.Exists(store.BuildFullPath(TemplateKind.Short, hash)));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task TemplateFileStore_reuses_matching_existing()
    {
        var root = CreateTempDataRoot();
        try
        {
            var o = OptionsFor(root);
            var store = new TemplateFileStore(o);
            var content = """["a"]"""u8.ToArray();
            var hash = Services.ContentHash.HexSha256(content);
            await store.EnsureAsync(TemplateKind.Short, hash, content, force: false, CancellationToken.None);
            var second = await store.EnsureAsync(TemplateKind.Short, hash, content, force: false, CancellationToken.None);
            Assert.Equal(TemplateStoreOutcome.Reused, second.Outcome);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task TemplateFileStore_conflict_when_content_mismatches_hash()
    {
        var root = CreateTempDataRoot();
        try
        {
            var o = OptionsFor(root);
            Directory.CreateDirectory(o.ResolveDiscoveredFormats());
            var store = new TemplateFileStore(o);
            var expected = """["a"]"""u8.ToArray();
            var hash = Services.ContentHash.HexSha256(expected);
            var path = store.BuildFullPath(TemplateKind.Short, hash);
            await File.WriteAllBytesAsync(path, """["wrong"]"""u8.ToArray());

            var result = await store.EnsureAsync(TemplateKind.Short, hash, expected, force: false, CancellationToken.None);
            Assert.Equal(TemplateStoreOutcome.Conflict, result.Outcome);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Runner_records_invalid_json()
    {
        var root = CreateTempDataRoot();
        try
        {
            var split = Path.Combine(root, "SplitRaw");
            Directory.CreateDirectory(split);
            await File.WriteAllTextAsync(Path.Combine(split, "bad.json"), "not json");

            var o = OptionsFor(root);
            var result = await new FormatDiscoveryRunner(o, NullLogger<FormatDiscoveryRunner>.Instance)
                .RunAsync(new FormatDiscoveryRunRequest(), CancellationToken.None);

            Assert.True(result.HadErrors);
            Assert.Contains(result.Messages, m => m.Text.Contains("Errors: 1"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Runner_fail_fast_stops_after_first_error()
    {
        var root = CreateTempDataRoot();
        try
        {
            var split = Path.Combine(root, "SplitRaw");
            Directory.CreateDirectory(split);
            await File.WriteAllTextAsync(Path.Combine(split, "a.json"), "not json");
            await File.WriteAllTextAsync(Path.Combine(split, "b.json"), "not json");

            var o = OptionsFor(root);
            var result = await new FormatDiscoveryRunner(o, NullLogger<FormatDiscoveryRunner>.Instance)
                .RunAsync(new FormatDiscoveryRunRequest { FailFast = true }, CancellationToken.None);

            Assert.True(result.HadErrors);
            var reports = Directory.GetFiles(Path.Combine(root, "Manifest"), "format-discovery-run-*.json");
            Assert.Single(reports);
            var report = JsonSerializer.Deserialize<FormatDiscoveryRunReport>(await File.ReadAllTextAsync(reports[0]));
            Assert.NotNull(report);
            Assert.Single(report!.Files);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task EndToEnd_runner_writes_alphabetically_sorted_long_template_to_disk()
    {
        var root = CreateTempDataRoot();
        try
        {
            var split = Path.Combine(root, "SplitRaw");
            Directory.CreateDirectory(split);
            await File.WriteAllTextAsync(
                Path.Combine(split, "legacy_shape.json"),
                """
                {
                  "title": "Example",
                  "create_time": 123,
                  "update_time": 456,
                  "mapping": {
                    "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee": {
                      "id": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
                      "message": {
                        "author": { "role": "user" },
                        "content": { "content_type": "text", "parts": ["hi"] }
                      }
                    }
                  }
                }
                """);

            var o = OptionsFor(root);
            var result = await new FormatDiscoveryRunner(o, NullLogger<FormatDiscoveryRunner>.Instance)
                .RunAsync(new FormatDiscoveryRunRequest(), CancellationToken.None);

            Assert.False(result.HadErrors);
            var longFiles = Directory.GetFiles(o.ResolveDiscoveredFormats(), "long_*.json");
            Assert.NotEmpty(longFiles);

            var text = await File.ReadAllTextAsync(longFiles[0]);
            using var doc = JsonDocument.Parse(text);
            var rootKeys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
            Assert.Equal(["create_time", "mapping", "title", "update_time"], rootKeys);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Integration_two_shapes_produce_two_short_and_two_long_templates()
    {
        var root = CreateTempDataRoot();
        try
        {
            var split = Path.Combine(root, "SplitRaw");
            Directory.CreateDirectory(split);
            await File.WriteAllTextAsync(Path.Combine(split, "one.json"), """{"title":"A","mapping":{}}""");
            await File.WriteAllTextAsync(Path.Combine(split, "two.json"), """{"title":"B","create_time":1}""");

            var o = OptionsFor(root);
            var result = await new FormatDiscoveryRunner(o, NullLogger<FormatDiscoveryRunner>.Instance)
                .RunAsync(new FormatDiscoveryRunRequest(), CancellationToken.None);

            Assert.False(result.HadErrors);
            var templates = Directory.GetFiles(o.ResolveDiscoveredFormats());
            Assert.Equal(4, templates.Length);
            Assert.Equal(2, templates.Count(p => Path.GetFileName(p).StartsWith("short_")));
            Assert.Equal(2, templates.Count(p => Path.GetFileName(p).StartsWith("long_")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Runner_template_conflict_stops_run()
    {
        var root = CreateTempDataRoot();
        try
        {
            var split = Path.Combine(root, "SplitRaw");
            var discovered = Path.Combine(root, "DiscoveredFormats");
            Directory.CreateDirectory(split);
            Directory.CreateDirectory(discovered);

            var record = """{"title":"x"}""";
            var shortResult = Builder.BuildShortTemplate(ParseRoot(record));
            var wrongPath = Path.Combine(discovered, $"short_{shortResult.ContentHash}.json");
            await File.WriteAllBytesAsync(wrongPath, """["wrong"]"""u8.ToArray());

            await File.WriteAllTextAsync(Path.Combine(split, "rec.json"), record);

            var o = OptionsFor(root);
            var result = await new FormatDiscoveryRunner(o, NullLogger<FormatDiscoveryRunner>.Instance)
                .RunAsync(new FormatDiscoveryRunRequest(), CancellationToken.None);

            Assert.True(result.HadErrors);
            Assert.Contains(result.Messages, m => m.Text.Contains("Template conflict"));
        }
        finally
        {
            TryDelete(root);
        }
    }
}
