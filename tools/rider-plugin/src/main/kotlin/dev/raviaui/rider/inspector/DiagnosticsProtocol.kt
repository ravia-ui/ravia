package dev.raviaui.rider.inspector

import com.google.gson.JsonElement

internal data class UiRect(
    val x: Float = 0f,
    val y: Float = 0f,
    val width: Float = 0f,
    val height: Float = 0f
)

internal data class UiPoint(
    val x: Float = 0f,
    val y: Float = 0f
)

internal data class UiTarget(
    val kind: String,
    val query: String? = null,
    val nodeIndex: Long = 0xFFFFFFFFL,
    val componentId: Long = 0L,
    val stableKey: Long = 0L,
    val point: UiPoint? = null
) {
    companion object {
        fun forElement(nodeIndex: Long, componentId: Long, stableKey: Long): UiTarget =
            UiTarget(
                kind = "Element",
                nodeIndex = nodeIndex,
                componentId = componentId,
                stableKey = stableKey
            )
    }
}

internal data class FrameMetricsSnapshot(
    val fullRenderCount: Int = 0,
    val cachedRedrawCount: Int = 0,
    val totalPresentedFrames: Int = 0,
    val layoutSolveCount: Long = 0L,
    val drawCalls: Int = 0,
    val instanceCount: Int = 0,
    val glyphCount: Int = 0,
    val atlasUsedBytes: Long = 0L,
    val nodeCount: Int = 0,
    val isDirty: Boolean = false,
    val hasActiveAnimations: Boolean = false,
    val lastFrameAllocatedBytes: Long = 0L
)

internal data class UiTreeNode(
    val nodeIndex: Long = 0L,
    val parentNodeIndex: Long? = null,
    val kind: String = "Container",
    val componentId: Long = 0L,
    val stableKey: Long = 0L,
    val testId: String? = null,
    val ariaLabel: String? = null,
    val role: String? = null,
    val text: String? = null,
    val placeholder: String? = null,
    val value: String? = null,
    val bounds: UiRect = UiRect(),
    val transformedBounds: UiRect = UiRect(),
    val clippedBounds: UiRect = UiRect(),
    val contentWidth: Float = 0f,
    val contentHeight: Float = 0f,
    val isVisible: Boolean = true,
    val isOccludedByModal: Boolean = false,
    val isInteractive: Boolean = false,
    val isFocused: Boolean = false,
    val isHovered: Boolean = false,
    val isPressed: Boolean = false,
    val isOverlay: Boolean = false,
    val overlayLayer: Int = 0,
    val effectiveOpacity: Float = 1f,
    val fontSize: Float = 0f,
    val fontWeight: Int = 400,
    val overflow: String? = null,
    val textColorHex: String? = null,
    val backgroundColorHex: String? = null,
    val effectiveBackgroundHex: String? = null,
    val scrollOffsetX: Float = 0f,
    val scrollOffsetY: Float = 0f,
    val children: List<UiTreeNode> = emptyList()
)

internal data class UiTreeSnapshot(
    val logicalWidth: Float = 0f,
    val logicalHeight: Float = 0f,
    val physicalWidth: Int = 0,
    val physicalHeight: Int = 0,
    val dpiScale: Float = 1f,
    val inputModality: String = "Pointer",
    val appBackgroundHex: String = "#000000FF",
    val totalNodeCount: Int = 0,
    val metrics: FrameMetricsSnapshot = FrameMetricsSnapshot(),
    val roots: List<UiTreeNode> = emptyList()
)

internal data class DiagnosticsRendererAttemptInfo(
    val attemptIndex: Long = 0L,
    val backendKind: String = "Unknown",
    val failureStage: String = "None",
    val statusCode: Long = 0L,
    val succeeded: Boolean = false,
    val isFallbackAdapter: Boolean = false
)

internal data class DiagnosticsRendererInfo(
    val requestedMode: String = "Auto",
    val activeBackend: String = "Unknown",
    val activeCapabilitiesMask: Long = 0L,
    val softwareCompiled: Boolean = false,
    val wgpuInitialized: Boolean = false,
    val preferSystemSoftwareAdapter: Boolean = false,
    val ignoredEnvironmentOverride: Boolean = false,
    val lastFailureStage: String = "None",
    val adapterName: String? = null,
    val startupAttemptCount: Int = 0,
    val wgpuProbed: Boolean = false,
    val startupAttempts: List<DiagnosticsRendererAttemptInfo> = emptyList()
)

internal data class DiagnosticsServerInfo(
    val serverVersion: String = "",
    val applicationTitle: String = "RaviaApp",
    val boundEndpoint: String = "",
    val activeClientCount: Int = 0,
    val isLiveClockHost: Boolean = true,
    val canResizeWindow: Boolean = true,
    val logicalWidth: Float = 0f,
    val logicalHeight: Float = 0f,
    val dpiScale: Float = 1f,
    val activeOverrideCount: Int = 0,
    val lanEnabled: Boolean = false,
    val lanHost: String? = null,
    val renderer: DiagnosticsRendererInfo? = null
)

internal data class DiagnosticsSourceInfo(
    val filePath: String = "",
    val line: Int = 1,
    val column: Int = 1,
    val tagName: String = "",
    val rawClass: String? = null
)

internal data class DiagnosticsStateEntry(
    val name: String = "",
    val kind: String = "",
    val typeName: String = "",
    val boolValue: Boolean? = null,
    val intValue: Long? = null,
    val doubleValue: Double? = null,
    val stringValue: String? = null,
    val collectionCount: Int? = null,
    val displayValue: String? = null,
    val isMasked: Boolean = false
)

internal data class DiagnosticsBoxModel(
    val bounds: UiRect = UiRect(),
    val clippedBounds: UiRect = UiRect(),
    val contentBounds: UiRect = UiRect(),
    val paddingTop: Float = 0f,
    val paddingRight: Float = 0f,
    val paddingBottom: Float = 0f,
    val paddingLeft: Float = 0f,
    val marginTop: Float = 0f,
    val marginRight: Float = 0f,
    val marginBottom: Float = 0f,
    val marginLeft: Float = 0f,
    val borderWidth: Float = 0f,
    val cornerRadiusTopLeft: Float = 0f,
    val cornerRadiusTopRight: Float = 0f,
    val cornerRadiusBottomRight: Float = 0f,
    val cornerRadiusBottomLeft: Float = 0f
)

internal data class DiagnosticsComputedStyle(
    val direction: String = "Row",
    val justifyContent: String = "FlexStart",
    val alignItems: String = "Stretch",
    val flexWrap: String = "NoWrap",
    val position: String = "Relative",
    val flexGrow: Float = 0f,
    val flexShrink: Float = 1f,
    val isGrid: Boolean = false,
    val gapRow: Float = 0f,
    val gapColumn: Float = 0f,
    val widthSpec: String = "auto",
    val heightSpec: String = "auto",
    val borderColorHex: String? = null
)

internal data class StyleOverridePatch(
    val tailwindClasses: String? = null,
    val paddingAll: Float? = null,
    val paddingX: Float? = null,
    val paddingY: Float? = null,
    val paddingTop: Float? = null,
    val paddingRight: Float? = null,
    val paddingBottom: Float? = null,
    val paddingLeft: Float? = null,
    val marginAll: Float? = null,
    val marginX: Float? = null,
    val marginY: Float? = null,
    val marginTop: Float? = null,
    val marginRight: Float? = null,
    val marginBottom: Float? = null,
    val marginLeft: Float? = null,
    val gap: Float? = null,
    val width: Float? = null,
    val height: Float? = null,
    val borderRadius: Float? = null,
    val borderWidth: Float? = null,
    val fontSize: Float? = null,
    val fontWeight: Int? = null,
    val opacity: Float? = null,
    val background: String? = null,
    val textColor: String? = null,
    val borderColor: String? = null,
    val displayNone: Boolean? = null
)

internal data class DiagnosticsElementInspection(
    val element: UiTreeNode = UiTreeNode(),
    val componentTypeName: String? = null,
    val source: DiagnosticsSourceInfo? = null,
    val callSiteSource: DiagnosticsSourceInfo? = null,
    val boxModel: DiagnosticsBoxModel = DiagnosticsBoxModel(),
    val computedStyle: DiagnosticsComputedStyle? = null,
    val activeStyleOverridePatch: StyleOverridePatch? = null,
    val componentState: List<DiagnosticsStateEntry> = emptyList(),
    val hasStyleOverride: Boolean = false,
    val isSubtreeMemoized: Boolean = false
)

internal data class DiagnosticsOverlayOptions(
    val showBoxModel: Boolean = false,
    val showHud: Boolean = false,
    val showSafeAreas: Boolean = false,
    val showMemoizationFlash: Boolean = false,
    val pickMode: Boolean = false,
    val showPerfPill: Boolean? = null,
    val showDevMenu: Boolean? = null,
    val inspectedTarget: UiTarget? = null
)

internal data class DiagnosticsFrameTimingRecord(
    val sequence: Long = 0L,
    val frameNumber: Int = 0,
    val buildMs: Double = 0.0,
    val layoutMs: Double = 0.0,
    val gpuMs: Double = 0.0,
    val totalMs: Double = 0.0,
    val layoutIncludedInGpu: Boolean = false,
    val allocBytes: Long = 0L,
    val drawCalls: Int = 0,
    val instanceCount: Int = 0,
    val glyphCount: Int = 0,
    val nodeCount: Int = 0,
    val memoHits: Int = 0,
    val memoMisses: Int = 0,
    val stepKind: String = "FullRender",
    val timestampUtcMs: Long = 0L,
    val backdropBlurCount: Int = 0,
    val foregroundBlurCount: Int = 0,
    val liquidGlassCount: Int = 0,
    val fxCoreCount: Int = 0,
    val fxProceduralCount: Int = 0,
    val fxPassCount: Int = 0,
    val innerShadowCount: Int = 0,
    val lightSceneCount: Int = 0,
    val lightSourceCount: Int = 0,
    val lightOccluderCount: Int = 0,
    val computeDispatchCount: Int = 0,
    val activeCapabilitiesMask: Long = 0L,
    val activeBackend: String = "Unknown"
)

internal data class DiagnosticsVramBreakdown(
    val glyphAtlasUsedBytes: Long = 0L,
    val imageCacheResidentBytes: Long = 0L,
    val imageCacheBudgetBytes: Long = 0L,
    val imageAtlasCount: Int = 0,
    val imageStandaloneCount: Int = 0,
    val imageAtlasAllocated: Boolean = false,
    val viewportResidentBytes: Long = 0L,
    val viewportBudgetBytes: Long = 0L,
    val activeViewportCount: Int = 0,
    val videoResidentBytes: Long = 0L,
    val videoBudgetBytes: Long = 0L,
    val activeVideoCount: Int = 0,
    val canvasCommandCount: Int = 0,
    val canvasPointCount: Int = 0,
    val canvasStagingBytes: Long = 0L,
    val swapchainEstimatedBytes: Long = 0L,
    val totalGpuEstimatedBytes: Long = 0L,
    val processFootprintBytes: Long = 0L,
    val backdropBlurPassCount: Int = 0,
    val liquidGlassPassCount: Int = 0,
    val fxDescriptorCount: Int = 0,
    val fxCorePassCount: Int = 0,
    val fxProceduralPassCount: Int = 0,
    val innerShadowCount: Int = 0,
    val lightSceneCount: Int = 0,
    val lightSourceCount: Int = 0,
    val lightOccluderCount: Int = 0,
    val fxStagingBytes: Long = 0L,
    val viewportPipelineCount: Int = 0,
    val viewportBufferCount: Int = 0,
    val computeShadersSupported: Boolean = false,
    val computeDispatchCount: Int = 0,
    val activeCapabilitiesMask: Long = 0L,
    val activeBackend: String = "Unknown",
    val requestedMode: String = "Auto",
    val wgpuInitialized: Boolean = false,
    val cpuPixelBufferCount: Int = 0,
    val cpuPixelBufferBytes: Long = 0L
)

internal data class DiagnosticsProfilerFramesSnapshot(
    val latestSequence: Long = 0L,
    val currentFps: Double = 0.0,
    val frames: List<DiagnosticsFrameTimingRecord> = emptyList(),
    val vram: DiagnosticsVramBreakdown = DiagnosticsVramBreakdown()
)

internal data class DiagnosticsMemoMissRecord(
    val sequence: Long = 0L,
    val frameNumber: Int = 0,
    val componentId: Long = 0L,
    val parentComponentId: Long = 0L,
    val componentTypeName: String = "",
    val reason: String = "None",
    val nodeCount: Int = 0
)

internal data class DiagnosticsMemoMissSnapshot(
    val latestSequence: Long = 0L,
    val totalMemoMissCount: Long = 0L,
    val totalMemoHitCount: Long = 0L,
    val misses: List<DiagnosticsMemoMissRecord> = emptyList()
)

internal data class DiagnosticsHttpHeader(
    val name: String = "",
    val value: String = ""
)

internal data class DiagnosticsHttpRecord(
    val sequence: Long = 0L,
    val method: String = "GET",
    val url: String = "",
    val displayPath: String = "/",
    val statusCode: Int = 0,
    val isSuccess: Boolean = false,
    val durationMs: Double = 0.0,
    val requestBytes: Long = 0L,
    val responseBytes: Long = 0L,
    val requestHeaders: List<DiagnosticsHttpHeader> = emptyList(),
    val responseHeaders: List<DiagnosticsHttpHeader> = emptyList(),
    val requestBodyPreview: String? = null,
    val responseBodyPreview: String? = null,
    val bodyTruncated: Boolean = false,
    val error: String? = null,
    val startedAtUtc: String = ""
)

internal data class DiagnosticsNetworkSnapshot(
    val latestSequence: Long = 0L,
    val totalCapturedCount: Long = 0L,
    val requests: List<DiagnosticsHttpRecord> = emptyList()
)

internal data class DiagnosticsActiveOverrideInfo(
    val componentId: Long = 0L,
    val stableKey: Long = 0L,
    val patch: StyleOverridePatch = StyleOverridePatch()
)

internal data class DiagnosticsSubscribeOptions(
    val events: List<String>? = null,
    val frameThrottleMs: Int = 100,
    val includeHoverPick: Boolean = false
)

internal data class DiagnosticsSubscriptionResult(
    val subscribedEvents: List<String> = emptyList(),
    val frameThrottleMs: Int = 100,
    val includeHoverPick: Boolean = false
)

internal data class DiagnosticsFrameUpdatedEvent(
    val frameSequence: Long = 0L,
    val totalPresentedFrames: Int = 0,
    val fullRenderCount: Int = 0,
    val cachedRedrawCount: Int = 0,
    val nodeCount: Int = 0,
    val drawCalls: Int = 0,
    val instanceCount: Int = 0,
    val lastFrameCpuMs: Double = 0.0,
    val lastFrameAllocatedBytes: Long = 0L,
    val isDirty: Boolean = false,
    val hasActiveAnimations: Boolean = false,
    val treeVersion: Long = 0L
)

internal data class DiagnosticsNodePickedEvent(
    val nodeIndex: Long = 0L,
    val componentId: Long = 0L,
    val stableKey: Long = 0L,
    val locked: Boolean = false,
    val x: Float = 0f,
    val y: Float = 0f,
    val source: DiagnosticsSourceInfo? = null
)

internal data class DiagnosticsStyleOverrideChangedEvent(
    val componentId: Long = 0L,
    val stableKey: Long = 0L,
    val clearedAll: Boolean = false,
    val hasOverride: Boolean = false,
    val patch: StyleOverridePatch? = null
)

internal data class RpcListActiveOverridesResult(
    val overrides: List<DiagnosticsActiveOverrideInfo> = emptyList()
)

internal data class RpcClearStyleOverridesResult(
    val clearedCount: Int = 0
)

internal data class JsonRpcErrorDetail(
    val code: Int = 0,
    val message: String = ""
)

internal data class JsonRpcRequest(
    val jsonrpc: String = "2.0",
    val id: Long,
    val method: String,
    val params: Any? = null
)

internal data class JsonRpcMessage(
    val id: JsonElement? = null,
    val method: String? = null,
    val params: JsonElement? = null,
    val result: JsonElement? = null,
    val error: JsonRpcErrorDetail? = null
)
