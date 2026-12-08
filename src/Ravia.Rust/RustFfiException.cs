using System.Text;

namespace Ravia.Rust;

/// <summary>
/// Structured exception raised when a Rust C-ABI entrypoint returns a non-zero <see cref="RustFfiStatus"/> code.
/// </summary>
public sealed class RustFfiException : Exception
{
    /// <summary>
    /// Initializes a new <see cref="RustFfiException"/> for a failed native FFI call.
    /// </summary>
    /// <param name="rawCode">The raw integer status code returned by the Rust FFI function.</param>
    /// <param name="operation">The logical name of the failed native operation.</param>
    /// <param name="detail">Optional human-readable diagnostic detail decoded from Rust.</param>
    public RustFfiException(int rawCode, string operation, string? detail = null)
        : base(FormatMessage(MapStatus(rawCode), rawCode, operation, detail))
    {
        ArgumentException.ThrowIfNullOrEmpty(operation);
        RawCode = rawCode;
        Status = MapStatus(rawCode);
        Operation = operation;
    }

    /// <summary>Gets the mapped <see cref="RustFfiStatus"/> for <see cref="RawCode"/>.</summary>
    public RustFfiStatus Status { get; }

    /// <summary>Gets the raw integer status code returned across the C ABI.</summary>
    public int RawCode { get; }

    /// <summary>Gets the name of the native operation that failed.</summary>
    public string Operation { get; }

    /// <summary>
    /// Maps a raw integer C-ABI status code to a known <see cref="RustFfiStatus"/> value,
    /// collapsing unrecognized non-zero codes to <see cref="RustFfiStatus.InternalError"/>.
    /// </summary>
    public static RustFfiStatus MapStatus(int rawCode) => rawCode switch
    {
        (int)RustFfiStatus.Ok => RustFfiStatus.Ok,
        (int)RustFfiStatus.InvalidArgument => RustFfiStatus.InvalidArgument,
        (int)RustFfiStatus.NullPointer => RustFfiStatus.NullPointer,
        (int)RustFfiStatus.OutOfMemory => RustFfiStatus.OutOfMemory,
        (int)RustFfiStatus.InvalidUtf8 => RustFfiStatus.InvalidUtf8,
        (int)RustFfiStatus.InvalidHandle => RustFfiStatus.InvalidHandle,
        (int)RustFfiStatus.NotFound => RustFfiStatus.NotFound,
        (int)RustFfiStatus.Stale => RustFfiStatus.Stale,
        (int)RustFfiStatus.InvalidState => RustFfiStatus.InvalidState,
        (int)RustFfiStatus.BufferTooSmall => RustFfiStatus.BufferTooSmall,
        (int)RustFfiStatus.Refused => RustFfiStatus.Refused,
        (int)RustFfiStatus.Cancelled => RustFfiStatus.Cancelled,
        (int)RustFfiStatus.Busy => RustFfiStatus.Busy,
        (int)RustFfiStatus.IoError => RustFfiStatus.IoError,
        (int)RustFfiStatus.Unsupported => RustFfiStatus.Unsupported,
        (int)RustFfiStatus.InternalError => RustFfiStatus.InternalError,
        (int)RustFfiStatus.Panic => RustFfiStatus.Panic,
        _ => RustFfiStatus.InternalError,
    };

    /// <summary>
    /// Throws a <see cref="RustFfiException"/> when <paramref name="code"/> is non-zero.
    /// Allocates 0 bytes on the success path (<paramref name="code"/> == 0).
    /// </summary>
    public static void ThrowIfError(int code, string operation)
    {
        if (code != (int)RustFfiStatus.Ok)
        {
            throw new RustFfiException(code, operation);
        }
    }

    /// <summary>
    /// Throws a <see cref="RustFfiException"/> with a UTF-8 detail payload when <paramref name="code"/> is non-zero.
    /// Allocates 0 bytes on the success path (<paramref name="code"/> == 0).
    /// </summary>
    public static void ThrowIfError(int code, string operation, ReadOnlySpan<byte> utf8Detail)
    {
        if (code != (int)RustFfiStatus.Ok)
        {
            string? detail = utf8Detail.IsEmpty ? null : Encoding.UTF8.GetString(utf8Detail);
            throw new RustFfiException(code, operation, detail);
        }
    }

    private static string FormatMessage(RustFfiStatus status, int rawCode, string operation, string? detail) =>
        string.IsNullOrEmpty(detail)
            ? $"Rust FFI call '{operation}' failed with {status} (code {rawCode})."
            : $"Rust FFI call '{operation}' failed with {status} (code {rawCode}): {detail}";
}
