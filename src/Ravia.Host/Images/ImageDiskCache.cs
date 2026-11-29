using System.Buffers;
using System.Security.Cryptography;
using System.Text;

namespace Ravia.Host;

/// <summary>
/// Bounded LRU on-disk cache for remote HTTP(S) image payloads using SHA-256 filenames,
/// atomic temp-file renames, and zero-LOH reads directly into <see cref="UnmanagedByteBuffer"/>.
/// </summary>
public sealed class ImageDiskCache
{
    /// <summary>Default disk cache cap (<c>64 MiB</c>).</summary>
    public const long DefaultMaxDiskBytes = 64L * 1024 * 1024;

    private const int ChunkSize = 16 * 1024;
    private readonly string _directory;
    private readonly long _maxBytes;
    private readonly Lock _pruneLock = new();

    /// <summary>Creates a bounded disk cache rooted at <paramref name="directory"/>.</summary>
    public ImageDiskCache(string? directory = null, long maxBytes = DefaultMaxDiskBytes)
    {
        _directory = string.IsNullOrWhiteSpace(directory)
            ? Path.Combine(Path.GetTempPath(), "ravia-image-cache")
            : directory;
        _maxBytes = Math.Max(256 * 1024L, maxBytes);
    }

    /// <summary>Cache root directory path.</summary>
    public string CacheDirectory => _directory;

    /// <summary>Computes the deterministic SHA-256 cache file path for <paramref name="uri"/>.</summary>
    public string GetEntryPath(string uri)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(uri));
        string hex = Convert.ToHexStringLower(hash);
        return Path.Combine(_directory, hex + ".bin");
    }

    /// <summary>Reads a cached entry directly into a zero-LOH <see cref="UnmanagedByteBuffer"/> if present.</summary>
    public async ValueTask<UnmanagedByteBuffer?> TryReadAsync(string uri, int maxBytes, CancellationToken ct)
    {
        string path = GetEntryPath(uri);
        if (!File.Exists(path))
        {
            return null;
        }

        FileInfo info = new(path);
        if (info.Length <= 0 || info.Length > maxBytes)
        {
            return null;
        }

        var buffer = new UnmanagedByteBuffer((int)info.Length);
        byte[] chunk = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                ChunkSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            while (true)
            {
                int read = await stream.ReadAsync(chunk.AsMemory(0, ChunkSize), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                if (!buffer.TryAppend(chunk.AsSpan(0, read), maxBytes))
                {
                    buffer.Dispose();
                    return null;
                }
            }

            if (buffer.Length == 0)
            {
                buffer.Dispose();
                return null;
            }

            try
            {
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            }
            catch
            {
                // Best-effort LRU timestamp touch.
            }

            return buffer;
        }
        catch
        {
            buffer.Dispose();
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    /// <summary>Atomically writes <paramref name="data"/> into the cache and enforces the LRU byte cap.</summary>
    public void TryWrite(string uri, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty || data.Length > _maxBytes)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_directory);
            string target = GetEntryPath(uri);
            string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, ChunkSize))
                {
                    fs.Write(data);
                }

                File.Move(temp, target, overwrite: true);
            }
            catch
            {
                TryDeleteFile(temp);
                return;
            }

            PruneIfOverBudget();
        }
        catch
        {
            // Disk cache is best-effort; never fail an image fetch on filesystem permission/quota errors.
        }
    }

    /// <summary>Evicts oldest-modified cache files until total size is at or below the byte cap.</summary>
    public void PruneIfOverBudget()
    {
        lock (_pruneLock)
        {
            if (!Directory.Exists(_directory))
            {
                return;
            }

            string[] files = Directory.GetFiles(_directory, "*.bin");
            if (files.Length == 0)
            {
                return;
            }

            var entries = new List<(string Path, long Length, DateTime LastWriteUtc)>(files.Length);
            long total = 0;
            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    var fi = new FileInfo(files[i]);
                    if (fi.Exists)
                    {
                        entries.Add((fi.FullName, fi.Length, fi.LastWriteTimeUtc));
                        total += fi.Length;
                    }
                }
                catch
                {
                    // Skip vanished files.
                }
            }

            if (total <= _maxBytes)
            {
                return;
            }

            entries.Sort(static (a, b) => a.LastWriteUtc.CompareTo(b.LastWriteUtc));
            for (int i = 0; i < entries.Count && total > _maxBytes; i++)
            {
                if (TryDeleteFile(entries[i].Path))
                {
                    total -= entries[i].Length;
                }
            }
        }
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
        }
        catch
        {
            // Ignore transient locks.
        }

        return false;
    }
}
