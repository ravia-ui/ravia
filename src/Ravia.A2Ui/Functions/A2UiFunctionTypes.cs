namespace Ravia.A2Ui;

/// <summary>Declares which side(s) are permitted to invoke a registered A2UI v1.0 function.</summary>
public enum A2UiAllowedCallers : byte
{
    /// <summary>Only the local renderer may invoke this function (rejected on <c>callRendererFunction</c> from agent if agent-only, and rejected on <c>callAgentFunction</c>).</summary>
    RendererOnly = 0,

    /// <summary>Only the remote agent hosts/executes this function (rejected when invoked locally on renderer).</summary>
    AgentOnly = 1,

    /// <summary>Both the renderer and agent (via <c>callRendererFunction</c>) may invoke this function.</summary>
    RendererOrAgent = 2,
}

/// <summary>Identifies the execution origin of a function invocation for security enforcement.</summary>
public enum A2UiInvocationOrigin : byte
{
    /// <summary>Passive expression evaluation during property binding or <c>@checks</c> (no user activation).</summary>
    PassiveExpression = 0,

    /// <summary>Physical user gesture on the renderer (e.g., clicking a <c>Button</c> or Markdown link).</summary>
    UserGesture = 1,

    /// <summary>Agent-initiated <c>callRendererFunction</c> RPC (never carries user activation).</summary>
    AgentRpc = 2,
}

/// <summary>
/// Metadata describing a registered A2UI v1.0 function for security checks and JSON Schema catalog manifest generation.
/// </summary>
public readonly record struct A2UiFunctionMetadata(
    string Name,
    string CatalogId,
    A2UiAllowedCallers AllowedCallers,
    bool RequiresUserActivation,
    string? Description = null,
    string? ReturnType = null);

/// <summary>
/// Non-boxing result of evaluating an A2UI v1.0 function call.
/// </summary>
public readonly struct A2UiFunctionResult
{
    /// <summary>True when evaluation failed with <see cref="Error"/>.</summary>
    public readonly bool HasError;

    /// <summary>True when the function returned a structured <see cref="A2UiValidationResult"/>.</summary>
    public readonly bool IsValidationResult;

    /// <summary>Scalar or container result value.</summary>
    public readonly A2UiValue Value;

    /// <summary>Structured validation result when <see cref="IsValidationResult"/> is <c>true</c>.</summary>
    public readonly A2UiValidationResult Validation;

    /// <summary>Protocol or runtime error when <see cref="HasError"/> is <c>true</c>.</summary>
    public readonly A2UiProtocolError Error;

    private A2UiFunctionResult(
        bool hasError,
        bool isValidationResult,
        in A2UiValue value,
        in A2UiValidationResult validation,
        in A2UiProtocolError error)
    {
        HasError = hasError;
        IsValidationResult = isValidationResult;
        Value = value;
        Validation = validation;
        Error = error;
    }

    /// <summary>Creates a value result.</summary>
    public static A2UiFunctionResult FromValue(in A2UiValue value) =>
        new(false, false, in value, default, default);

    /// <summary>Creates a validation result (automatically coerces <see cref="Value"/> to its boolean validity).</summary>
    public static A2UiFunctionResult FromValidation(in A2UiValidationResult validation) =>
        new(false, true, A2UiValue.FromBool(validation.Valid), in validation, default);

    /// <summary>Creates an error result.</summary>
    public static A2UiFunctionResult FromError(in A2UiProtocolError error) =>
        new(true, false, A2UiValue.Undefined, default, in error);

    /// <summary>Coerces this result to a boolean (honoring <see cref="A2UiValidationResult.Valid"/> seamlessly).</summary>
    public bool ToBoolean(A2UiDataModel? model = null)
    {
        if (HasError)
        {
            return false;
        }

        return IsValidationResult ? Validation.Valid : Value.ToBoolean(model);
    }
}

/// <summary>
/// Stack-passed evaluation context supplied to <see cref="IA2UiFunction.Invoke"/> without heap allocations.
/// </summary>
public readonly ref struct A2UiEvalContext
{
    /// <summary>Creates an <see cref="A2UiEvalContext"/>.</summary>
    public A2UiEvalContext(
        A2UiDataModel dataModel,
        A2UiFunctionRegistry functions,
        A2UiLimits limits,
        A2UiSurfaceOptions options,
        string? scopePrefix,
        A2UiInvocationOrigin origin,
        int callDepth)
    {
        DataModel = dataModel;
        Functions = functions;
        Limits = limits;
        Options = options;
        ScopePrefix = scopePrefix;
        Origin = origin;
        CallDepth = callDepth;
    }

    /// <summary>Active surface data model.</summary>
    public A2UiDataModel DataModel { get; }

    /// <summary>Active function registry.</summary>
    public A2UiFunctionRegistry Functions { get; }

    /// <summary>Active resource/security limits.</summary>
    public A2UiLimits Limits { get; }

    /// <summary>Active surface host options (URL policy, <c>OpenUrlHandler</c>).</summary>
    public A2UiSurfaceOptions Options { get; }

    /// <summary>Optional active template scope prefix (e.g. <c>"/items/0"</c>).</summary>
    public string? ScopePrefix { get; }

    /// <summary>Origin of this invocation for <c>allowedCallers</c> and <c>requiresUserActivation</c> checks.</summary>
    public A2UiInvocationOrigin Origin { get; }

    /// <summary>Current nested <c>@call</c> recursion depth.</summary>
    public int CallDepth { get; }

    /// <summary>Evaluates a named argument expression from <paramref name="args"/>.</summary>
    public A2UiFunctionResult EvaluateArg(A2UiNamedArg[] args, string name)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i].Name, name, StringComparison.Ordinal))
            {
                A2UiDynamicValue v = args[i].Value;
                return A2UiExpressionEvaluator.Evaluate(in v, this);
            }
        }

        return A2UiFunctionResult.FromValue(A2UiValue.Undefined);
    }

    /// <summary>Attempts to find a named argument expression from <paramref name="args"/>.</summary>
    public bool TryGetArg(A2UiNamedArg[] args, string name, out A2UiDynamicValue dynamicValue)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i].Name, name, StringComparison.Ordinal))
            {
                dynamicValue = args[i].Value;
                return true;
            }
        }

        dynamicValue = A2UiDynamicValue.Unset;
        return false;
    }
}

/// <summary>
/// Reflection-free, NativeAOT-safe contract implemented by all built-in and custom A2UI v1.0 functions.
/// </summary>
public interface IA2UiFunction
{
    /// <summary>Metadata declaring catalog ID, caller permissions, and user activation requirements.</summary>
    A2UiFunctionMetadata Metadata { get; }

    /// <summary>Invokes the function against <paramref name="args"/> within <paramref name="context"/>.</summary>
    A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context);
}
