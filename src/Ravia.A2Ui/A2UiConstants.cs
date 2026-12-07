namespace Ravia.A2Ui;

/// <summary>
/// Canonical constants defined by the A2UI v1.0 wire specification and Basic Catalog.
/// </summary>
public static class A2UiConstants
{
    /// <summary>Supported strict A2UI protocol version string (<c>"1.0"</c>).</summary>
    public const string ProtocolVersion = "1.0";

    /// <summary>Canonical A2UI v1.0 Basic Catalog identifier URI.</summary>
    public const string BasicCatalogId = "https://a2ui.org/specification/v1_0/catalogs/basic/catalog.json";

    /// <summary>Default root component identifier when rendering a surface.</summary>
    public const string DefaultRootComponentId = "root";

    /// <summary>Default JSON Pointer root path.</summary>
    public const string RootPointer = "/";

    /// <summary>Envelope key for surface creation.</summary>
    public const string CreateSurfaceKey = "createSurface";

    /// <summary>Envelope key for component upserts.</summary>
    public const string UpdateComponentsKey = "updateComponents";

    /// <summary>Envelope key for data model mutations.</summary>
    public const string UpdateDataModelKey = "updateDataModel";

    /// <summary>Envelope key for surface deletion.</summary>
    public const string DeleteSurfaceKey = "deleteSurface";

    /// <summary>Envelope key for agent-to-renderer function invocation.</summary>
    public const string CallRendererFunctionKey = "callRendererFunction";

    /// <summary>Envelope key for agent response to a <c>callAgentFunction</c> request.</summary>
    public const string AgentFunctionResponseKey = "agentFunctionResponse";

    /// <summary>Canonical outgoing envelope key for user actions.</summary>
    public const string ActionKey = "action";

    /// <summary>Outgoing envelope key for renderer-to-agent function invocation.</summary>
    public const string CallAgentFunctionKey = "callAgentFunction";

    /// <summary>Outgoing envelope key for renderer response to a <c>callRendererFunction</c> request.</summary>
    public const string RendererFunctionResponseKey = "rendererFunctionResponse";

    /// <summary>Outgoing envelope key for protocol errors.</summary>
    public const string ErrorKey = "error";
}
