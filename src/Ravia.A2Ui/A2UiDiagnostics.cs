namespace Ravia.A2Ui;

/// <summary>
/// Structured A2UI v1.0 protocol, security, and runtime error codes.
/// </summary>
public enum A2UiErrorCode : byte
{
    /// <summary>No error.</summary>
    None = 0,

    /// <summary>Wire message declared a protocol version other than <c>"1.0"</c>.</summary>
    UnsupportedVersion = 1,

    /// <summary>Wire message JSON was malformed or missing a recognized envelope.</summary>
    InvalidMessage = 2,

    /// <summary>Message targeted a <c>surfaceId</c> that does not exist.</summary>
    UnknownSurface = 3,

    /// <summary>Payload violated A2UI v1.0 schema rules (missing required fields, invalid pointer, invalid type).</summary>
    SchemaViolation = 4,

    /// <summary>Function call violated the registered <see cref="A2UiAllowedCallers"/> policy.</summary>
    UnauthorizedCaller = 5,

    /// <summary>Function requires physical user activation (e.g., <c>openUrl</c>) and cannot be invoked passively or by an agent.</summary>
    UserActivationRequired = 6,

    /// <summary>Message, surface, data model, or expression exceeded configured <see cref="A2UiLimits"/>.</summary>
    ResourceLimitExceeded = 7,

    /// <summary>Referenced function or catalog was not found in the active registry.</summary>
    UnknownFunction = 8,

    /// <summary>Expression or function evaluation failed at runtime.</summary>
    ExpressionError = 9,

    /// <summary>Media or navigation URL was rejected by <see cref="A2UiUrlPolicy"/>.</summary>
    BlockedUrl = 10,
}

/// <summary>Severity level for A2UI validation results and protocol diagnostics.</summary>
public enum A2UiSeverity : byte
{
    /// <summary>Informational feedback.</summary>
    Info = 0,

    /// <summary>Non-blocking warning.</summary>
    Warning = 1,

    /// <summary>Blocking validation or protocol error.</summary>
    Error = 2,
}

/// <summary>
/// Structured diagnostic emitted when an incoming A2UI v1.0 message, function call, or mutation fails validation.
/// </summary>
/// <param name="Code">Structured error code.</param>
/// <param name="Message">Human-readable diagnostic description.</param>
/// <param name="SurfaceId">Optional target surface identifier.</param>
/// <param name="Path">Optional RFC 6901 JSON Pointer or component path.</param>
public readonly record struct A2UiProtocolError(
    A2UiErrorCode Code,
    string Message,
    string? SurfaceId = null,
    string? Path = null)
{
    /// <summary>Returns the canonical wire string code for <see cref="Code"/>.</summary>
    public string WireCode => ToWireCode(Code);

    /// <summary>Maps an <see cref="A2UiErrorCode"/> to its canonical wire string identifier.</summary>
    public static string ToWireCode(A2UiErrorCode code) => code switch
    {
        A2UiErrorCode.UnsupportedVersion => "UNSUPPORTED_VERSION",
        A2UiErrorCode.InvalidMessage => "INVALID_MESSAGE",
        A2UiErrorCode.UnknownSurface => "UNKNOWN_SURFACE",
        A2UiErrorCode.SchemaViolation => "SCHEMA_VIOLATION",
        A2UiErrorCode.UnauthorizedCaller => "UNAUTHORIZED_CALLER",
        A2UiErrorCode.UserActivationRequired => "USER_ACTIVATION_REQUIRED",
        A2UiErrorCode.ResourceLimitExceeded => "RESOURCE_LIMIT_EXCEEDED",
        A2UiErrorCode.UnknownFunction => "UNKNOWN_FUNCTION",
        A2UiErrorCode.ExpressionError => "EXPRESSION_ERROR",
        A2UiErrorCode.BlockedUrl => "BLOCKED_URL",
        _ => "NONE",
    };
}

/// <summary>
/// Non-boxing validation result returned by A2UI v1.0 validation functions (<c>required</c>, <c>regex</c>,
/// <c>length</c>, <c>numeric</c>, <c>email</c>) and coerced seamlessly in boolean logic operators.
/// </summary>
/// <param name="Valid">Whether the check passed.</param>
/// <param name="Code">Optional machine-readable validation code.</param>
/// <param name="Message">Optional validation message.</param>
/// <param name="Severity">Result severity (defaults to <see cref="A2UiSeverity.Error"/> when invalid).</param>
public readonly record struct A2UiValidationResult(
    bool Valid,
    string? Code = null,
    string? Message = null,
    A2UiSeverity Severity = A2UiSeverity.Error)
{
    /// <summary>Shared passing validation result.</summary>
    public static readonly A2UiValidationResult Pass = new(true, null, null, A2UiSeverity.Info);

    /// <summary>Creates a failing validation result.</summary>
    public static A2UiValidationResult Fail(string code, string message, A2UiSeverity severity = A2UiSeverity.Error) =>
        new(false, code, message, severity);
}
