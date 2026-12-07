namespace Ravia.A2Ui;

/// <summary>
/// A2UI v1.0 component-level validation check rule from <c>@checks</c>.
/// </summary>
/// <param name="Condition">Dynamic boolean or validation function call.</param>
/// <param name="Message">Dynamic error message shown when <paramref name="Condition"/> evaluates to false/invalid.</param>
public readonly record struct A2UiCheckRule(A2UiDynamicValue Condition, A2UiDynamicValue Message);

/// <summary>
/// Zero-boxing expression and <c>@checks</c> evaluator resolving literals, RFC 6901 <c>@path</c> bindings,
/// and nested <c>@call</c> invocations under strict security and recursion caps.
/// </summary>
public static class A2UiExpressionEvaluator
{
    /// <summary>Evaluates <paramref name="dynamicValue"/> within <paramref name="context"/>.</summary>
    public static A2UiFunctionResult Evaluate(in A2UiDynamicValue dynamicValue, in A2UiEvalContext context)
    {
        switch (dynamicValue.Kind)
        {
            case A2UiDynamicValueKind.Unset:
                return A2UiFunctionResult.FromValue(A2UiValue.Undefined);

            case A2UiDynamicValueKind.Literal:
                return A2UiFunctionResult.FromValue(in dynamicValue.Literal);

            case A2UiDynamicValueKind.Path:
                if (context.DataModel.TryGetValue(dynamicValue.Path, out A2UiValue val, out _, context.ScopePrefix))
                {
                    return A2UiFunctionResult.FromValue(in val);
                }

                return A2UiFunctionResult.FromValue(A2UiValue.Undefined);

            case A2UiDynamicValueKind.FunctionCall:
                return dynamicValue.Call is not null
                    ? EvaluateCall(dynamicValue.Call, in context)
                    : A2UiFunctionResult.FromValue(A2UiValue.Undefined);

            default:
                return A2UiFunctionResult.FromValue(A2UiValue.Undefined);
        }
    }

    /// <summary>
    /// Evaluates a <see cref="A2UiFunctionCall"/> locally against <see cref="A2UiEvalContext.Functions"/>,
    /// enforcing <see cref="A2UiLimits.MaxFunctionCallDepth"/>, <see cref="A2UiAllowedCallers"/>, and
    /// <see cref="A2UiFunctionMetadata.RequiresUserActivation"/>.
    /// </summary>
    public static A2UiFunctionResult EvaluateCall(A2UiFunctionCall call, in A2UiEvalContext context)
    {
        if (context.CallDepth >= context.Limits.MaxFunctionCallDepth)
        {
            return A2UiFunctionResult.FromError(new A2UiProtocolError(
                A2UiErrorCode.ResourceLimitExceeded,
                $"Function call depth exceeded limit ({context.Limits.MaxFunctionCallDepth})."));
        }

        if (!context.Functions.TryResolve(call.CatalogId, call.Name, out IA2UiFunction? fn) || fn is null)
        {
            return A2UiFunctionResult.FromError(new A2UiProtocolError(
                A2UiErrorCode.UnknownFunction,
                $"Function '{call.Name}' is not registered in the active catalog."));
        }

        if (!A2UiFunctionRegistry.TryAuthorizeLocalExecution(fn, context.Origin, out A2UiProtocolError authError))
        {
            return A2UiFunctionResult.FromError(in authError);
        }

        // Preserve AgentRpc origin on nested calls so callRendererFunction cannot escalate into
        // RendererOnly functions; otherwise downgrade UserGesture -> PassiveExpression so user activation
        // never cascades implicitly to inner argument evaluations.
        A2UiInvocationOrigin nestedOrigin = context.Origin == A2UiInvocationOrigin.AgentRpc
            ? A2UiInvocationOrigin.AgentRpc
            : A2UiInvocationOrigin.PassiveExpression;

        var nested = new A2UiEvalContext(
            context.DataModel,
            context.Functions,
            context.Limits,
            context.Options,
            context.ScopePrefix,
            nestedOrigin,
            context.CallDepth + 1);

        return fn.Invoke(call.Args, in nested);
    }

    /// <summary>
    /// Evaluates an ordered array of <c>@checks</c> rules, returning <c>true</c> if all pass,
    /// or <c>false</c> with the first failing error message in <paramref name="failureMessage"/>.
    /// </summary>
    public static bool EvaluateChecks(
        A2UiCheckRule[]? checks,
        in A2UiEvalContext context,
        out string? failureMessage)
    {
        if (checks is null || checks.Length == 0)
        {
            failureMessage = null;
            return true;
        }

        for (int i = 0; i < checks.Length; i++)
        {
            ref readonly A2UiCheckRule rule = ref checks[i];
            A2UiDynamicValue cond = rule.Condition;
            A2UiFunctionResult res = Evaluate(in cond, in context);
            if (!res.ToBoolean(context.DataModel))
            {
                A2UiDynamicValue msgDyn = rule.Message;
                if (!msgDyn.IsUnset)
                {
                    A2UiFunctionResult msgRes = Evaluate(in msgDyn, in context);
                    string msg = msgRes.HasError ? string.Empty : msgRes.Value.ToDisplayString();
                    if (!string.IsNullOrEmpty(msg))
                    {
                        failureMessage = msg;
                        return false;
                    }
                }

                failureMessage = res.IsValidationResult && !string.IsNullOrEmpty(res.Validation.Message)
                    ? res.Validation.Message
                    : "Validation failed.";
                return false;
            }
        }

        failureMessage = null;
        return true;
    }
}
