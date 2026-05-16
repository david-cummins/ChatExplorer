using System.Text.Json;
using System.Text.RegularExpressions;

namespace ChatLogImporter.Services.FormatDiscovery;

/// <summary>
/// Detects whether object keys look like dynamic identifiers (GUIDs, hashes, numeric ids, etc.).
/// </summary>
public static class DictionaryLikeKeyDetector
{
    public const int LongKeyThreshold = 24;

    private static readonly Regex ValidPropertyName = new(
        @"^[A-Za-z_][A-Za-z0-9_]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex NumericOnly = new(@"^\d+$", RegexOptions.Compiled);

    private static readonly Regex GuidLike = new(
        @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$",
        RegexOptions.Compiled);

    private static readonly Regex HashLike32 = new(@"^[0-9a-fA-F]{32}$", RegexOptions.Compiled);
    private static readonly Regex HashLike40 = new(@"^[0-9a-fA-F]{40}$", RegexOptions.Compiled);
    private static readonly Regex HashLike64 = new(@"^[0-9a-fA-F]{64}$", RegexOptions.Compiled);

    public static bool IsDictionaryLikeKey(string key)
    {
        if (NumericOnly.IsMatch(key))
            return true;
        if (!ValidPropertyName.IsMatch(key))
            return true;
        if (key.Length >= LongKeyThreshold)
            return true;
        if (key.Contains('-'))
            return true;
        if (GuidLike.IsMatch(key))
            return true;
        if (HashLike32.IsMatch(key) || HashLike40.IsMatch(key) || HashLike64.IsMatch(key))
            return true;
        return false;
    }

    public static bool IsDictionaryLikeObject(JsonElement.ObjectEnumerator properties)
    {
        var hasAny = false;
        foreach (var prop in properties)
        {
            hasAny = true;
            if (!IsDictionaryLikeKey(prop.Name))
                return false;
        }

        return hasAny;
    }
}
