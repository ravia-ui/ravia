using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Ravia.Maps;

/// <summary>
/// Bounded LRU on-disk slippy tile cache storing validated tiles at
/// <c>{root}/{sanitizedNs}/{z}/{x}/{y}_{scale}x.tile</c> with atomic temp-file renames and
/// zero-LOH reads straight into <see cref="UnmanagedByteBuffer"/>.
/// </summary>
public sealed class DiskMapTileCache : IMapTileCache
{
    /// <summary>Default disk cache cap (<c>128 MiB</c>).</summary>
    public const long DefaultMaxDiskBytes = 128L * 1024 * 1024;

    private const int ChunkSize = 16 * 1024;
    private readonly string _rootDirectory;
    private readonly long _maxBytes;
    private readonly Lock _pruneLock = new();
    private long _trackedBytes = -1;

    /// <summary>Creates a bounded LRU <see cref="DiskMapTileCache"/> rooted at <paramref name="directory"/>.</summary>
    public DiskMapTileCache(string? directory = null, long maxBytes = DefaultMaxDiskBytes)
    {
        _rootDirectory = string.IsNullOrWhiteSpace(directory)
            ? Path.Combine(Path.GetTempPath(), "ravia-map-tiles")
            : Path.GetFullPath(directory);
        _maxBytes = Math.Max(256 * 1024L, maxBytes);
    }

    /// <summary>Root directory where cached tile files are stored.</summary>
    public string CacheDirectory => _rootDirectory;

    /// <summary>Maximum byte budget enforced by LRU pruning.</summary>
    public long MaxBytes => _maxBytes;

    /// <summary>Sanitizes <paramref name="cacheNamespace"/> into a traversal-safe single path segment.</summary>
    public static string SanitizeNamespace(string cacheNamespace)
    {
        if (string.IsNullOrWhiteSpace(cacheNamespace))
        {
            return "default";
        }

        bool safe = cacheNamespace.Length <= 48;
        if (safe)
        {
            for (int i = 0; i < cacheNamespace.Length; i++)
            {
                char c = cacheNamespace[i];
                if (!((c >= 'a' && c <= 'z') ||
                      (c >= 'A' && c <= 'Z') ||
                      (c >= '0' && c <= '9') ||
                      c == '-' ||
                      c == '_'))
                {
                    safe = false;
                    break;
                }
            }
        }

        if (safe)
        {
            return cacheNamespace;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(cacheNamespace));
        return "ns_" + Convert.ToHexStringLower(hash.AsSpan(0, 12));
    }

    /// <summary>Computes the deterministic canonical cache path for (<paramref name="cacheNamespace"/>, <paramref name="key"/>).</summary>
    public string GetTilePath(string cacheNamespace, MapTileKey key)
    {
        string ns = SanitizeNamespace(cacheNamespace);
        string zDir = Math.Max(0, key.Z).ToString(CultureInfo.InvariantCulture);
        string xDir = Math.Max(0, key.X).ToString(CultureInfo.InvariantCulture);
        string fileName = string.Create(
            CultureInfo.InvariantCulture,
            $"{Math.Max(0, key.Y)}_{Math.Max((byte)1, key.ScaleFactor)}x.tile");
        return Path.Combine(_rootDirectory, ns, zDir, xDir, fileName);
    }

    /// <inheritdoc />
    public async ValueTask<UnmanagedByteBuffer?> TryReadAsync(
        string cacheNamespace,
        MapTileKey key,
        int maxBytes,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string path = GetTilePath(cacheNamespace, key);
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

            TouchLruBestEffort(path);
            return buffer;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            buffer.Dispose();
            throw;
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

    /// <inheritdoc />
    public UnmanagedByteBuffer? TryReadSync(string cacheNamespace, MapTileKey key, int maxBytes)
    {
        string path = GetTilePath(cacheNamespace, key);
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
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, ChunkSize);
            while (true)
            {
                int read = stream.Read(chunk, 0, ChunkSize);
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

            TouchLruBestEffort(path);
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

    /// <inheritdoc />
    public void TryWrite(string cacheNamespace, MapTileKey key, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty || data.Length > _maxBytes)
        {
            return;
        }

        try
        {
            string target = GetTilePath(cacheNamespace, key);
            string? dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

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

            bool needsPrune;
            lock (_pruneLock)
            {
                if (_trackedBytes < 0)
                {
                    needsPrune = true;
                }
                else
                {
                    _trackedBytes += data.Length;
                    needsPrune = _trackedBytes > _maxBytes;
                }
            }

            if (needsPrune)
            {
                PruneIfOverBudget();
            }
        }
        catch
        {
            // Best-effort disk cache: never fail tile display on filesystem permission/quota errors.
        }
    }

    /// <summary>Evicts oldest-modified <c>*.tile</c> files until total cache size is at or below <see cref="MaxBytes"/>.</summary>
    public void PruneIfOverBudget()
    {
        lock (_pruneLock)
        {
            if (!Directory.Exists(_rootDirectory))
            {
                _trackedBytes = 0;
                return;
            }

            string[] files = Directory.GetFiles(_rootDirectory, "*.tile", SearchOption.AllDirectories);
            if (files.Length == 0)
            {
                _trackedBytes = 0;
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
                _trackedBytes = total;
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

            _trackedBytes = Math.Max(0, total);
        }
    }

    private static void TouchLruBestEffort(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch
        {
            // Best-effort LRU timestamp update.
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
