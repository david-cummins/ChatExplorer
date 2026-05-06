using System.Text.Json;

namespace ChatLogImporter.Services.Splitter;

/// <summary>
/// Builds stable, filesystem-safe identity segments for split output filenames.
/// </summary>
public static class SplitOutputNaming
{
    private static readonly HashSet<char> InvalidChars = new(Path.GetInvalidFileNameChars());

    /// <summary>
    /// Attempts to extract a top-level string <c>id</c> from one raw array element.
    /// Returns <c>false</c> for invalid JSON or missing/non-string/blank identifiers.
    /// </summary>
    public static bool TryGetConversationIdString(string rawJson, out string? id)
    {
        id = null;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;
            if (!root.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.String)
                return false;
            id = idProp.GetString();
            return !string.IsNullOrWhiteSpace(id);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Sanitizes a value for safe filename usage by replacing invalid/path characters and trimming noise.
    /// Returns an empty string when no usable content remains after sanitization.
    /// </summary>
    public static string SanitizeForFileName(string value, int maxLength = 120)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
            return "";

        Span<char> buffer = trimmed.Length <= 512 ? stackalloc char[trimmed.Length] : trimmed.ToCharArray();
        trimmed.AsSpan().CopyTo(buffer);
        int w = 0;
        for (int r = 0; r < buffer.Length; r++)
        {
            var c = buffer[r];
            if (c < 32 || InvalidChars.Contains(c) || c is '/' or '\\')
                buffer[w++] = '_';
            else
                buffer[w++] = c;
        }

        var s = new string(buffer[..w]);
        if (s.Length > maxLength)
            s = s[..maxLength];
        return s.Trim('_');
    }

    /// <summary>
    /// Builds either <c>id_*</c> or fallback <c>hash_*</c> identity segment for the split filename.
    /// Fallback to hash is deliberate to keep naming deterministic when ids are absent or unusable.
    /// </summary>
    public static string BuildIdentitySegment(string rawJson, string contentHashFullHex)
    {
        if (TryGetConversationIdString(rawJson, out var id) && id is not null)
        {
            var s = SanitizeForFileName(id);
            if (s.Length > 0)
                return "id_" + s;
        }

        return "hash_" + ContentHash.ShortHashPrefix(contentHashFullHex);
    }
}
