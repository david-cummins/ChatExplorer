namespace ChatLogImporter.Services;

/// <summary>
/// Writes files via temp-then-rename to avoid exposing partially written outputs.
/// </summary>
public static class AtomicFileWriter
{
    /// <summary>
    /// Atomically writes bytes to <paramref name="finalPath"/> and fails if the target already exists.
    /// </summary>
    public static async Task WriteAllBytesAtomicAsync(
        string finalPath,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken)
        => await WriteAllBytesAtomicAsync(finalPath, content, overwrite: false, cancellationToken);

    /// <summary>
    /// Atomically writes bytes to <paramref name="finalPath"/> using temp-then-rename semantics.
    /// </summary>
    public static async Task WriteAllBytesAtomicAsync(
        string finalPath,
        ReadOnlyMemory<byte> content,
        bool overwrite,
        CancellationToken cancellationToken)
    {
        var dir = Path.GetDirectoryName(finalPath)
                  ?? throw new InvalidOperationException("Invalid path.");
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, Path.GetFileName(finalPath) + ".tmp." + Guid.NewGuid().ToString("N"));
        try
        {
            await using (var fs = new FileStream(
                             tmp,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             bufferSize: 65536,
                             FileOptions.WriteThrough))
            {
                await fs.WriteAsync(content, cancellationToken);
                await fs.FlushAsync(cancellationToken);
            }

            File.Move(tmp, finalPath, overwrite);
        }
        finally
        {
            try
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
            catch
            {
                // best effort
            }
        }
    }
}
