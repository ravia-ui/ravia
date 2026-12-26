using System.Text.Json;
using System.Text.Json.Serialization;
using Ravia.Testing;

namespace Ravia.Diagnostics;

/// <summary>
/// JSON-RPC 2.0 error codes returned by <see cref="RaviaDiagnosticsAgent"/> and mapped to strongly-typed
/// exceptions by <see cref="RaviaRemoteDriver"/>.
/// </summary>
public static class DiagnosticsRpcErrorCodes
{
    /// <summary>Invalid JSON received by the server.</summary>
    public const int ParseError = -32700;

    /// <summary>JSON is not a valid JSON-RPC 2.0 Request object.</summary>
    public const int InvalidRequest = -32600;

    /// <summary>Requested RPC method does not exist.</summary>
    public const int MethodNotFound = -32601;

    /// <summary>Invalid method parameters (e.g., malformed Tailwind token).</summary>
    public const int InvalidParams = -32602;

    /// <summary>Internal server error.</summary>
    public const int InternalError = -32603;

    /// <summary>UI target resolution, settle timeout, or assertion failure (<see cref="RaviaAssertionException"/>).</summary>
    public const int AssertionFailed = -32001;

    /// <summary>Unsupported operation (<see cref="NotSupportedException"/>, e.g., <c>PinchAsync</c> prior to M5b).</summary>
    public const int NotSupported = -32002;

    /// <summary>GPU surface is currently detached, backgrounded, or zero-sized (<see cref="RaviaAssertionException"/>).</summary>
    public const int SurfaceUnavailable = -32003;
}

/// <summary>
/// Individual startup backend-selection probe attempt serialized inside <see cref="DiagnosticsRendererInfo"/>.
/// </summary>
public sealed record DiagnosticsRendererAttemptInfo
{
    /// <summary>Zero-based attempt index within the bounded startup selection budget.</summary>
    public uint AttemptIndex { get; init; }

    /// <summary>Renderer backend attempted on this step.</summary>
    public RaviaRendererBackendKind BackendKind { get; init; }

    /// <summary>Failure stage recorded on this attempt, or <see cref="RaviaRendererFailureStage.None"/> on success.</summary>
    public RaviaRendererFailureStage FailureStage { get; init; }

    /// <summary>Structured native or host status code returned by this attempt.</summary>
    public uint StatusCode { get; init; }

    /// <summary><c>true</c> when this attempt succeeded.</summary>
    public bool Succeeded { get; init; }

    /// <summary><c>true</c> when this attempt targeted or selected a system fallback software GPU adapter.</summary>
    public bool IsFallbackAdapter { get; init; }
}

/// <summary>
/// Active renderer backend, requested policy, live capability mask, and startup selection trace
/// exposed by <c>diagnostics.getServerInfo</c>.
/// </summary>
public sealed record DiagnosticsRendererInfo
{
    /// <summary>Requested startup renderer policy (<c>Auto</c>, <c>HardwareOnly</c>, or <c>SoftwareOnly</c>).</summary>
    public RaviaRendererMode RequestedMode { get; init; }

    /// <summary>Active rendering backend selected for the host.</summary>
    public RaviaRendererBackendKind ActiveBackend { get; init; }

    /// <summary>Raw <see cref="RenderCapabilities"/> bitmask currently active on the frame arena.</summary>
    public uint ActiveCapabilitiesMask { get; init; }

    /// <summary><c>true</c> when the built-in <c>tiny-skia</c> CPU renderer is compiled into the native library.</summary>
    public bool SoftwareCompiled { get; init; }

    /// <summary><c>true</c> when <c>wgpu</c> was initialized for this host (<c>false</c> in built-in CPU mode).</summary>
    public bool WgpuInitialized { get; init; }

    /// <summary><c>true</c> when policy resolution preferred a system software GPU adapter.</summary>
    public bool PreferSystemSoftwareAdapter { get; init; }

    /// <summary><c>true</c> when an explicit app policy ignored a conflicting <c>RAVIA_RENDERER</c> override.</summary>
    public bool IgnoredEnvironmentOverride { get; init; }

    /// <summary>Most recent startup or runtime renderer failure stage, or <see cref="RaviaRendererFailureStage.None"/>.</summary>
    public RaviaRendererFailureStage LastFailureStage { get; init; }

    /// <summary>Optional human-readable GPU adapter or software renderer label.</summary>
    public string? AdapterName { get; init; }

    /// <summary>Total startup selection probe attempts recorded by the host.</summary>
    public int StartupAttemptCount { get; init; }

    /// <summary><c>true</c> when <c>wgpu</c> was probed at any point during startup selection.</summary>
    public bool WgpuProbed { get; init; }

    /// <summary>Ordered list of startup selection attempts captured during primary host initialization.</summary>
    public DiagnosticsRendererAttemptInfo[] StartupAttempts { get; init; } = Array.Empty<DiagnosticsRendererAttemptInfo>();
}

/// <summary>
/// Server metadata snapshot returned by <c>diagnostics.getServerInfo</c>.
/// </summary>
public sealed record DiagnosticsServerInfo(
    string ServerVersion,
    string ApplicationTitle,
    string BoundEndpoint,
    int ActiveClientCount,
    bool IsLiveClockHost,
    bool CanResizeWindow,
    float LogicalWidth,
    float LogicalHeight,
    float DpiScale)
{
    /// <summary>Number of currently active live <see cref="StyleOverride"/> entries across mounted components.</summary>
    public int ActiveOverrideCount { get; init; }

    /// <summary><c>true</c> when the diagnostics agent is listening on a non-loopback LAN interface (Debug-only).</summary>
    public bool LanEnabled { get; init; }

    /// <summary>Non-secret detected LAN IP address of the running app when <see cref="LanEnabled"/> is <c>true</c>.</summary>
    public string? LanHost { get; init; }

    /// <summary>Active renderer backend, capabilities, and startup selection telemetry (<c>M14</c>).</summary>
    public DiagnosticsRendererInfo? Renderer { get; init; }
}

/// <summary>
/// Compile-time <c>.ravia</c> source location resolved from generated <see cref="RaviaComponent.TryResolveSourceLocation"/>.
/// </summary>
public sealed record DiagnosticsSourceInfo(
    string FilePath,
    int Line,
    int Column,
    string TagName,
    string? RawClass)
{
    internal static DiagnosticsSourceInfo FromCore(in RaviaSourceLocation loc) =>
        new(loc.FilePath, loc.Line, loc.Column, loc.TagName, loc.RawClass);
}

/// <summary>
/// Single reflection-free component parameter, cascading parameter, property, or field snapshot
/// captured via <see cref="RaviaComponent.InspectState"/>.
/// </summary>
public sealed class DiagnosticsStateEntry
{
    /// <summary>Member identifier in C# / <c>@code</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Classification (<c>Parameter</c>, <c>CascadingParameter</c>, <c>Property</c>, or <c>Field</c>).</summary>
    public DiagnosticsMemberKind Kind { get; init; }

    /// <summary>Minimally qualified C# type display string.</summary>
    public required string TypeName { get; init; }

    /// <summary>Boolean value when <see cref="TypeName"/> is <c>bool</c>.</summary>
    public bool? BoolValue { get; init; }

    /// <summary>64-bit integer value when numeric integer.</summary>
    public long? IntValue { get; init; }

    /// <summary>Floating-point value when <c>float</c>, <c>double</c>, or <c>decimal</c>.</summary>
    public double? DoubleValue { get; init; }

    /// <summary>String value (or masked <c>"••••••••"</c> when <see cref="IsMasked"/> is <c>true</c>).</summary>
    public string? StringValue { get; init; }

    /// <summary>Item count when the member is a non-null collection or array.</summary>
    public int? CollectionCount { get; init; }

    /// <summary>Formatted summary string (or <c>"&lt;!ExceptionType&gt;"</c> if a property getter threw).</summary>
    public string? DisplayValue { get; init; }

    /// <summary><c>true</c> when the member matched secret-masking rules (<c>*Password*</c>, <c>*Secret*</c>, <c>*Token*</c>).</summary>
    public bool IsMasked { get; init; }
}

/// <summary>
/// Resolved CSS Flexbox box-model geometry and edge thicknesses in logical points for an inspected element.
/// </summary>
public sealed record DiagnosticsBoxModel(
    UiRect Bounds,
    UiRect ClippedBounds,
    UiRect ContentBounds,
    float PaddingTop,
    float PaddingRight,
    float PaddingBottom,
    float PaddingLeft,
    float MarginTop,
    float MarginRight,
    float MarginBottom,
    float MarginLeft,
    float BorderWidth,
    float CornerRadiusTopLeft,
    float CornerRadiusTopRight,
    float CornerRadiusBottomRight,
    float CornerRadiusBottomLeft);

/// <summary>
/// Computed Flexbox/Grid layout and border style properties read directly from an inspected <see cref="ElementNode"/>.
/// </summary>
public sealed record DiagnosticsComputedStyle(
    FlexDirection Direction,
    JustifyContent JustifyContent,
    AlignItems AlignItems,
    FlexWrap FlexWrap,
    PositionMode Position,
    float FlexGrow,
    float FlexShrink,
    bool IsGrid,
    float GapRow,
    float GapColumn,
    string WidthSpec,
    string HeightSpec,
    string? BorderColorHex);

/// <summary>
/// Active transient <see cref="StyleOverridePatch"/> tracked for a specific mounted <c>(ComponentId, StableKey)</c>.
/// </summary>
public sealed record DiagnosticsActiveOverrideInfo(
    uint ComponentId,
    uint StableKey,
    StyleOverridePatch Patch);

/// <summary>
/// Subscription options passed to <c>diagnostics.subscribe</c> for opt-in, zero-GC server-push notifications.
/// </summary>
public sealed class DiagnosticsSubscribeOptions
{
    /// <summary>
    /// Event names to subscribe to (<c>"frameUpdated"</c>, <c>"nodePicked"</c>, <c>"styleOverrideChanged"</c>,
    /// or their <c>diagnostics.*</c> qualified equivalents). When <c>null</c> or empty, subscribes to all 3 events.
    /// </summary>
    public IReadOnlyList<string>? Events { get; init; }

    /// <summary>Minimum interval in milliseconds between coalesced <c>diagnostics.frameUpdated</c> pushes (clamped <c>16..1000</c>, default <c>100</c>).</summary>
    public int FrameThrottleMs { get; init; } = 100;

    /// <summary>When <c>true</c>, also pushes throttled hover updates (<c>Locked == false</c>) while <c>PickMode</c> is active.</summary>
    public bool IncludeHoverPick { get; init; }
}

/// <summary>
/// Active server-push subscription state returned by <c>diagnostics.subscribe</c> and <c>diagnostics.unsubscribe</c>.
/// </summary>
public sealed record DiagnosticsSubscriptionResult(
    IReadOnlyList<string> SubscribedEvents,
    int FrameThrottleMs,
    bool IncludeHoverPick);

/// <summary>
/// Coalesced frame telemetry notification pushed by <c>diagnostics.frameUpdated</c> after committed frames.
/// </summary>
public sealed record DiagnosticsFrameUpdatedEvent(
    long FrameSequence,
    int TotalPresentedFrames,
    int FullRenderCount,
    int CachedRedrawCount,
    int NodeCount,
    uint DrawCalls,
    uint InstanceCount,
    double LastFrameCpuMs,
    long LastFrameAllocatedBytes,
    bool IsDirty,
    bool HasActiveAnimations,
    long TreeVersion);

/// <summary>
/// Interactive Tap-to-Pick selection notification pushed by <c>diagnostics.nodePicked</c>.
/// </summary>
public sealed record DiagnosticsNodePickedEvent(
    uint NodeIndex,
    uint ComponentId,
    uint StableKey,
    bool Locked,
    float X,
    float Y,
    DiagnosticsSourceInfo? Source);

/// <summary>
/// Broadcast notification pushed by <c>diagnostics.styleOverrideChanged</c> when live style overrides mutate or clear.
/// </summary>
public sealed record DiagnosticsStyleOverrideChangedEvent(
    uint ComponentId,
    uint StableKey,
    bool ClearedAll,
    bool HasOverride,
    StyleOverridePatch? Patch);

/// <summary>
/// Rich live element inspection combining projected layout geometry, compile-time <c>SourceMap</c>,
/// C# control parent call-site source, box-model edges, reflection-free component state, and memoization status.
/// </summary>
public sealed class DiagnosticsElementInspection
{
    /// <summary>Projected <see cref="UiTreeNode"/> from the active <see cref="FrameArena"/>.</summary>
    public required UiTreeNode Element { get; init; }

    /// <summary>Runtime C# type name of the owning <see cref="RaviaComponent"/>, if mounted.</summary>
    public string? ComponentTypeName { get; init; }

    /// <summary>
    /// Primary <c>.ravia</c> source location (leaf element location for <c>.ravia</c> primitives,
    /// or parent instantiation call-site fallback for C#-authored <c>Ravia.Controls</c>).
    /// </summary>
    public DiagnosticsSourceInfo? Source { get; init; }

    /// <summary>
    /// Parent <c>.ravia</c> component call-site location when this element lives inside a child component.
    /// </summary>
    public DiagnosticsSourceInfo? CallSiteSource { get; init; }

    /// <summary>Computed margin, border, padding, and content box-model geometry.</summary>
    public required DiagnosticsBoxModel BoxModel { get; init; }

    /// <summary>Computed Flexbox/Grid layout and border style snapshot, if available.</summary>
    public DiagnosticsComputedStyle? ComputedStyle { get; init; }

    /// <summary>Currently active transient <see cref="StyleOverridePatch"/> applied to this element, if any.</summary>
    public StyleOverridePatch? ActiveStyleOverridePatch { get; init; }

    /// <summary>Reflection-free parameter, property, and field state of the owning component.</summary>
    public required IReadOnlyList<DiagnosticsStateEntry> ComponentState { get; init; }

    /// <summary><c>true</c> when a transient live <see cref="StyleOverride"/> is currently applied to this element.</summary>
    public bool HasStyleOverride { get; init; }

    /// <summary><c>true</c> when the owning component's subtree was served from ping-pong memoization on the last frame.</summary>
    public bool IsSubtreeMemoized { get; init; }

    /// <summary>
    /// Resolved owning <see cref="ComponentId"/> value (this element's own <see cref="UiTreeNode.ComponentId"/>
    /// or the nearest owning ancestor's component identifier).
    /// </summary>
    public uint OwnerComponentId { get; init; }

    /// <summary>
    /// Resolved owning <see cref="ElementNode.StableKey"/> (this element's own <see cref="UiTreeNode.StableKey"/>
    /// or the nearest owning ancestor's target key).
    /// </summary>
    public uint OwnerStableKey { get; init; }

    /// <summary>
    /// Resolved owning <see cref="ElementNode.EventSlotId"/> (<see cref="ElementNode.NoEventSlot"/>, a generated slot,
    /// or <see cref="ElementNode.SimpleEventSlot"/>) from this element or its resolved owning ancestor.
    /// </summary>
    public ushort OwnerEventSlotId { get; init; }
}

/// <summary>
/// Duplicate interactive or measured-canvas (<see cref="ElementKind.Canvas"/>) target identity collision
/// returned by <c>diagnostics.getDuplicateTarget</c>.
/// </summary>
/// <param name="ComponentId">Owning component identifier shared by both colliding targets.</param>
/// <param name="StableKey">Colliding non-zero resolved stable key.</param>
/// <param name="FirstNodeIndex">Arena node index of the first emitted target.</param>
/// <param name="DuplicateNodeIndex">Arena node index of the colliding duplicate target.</param>
/// <param name="FirstKind">Element kind of the first emitted target.</param>
/// <param name="DuplicateKind">Element kind of the colliding duplicate target.</param>
public sealed record DiagnosticsDuplicateTargetInfo(
    uint ComponentId,
    uint StableKey,
    uint FirstNodeIndex,
    uint DuplicateNodeIndex,
    ElementKind FirstKind,
    ElementKind DuplicateKind);

/// <summary>
/// Configuration controlling the in-engine single-pass GPU Box-Model, Safe-Area, Memoization-Flash,
/// Tap-to-Pick, Frame/GC HUD, Live Perf Pill, and Mobile Dev Menu overlay layers.
/// </summary>
public sealed record DiagnosticsOverlayOptions
{
    /// <summary>Draws Content (blue), Padding (green), Border (amber), and Margin (coral) bands + source callout badge.</summary>
    public bool ShowBoxModel { get; init; }

    /// <summary>Draws the compact top-right Frame / Nodes / Memo / GC HUD pill.</summary>
    public bool ShowHud { get; init; }

    /// <summary>Draws translucent safe-area and software-keyboard inset guide bands.</summary>
    public bool ShowSafeAreas { get; init; }

    /// <summary>Draws cyan outlines around child component subtrees served from ping-pong memoization.</summary>
    public bool ShowMemoizationFlash { get; init; }

    /// <summary>Intercepts pointer hover/click in the live app window to highlight and select any visible element.</summary>
    public bool PickMode { get; init; }

    /// <summary>Draws the floating live <c>FPS · ms · 0 B GC · MiB · draws</c> Perf Pill (1-tap toggles the Dev Menu).</summary>
    public bool ShowPerfPill { get; init; }

    /// <summary>Draws the interactive on-device Debug Dev Menu drawer (Controls, Errors, Network).</summary>
    public bool ShowDevMenu { get; init; }

    /// <summary>Optional target element to highlight immediately in the Box-Model overlay.</summary>
    public UiTarget? InspectedTarget { get; init; }

    /// <summary><c>true</c> when any desktop/inspector overlay layer (Box-Model, HUD, Safe-Areas, Memo-Flash, or Pick Mode) is enabled.</summary>
    [JsonIgnore]
    public bool HasInspectorOverlayLayer =>
        ShowBoxModel || ShowHud || ShowSafeAreas || ShowMemoizationFlash || PickMode;

    /// <summary><c>true</c> when any visual overlay layer, pick mode, Perf Pill, or Dev Menu is enabled.</summary>
    [JsonIgnore]
    public bool HasAnyActiveLayer =>
        ShowBoxModel || ShowHud || ShowSafeAreas || ShowMemoizationFlash || PickMode || ShowPerfPill || ShowDevMenu;
}

/// <summary>
/// Wire-safe structured style tweak accepted alongside (or instead of) Tailwind utility strings
/// in <see cref="RaviaRemoteDriver.SetStyleOverrideAsync(UiTarget, StyleOverridePatch, CancellationToken)"/> and MCP <c>tweak_style</c>.
/// </summary>
public sealed class StyleOverridePatch
{
    /// <summary>Space-separated Tailwind utility tokens (e.g., <c>"px-6 py-3 rounded-xl bg-accent opacity-90"</c>).</summary>
    public string? TailwindClasses { get; init; }

    /// <summary>Uniform padding in logical points across all 4 edges.</summary>
    public float? PaddingAll { get; init; }

    /// <summary>Horizontal (left + right) padding in logical points.</summary>
    public float? PaddingX { get; init; }

    /// <summary>Vertical (top + bottom) padding in logical points.</summary>
    public float? PaddingY { get; init; }

    /// <summary>Top padding in logical points.</summary>
    public float? PaddingTop { get; init; }

    /// <summary>Right padding in logical points.</summary>
    public float? PaddingRight { get; init; }

    /// <summary>Bottom padding in logical points.</summary>
    public float? PaddingBottom { get; init; }

    /// <summary>Left padding in logical points.</summary>
    public float? PaddingLeft { get; init; }

    /// <summary>Uniform margin in logical points across all 4 edges.</summary>
    public float? MarginAll { get; init; }

    /// <summary>Horizontal (left + right) margin in logical points.</summary>
    public float? MarginX { get; init; }

    /// <summary>Vertical (top + bottom) margin in logical points.</summary>
    public float? MarginY { get; init; }

    /// <summary>Top margin in logical points.</summary>
    public float? MarginTop { get; init; }

    /// <summary>Right margin in logical points.</summary>
    public float? MarginRight { get; init; }

    /// <summary>Bottom margin in logical points.</summary>
    public float? MarginBottom { get; init; }

    /// <summary>Left margin in logical points.</summary>
    public float? MarginLeft { get; init; }

    /// <summary>Row and column Flexbox/Grid gap in logical points.</summary>
    public float? Gap { get; init; }

    /// <summary>Explicit width in logical points.</summary>
    public float? Width { get; init; }

    /// <summary>Explicit height in logical points.</summary>
    public float? Height { get; init; }

    /// <summary>Uniform corner radius in logical points.</summary>
    public float? BorderRadius { get; init; }

    /// <summary>Border thickness in logical points.</summary>
    public float? BorderWidth { get; init; }

    /// <summary>Font size in logical points.</summary>
    public float? FontSize { get; init; }

    /// <summary>Font weight (<c>100..900</c>, e.g., <c>400</c>, <c>600</c>, <c>700</c>).</summary>
    public ushort? FontWeight { get; init; }

    /// <summary>Post-layout GPU opacity in <c>[0, 1]</c>.</summary>
    public float? Opacity { get; init; }

    /// <summary>Background color (<c>#RRGGBB</c>, <c>#RRGGBBAA</c>, or theme token name such as <c>"accent"</c>).</summary>
    public string? Background { get; init; }

    /// <summary>Text/icon color (<c>#RRGGBB</c>, <c>#RRGGBBAA</c>, or theme token name).</summary>
    public string? TextColor { get; init; }

    /// <summary>Border color (<c>#RRGGBB</c>, <c>#RRGGBBAA</c>, or theme token name).</summary>
    public string? BorderColor { get; init; }

    /// <summary>Toggles <c>DisplayNone</c> (<c>hidden</c> / <c>block</c>).</summary>
    public bool? DisplayNone { get; init; }
}

/// <summary>
/// Hot Reload capability and live status snapshot returned by <c>diagnostics.getHotReloadStatus</c>.
/// </summary>
/// <param name="UpdateCount">Monotonic <see cref="RaviaHotReloadRegistry.UpdateCount"/> across the process.</param>
/// <param name="HotReloadGeneration">Monotonic <see cref="ComponentHost.HotReloadGeneration"/> on the hosted scene (or <c>0</c> if unavailable).</param>
/// <param name="MetadataUpdaterSupported"><c>true</c> when <see cref="System.Reflection.Metadata.MetadataUpdater.IsSupported"/> is enabled in this runtime.</param>
/// <param name="ActiveComponentCount">Number of currently mounted <see cref="RaviaComponent"/> instances in the hosted <see cref="ComponentHost"/>.</param>
public sealed record DiagnosticsHotReloadStatus(
    long UpdateCount,
    long HotReloadGeneration,
    bool MetadataUpdaterSupported,
    int ActiveComponentCount);

/// <summary>
/// Result returned by <c>diagnostics.triggerHotReload</c> and <c>diagnostics.applyMetadataDelta</c>.
/// </summary>
/// <param name="UpdateCount">Updated <see cref="RaviaHotReloadRegistry.UpdateCount"/> after dispatching the reload.</param>
/// <param name="HotReloadGeneration">Updated <see cref="ComponentHost.HotReloadGeneration"/> after UI-thread drain.</param>
/// <param name="InvalidatedComponentCount">Number of mounted components marked dirty on the UI thread.</param>
public sealed record RpcHotReloadTriggerResult(
    long UpdateCount,
    long HotReloadGeneration,
    int InvalidatedComponentCount);

/// <summary>
/// Parameters for <c>diagnostics.applyMetadataDelta</c> pushing compiled metadata/IL/PDB deltas to a live Debug runtime.
/// </summary>
/// <param name="Mvid">Expected <see cref="System.Reflection.Module.ModuleVersionId"/> of the loaded target assembly.</param>
/// <param name="MetadataDeltaBase64">Base64-encoded metadata delta bytes (max 4 MiB decoded).</param>
/// <param name="IlDeltaBase64">Base64-encoded IL delta bytes (max 4 MiB decoded).</param>
/// <param name="PdbDeltaBase64">Optional Base64-encoded PDB delta bytes (max 4 MiB decoded).</param>
public sealed record RpcApplyMetadataDeltaParams(
    Guid Mvid,
    string MetadataDeltaBase64,
    string IlDeltaBase64,
    string? PdbDeltaBase64 = null);

/// <summary>
/// Parameters for single-RPC batch <c>diagnostics.applySourceStylePatch</c> updating every mounted element
/// originating from a specific <c>.ravia</c> source file and 1-based line number.
/// </summary>
/// <param name="FilePath">Path to the edited <c>.ravia</c> source file (canonicalized/suffix-matched against compile-time <c>SourceMap</c>).</param>
/// <param name="Line">1-based line number of the edited element's <c>Class="..."</c> attribute.</param>
/// <param name="NewClasses">Updated whitespace-separated Tailwind utility classes.</param>
/// <param name="BaselineClasses">Optional original compiled Tailwind utility classes used to reset removed scalar properties.</param>
public sealed record RpcApplySourceStylePatchParams(
    string FilePath,
    int Line,
    string NewClasses,
    string? BaselineClasses = null);

/// <summary>
/// Result returned by <c>diagnostics.applySourceStylePatch</c>.
/// </summary>
/// <param name="PatchedCount">Number of distinct mounted <c>(ComponentId, StableKey)</c> instances patched in place.</param>
/// <param name="RequiresRebuild"><c>true</c> when the edit adds or removes tokens outside the resettable scalar subset and requires an incremental rebuild.</param>
/// <param name="Reason">Optional diagnostic reason explaining why <see cref="RequiresRebuild"/> is <c>true</c> or why zero nodes matched.</param>
public sealed record RpcApplySourceStylePatchResult(
    int PatchedCount,
    bool RequiresRebuild,
    string? Reason = null);

/// <summary>
/// Single recorded UI interaction step accepted by MCP <c>export_e2e_test</c> to emit C# <see cref="IRaviaDriver"/> code.
/// </summary>
public sealed class ExportedE2eStep
{
    /// <summary>Action kind (<c>tap</c>, <c>doubleTap</c>, <c>longPress</c>, <c>contextMenu</c>, <c>enterText</c>, <c>sendKey</c>, <c>back</c>, <c>waitSettled</c>, <c>assertVisible</c>, <c>assertText</c>).</summary>
    public required string Action { get; init; }

    /// <summary>Target <c>TestId</c> key when targeting by key.</summary>
    public string? Key { get; init; }

    /// <summary>Target text or assertion text.</summary>
    public string? Text { get; init; }

    /// <summary>Target <c>AriaLabel</c> when targeting by accessible label.</summary>
    public string? AriaLabel { get; init; }

    /// <summary>Input text payload for <c>enterText</c> or key name for <c>sendKey</c>.</summary>
    public string? Value { get; init; }

    /// <summary>Whether <c>enterText</c> clears existing content before typing.</summary>
    public bool ClearExisting { get; init; }
}

// ---------------------------------------------------------------------------
// Internal JSON-RPC 2.0 & MCP Wire Envelopes (source-generated via RaviaDiagnosticsJsonContext)
// ---------------------------------------------------------------------------

internal sealed class JsonRpcRequestEnvelope
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    [JsonPropertyName("id")]
    public JsonElement? Id { get; init; }

    [JsonPropertyName("method")]
    public string? Method { get; init; }

    [JsonPropertyName("params")]
    public JsonElement? Params { get; init; }
}

internal sealed class JsonRpcResponseEnvelope
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public JsonElement? Id { get; init; }

    [JsonPropertyName("result")]
    public JsonElement? Result { get; init; }

    [JsonPropertyName("error")]
    public JsonRpcErrorDetail? Error { get; init; }
}

internal sealed record JsonRpcErrorDetail(
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message);

internal sealed class JsonRpcNotificationEnvelope
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    [JsonPropertyName("method")]
    public required string Method { get; init; }

    [JsonPropertyName("params")]
    public JsonElement Params { get; init; }
}

internal sealed record RpcUnsubscribeParams(IReadOnlyList<string>? Events = null);
internal sealed record RpcListActiveOverridesResult(DiagnosticsActiveOverrideInfo[] Overrides);

internal sealed record RpcFindByKeyParams(string Key);
internal sealed record RpcFindByTextParams(string Text, TextMatchMode MatchMode = TextMatchMode.Exact);
internal sealed record RpcFindByAriaLabelParams(string Label);
internal sealed record RpcFindByRoleParams(AccessibilityRole Role, string? Label = null);
internal sealed record RpcTargetParams(UiTarget Target);
internal sealed record RpcLongPressParams(UiTarget Target, double? DurationSeconds = null);
internal sealed record RpcDragParams(UiPoint From, UiPoint To, int Steps = 10, double? DurationSeconds = null);
internal sealed record RpcPinchParams(UiPoint FocalPoint, float ScaleDelta, int Steps = 10, double? DurationSeconds = null);
internal sealed record RpcScrollUntilVisibleParams(
    UiTarget Scrollable,
    UiTarget Target,
    ScrollSearchDirection Direction = ScrollSearchDirection.Down,
    float StepDistancePt = 160f,
    int MaxScrolls = 30);
internal sealed record RpcEnterTextParams(UiTarget Target, string Text, bool ClearExisting = false);
internal sealed record RpcSendKeyParams(KeyCode Key, KeyModifiers Modifiers = KeyModifiers.None);
internal sealed record RpcSetViewportParams(
    float LogicalWidth,
    float LogicalHeight,
    float DpiScale = 1f,
    InputModality? Modality = null,
    SafeAreaInsets? SafeArea = null);
internal sealed record RpcSetThemeParams(RaviaThemeMode Mode);
internal sealed record RpcCapturePngResult(string PngBase64, int Width, int Height);
internal sealed record RpcSetStyleOverrideParams(UiTarget Target, StyleOverridePatch Patch);
internal sealed record RpcClearStyleOverridesResult(int ClearedCount);
internal sealed record RpcAckResult(bool Ok = true);
internal sealed record RpcBackResult(bool Handled);

// MCP 2024-11-05 / 2025-03-26 wire types
internal sealed record McpServerCapabilities(McpToolsCapability Tools);
internal sealed record McpToolsCapability(bool ListChanged = false);
internal sealed record McpImplementationInfo(string Name, string Version);
internal sealed record McpInitializeResult(
    string ProtocolVersion,
    McpServerCapabilities Capabilities,
    McpImplementationInfo ServerInfo);
internal sealed record McpToolDefinition(
    string Name,
    string Description,
    JsonElement InputSchema);
internal sealed record McpToolsListResult(McpToolDefinition[] Tools);
internal sealed record McpCallToolParams(string Name, JsonElement? Arguments = null);
internal sealed record McpContentBlock(
    string Type,
    string? Text = null,
    string? Data = null,
    string? MimeType = null);
internal sealed record McpCallToolResult(
    McpContentBlock[] Content,
    bool IsError = false);

internal sealed class McpInspectElementArgs
{
    public string? Key { get; init; }
    public string? Text { get; init; }
    public string? AriaLabel { get; init; }
    public uint? NodeIndex { get; init; }
    public float? X { get; init; }
    public float? Y { get; init; }
}

internal sealed class McpTweakStyleArgs
{
    public string? Key { get; init; }
    public string? Text { get; init; }
    public string? AriaLabel { get; init; }
    public string? Classes { get; init; }
    public string? TailwindClasses { get; init; }
    public StyleOverridePatch? Patch { get; init; }
    public bool Reset { get; init; }
    public bool ResetAll { get; init; }
}

internal sealed class McpInteractArgs
{
    public required string Action { get; init; }
    public string? Key { get; init; }
    public string? Text { get; init; }
    public string? AriaLabel { get; init; }
    public float? X { get; init; }
    public float? Y { get; init; }
    public float? ToX { get; init; }
    public float? ToY { get; init; }
    public string? Value { get; init; }
    public bool ClearExisting { get; init; }
    public KeyCode? KeyCode { get; init; }
    public KeyModifiers Modifiers { get; init; } = KeyModifiers.None;
    public RaviaThemeMode? Theme { get; init; }
}

internal sealed class McpExportE2eArgs
{
    public string TestClassName { get; init; } = "GeneratedRaviaE2ETests";
    public string TestMethodName { get; init; } = "UserFlow_Succeeds";
    public string Namespace { get; init; } = "App.Tests";
    public string? RootComponentType { get; init; }
    public ExportedE2eStep[]? Steps { get; init; }
}

/// <summary>
/// Cold-path diagnostics description of a single activated <see cref="IRaviaPlugin"/> returned by
/// <c>diagnostics.getPlugins</c> and MCP <c>get_plugins</c>.
/// </summary>
public sealed record DiagnosticsPluginInfo(
    string PluginId,
    string EntryPointType,
    string Origin,
    string[] RegisteredServices,
    string[] RegisteredViewKeys);

/// <summary>
/// Cold-path snapshot of all plugins activated during host startup returned by
/// <c>diagnostics.getPlugins</c> and MCP <c>get_plugins</c>.
/// </summary>
public sealed record DiagnosticsPluginsSnapshot(
    DiagnosticsPluginInfo[] Plugins);
