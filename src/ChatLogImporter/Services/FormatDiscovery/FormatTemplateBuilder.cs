using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ChatLogImporter.Services.FormatDiscovery;

/// <summary>
/// Builds short and long structural templates from a root JSON object record.
/// </summary>
public sealed class FormatTemplateBuilder
{
    public static readonly JsonSerializerOptions TemplateSerializerOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public ShortTemplateResult BuildShortTemplate(JsonElement rootObject)
    {
        if (rootObject.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Short template requires a JSON object root.");

        var keys = new List<string>();
        foreach (var prop in rootObject.EnumerateObject())
            keys.Add(prop.Name);

        var json = JsonSerializer.Serialize(keys, TemplateSerializerOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        var hash = ContentHash.HexSha256(bytes);
        return new ShortTemplateResult(json, bytes, hash);
    }

    public LongTemplateResult BuildLongTemplate(JsonElement rootObject)
    {
        if (rootObject.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Long template requires a JSON object root.");

        var json = JsonTemplateNormalizer.ToIndentedTemplateJson(rootObject);
        var bytes = Encoding.UTF8.GetBytes(json);
        var hash = ContentHash.HexSha256(bytes);
        return new LongTemplateResult(json, bytes, hash);
    }
}

public readonly record struct ShortTemplateResult(string Json, byte[] Utf8Bytes, string ContentHash);

public readonly record struct LongTemplateResult(string Json, byte[] Utf8Bytes, string ContentHash);
