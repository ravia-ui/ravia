namespace Ravia.A2Ui;

/// <summary>
/// Immutable-after-build registry of A2UI v1.0 functions with strict <see cref="A2UiAllowedCallers"/>
/// and <see cref="A2UiFunctionMetadata.RequiresUserActivation"/> security enforcement.
/// </summary>
public sealed class A2UiFunctionRegistry
{
    private readonly Dictionary<(string CatalogId, string Name), IA2UiFunction> _byCatalogAndName = new();
    private readonly Dictionary<string, IA2UiFunction> _byNameFallback = new(StringComparer.Ordinal);
    private readonly List<IA2UiFunction> _all = new(24);

    /// <summary>Registers a function implementation.</summary>
    public void Register(IA2UiFunction function)
    {
        ArgumentNullException.ThrowIfNull(function);
        A2UiFunctionMetadata meta = function.Metadata;
        var key = (meta.CatalogId, meta.Name);
        if (_byCatalogAndName.ContainsKey(key))
        {
            for (int i = 0; i < _all.Count; i++)
            {
                if (string.Equals(_all[i].Metadata.CatalogId, meta.CatalogId, StringComparison.Ordinal) &&
                    string.Equals(_all[i].Metadata.Name, meta.Name, StringComparison.Ordinal))
                {
                    _all[i] = function;
                    break;
                }
            }
        }
        else
        {
            _all.Add(function);
        }

        _byCatalogAndName[key] = function;
        _byNameFallback[meta.Name] = function;
    }

    /// <summary>Registers all 14 standard A2UI v1.0 Basic Catalog functions.</summary>
    public void RegisterBasicCatalogFunctions()
    {
        A2UiBasicValidationFunctions.RegisterAll(this);
        A2UiBasicFormattingFunctions.RegisterAll(this);
        A2UiBasicLogicAndActionFunctions.RegisterAll(this);
    }

    /// <summary>Returns all registered functions (for JSON Schema catalog manifest generation).</summary>
    public IReadOnlyList<IA2UiFunction> All => _all;

    /// <summary>Attempts to resolve a function by optional <paramref name="catalogId"/> and <paramref name="name"/>.</summary>
    public bool TryResolve(string? catalogId, string name, out IA2UiFunction? function)
    {
        if (!string.IsNullOrEmpty(catalogId) &&
            _byCatalogAndName.TryGetValue((catalogId, name), out IA2UiFunction? exact))
        {
            function = exact;
            return true;
        }

        if (_byCatalogAndName.TryGetValue((A2UiConstants.BasicCatalogId, name), out IA2UiFunction? basic))
        {
            function = basic;
            return true;
        }

        if (_byNameFallback.TryGetValue(name, out IA2UiFunction? fallback))
        {
            function = fallback;
            return true;
        }

        function = null;
        return false;
    }

    /// <summary>
    /// Validates caller permission and user-activation rules for <paramref name="function"/> under <paramref name="origin"/>.
    /// </summary>
    public static bool TryAuthorizeLocalExecution(
        IA2UiFunction function,
        A2UiInvocationOrigin origin,
        out A2UiProtocolError error)
    {
        A2UiFunctionMetadata meta = function.Metadata;

        if (meta.AllowedCallers == A2UiAllowedCallers.AgentOnly)
        {
            error = new A2UiProtocolError(
                A2UiErrorCode.UnauthorizedCaller,
                $"Function '{meta.Name}' is AgentOnly and cannot execute locally on the renderer.");
            return false;
        }

        if (origin == A2UiInvocationOrigin.AgentRpc && meta.AllowedCallers == A2UiAllowedCallers.RendererOnly)
        {
            error = new A2UiProtocolError(
                A2UiErrorCode.UnauthorizedCaller,
                $"Function '{meta.Name}' is RendererOnly and cannot be invoked via callRendererFunction.");
            return false;
        }

        if (meta.RequiresUserActivation && origin != A2UiInvocationOrigin.UserGesture)
        {
            error = new A2UiProtocolError(
                A2UiErrorCode.UserActivationRequired,
                $"Function '{meta.Name}' requires physical user activation.");
            return false;
        }

        error = default;
        return true;
    }

    /// <summary>
    /// Validates whether the renderer is permitted to dispatch a remote <c>callAgentFunction</c> for <paramref name="call"/>.
    /// </summary>
    public bool TryAuthorizeAgentInvocation(A2UiFunctionCall call, out A2UiProtocolError error)
    {
        if (TryResolve(call.CatalogId, call.Name, out IA2UiFunction? fn) &&
            fn is not null &&
            fn.Metadata.AllowedCallers == A2UiAllowedCallers.RendererOnly)
        {
            error = new A2UiProtocolError(
                A2UiErrorCode.UnauthorizedCaller,
                $"Function '{call.Name}' is RendererOnly and cannot be dispatched via callAgentFunction.");
            return false;
        }

        error = default;
        return true;
    }
}
