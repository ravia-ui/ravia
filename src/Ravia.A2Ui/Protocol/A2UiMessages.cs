namespace Ravia.A2Ui;

/// <summary>Execution mode of an A2UI v1.0 component <c>Action</c>.</summary>
public enum A2UiActionKind : byte
{
    /// <summary>No action configured.</summary>
    None = 0,

    /// <summary>Dispatches a user <c>action</c> event back to the agent.</summary>
    Event = 1,

    /// <summary>Executes a renderer function locally (or dispatches <c>callAgentFunction</c> if remote).</summary>
    FunctionCall = 2,
}

/// <summary>
/// Immutable A2UI v1.0 <c>Action</c> descriptor bound to interactive components such as <c>Button</c>.
/// </summary>
public sealed class A2UiAction
{
    /// <summary>Creates an event-based <see cref="A2UiAction"/>.</summary>
    public A2UiAction(string eventName, A2UiNamedArg[]? contextArgs = null, A2UiDynamicValue userMessage = default)
    {
        Kind = A2UiActionKind.Event;
        EventName = eventName;
        ContextArgs = contextArgs ?? Array.Empty<A2UiNamedArg>();
        UserMessage = userMessage;
    }

    /// <summary>Creates a function-call <see cref="A2UiAction"/>.</summary>
    public A2UiAction(A2UiFunctionCall functionCall)
    {
        Kind = A2UiActionKind.FunctionCall;
        FunctionCall = functionCall;
        ContextArgs = Array.Empty<A2UiNamedArg>();
    }

    /// <summary>Action execution kind.</summary>
    public A2UiActionKind Kind { get; }

    /// <summary>Event name when <see cref="Kind"/> is <see cref="A2UiActionKind.Event"/>.</summary>
    public string? EventName { get; }

    /// <summary>Dynamic context key/value bindings resolved when emitting the event.</summary>
    public A2UiNamedArg[] ContextArgs { get; }

    /// <summary>Optional dynamic human-readable summary attached to the outgoing <c>action</c>.</summary>
    public A2UiDynamicValue UserMessage { get; }

    /// <summary>Target function call when <see cref="Kind"/> is <see cref="A2UiActionKind.FunctionCall"/>.</summary>
    public A2UiFunctionCall? FunctionCall { get; }
}

/// <summary>Resolved key/value pair serialized into an outgoing A2UI v1.0 message payload.</summary>
public readonly record struct A2UiResolvedProperty(string Name, A2UiValue Value);

/// <summary>Envelope discriminator for outgoing <c>renderer_to_agent</c> A2UI v1.0 client messages.</summary>
public enum A2UiClientMessageKind : byte
{
    /// <summary>User-triggered <c>action</c> event (<c>userAction</c>).</summary>
    Action = 0,

    /// <summary>Renderer-to-agent RPC invocation (<c>callAgentFunction</c>).</summary>
    CallAgentFunction = 1,

    /// <summary>Renderer response to an agent <c>callRendererFunction</c> request.</summary>
    RendererFunctionResponse = 2,

    /// <summary>Structured protocol or validation error (<c>error</c>).</summary>
    Error = 3,
}

/// <summary>
/// Outgoing A2UI v1.0 <c>renderer_to_agent</c> message emitted by <see cref="A2UiSession"/> and <see cref="A2UiSurface"/>.
/// Serialize to canonical UTF-8 JSON via <see cref="A2UiProtocolSerializer"/>.
/// </summary>
public readonly struct A2UiClientMessage
{
    /// <summary>Message envelope kind.</summary>
    public readonly A2UiClientMessageKind Kind;

    /// <summary>Target surface identifier (if applicable).</summary>
    public readonly string? SurfaceId;

    /// <summary>Source component identifier (for <see cref="A2UiClientMessageKind.Action"/>).</summary>
    public readonly string? SourceComponentId;

    /// <summary>Action name or invoked function name.</summary>
    public readonly string? Name;

    /// <summary>Optional catalog URI for <c>callAgentFunction</c>.</summary>
    public readonly string? CatalogId;

    /// <summary>Correlation identifier for bidirectional RPC calls and responses.</summary>
    public readonly string? FunctionCallId;

    /// <summary>ISO-8601 UTC timestamp for user actions.</summary>
    public readonly string? Timestamp;

    /// <summary>Optional user-facing summary message for user actions.</summary>
    public readonly string? UserMessage;

    /// <summary>Resolved key/value payload for <c>action.context</c> or <c>callAgentFunction.call.args</c>.</summary>
    public readonly A2UiResolvedProperty[]? Payload;

    /// <summary>Return value for <see cref="A2UiClientMessageKind.RendererFunctionResponse"/>.</summary>
    public readonly A2UiValue ReturnValue;

    /// <summary>Structured error for <see cref="A2UiClientMessageKind.Error"/> or failed <c>rendererFunctionResponse</c>.</summary>
    public readonly A2UiProtocolError Error;

    /// <summary>True when <see cref="Error"/> represents a non-empty failure.</summary>
    public readonly bool HasError;

    /// <summary>Optional pre-serialized UTF-8 JSON bytes of the surface <c>dataModel</c> when <c>sendDataModel</c> is enabled.</summary>
    public readonly byte[]? DataModelSnapshotUtf8;

    private A2UiClientMessage(
        A2UiClientMessageKind kind,
        string? surfaceId,
        string? sourceComponentId,
        string? name,
        string? catalogId,
        string? functionCallId,
        string? timestamp,
        string? userMessage,
        A2UiResolvedProperty[]? payload,
        in A2UiValue returnValue,
        in A2UiProtocolError error,
        bool hasError,
        byte[]? dataModelSnapshotUtf8)
    {
        Kind = kind;
        SurfaceId = surfaceId;
        SourceComponentId = sourceComponentId;
        Name = name;
        CatalogId = catalogId;
        FunctionCallId = functionCallId;
        Timestamp = timestamp;
        UserMessage = userMessage;
        Payload = payload;
        ReturnValue = returnValue;
        Error = error;
        HasError = hasError;
        DataModelSnapshotUtf8 = dataModelSnapshotUtf8;
    }

    /// <summary>Creates a canonical user <c>action</c> message.</summary>
    public static A2UiClientMessage CreateAction(
        string surfaceId,
        string sourceComponentId,
        string actionName,
        string timestamp,
        A2UiResolvedProperty[]? context,
        string? userMessage = null,
        byte[]? dataModelSnapshotUtf8 = null) =>
        new(
            A2UiClientMessageKind.Action,
            surfaceId,
            sourceComponentId,
            actionName,
            null,
            null,
            timestamp,
            userMessage,
            context,
            A2UiValue.Undefined,
            default,
            false,
            dataModelSnapshotUtf8);

    /// <summary>Creates a <c>callAgentFunction</c> RPC request message.</summary>
    public static A2UiClientMessage CreateCallAgentFunction(
        string surfaceId,
        string functionCallId,
        string functionName,
        string? catalogId,
        A2UiResolvedProperty[]? args) =>
        new(
            A2UiClientMessageKind.CallAgentFunction,
            surfaceId,
            null,
            functionName,
            catalogId,
            functionCallId,
            null,
            null,
            args,
            A2UiValue.Undefined,
            default,
            false,
            null);

    /// <summary>Creates a successful <c>rendererFunctionResponse</c> message.</summary>
    public static A2UiClientMessage CreateRendererFunctionResponse(string functionCallId, in A2UiValue returnValue) =>
        new(
            A2UiClientMessageKind.RendererFunctionResponse,
            null,
            null,
            null,
            null,
            functionCallId,
            null,
            null,
            null,
            in returnValue,
            default,
            false,
            null);

    /// <summary>Creates an error <c>rendererFunctionResponse</c> message.</summary>
    public static A2UiClientMessage CreateRendererFunctionError(string functionCallId, in A2UiProtocolError error) =>
        new(
            A2UiClientMessageKind.RendererFunctionResponse,
            error.SurfaceId,
            null,
            null,
            null,
            functionCallId,
            null,
            null,
            null,
            A2UiValue.Undefined,
            in error,
            true,
            null);

    /// <summary>Creates a standalone protocol <c>error</c> message.</summary>
    public static A2UiClientMessage CreateError(in A2UiProtocolError error) =>
        new(
            A2UiClientMessageKind.Error,
            error.SurfaceId,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            A2UiValue.Undefined,
            in error,
            true,
            null);
}

/// <summary>Result returned asynchronously when an agent responds to <c>callAgentFunction</c>.</summary>
public readonly record struct A2UiAgentFunctionResult(
    bool Succeeded,
    A2UiValue Value,
    A2UiProtocolError Error,
    string? RawJsonValue = null);

/// <summary>Transport-agnostic sink receiving outgoing A2UI v1.0 <see cref="A2UiClientMessage"/>s.</summary>
public interface IA2UiClientMessageSink
{
    /// <summary>Called synchronously when an outgoing <see cref="A2UiClientMessage"/> is produced.</summary>
    void OnClientMessage(in A2UiClientMessage message);
}
