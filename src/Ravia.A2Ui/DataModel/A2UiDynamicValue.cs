namespace Ravia.A2Ui;

/// <summary>Binding mode of an <see cref="A2UiDynamicValue"/>.</summary>
public enum A2UiDynamicValueKind : byte
{
    /// <summary>Unset / omitted property.</summary>
    Unset = 0,

    /// <summary>Static literal value.</summary>
    Literal = 1,

    /// <summary>Reactive RFC 6901 JSON Pointer (<c>{ "@path": "..." }</c>).</summary>
    Path = 2,

    /// <summary>Dynamic function call expression (<c>{ "@call": "...", "args": { ... } }</c>).</summary>
    FunctionCall = 3,

    /// <summary>Dynamic list of sub-expressions (used by <c>and</c>/<c>or</c> <c>values: [...]</c>).</summary>
    List = 4,
}

/// <summary>Named argument pair stored on an <see cref="A2UiFunctionCall"/>.</summary>
/// <param name="Name">Argument key.</param>
/// <param name="Value">Dynamic argument expression.</param>
public readonly record struct A2UiNamedArg(string Name, A2UiDynamicValue Value);

/// <summary>
/// Immutable AST node representing a <c>@call</c> invocation (used in dynamic property bindings,
/// <c>@checks</c>, <c>Button.action.functionCall</c>, <c>callRendererFunction</c>, and <c>callAgentFunction</c>).
/// </summary>
public sealed class A2UiFunctionCall
{
    /// <summary>Creates an <see cref="A2UiFunctionCall"/>.</summary>
    public A2UiFunctionCall(string name, string? catalogId, A2UiNamedArg[] args)
    {
        Name = name;
        CatalogId = catalogId;
        Args = args;
    }

    /// <summary>Target function name (from <c>@call</c>).</summary>
    public string Name { get; }

    /// <summary>Optional catalog URI scoping the function lookup.</summary>
    public string? CatalogId { get; }

    /// <summary>Ordered argument bindings.</summary>
    public A2UiNamedArg[] Args { get; }

    /// <summary>Finds an argument expression by name without allocation.</summary>
    public bool TryGetArg(string name, out A2UiDynamicValue value)
    {
        for (int i = 0; i < Args.Length; i++)
        {
            if (string.Equals(Args[i].Name, name, StringComparison.Ordinal))
            {
                value = Args[i].Value;
                return true;
            }
        }

        value = A2UiDynamicValue.Unset;
        return false;
    }
}

/// <summary>
/// Explicit non-boxing tagged union representing an A2UI v1.0 dynamic property:
/// a static literal, a <c>{ "@path": "..." }</c> JSON Pointer binding, or a <c>{ "@call": "..." }</c> expression.
/// </summary>
public readonly struct A2UiDynamicValue
{
    /// <summary>Shared unset dynamic value.</summary>
    public static readonly A2UiDynamicValue Unset = default;

    /// <summary>Binding discriminator.</summary>
    public readonly A2UiDynamicValueKind Kind;

    /// <summary>Literal value when <see cref="Kind"/> is <see cref="A2UiDynamicValueKind.Literal"/>.</summary>
    public readonly A2UiValue Literal;

    /// <summary>JSON Pointer string when <see cref="Kind"/> is <see cref="A2UiDynamicValueKind.Path"/>.</summary>
    public readonly string? Path;

    /// <summary>Function call AST node when <see cref="Kind"/> is <see cref="A2UiDynamicValueKind.FunctionCall"/>.</summary>
    public readonly A2UiFunctionCall? Call;

    /// <summary>Optional literal string array (used for static <c>DynamicStringList</c> bindings).</summary>
    public readonly string[]? LiteralStringArray;

    /// <summary>Optional array of dynamic sub-expressions when <see cref="Kind"/> is <see cref="A2UiDynamicValueKind.List"/>.</summary>
    public readonly A2UiDynamicValue[]? DynamicList;

    private A2UiDynamicValue(
        A2UiDynamicValueKind kind,
        in A2UiValue literal,
        string? path,
        A2UiFunctionCall? call,
        string[]? literalStringArray = null,
        A2UiDynamicValue[]? dynamicList = null)
    {
        Kind = kind;
        Literal = literal;
        Path = path;
        Call = call;
        LiteralStringArray = literalStringArray;
        DynamicList = dynamicList;
    }

    /// <summary>True when no value was supplied in JSON.</summary>
    public bool IsUnset => Kind == A2UiDynamicValueKind.Unset;

    /// <summary>True when this binding targets a two-way writable <c>@path</c>.</summary>
    public bool IsPath => Kind == A2UiDynamicValueKind.Path && !string.IsNullOrEmpty(Path);

    /// <summary>Creates a literal <see cref="A2UiDynamicValue"/>.</summary>
    public static A2UiDynamicValue FromLiteral(in A2UiValue literal) =>
        new(A2UiDynamicValueKind.Literal, in literal, null, null);

    /// <summary>Creates a literal string array <see cref="A2UiDynamicValue"/>.</summary>
    public static A2UiDynamicValue FromStringArray(string[] items) =>
        new(A2UiDynamicValueKind.Literal, A2UiValue.Undefined, null, null, items);

    /// <summary>Creates a <c>@path</c> binding.</summary>
    public static A2UiDynamicValue FromPath(string path) =>
        new(A2UiDynamicValueKind.Path, A2UiValue.Undefined, path, null);

    /// <summary>Creates a <c>@call</c> binding.</summary>
    public static A2UiDynamicValue FromCall(A2UiFunctionCall call) =>
        new(A2UiDynamicValueKind.FunctionCall, A2UiValue.Undefined, null, call);

    /// <summary>Creates a dynamic expression list (e.g., <c>and</c>/<c>or</c> <c>values</c>).</summary>
    public static A2UiDynamicValue FromDynamicList(A2UiDynamicValue[] items) =>
        new(A2UiDynamicValueKind.List, A2UiValue.Undefined, null, null, null, items);
}

/// <summary>
/// A2UI v1.0 <c>ChildList</c> representing either a static array of child component IDs
/// or a dynamic data-bound template (<c>{ "componentId": "...", "path": "/items" }</c>).
/// </summary>
public readonly struct A2UiChildList
{
    /// <summary>Empty child list.</summary>
    public static readonly A2UiChildList Empty = default;

    /// <summary>Static child component IDs when <see cref="IsTemplate"/> is <c>false</c>.</summary>
    public readonly string[]? StaticIds;

    /// <summary>Template component ID when <see cref="IsTemplate"/> is <c>true</c>.</summary>
    public readonly string? TemplateComponentId;

    /// <summary>Data model array JSON Pointer when <see cref="IsTemplate"/> is <c>true</c>.</summary>
    public readonly string? TemplatePath;

    /// <summary>True when this child list expands dynamically from a data-model array.</summary>
    public readonly bool IsTemplate;

    private A2UiChildList(string[]? staticIds, string? templateComponentId, string? templatePath, bool isTemplate)
    {
        StaticIds = staticIds;
        TemplateComponentId = templateComponentId;
        TemplatePath = templatePath;
        IsTemplate = isTemplate;
    }

    /// <summary>Creates a static ID child list.</summary>
    public static A2UiChildList FromIds(string[] ids) => new(ids, null, null, false);

    /// <summary>Creates a dynamic template child list.</summary>
    public static A2UiChildList FromTemplate(string componentId, string path) => new(null, componentId, path, true);
}
