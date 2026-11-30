namespace Ravia.Bridge;

/// <summary>Allocation-free no-op <see cref="IClipboard"/> returned when no clipboard backend is attached.</summary>
public sealed class NullClipboard : IClipboard
{
    /// <summary>Shared singleton instance.</summary>
    public static NullClipboard Instance { get; } = new();

    private NullClipboard()
    {
    }

    /// <inheritdoc />
    public bool TryReadUtf8(Span<byte> destination, out int bytesWritten)
    {
        bytesWritten = 0;
        return false;
    }

    /// <inheritdoc />
    public void WriteUtf8(ReadOnlySpan<byte> utf8)
    {
    }

    /// <inheritdoc />
    public string? GetText() => null;

    /// <inheritdoc />
    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
    }

    /// <inheritdoc />
    public bool Clear() => false;
}

/// <summary>Allocation-free fallback <see cref="IFileDialog"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedFileDialog : IFileDialog
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedFileDialog Instance { get; } = new();

    private UnsupportedFileDialog()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ValueTask<FileDialogResult> OpenAsync(
        OpenFileDialogOptions options = default,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(FileDialogResult.Cancelled);

    /// <inheritdoc />
    public ValueTask<FileDialogResult> SaveAsync(
        SaveFileDialogOptions options = default,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(FileDialogResult.Cancelled);
}

/// <summary>Allocation-free fallback <see cref="ISecureStore"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedSecureStore : ISecureStore
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedSecureStore Instance { get; } = new();

    private UnsupportedSecureStore()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ValueTask<SecureStoreResult> GetAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new SecureStoreResult(SecureStoreStatus.Unavailable, ErrorMessage: "Secure storage is not available on this host."));

    /// <inheritdoc />
    public ValueTask<SecureStoreStatus> SetAsync(
        string service,
        string account,
        string secret,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(SecureStoreStatus.Unavailable);

    /// <inheritdoc />
    public ValueTask<SecureStoreStatus> RemoveAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(SecureStoreStatus.Unavailable);
}

/// <summary>Allocation-free fallback <see cref="IShare"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedShare : IShare
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedShare Instance { get; } = new();

    private UnsupportedShare()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ValueTask<ShareResult> ShareAsync(
        ShareRequest request,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new ShareResult(ShareStatus.Unavailable, "Sharing is not available on this host."));
}

/// <summary>Allocation-free fallback <see cref="INotifications"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedNotifications : INotifications
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedNotifications Instance { get; } = new();

    private UnsupportedNotifications()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(NotificationPermissionStatus.Unavailable);

    /// <inheritdoc />
    public ValueTask<NotificationResult> ShowAsync(
        NotificationRequest request,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new NotificationResult(NotificationStatus.Unavailable, "Notifications are not available on this host."));

    /// <inheritdoc />
    public ValueTask<bool> CancelAsync(string id, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(false);
}

/// <summary>Allocation-free fallback <see cref="IMenuBar"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedMenuBar : IMenuBar
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedMenuBar Instance { get; } = new();

    private UnsupportedMenuBar()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public event Action<string>? ItemInvoked
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public void SetMenus(IReadOnlyList<MenuSection> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
    }

    /// <inheritdoc />
    public void Clear()
    {
    }
}

/// <summary>Allocation-free fallback <see cref="ITrayIcon"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedTrayIcon : ITrayIcon
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedTrayIcon Instance { get; } = new();

    private UnsupportedTrayIcon()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public bool IsVisible => false;

    /// <inheritdoc />
    public event Action? Clicked
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public event Action<string>? MenuItemInvoked
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public void SetState(in TrayIconState state)
    {
    }

    /// <inheritdoc />
    public void SetMenu(IReadOnlyList<MenuItem>? items)
    {
    }

    /// <inheritdoc />
    public void Hide()
    {
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}

/// <summary>Allocation-free fallback <see cref="IHaptics"/> for unsupported or desktop hosts.</summary>
public sealed class UnsupportedHaptics : IHaptics
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedHaptics Instance { get; } = new();

    private UnsupportedHaptics()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public bool Trigger(HapticFeedbackKind kind)
    {
        _ = kind;
        return false;
    }
}
