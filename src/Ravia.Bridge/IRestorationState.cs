using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Ravia.Bridge;

/// <summary>
/// Configuration options for <see cref="IRestorationState"/> controlling inline payload caps
/// and optional desktop persistence across launches.
/// </summary>
/// <param name="MaxTotalBytes">
/// Hard maximum serialized snapshot size in bytes (clamped to <c>[4 KiB, 512 KiB]</c>; defaults to <c>128 KiB</c>
/// to prevent Android Binder <c>TransactionTooLargeException</c>).
/// </param>
/// <param name="MaxEntryBytes">
/// Hard maximum byte size of a single entry payload (clamped to <c>[256 B, MaxTotalBytes]</c>; defaults to <c>64 KiB</c>).
/// </param>
/// <param name="PersistAcrossDesktopLaunches">
/// When <c>true</c>, desktop hosts (such as macOS) persist restoration snapshots across normal app restarts.
/// Defaults to <c>false</c>.
/// </param>
public readonly record struct RestorationOptions(
    int MaxTotalBytes = RestorationOptions.DefaultMaxTotalBytes,
    int MaxEntryBytes = RestorationOptions.DefaultMaxEntryBytes,
    bool PersistAcrossDesktopLaunches = false)
{
    /// <summary>Default total snapshot cap (128 KiB).</summary>
    public const int DefaultMaxTotalBytes = 128 * 1024;

    /// <summary>Minimum allowed total snapshot cap (4 KiB).</summary>
    public const int MinTotalBytes = 4 * 1024;

    /// <summary>Maximum allowed total snapshot cap (512 KiB).</summary>
    public const int MaxAllowedTotalBytes = 512 * 1024;

    /// <summary>Default single-entry payload cap (64 KiB).</summary>
    public const int DefaultMaxEntryBytes = 64 * 1024;

    /// <summary>Minimum allowed single-entry payload cap (256 bytes).</summary>
    public const int MinEntryBytes = 256;

    /// <summary>
    /// Returns a normalized copy with <see cref="MaxTotalBytes"/> clamped to <c>[4 KiB, 512 KiB]</c>
    /// and <see cref="MaxEntryBytes"/> clamped to <c>[256 B, MaxTotalBytes]</c> (treating non-positive values as defaults).
    /// </summary>
    public RestorationOptions Normalize()
    {
        int total = MaxTotalBytes <= 0
            ? DefaultMaxTotalBytes
            : Math.Clamp(MaxTotalBytes, MinTotalBytes, MaxAllowedTotalBytes);
        int entry = MaxEntryBytes <= 0
            ? Math.Min(DefaultMaxEntryBytes, total)
            : Math.Clamp(MaxEntryBytes, MinEntryBytes, total);
        return new RestorationOptions(total, entry, PersistAcrossDesktopLaunches);
    }
}

/// <summary>Result status returned by <see cref="IRestorationWriter"/> write operations.</summary>
public enum RestorationWriteStatus : byte
{
    /// <summary>The entry was encoded and stored within the snapshot byte budget.</summary>
    Ok = 0,

    /// <summary>Writing the entry would exceed <see cref="IRestorationState.MaxTotalBytes"/>.</summary>
    QuotaExceeded = 1,

    /// <summary>The single entry payload exceeds <see cref="RestorationOptions.MaxEntryBytes"/>.</summary>
    EntryTooLarge = 2,

    /// <summary>The entry key was null, empty, whitespace, or exceeded the maximum UTF-8 key length.</summary>
    InvalidKey = 3,
}

/// <summary>
/// Zero-reflection, typed reader for a single restored state bucket.
/// </summary>
public interface IRestorationReader
{
    /// <summary>Returns <c>true</c> when an entry with <paramref name="key"/> exists in this bucket.</summary>
    bool ContainsKey(string key);

    /// <summary>Attempts to read a UTF-8 string entry for <paramref name="key"/>.</summary>
    bool TryGetString(string key, [MaybeNullWhen(false)] out string value);

    /// <summary>Attempts to read a 32-bit signed integer entry for <paramref name="key"/>.</summary>
    bool TryGetInt32(string key, out int value);

    /// <summary>Attempts to read a 64-bit signed integer entry for <paramref name="key"/>.</summary>
    bool TryGetInt64(string key, out long value);

    /// <summary>Attempts to read a 32-bit floating-point entry for <paramref name="key"/>.</summary>
    bool TryGetSingle(string key, out float value);

    /// <summary>Attempts to read a 64-bit floating-point entry for <paramref name="key"/>.</summary>
    bool TryGetDouble(string key, out double value);

    /// <summary>Attempts to read a boolean entry for <paramref name="key"/>.</summary>
    bool TryGetBoolean(string key, out bool value);

    /// <summary>Attempts to read a raw byte array entry for <paramref name="key"/>.</summary>
    bool TryGetBytes(string key, [MaybeNullWhen(false)] out byte[] value);

    /// <summary>Attempts to read a string list entry for <paramref name="key"/>.</summary>
    bool TryGetStringList(string key, [MaybeNullWhen(false)] out string[] value);
}

/// <summary>
/// Byte-bounded, zero-reflection writer supplied to restoration participants during OS save transitions.
/// </summary>
public interface IRestorationWriter
{
    /// <summary>Remaining available serialized bytes across the entire restoration snapshot.</summary>
    int RemainingBytes { get; }

    /// <summary>Stores a UTF-8 string entry under <paramref name="key"/> (<c>null</c> removes or skips the key).</summary>
    RestorationWriteStatus TrySetString(string key, string? value);

    /// <summary>Stores a 32-bit signed integer entry under <paramref name="key"/>.</summary>
    RestorationWriteStatus TrySetInt32(string key, int value);

    /// <summary>Stores a 64-bit signed integer entry under <paramref name="key"/>.</summary>
    RestorationWriteStatus TrySetInt64(string key, long value);

    /// <summary>Stores a 32-bit floating-point entry under <paramref name="key"/>.</summary>
    RestorationWriteStatus TrySetSingle(string key, float value);

    /// <summary>Stores a 64-bit floating-point entry under <paramref name="key"/>.</summary>
    RestorationWriteStatus TrySetDouble(string key, double value);

    /// <summary>Stores a boolean entry under <paramref name="key"/>.</summary>
    RestorationWriteStatus TrySetBoolean(string key, bool value);

    /// <summary>Stores a raw byte span entry under <paramref name="key"/>.</summary>
    RestorationWriteStatus TrySetBytes(string key, ReadOnlySpan<byte> value);

    /// <summary>Stores an ordered string list entry under <paramref name="key"/>.</summary>
    RestorationWriteStatus TrySetStringList(string key, IReadOnlyList<string> values);
}

/// <summary>
/// NativeAOT-safe <see cref="System.Text.Json"/> extension methods over <see cref="IRestorationWriter"/>
/// and <see cref="IRestorationReader"/> requiring explicit source-generated <see cref="JsonTypeInfo{T}"/> metadata.
/// </summary>
public static class RestorationJsonExtensions
{
    /// <summary>
    /// Serializes <paramref name="value"/> using source-generated <paramref name="typeInfo"/> and stores it
    /// as UTF-8 bytes under <paramref name="key"/> with zero runtime reflection.
    /// </summary>
    public static RestorationWriteStatus TrySetJson<T>(
        this IRestorationWriter writer,
        string key,
        T value,
        JsonTypeInfo<T> typeInfo)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(typeInfo);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
        return writer.TrySetBytes(key, bytes);
    }

    /// <summary>
    /// Deserializes a value stored by <see cref="TrySetJson{T}"/> using source-generated <paramref name="typeInfo"/>.
    /// Returns <c>false</c> cleanly if the key is missing or contains invalid JSON.
    /// </summary>
    public static bool TryGetJson<T>(
        this IRestorationReader reader,
        string key,
        JsonTypeInfo<T> typeInfo,
        [MaybeNullWhen(false)] out T value)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(typeInfo);
        if (reader.TryGetBytes(key, out byte[]? bytes))
        {
            try
            {
                T? deserialized = JsonSerializer.Deserialize(bytes, typeInfo);
                if (deserialized is not null)
                {
                    value = deserialized;
                    return true;
                }
            }
            catch (JsonException)
            {
                // Corrupt or schema-mismatched JSON degrades gracefully.
            }
        }

        value = default;
        return false;
    }
}

/// <summary>
/// Pull-on-save restoration participant invoked strictly on OS save transitions (0 B steady-state GC).
/// </summary>
public interface IRestorationParticipant
{
    /// <summary>Writes serializable state into <paramref name="writer"/>.</summary>
    void SaveState(IRestorationWriter writer);
}

/// <summary>
/// Cross-platform OS process-death state restoration service for navigation stacks, scroll offsets,
/// and form drafts. Runs strictly on mount (<see cref="TryConsumeBucket"/>) and OS save transitions
/// (<see cref="CaptureSnapshot"/>), allocating 0 bytes on steady-state render, scroll, and input frames.
/// </summary>
public interface IRestorationState
{
    /// <summary>True when state restoration persistence is active on the current host.</summary>
    bool IsSupported { get; }

    /// <summary>True while at least one unconsumed restored bucket remains available.</summary>
    bool HasRestoredState { get; }

    /// <summary>Hard maximum serialized snapshot size in bytes.</summary>
    int MaxTotalBytes { get; }

    /// <summary>Non-destructive check for whether an unconsumed restored bucket exists for <paramref name="bucketId"/>.</summary>
    bool ContainsBucket(string bucketId);

    /// <summary>
    /// Primary one-shot restore API: consumes and removes the restored bucket for <paramref name="bucketId"/>
    /// on first read so subsequent mounts in the same live session never replay stale cold-boot drafts.
    /// </summary>
    bool TryConsumeBucket(string bucketId, [MaybeNullWhen(false)] out IRestorationReader reader);

    /// <summary>
    /// Non-destructive bucket inspection for diagnostics or explicit multi-reader opt-in.
    /// Prefer <see cref="TryConsumeBucket"/> inside component <c>OnInitialized()</c>.
    /// </summary>
    bool TryGetBucket(string bucketId, [MaybeNullWhen(false)] out IRestorationReader reader);

    /// <summary>
    /// Registers a pull-on-save delegate for <paramref name="bucketId"/> invoked strictly during OS save transitions.
    /// Dispose the returned handle in <c>OnUnmount()</c> to unregister.
    /// </summary>
    IDisposable RegisterParticipant(string bucketId, Action<IRestorationWriter> onSave);

    /// <summary>
    /// Registers a pull-on-save <see cref="IRestorationParticipant"/> for <paramref name="bucketId"/>.
    /// Dispose the returned handle in <c>OnUnmount()</c> to unregister.
    /// </summary>
    IDisposable RegisterParticipant(string bucketId, IRestorationParticipant participant);

    /// <summary>
    /// Invokes all registered participants into a byte-bounded <c>"RVRS"</c> binary snapshot,
    /// isolating per-participant exceptions.
    /// </summary>
    byte[] CaptureSnapshot();

    /// <summary>Clears all in-memory restored buckets and instructs the host to delete any persisted snapshot.</summary>
    void Clear();

    /// <summary>Raised after <see cref="CaptureSnapshot"/> completes.</summary>
    event Action? StateSaved;
}

/// <summary>
/// Platform-neutral host extension source bridging OS persistence hooks (iOS <c>UIScene</c> / Application Support,
/// Android <c>Activity.OnSaveInstanceState</c> <c>Bundle</c>, or desktop file persistence) into
/// <see cref="HostRestorationState"/> without cross-host assembly dependencies.
/// </summary>
public interface IRestorationHostSource
{
    /// <summary>True when the host supports persisting and restoring state snapshots.</summary>
    bool IsSupported { get; }

    /// <summary>Normalized restoration options configured by the host (defaults to 128 KiB total / 64 KiB entry).</summary>
    RestorationOptions Options => default(RestorationOptions).Normalize();

    /// <summary>
    /// Extracts the initial cold-launch snapshot bytes captured from the OS, returning <c>null</c>
    /// when starting a fresh session.
    /// </summary>
    byte[]? TakeInitialSnapshot();

    /// <summary>
    /// Registers the snapshot capture callback invoked by the host when the OS requests state preservation.
    /// </summary>
    IDisposable RegisterSaveHandler(Func<byte[]?> captureSnapshot);

    /// <summary>Deletes any persisted OS restoration state (called by <see cref="IRestorationState.Clear"/>).</summary>
    void ClearPersistedSnapshot();
}
