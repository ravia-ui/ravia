using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Diagnostics;

/// <summary>
/// NativeAOT source-generated JSON serialization context for <c>Ravia.Diagnostics</c> JSON-RPC 2.0
/// loopback WebSocket messages and BOM-free compact MCP stdio framing (<c>WriteIndented = false</c>,
/// zero runtime reflection, zero <c>IL2026</c>/<c>IL3050</c>).
/// </summary>
[ExcludeFromCodeCoverage]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false,
    Converters = [
        typeof(JsonStringEnumConverter<ElementKind>),
        typeof(JsonStringEnumConverter<AccessibilityRole>),
        typeof(JsonStringEnumConverter<InputModality>),
        typeof(JsonStringEnumConverter<OverflowMode>),
        typeof(JsonStringEnumConverter<UiTargetKind>),
        typeof(JsonStringEnumConverter<TextMatchMode>),
        typeof(JsonStringEnumConverter<ScrollSearchDirection>),
        typeof(JsonStringEnumConverter<RaviaThemeMode>),
        typeof(JsonStringEnumConverter<VisualLintRule>),
        typeof(JsonStringEnumConverter<KeyCode>),
        typeof(JsonStringEnumConverter<KeyModifiers>),
        typeof(JsonStringEnumConverter<DiagnosticsMemberKind>),
        typeof(JsonStringEnumConverter<FlexDirection>),
        typeof(JsonStringEnumConverter<JustifyContent>),
        typeof(JsonStringEnumConverter<AlignItems>),
        typeof(JsonStringEnumConverter<FlexWrap>),
        typeof(JsonStringEnumConverter<PositionMode>),
        typeof(JsonStringEnumConverter<MemoizationMissReason>),
        typeof(JsonStringEnumConverter<FrameStepKind>),
        typeof(JsonStringEnumConverter<RaviaRendererMode>),
        typeof(JsonStringEnumConverter<RaviaRendererBackendKind>),
        typeof(JsonStringEnumConverter<RaviaRendererFailureStage>),
        typeof(JsonStringEnumConverter<StyleOrigin>),
        typeof(JsonStringEnumConverter<StyleConditionBucket>),
        typeof(JsonStringEnumConverter<StyleConditionFlags>),
        typeof(JsonStringEnumConverter<StyleBreakpointBucket>),
        typeof(JsonStringEnumConverter<StyleImpact>),
        typeof(JsonStringEnumConverter<ColorScheme>),
        typeof(JsonStringEnumConverter<SystemColorScheme>),
        typeof(JsonStringEnumConverter<StyleDeclarationStatus>),
        typeof(JsonStringEnumConverter<StyleSafetyAdjustmentKind>)
    ])]
[JsonSerializable(typeof(JsonRpcRequestEnvelope))]
[JsonSerializable(typeof(JsonRpcResponseEnvelope))]
[JsonSerializable(typeof(JsonRpcNotificationEnvelope))]
[JsonSerializable(typeof(JsonRpcErrorDetail))]
[JsonSerializable(typeof(DiagnosticsServerInfo))]
[JsonSerializable(typeof(DiagnosticsRendererInfo))]
[JsonSerializable(typeof(DiagnosticsRendererAttemptInfo))]
[JsonSerializable(typeof(DiagnosticsRendererAttemptInfo[]))]
[JsonSerializable(typeof(DiagnosticsSourceInfo))]
[JsonSerializable(typeof(DiagnosticsStateEntry))]
[JsonSerializable(typeof(DiagnosticsStateEntry[]))]
[JsonSerializable(typeof(List<DiagnosticsStateEntry>))]
[JsonSerializable(typeof(DiagnosticsBoxModel))]
[JsonSerializable(typeof(DiagnosticsComputedStyle))]
[JsonSerializable(typeof(DiagnosticsActiveOverrideInfo))]
[JsonSerializable(typeof(DiagnosticsActiveOverrideInfo[]))]
[JsonSerializable(typeof(DiagnosticsSubscribeOptions))]
[JsonSerializable(typeof(DiagnosticsSubscriptionResult))]
[JsonSerializable(typeof(DiagnosticsFrameUpdatedEvent))]
[JsonSerializable(typeof(DiagnosticsNodePickedEvent))]
[JsonSerializable(typeof(DiagnosticsStyleOverrideChangedEvent))]
[JsonSerializable(typeof(DiagnosticsElementInspection))]
[JsonSerializable(typeof(DiagnosticsDuplicateTargetInfo))]
[JsonSerializable(typeof(DiagnosticsOverlayOptions))]
[JsonSerializable(typeof(StyleOverridePatch))]
[JsonSerializable(typeof(DiagnosticsHotReloadStatus))]
[JsonSerializable(typeof(RpcHotReloadTriggerResult))]
[JsonSerializable(typeof(RpcApplyMetadataDeltaParams))]
[JsonSerializable(typeof(RpcApplySourceStylePatchParams))]
[JsonSerializable(typeof(RpcApplySourceStylePatchResult))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(RpcUnsubscribeParams))]
[JsonSerializable(typeof(RpcListActiveOverridesResult))]
[JsonSerializable(typeof(ExportedE2eStep))]
[JsonSerializable(typeof(ExportedE2eStep[]))]
[JsonSerializable(typeof(UiTreeSnapshot))]
[JsonSerializable(typeof(UiTreeNode))]
[JsonSerializable(typeof(UiElementRef))]
[JsonSerializable(typeof(UiElementRef[]))]
[JsonSerializable(typeof(List<UiElementRef>))]
[JsonSerializable(typeof(UiTarget))]
[JsonSerializable(typeof(UiRect))]
[JsonSerializable(typeof(UiPoint))]
[JsonSerializable(typeof(SafeAreaInsets))]
[JsonSerializable(typeof(SettleOptions))]
[JsonSerializable(typeof(SettleResult))]
[JsonSerializable(typeof(FrameMetricsSnapshot))]
[JsonSerializable(typeof(RuntimeErrorRecord))]
[JsonSerializable(typeof(RuntimeErrorRecord[]))]
[JsonSerializable(typeof(VisualLintReport))]
[JsonSerializable(typeof(VisualLintViolation))]
[JsonSerializable(typeof(RpcFindByKeyParams))]
[JsonSerializable(typeof(RpcFindByTextParams))]
[JsonSerializable(typeof(RpcFindByAriaLabelParams))]
[JsonSerializable(typeof(RpcFindByRoleParams))]
[JsonSerializable(typeof(RpcTargetParams))]
[JsonSerializable(typeof(RpcLongPressParams))]
[JsonSerializable(typeof(RpcDragParams))]
[JsonSerializable(typeof(RpcPinchParams))]
[JsonSerializable(typeof(RpcScrollUntilVisibleParams))]
[JsonSerializable(typeof(RpcEnterTextParams))]
[JsonSerializable(typeof(RpcSendKeyParams))]
[JsonSerializable(typeof(RpcSetViewportParams))]
[JsonSerializable(typeof(RpcSetThemeParams))]
[JsonSerializable(typeof(RpcCapturePngResult))]
[JsonSerializable(typeof(RpcSetStyleOverrideParams))]
[JsonSerializable(typeof(RpcClearStyleOverridesResult))]
[JsonSerializable(typeof(RpcAckResult))]
[JsonSerializable(typeof(RpcBackResult))]
[JsonSerializable(typeof(McpServerCapabilities))]
[JsonSerializable(typeof(McpToolsCapability))]
[JsonSerializable(typeof(McpImplementationInfo))]
[JsonSerializable(typeof(McpInitializeResult))]
[JsonSerializable(typeof(McpToolDefinition))]
[JsonSerializable(typeof(McpToolDefinition[]))]
[JsonSerializable(typeof(McpToolsListResult))]
[JsonSerializable(typeof(McpCallToolParams))]
[JsonSerializable(typeof(McpContentBlock))]
[JsonSerializable(typeof(McpContentBlock[]))]
[JsonSerializable(typeof(McpCallToolResult))]
[JsonSerializable(typeof(McpInspectElementArgs))]
[JsonSerializable(typeof(McpTweakStyleArgs))]
[JsonSerializable(typeof(McpInteractArgs))]
[JsonSerializable(typeof(McpExportE2eArgs))]
[JsonSerializable(typeof(DiagnosticsFrameTimingRecord))]
[JsonSerializable(typeof(DiagnosticsFrameTimingRecord[]))]
[JsonSerializable(typeof(DiagnosticsVramBreakdown))]
[JsonSerializable(typeof(DiagnosticsProfilerFramesSnapshot))]
[JsonSerializable(typeof(DiagnosticsMemoMissRecord))]
[JsonSerializable(typeof(DiagnosticsMemoMissRecord[]))]
[JsonSerializable(typeof(DiagnosticsMemoMissSnapshot))]
[JsonSerializable(typeof(DiagnosticsHttpHeader))]
[JsonSerializable(typeof(DiagnosticsHttpHeader[]))]
[JsonSerializable(typeof(DiagnosticsHttpRecord))]
[JsonSerializable(typeof(DiagnosticsHttpRecord[]))]
[JsonSerializable(typeof(DiagnosticsNetworkSnapshot))]
[JsonSerializable(typeof(RpcProfilerQueryParams))]
[JsonSerializable(typeof(RpcNetworkQueryParams))]
[JsonSerializable(typeof(ulong[]))]
[JsonSerializable(typeof(DiagnosticsStyleSystemInfo))]
[JsonSerializable(typeof(DiagnosticsStyleScopeEntry))]
[JsonSerializable(typeof(DiagnosticsStyleScopeEntry[]))]
[JsonSerializable(typeof(DiagnosticsStyleDeclaration))]
[JsonSerializable(typeof(DiagnosticsStyleDeclaration[]))]
[JsonSerializable(typeof(DiagnosticsStylePropertyEntry))]
[JsonSerializable(typeof(DiagnosticsStylePropertyEntry[]))]
[JsonSerializable(typeof(DiagnosticsStyleSafetyAdjustment))]
[JsonSerializable(typeof(DiagnosticsStyleSafetyAdjustment[]))]
[JsonSerializable(typeof(DiagnosticsEffectiveStyleInspection))]
[JsonSerializable(typeof(DiagnosticsInspectEffectiveStyleParams))]
[JsonSerializable(typeof(DiagnosticsPluginInfo))]
[JsonSerializable(typeof(DiagnosticsPluginInfo[]))]
[JsonSerializable(typeof(DiagnosticsPluginsSnapshot))]
internal sealed partial class RaviaDiagnosticsJsonContext : JsonSerializerContext;
