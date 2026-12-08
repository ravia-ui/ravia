namespace Ravia.Rust;

/// <summary>
/// Standardized C-ABI status codes shared across Ravia's Rust hot-path FFI shims and C# callers.
/// </summary>
public enum RustFfiStatus
{
    /// <summary>The native FFI call succeeded.</summary>
    Ok = 0,

    /// <summary>One or more input arguments were outside their valid domain.</summary>
    InvalidArgument = 1,

    /// <summary>A required native pointer argument was null.</summary>
    NullPointer = 2,

    /// <summary>The native allocator could not satisfy a memory request.</summary>
    OutOfMemory = 3,

    /// <summary>An input byte slice was not valid UTF-8.</summary>
    InvalidUtf8 = 4,

    /// <summary>The supplied opaque handle or token was invalid or already closed.</summary>
    InvalidHandle = 5,

    /// <summary>The requested item or resource does not exist.</summary>
    NotFound = 6,

    /// <summary>The requested generation or version is stale.</summary>
    Stale = 7,

    /// <summary>The native object is not in a state that permits the requested operation.</summary>
    InvalidState = 8,

    /// <summary>The caller-provided output buffer was too small.</summary>
    BufferTooSmall = 9,

    /// <summary>The native engine refused the operation due to a validation or policy rule.</summary>
    Refused = 10,

    /// <summary>The operation was cancelled before completion.</summary>
    Cancelled = 11,

    /// <summary>The target resource is busy or temporarily locked.</summary>
    Busy = 12,

    /// <summary>An underlying filesystem or I/O error occurred.</summary>
    IoError = 13,

    /// <summary>The requested capability is not supported on this platform or build.</summary>
    Unsupported = 14,

    /// <summary>An unexpected internal native error or poisoned lock occurred.</summary>
    InternalError = 15,

    /// <summary>A Rust panic was caught at the <c>extern "C"</c> FFI boundary via <c>catch_unwind</c>.</summary>
    Panic = 255,
}
