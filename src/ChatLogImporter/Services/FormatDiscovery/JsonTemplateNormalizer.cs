using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ChatLogImporter.Services.FormatDiscovery;

/// <summary>
/// Recursively builds a simplified structural JSON template from a parsed record.
/// Object keys are written in ordinal alphabetical order at every object level.
/// </summary>
public static class JsonTemplateNormalizer
{
    private static readonly StringComparer KeyComparer = StringComparer.Ordinal;

    private static readonly JsonWriterOptions IndentedWriterOptions = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonWriterOptions CompactWriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// Builds the long-template JSON in one pass directly from the source record.
    /// </summary>
    public static string ToIndentedTemplateJson(JsonElement source)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, IndentedWriterOptions))
            WriteTemplate(writer, source);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteTemplate(Utf8JsonWriter writer, JsonElement source)
    {
        switch (source.ValueKind)
        {
            case JsonValueKind.Object:
                if (DictionaryLikeKeyDetector.IsDictionaryLikeObject(source.EnumerateObject()))
                    WriteDictionaryLikeTemplate(writer, source);
                else
                    WriteRegularObjectTemplate(writer, source);
                break;
            case JsonValueKind.Array:
                WriteArrayTemplate(writer, source);
                break;
            case JsonValueKind.String:
            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
            case JsonValueKind.Null:
                writer.WriteStringValue("value");
                break;
            default:
                writer.WriteStringValue("value");
                break;
        }
    }

    private static void WriteRegularObjectTemplate(Utf8JsonWriter writer, JsonElement source)
    {
        writer.WriteStartObject();
        foreach (var prop in OrderProperties(source))
        {
            writer.WritePropertyName(prop.Name);
            WriteTemplate(writer, prop.Value);
        }

        writer.WriteEndObject();
    }

    private static void WriteDictionaryLikeTemplate(Utf8JsonWriter writer, JsonElement source)
    {
        JsonElement? bestChild = null;
        var bestLength = -1;

        foreach (var prop in source.EnumerateObject())
        {
            var len = CompactTemplateByteLength(prop.Value);
            if (len > bestLength)
            {
                bestLength = len;
                bestChild = prop.Value;
            }
        }

        writer.WriteStartObject();
        writer.WritePropertyName("__key__");
        if (bestChild is { } child)
            WriteTemplate(writer, child);
        else
            writer.WriteNullValue();
        writer.WriteEndObject();
    }

    private static void WriteArrayTemplate(Utf8JsonWriter writer, JsonElement source)
    {
        if (source.GetArrayLength() == 0)
        {
            writer.WriteStartArray();
            writer.WriteEndArray();
            return;
        }

        JsonElement? bestItem = null;
        var bestLength = -1;

        foreach (var item in source.EnumerateArray())
        {
            var len = CompactTemplateByteLength(item);
            if (len > bestLength)
            {
                bestLength = len;
                bestItem = item;
            }
        }

        writer.WriteStartArray();
        if (bestItem is { } chosen)
            WriteTemplate(writer, chosen);
        writer.WriteEndArray();
    }

    private static int CompactTemplateByteLength(JsonElement source)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, CompactWriterOptions))
            WriteTemplate(writer, source);
        return (int)stream.Length;
    }

    private static List<JsonProperty> OrderProperties(JsonElement source) =>
        source.EnumerateObject().OrderBy(p => p.Name, KeyComparer).ToList();
}
