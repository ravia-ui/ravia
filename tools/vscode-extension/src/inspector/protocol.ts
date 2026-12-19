export interface UiRect {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface UiPoint {
  x: number;
  y: number;
}

export interface UiTarget {
  kind: 'Key' | 'Text' | 'AriaLabel' | 'Role' | 'Element' | 'Point';
  query?: string;
  nodeIndex?: number;
  componentId?: number;
  stableKey?: number;
  point?: UiPoint;
}

export interface FrameMetricsSnapshot {
  fullRenderCount: number;
  cachedRedrawCount: number;
  totalPresentedFrames: number;
  layoutSolveCount: number;
  drawCalls: number;
  instanceCount: number;
  glyphCount: number;
  atlasUsedBytes: number;
  nodeCount: number;
  isDirty: boolean;
  hasActiveAnimations: boolean;
  lastFrameAllocatedBytes: number;
}

export interface UiTreeNode {
  nodeIndex: number;
  parentNodeIndex?: number | null;
  kind: string;
  componentId: number;
  stableKey: number;
  testId?: string | null;
  ariaLabel?: string | null;
  role?: string | null;
  text?: string | null;
  placeholder?: string | null;
  value?: string | null;
  bounds: UiRect;
  transformedBounds: UiRect;
  clippedBounds: UiRect;
  contentWidth: number;
  contentHeight: number;
  isVisible: boolean;
  isOccludedByModal: boolean;
  isInteractive: boolean;
  isFocused: boolean;
  isHovered: boolean;
  isPressed: boolean;
  isOverlay: boolean;
  overlayLayer: number;
  effectiveOpacity: number;
  fontSize: number;
  fontWeight: number;
  overflow?: string;
  textColorHex?: string | null;
  backgroundColorHex?: string | null;
  effectiveBackgroundHex?: string | null;
  scrollOffsetX: number;
  scrollOffsetY: number;
  children: UiTreeNode[];
}

export interface UiTreeSnapshot {
  logicalWidth: number;
  logicalHeight: number;
  physicalWidth: number;
  physicalHeight: number;
  dpiScale: number;
  inputModality: string;
  appBackgroundHex: string;
  totalNodeCount: number;
  metrics: FrameMetricsSnapshot;
  roots: UiTreeNode[];
}

export interface DiagnosticsRendererAttemptInfo {
  attemptIndex: number;
  backendKind: string;
  failureStage: string;
  statusCode: number;
  succeeded: boolean;
  isFallbackAdapter: boolean;
}

export interface DiagnosticsRendererInfo {
  requestedMode: string;
  activeBackend: string;
  activeCapabilitiesMask: number;
  softwareCompiled: boolean;
  wgpuInitialized: boolean;
  preferSystemSoftwareAdapter: boolean;
  ignoredEnvironmentOverride: boolean;
  lastFailureStage: string;
  adapterName?: string | null;
  startupAttemptCount: number;
  wgpuProbed: boolean;
  startupAttempts: DiagnosticsRendererAttemptInfo[];
}

export interface DiagnosticsServerInfo {
  serverVersion: string;
  applicationTitle: string;
  boundEndpoint: string;
  activeClientCount: number;
  isLiveClockHost: boolean;
  canResizeWindow: boolean;
  logicalWidth: number;
  logicalHeight: number;
  dpiScale: number;
  activeOverrideCount?: number;
  lanEnabled?: boolean;
  lanHost?: string | null;
  renderer?: DiagnosticsRendererInfo | null;
}

export interface DiagnosticsSourceInfo {
  filePath: string;
  line: number;
  column: number;
  tagName: string;
  rawClass?: string | null;
}

export interface DiagnosticsStateEntry {
  name: string;
  kind: string;
  typeName: string;
  displayValue?: string | null;
  isMasked?: boolean;
}

export interface DiagnosticsBoxModel {
  bounds: UiRect;
  clippedBounds: UiRect;
  contentBounds: UiRect;
  paddingTop: number;
  paddingRight: number;
  paddingBottom: number;
  paddingLeft: number;
  marginTop: number;
  marginRight: number;
  marginBottom: number;
  marginLeft: number;
  borderWidth: number;
  cornerRadiusTopLeft: number;
  cornerRadiusTopRight: number;
  cornerRadiusBottomRight: number;
  cornerRadiusBottomLeft: number;
}

export interface DiagnosticsComputedStyle {
  direction: string;
  justifyContent: string;
  alignItems: string;
  flexWrap: string;
  position: string;
  flexGrow: number;
  flexShrink: number;
  isGrid: boolean;
  gapRow: number;
  gapColumn: number;
  widthSpec: string;
  heightSpec: string;
  borderColorHex?: string | null;
}

export interface StyleOverridePatch {
  tailwindClasses?: string | null;
  paddingAll?: number | null;
  paddingX?: number | null;
  paddingY?: number | null;
  paddingTop?: number | null;
  paddingRight?: number | null;
  paddingBottom?: number | null;
  paddingLeft?: number | null;
  marginAll?: number | null;
  marginX?: number | null;
  marginY?: number | null;
  marginTop?: number | null;
  marginRight?: number | null;
  marginBottom?: number | null;
  marginLeft?: number | null;
  gap?: number | null;
  width?: number | null;
  height?: number | null;
  borderRadius?: number | null;
  borderWidth?: number | null;
  fontSize?: number | null;
  fontWeight?: number | null;
  opacity?: number | null;
  background?: string | null;
  textColor?: string | null;
  borderColor?: string | null;
  displayNone?: boolean | null;
}

export interface DiagnosticsElementInspection {
  element: UiTreeNode;
  componentTypeName?: string | null;
  source?: DiagnosticsSourceInfo | null;
  callSiteSource?: DiagnosticsSourceInfo | null;
  boxModel: DiagnosticsBoxModel;
  computedStyle?: DiagnosticsComputedStyle | null;
  activeStyleOverridePatch?: StyleOverridePatch | null;
  componentState: DiagnosticsStateEntry[];
  hasStyleOverride: boolean;
  isSubtreeMemoized: boolean;
}

export interface DiagnosticsOverlayOptions {
  showBoxModel: boolean;
  showHud: boolean;
  showSafeAreas: boolean;
  showMemoizationFlash: boolean;
  pickMode: boolean;
  showPerfPill?: boolean;
  showDevMenu?: boolean;
  inspectedTarget?: UiTarget | null;
}

export interface DiagnosticsFrameTimingRecord {
  sequence: number;
  frameNumber: number;
  buildMs: number;
  layoutMs: number;
  gpuMs: number;
  totalMs: number;
  layoutIncludedInGpu: boolean;
  allocBytes: number;
  drawCalls: number;
  instanceCount: number;
  glyphCount: number;
  nodeCount: number;
  memoHits: number;
  memoMisses: number;
  stepKind: string;
  timestampUtcMs: number;
  backdropBlurCount?: number;
  foregroundBlurCount?: number;
  liquidGlassCount?: number;
  fxCoreCount?: number;
  fxProceduralCount?: number;
  fxPassCount?: number;
  innerShadowCount?: number;
  lightSceneCount?: number;
  lightSourceCount?: number;
  lightOccluderCount?: number;
  computeDispatchCount?: number;
  activeCapabilitiesMask?: number;
  activeBackend?: string;
}

export interface DiagnosticsVramBreakdown {
  glyphAtlasUsedBytes: number;
  imageCacheResidentBytes: number;
  imageCacheBudgetBytes: number;
  imageAtlasCount: number;
  imageStandaloneCount: number;
  imageAtlasAllocated: boolean;
  viewportResidentBytes: number;
  viewportBudgetBytes: number;
  activeViewportCount: number;
  videoResidentBytes: number;
  videoBudgetBytes: number;
  activeVideoCount: number;
  canvasCommandCount: number;
  canvasPointCount: number;
  canvasStagingBytes: number;
  swapchainEstimatedBytes: number;
  totalGpuEstimatedBytes: number;
  processFootprintBytes: number;
  backdropBlurPassCount?: number;
  liquidGlassPassCount?: number;
  fxDescriptorCount?: number;
  fxCorePassCount?: number;
  fxProceduralPassCount?: number;
  innerShadowCount?: number;
  lightSceneCount?: number;
  lightSourceCount?: number;
  lightOccluderCount?: number;
  fxStagingBytes?: number;
  viewportPipelineCount?: number;
  viewportBufferCount?: number;
  computeShadersSupported?: boolean;
  computeDispatchCount?: number;
  activeCapabilitiesMask?: number;
  activeBackend?: string;
  requestedMode?: string;
  wgpuInitialized?: boolean;
  cpuPixelBufferCount?: number;
  cpuPixelBufferBytes?: number;
}

export interface DiagnosticsProfilerFramesSnapshot {
  latestSequence: number;
  currentFps: number;
  frames: DiagnosticsFrameTimingRecord[];
  vram: DiagnosticsVramBreakdown;
}

export interface DiagnosticsMemoMissRecord {
  sequence: number;
  frameNumber: number;
  componentId: number;
  parentComponentId: number;
  componentTypeName: string;
  reason: string;
  nodeCount: number;
}

export interface DiagnosticsMemoMissSnapshot {
  latestSequence: number;
  totalMemoMissCount: number;
  totalMemoHitCount: number;
  misses: DiagnosticsMemoMissRecord[];
}

export interface DiagnosticsHttpHeader {
  name: string;
  value: string;
}

export interface DiagnosticsHttpRecord {
  sequence: number;
  method: string;
  url: string;
  displayPath: string;
  statusCode: number;
  isSuccess: boolean;
  durationMs: number;
  requestBytes: number;
  responseBytes: number;
  requestHeaders: DiagnosticsHttpHeader[];
  responseHeaders: DiagnosticsHttpHeader[];
  requestBodyPreview?: string | null;
  responseBodyPreview?: string | null;
  bodyTruncated: boolean;
  error?: string | null;
  startedAtUtc: string;
}

export interface DiagnosticsNetworkSnapshot {
  latestSequence: number;
  totalCapturedCount: number;
  requests: DiagnosticsHttpRecord[];
}

export type InspectorTabId = 'inspector' | 'profiler' | 'vram' | 'network';

export interface DiagnosticsActiveOverrideInfo {
  componentId: number;
  stableKey: number;
  patch: StyleOverridePatch;
}

export interface DiagnosticsSubscribeOptions {
  events?: string[];
  frameThrottleMs?: number;
  includeHoverPick?: boolean;
}

export interface DiagnosticsSubscriptionResult {
  subscribedEvents: string[];
  frameThrottleMs: number;
  includeHoverPick: boolean;
}

export interface DiagnosticsFrameUpdatedEvent {
  frameSequence: number;
  totalPresentedFrames: number;
  fullRenderCount: number;
  cachedRedrawCount: number;
  nodeCount: number;
  drawCalls: number;
  instanceCount: number;
  lastFrameCpuMs: number;
  lastFrameAllocatedBytes: number;
  isDirty: boolean;
  hasActiveAnimations: boolean;
  treeVersion: number;
}

export interface DiagnosticsNodePickedEvent {
  nodeIndex: number;
  componentId: number;
  stableKey: number;
  locked: boolean;
  x: number;
  y: number;
  source?: DiagnosticsSourceInfo | null;
}

export interface DiagnosticsStyleOverrideChangedEvent {
  componentId: number;
  stableKey: number;
  clearedAll: boolean;
  hasOverride: boolean;
  patch?: StyleOverridePatch | null;
}

export type TargetKind = 'local' | 'ios-simulator' | 'android' | 'ios-physical';

export interface InspectorTarget {
  id: string;
  kind: TargetKind;
  label: string;
  endpointUri?: string;
  deviceId?: string;
  detail?: string;
}

export interface NodeIdentity {
  componentId: number;
  stableKey: number;
  nodeIndex: number;
}

export interface OverlayToggleState {
  showBoxModel: boolean;
  showHud: boolean;
  showSafeAreas: boolean;
  showMemoizationFlash: boolean;
  pickMode: boolean;
}

// Extension Host -> Webview typed messages
export type HostToWebviewMessage =
  | {
      type: 'state';
      connected: boolean;
      statusText: string;
      targets: InspectorTarget[];
      selectedTargetId?: string;
      serverInfo?: DiagnosticsServerInfo | null;
      tree?: UiTreeSnapshot | null;
      selectedIdentity?: NodeIdentity | null;
      inspection?: DiagnosticsElementInspection | null;
      activeOverrideKeys: string[];
      overlay: OverlayToggleState;
      themeMode: 'Dark' | 'Light';
      hudText: string;
      error?: string | null;
      activeTab?: InspectorTabId;
      profilerFrames?: DiagnosticsProfilerFramesSnapshot | null;
      memoMisses?: DiagnosticsMemoMissSnapshot | null;
      vram?: DiagnosticsVramBreakdown | null;
      network?: DiagnosticsNetworkSnapshot | null;
    }
  | { type: 'hud'; hudText: string }
  | { type: 'error'; message: string | null }
  | {
      type: 'profilerData';
      profilerFrames?: DiagnosticsProfilerFramesSnapshot | null;
      memoMisses?: DiagnosticsMemoMissSnapshot | null;
      vram?: DiagnosticsVramBreakdown | null;
      network?: DiagnosticsNetworkSnapshot | null;
    };

// Webview -> Extension Host typed messages
export type WebviewToHostMessage =
  | { type: 'ready' }
  | { type: 'refreshTargets' }
  | { type: 'connect'; targetId?: string; customUrl?: string }
  | { type: 'disconnect' }
  | { type: 'selectNode'; identity: NodeIdentity }
  | { type: 'jumpToSource'; source: DiagnosticsSourceInfo }
  | { type: 'jumpToNodeSource'; identity: NodeIdentity }
  | { type: 'setOverlay'; overlay: OverlayToggleState }
  | { type: 'toggleTheme' }
  | { type: 'applyPatch'; identity: NodeIdentity; patch: StyleOverridePatch }
  | { type: 'clearOverride'; identity: NodeIdentity }
  | { type: 'clearAllOverrides' }
  | { type: 'copyTailwind'; text: string }
  | { type: 'setActiveTab'; tab: InspectorTabId }
  | { type: 'refreshActiveTab' }
  | { type: 'resetProfiler' }
  | { type: 'clearNetwork' };
