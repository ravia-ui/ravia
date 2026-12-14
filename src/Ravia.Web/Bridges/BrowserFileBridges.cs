using System.Text;
using Ravia.Bridge;

namespace Ravia.Web.Bridges;

/// <summary>Configuration options for <see cref="BrowserFileDialog"/>.</summary>
/// <param name="AllowBlobSaveFallback">
/// When <c>true</c> (default), browsers lacking <c>window.showSaveFilePicker</c> return a virtual
/// <c>ravia-file://blob-save/...</c> handle that triggers a <c>Blob</c> download when written via
/// <see cref="IBrowserFileHandleStore.WriteBytesAsync"/>.
/// </param>
public readonly record struct BrowserFileDialogOptions(
    bool AllowBlobSaveFallback = true)
{
    /// <summary>Creates default file dialog options with <see cref="AllowBlobSaveFallback"/> enabled.</summary>
    public BrowserFileDialogOptions()
        : this(AllowBlobSaveFallback: true)
    {
    }
}

/// <summary>
/// Thread-safe, bounded FIFO-LRU <see cref="IBrowserFileHandleStore"/> retaining at most
/// <see cref="DefaultMaxRetainedHandles"/> virtual browser file handles (<c>ravia-file://...</c>)
/// and releasing evicted or disposed handles in JS so browser <c>File</c>/<c>FileSystemFileHandle</c>
/// objects never leak.
/// </summary>
public sealed class BrowserFileHandleStore : IBrowserFileHandleStore
{
    /// <summary>Default cap on retained browser file handles (64).</summary>
    public const int DefaultMaxRetainedHandles = 64;

    private readonly Lock _lock = new();
    private readonly IBrowserFileInterop _interop;
    private readonly LinkedList<string> _lruOrder = new();
    private readonly Dictionary<string, LinkedListNode<string>> _nodes = new(StringComparer.Ordinal);
    private readonly int _maxHandles;
    private bool _disposed;

    /// <summary>Creates a <see cref="BrowserFileHandleStore"/> backed by <paramref name="interop"/>.</summary>
    public BrowserFileHandleStore(IBrowserFileInterop interop, int maxRetainedHandles = DefaultMaxRetainedHandles)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _maxHandles = Math.Clamp(maxRetainedHandles, 1, 1024);
    }

    /// <inheritdoc />
    public int RetainedHandleCount
    {
        get
        {
            lock (_lock)
            {
                return _nodes.Count;
            }
        }
    }

    /// <inheritdoc />
    public int MaxRetainedHandles => _maxHandles;

    /// <summary>Registers <paramref name="virtualPath"/> in the bounded LRU table, evicting the oldest handle if full.</summary>
    internal void Track(string virtualPath)
    {
        if (string.IsNullOrWhiteSpace(virtualPath))
        {
            return;
        }

        string? evicted = null;
        bool releaseImmediately = false;
        lock (_lock)
        {
            if (_disposed)
            {
                releaseImmediately = true;
            }
            else if (_nodes.TryGetValue(virtualPath, out LinkedListNode<string>? existing))
            {
                _lruOrder.Remove(existing);
                _lruOrder.AddLast(existing);
                return;
            }
            else
            {
                LinkedListNode<string> node = _lruOrder.AddLast(virtualPath);
                _nodes[virtualPath] = node;

                if (_nodes.Count > _maxHandles && _lruOrder.First is LinkedListNode<string> oldest)
                {
                    evicted = oldest.Value;
                    _lruOrder.RemoveFirst();
                    _ = _nodes.Remove(evicted);
                }
            }
        }

        if (releaseImmediately)
        {
            _interop.ReleaseVirtualFile(virtualPath);
            return;
        }

        if (evicted is not null)
        {
            _interop.ReleaseVirtualFile(evicted);
        }
    }

    /// <inheritdoc />
    public ValueTask<byte[]?> ReadBytesAsync(string virtualPath, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || string.IsNullOrWhiteSpace(virtualPath))
        {
            return ValueTask.FromResult<byte[]?>(null);
        }

        lock (_lock)
        {
            if (_disposed || !_nodes.ContainsKey(virtualPath))
            {
                return ValueTask.FromResult<byte[]?>(null);
            }
        }

        return _interop.ReadVirtualFileAsync(virtualPath);
    }

    /// <inheritdoc />
    public ValueTask<bool> WriteBytesAsync(
        string virtualPath,
        ReadOnlyMemory<byte> content,
        string mimeType = "application/octet-stream",
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || string.IsNullOrWhiteSpace(virtualPath))
        {
            return ValueTask.FromResult(false);
        }

        lock (_lock)
        {
            if (_disposed || !_nodes.ContainsKey(virtualPath))
            {
                return ValueTask.FromResult(false);
            }
        }

        return _interop.WriteVirtualFileAsync(virtualPath, content, string.IsNullOrWhiteSpace(mimeType) ? "application/octet-stream" : mimeType);
    }

    /// <inheritdoc />
    public bool Release(string virtualPath)
    {
        if (string.IsNullOrWhiteSpace(virtualPath))
        {
            return false;
        }

        bool removed;
        lock (_lock)
        {
            if (_nodes.Remove(virtualPath, out LinkedListNode<string>? node))
            {
                _lruOrder.Remove(node);
                removed = true;
            }
            else
            {
                removed = false;
            }
        }

        if (removed)
        {
            _interop.ReleaseVirtualFile(virtualPath);
        }

        return removed;
    }

    /// <inheritdoc />
    public void ReleaseAll()
    {
        string[] snapshot;
        lock (_lock)
        {
            if (_nodes.Count == 0)
            {
                return;
            }

            snapshot = new string[_nodes.Count];
            int idx = 0;
            foreach (string path in _lruOrder)
            {
                snapshot[idx++] = path;
            }

            _lruOrder.Clear();
            _nodes.Clear();
        }

        for (int i = 0; i < snapshot.Length; i++)
        {
            _interop.ReleaseVirtualFile(snapshot[i]);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        ReleaseAll();
    }
}

/// <summary>
/// Browser <see cref="IFileDialog"/> supporting the File System Access API
/// (<c>showOpenFilePicker</c>, <c>showSaveFilePicker</c>, <c>showDirectoryPicker</c>) with automatic
/// fallback to a module-retained <c>&lt;input type="file"&gt;</c> and <c>Blob</c> download save handles
/// managed through a shared <see cref="BrowserFileHandleStore"/>.
/// </summary>
public sealed class BrowserFileDialog : IFileDialog
{
    private readonly IBrowserFileInterop _interop;
    private readonly BrowserFileHandleStore _handleStore;
    private readonly BrowserFileDialogOptions _options;

    /// <summary>Creates a <see cref="BrowserFileDialog"/> backed by <paramref name="interop"/>.</summary>
    public BrowserFileDialog(IBrowserInteropBridge interop)
        : this(interop, new BrowserFileHandleStore(interop), options: null)
    {
    }

    /// <summary>
    /// Creates a <see cref="BrowserFileDialog"/> sharing <paramref name="handleStore"/> with
    /// <see cref="IBrowserFileHandleStore"/> so returned virtual paths resolve cleanly for read/write and disposal.
    /// </summary>
    public BrowserFileDialog(
        IBrowserFileInterop interop,
        BrowserFileHandleStore handleStore,
        BrowserFileDialogOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(interop);
        ArgumentNullException.ThrowIfNull(handleStore);
        _interop = interop;
        _handleStore = handleStore;
        _options = options ?? new BrowserFileDialogOptions();
    }

    /// <summary>Shared virtual handle store backing paths returned by this dialog.</summary>
    public IBrowserFileHandleStore HandleStore => _handleStore;

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public bool CanSave => _interop.CanSaveFile;

    /// <inheritdoc />
    public async ValueTask<FileDialogResult> OpenAsync(
        OpenFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !_interop.IsSupported)
        {
            return FileDialogResult.Cancelled;
        }

        bool chooseFiles = options.CanChooseFiles || !options.CanChooseDirectories;
        string? accept = BuildAcceptString(options.Filters);
        int opId = BrowserOperationIds.Next();
        using CancellationTokenRegistration cancelReg = cancellationToken.UnsafeRegister(
            static state =>
            {
                (IBrowserFileInterop interop, int id) = ((IBrowserFileInterop, int))state!;
                interop.CancelPendingOperation(id);
            },
            (_interop, opId));

        string[] files = await _interop.OpenFilePickerExAsync(
            opId,
            options.AllowMultiple,
            options.CanChooseDirectories,
            chooseFiles,
            accept).ConfigureAwait(false);

        if (cancellationToken.IsCancellationRequested)
        {
            for (int i = 0; i < files.Length; i++)
            {
                if (files[i].StartsWith("ravia-file://", StringComparison.Ordinal))
                {
                    _interop.ReleaseVirtualFile(files[i]);
                }
            }

            return FileDialogResult.Cancelled;
        }

        if (files.Length == 0)
        {
            return FileDialogResult.Cancelled;
        }

        for (int i = 0; i < files.Length; i++)
        {
            if (files[i].StartsWith("ravia-file://", StringComparison.Ordinal))
            {
                _handleStore.Track(files[i]);
            }
        }

        return FileDialogResult.Selected(files);
    }

    /// <inheritdoc />
    public async ValueTask<FileDialogResult> SaveAsync(
        SaveFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !_interop.IsSupported || !_interop.CanSaveFile)
        {
            return FileDialogResult.Cancelled;
        }

        string? accept = BuildAcceptString(options.Filters);
        int opId = BrowserOperationIds.Next();
        using CancellationTokenRegistration cancelReg = cancellationToken.UnsafeRegister(
            static state =>
            {
                (IBrowserFileInterop interop, int id) = ((IBrowserFileInterop, int))state!;
                interop.CancelPendingOperation(id);
            },
            (_interop, opId));

        string? path = await _interop.SaveFilePickerAsync(
            opId,
            options.DefaultFileName,
            accept,
            _options.AllowBlobSaveFallback).ConfigureAwait(false);

        if (cancellationToken.IsCancellationRequested)
        {
            if (!string.IsNullOrWhiteSpace(path) && path.StartsWith("ravia-file://", StringComparison.Ordinal))
            {
                _interop.ReleaseVirtualFile(path);
            }

            return FileDialogResult.Cancelled;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return FileDialogResult.Cancelled;
        }

        if (path.StartsWith("ravia-file://", StringComparison.Ordinal))
        {
            _handleStore.Track(path);
        }

        return FileDialogResult.Selected(path);
    }

    /// <summary>Builds a normalized comma-separated browser <c>accept</c> extension list in C#.</summary>
    public static string? BuildAcceptString(FileFilter[]? filters)
    {
        if (filters is null || filters.Length == 0)
        {
            return null;
        }

        var sb = new StringBuilder();
        for (int i = 0; i < filters.Length; i++)
        {
            string[] exts = filters[i].Extensions;
            if (exts is null)
            {
                continue;
            }

            for (int j = 0; j < exts.Length; j++)
            {
                string ext = exts[j];
                if (string.IsNullOrWhiteSpace(ext))
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.Append(',');
                }

                if (!ext.StartsWith('.'))
                {
                    sb.Append('.');
                }

                sb.Append(ext);
            }
        }

        return sb.Length == 0 ? null : sb.ToString();
    }
}
