namespace Ravia.A2Ui;

/// <summary>
/// A2UI v1.0 Basic Catalog logic operators (<c>and</c>, <c>or</c>, <c>not</c>) and user-activated action (<c>openUrl</c>).
/// </summary>
internal static class A2UiBasicLogicAndActionFunctions
{
    internal static void RegisterAll(A2UiFunctionRegistry registry)
    {
        registry.Register(new AndFunction());
        registry.Register(new OrFunction());
        registry.Register(new NotFunction());
        registry.Register(new OpenUrlFunction());
    }

    private sealed class AndFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "and",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Returns true when all supplied boolean or validation values evaluate to true.",
            ReturnType: "boolean");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            if (args.Length == 0)
            {
                return A2UiFunctionResult.FromValue(A2UiValue.True);
            }

            for (int i = 0; i < args.Length; i++)
            {
                A2UiDynamicValue argVal = args[i].Value;
                if (argVal.Kind == A2UiDynamicValueKind.List && argVal.DynamicList is { } list)
                {
                    for (int j = 0; j < list.Length; j++)
                    {
                        A2UiFunctionResult elem = A2UiExpressionEvaluator.Evaluate(in list[j], in context);
                        if (elem.HasError)
                        {
                            return elem;
                        }

                        if (!elem.ToBoolean(context.DataModel))
                        {
                            return A2UiFunctionResult.FromValue(A2UiValue.False);
                        }
                    }

                    continue;
                }

                A2UiFunctionResult r = A2UiExpressionEvaluator.Evaluate(in argVal, in context);
                if (r.HasError)
                {
                    return r;
                }

                if (r.Value.Kind == A2UiValueKind.Array)
                {
                    int len = context.DataModel.GetArrayLength(r.Value.ContainerHandle);
                    for (int j = 0; j < len; j++)
                    {
                        if (context.DataModel.TryGetArrayItem(r.Value.ContainerHandle, j, out A2UiValue item) &&
                            !item.ToBoolean(context.DataModel))
                        {
                            return A2UiFunctionResult.FromValue(A2UiValue.False);
                        }
                    }
                }
                else if (!r.ToBoolean(context.DataModel))
                {
                    return A2UiFunctionResult.FromValue(A2UiValue.False);
                }
            }

            return A2UiFunctionResult.FromValue(A2UiValue.True);
        }
    }

    private sealed class OrFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "or",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Returns true when any supplied boolean or validation value evaluates to true.",
            ReturnType: "boolean");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            for (int i = 0; i < args.Length; i++)
            {
                A2UiDynamicValue argVal = args[i].Value;
                if (argVal.Kind == A2UiDynamicValueKind.List && argVal.DynamicList is { } list)
                {
                    for (int j = 0; j < list.Length; j++)
                    {
                        A2UiFunctionResult elem = A2UiExpressionEvaluator.Evaluate(in list[j], in context);
                        if (elem.HasError)
                        {
                            return elem;
                        }

                        if (elem.ToBoolean(context.DataModel))
                        {
                            return A2UiFunctionResult.FromValue(A2UiValue.True);
                        }
                    }

                    continue;
                }

                A2UiFunctionResult r = A2UiExpressionEvaluator.Evaluate(in argVal, in context);
                if (r.HasError)
                {
                    return r;
                }

                if (r.Value.Kind == A2UiValueKind.Array)
                {
                    int len = context.DataModel.GetArrayLength(r.Value.ContainerHandle);
                    for (int j = 0; j < len; j++)
                    {
                        if (context.DataModel.TryGetArrayItem(r.Value.ContainerHandle, j, out A2UiValue item) &&
                            item.ToBoolean(context.DataModel))
                        {
                            return A2UiFunctionResult.FromValue(A2UiValue.True);
                        }
                    }
                }
                else if (r.ToBoolean(context.DataModel))
                {
                    return A2UiFunctionResult.FromValue(A2UiValue.True);
                }
            }

            return A2UiFunctionResult.FromValue(A2UiValue.False);
        }
    }

    private sealed class NotFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "not",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Negates a boolean or validation result.",
            ReturnType: "boolean");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult valRes = context.EvaluateArg(args, "value");
            if (valRes.HasError)
            {
                return valRes;
            }

            return A2UiFunctionResult.FromValue(A2UiValue.FromBool(!valRes.ToBoolean(context.DataModel)));
        }
    }

    private sealed class OpenUrlFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "openUrl",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOnly,
            RequiresUserActivation: true,
            Description: "Opens a validated http(s) URL in response to a physical user gesture.",
            ReturnType: "boolean");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult urlRes = context.EvaluateArg(args, "url");
            if (urlRes.HasError)
            {
                return urlRes;
            }

            string rawUrl = urlRes.Value.ToDisplayString();
            if (!context.Options.UrlPolicy.TryValidateNavigationUri(rawUrl, out Uri? uri) || uri is null)
            {
                return A2UiFunctionResult.FromError(new A2UiProtocolError(
                    A2UiErrorCode.BlockedUrl,
                    $"URL '{rawUrl}' was rejected by A2UiUrlPolicy."));
            }

            bool handled = context.Options.OpenUrlHandler?.Invoke(uri) ?? false;
            return A2UiFunctionResult.FromValue(A2UiValue.FromBool(handled));
        }
    }
}
