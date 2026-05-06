using System.Text.Json;

namespace ChatLogImporter.Services.Splitter;

/// <summary>
/// Performs fast validation that a source file starts with a JSON array root token.
/// Validation is intentionally separated from splitting so non-array sources fail early with a clear message.
/// </summary>
public static class JsonRootArrayValidator
{
    private const int MaxPrefixBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Validates that the first non-comment token is <see cref="JsonTokenType.StartArray"/>.
    /// Reads only a prefix for common cases, then falls back to full-buffer validation when the root token
    /// cannot be determined from the prefix alone.
    /// </summary>
    public static async Task ValidateRootIsJsonArrayAsync(string path, CancellationToken cancellationToken)
    {
        var length = new FileInfo(path).Length;
        if (length == 0)
            throw new JsonException("Empty JSON.");

        await using var stream = File.OpenRead(path);
        var prefixLen = (int)Math.Min(length, MaxPrefixBytes);
        var prefix = new byte[prefixLen];
        await stream.ReadExactlyAsync(prefix.AsMemory(0, prefixLen), cancellationToken);

        var reader = new Utf8JsonReader(prefix, isFinalBlock: prefixLen == length, new JsonReaderState());
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.Comment)
                continue;
            if (reader.TokenType == JsonTokenType.StartArray)
                return;
            throw new InvalidDataException(
                $"Validation error: root JSON token is {reader.TokenType}, but this stage requires Array.");
        }

        if (prefixLen < length)
        {
            // Fallback keeps behavior correct for very large leading trivia/whitespace while preserving a
            // deterministic validation result before streaming split work begins.
            if (length > int.MaxValue)
            {
                throw new NotSupportedException(
                    "Source files larger than 2 GiB are not supported for root validation in this build.");
            }

            await using var full = File.OpenRead(path);
            var all = new byte[(int)length];
            await full.ReadExactlyAsync(all.AsMemory(0, (int)length), cancellationToken);
            reader = new Utf8JsonReader(all, isFinalBlock: true, new JsonReaderState());
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.Comment)
                    continue;
                if (reader.TokenType == JsonTokenType.StartArray)
                    return;
                throw new InvalidDataException(
                    $"Validation error: root JSON token is {reader.TokenType}, but this stage requires Array.");
            }
        }

        throw new JsonException("Invalid JSON: could not determine root token.");
    }
}
