using System.Security.Cryptography;
using System.Text;

namespace ChatLogImporter.Services;

public static class ContentHash
{
    public static string HexSha256(ReadOnlySpan<byte> data)
    {
        var hash = SHA256.HashData(data);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string HexSha256(string utf8Text)
    {
        var bytes = Encoding.UTF8.GetBytes(utf8Text);
        return HexSha256(bytes);
    }

    public static async Task<string> HexSha256FileAsync(string path, CancellationToken cancellationToken)
    {
        await using var fs = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(fs, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string ShortHashPrefix(string fullHexSha256, int hexCharCount = 8) =>
        fullHexSha256.Length >= hexCharCount
            ? fullHexSha256[..hexCharCount]
            : fullHexSha256;
}
