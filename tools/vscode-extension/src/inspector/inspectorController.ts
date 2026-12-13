import * as vscode from 'vscode';
import { ActiveTunnel, DeviceTunnelManager } from './deviceTunnelManager';
import { DiagnosticsClient } from './diagnosticsClient';
import { InspectorPanel } from './inspectorPanel';
import { InspectorSidebarProvider } from './inspectorSidebarProvider';
import {
  DiagnosticsElementInspection,
  DiagnosticsFrameUpdatedEvent,
  DiagnosticsMemoMissSnapshot,
  DiagnosticsNetworkSnapshot,
  DiagnosticsNodePickedEvent,
  DiagnosticsProfilerFramesSnapshot,
  DiagnosticsServerInfo,
  DiagnosticsStyleOverrideChangedEvent,
  DiagnosticsVramBreakdown,
  InspectorTabId,
  InspectorTarget,
  NodeIdentity,
  OverlayToggleState,
  StyleOverridePatch,
  UiTreeSnapshot,
  WebviewToHostMessage,
} from './protocol';
import { findNodeByIdentity, overrideKey, targetForIdentity } from './treeHelpers';

/**
 * Coordinates the single Extension-Host [DiagnosticsClient] + [DeviceTunnelManager] session and keeps both
 * the Activity Bar [InspectorSidebarProvider] and the full [InspectorPanel] Webview in sync.
 */
export class InspectorController implements vscode.Disposable {
  private readonly tunnelManager = new DeviceTunnelManager();
  private readonly panel: InspectorPanel;
  readonly sidebarProvider = new InspectorSidebarProvider();

  private activeTunnel: ActiveTunnel | undefined;
  private activeClient: DiagnosticsClient | undefined;
  private targets: InspectorTarget[] = [];
  private selectedTargetId: string | undefined;
  private serverInfo: DiagnosticsServerInfo | null = null;
  private tree: UiTreeSnapshot | null = null;
  private selectedIdentity: NodeIdentity | null = null;
  private inspection: DiagnosticsElementInspection | null = null;
  private activeOverrideKeys = new Set<string>();
  private lastTreeVersion = -1;
  private statusText = 'Disconnected';
  private hudText = 'Idle';
  private lastError: string | null = null;
  private themeMode: 'Dark' | 'Light' = 'Dark';
  private overlay: OverlayToggleState = {
    showBoxModel: true,
    showHud: true,
    showSafeAreas: false,
    showMemoizationFlash: false,
    pickMode: false,
  };
  private activeTab: InspectorTabId = 'inspector';
  private profilerFrames: DiagnosticsProfilerFramesSnapshot | null = null;
  private memoMisses: DiagnosticsMemoMissSnapshot | null = null;
  private vram: DiagnosticsVramBreakdown | null = null;
  private network: DiagnosticsNetworkSnapshot | null = null;
  private tabRefreshTimer: NodeJS.Timeout | undefined;
  private lastTabRefreshAt = 0;
  private animatedRefreshTimer: NodeJS.Timeout | undefined;
  private connectGen = 0;
  private disposed = false;

  constructor(private readonly context: vscode.ExtensionContext) {
    this.panel = new InspectorPanel(context.extensionUri, (msg) => {
      void this.handleWebviewMessage(msg);
    });
    void this.refreshTargets();
  }

  async openPanel(selectIdentity?: NodeIdentity): Promise<void> {
    this.panel.reveal();
    if (this.targets.length === 0) {
      await this.refreshTargets();
    }
    if (selectIdentity && this.activeClient?.isOpen) {
      await this.selectAndInspectNode(selectIdentity, true);
    } else {
      this.broadcastState();
    }
  }

  async refreshTargets(): Promise<void> {
    const config = vscode.workspace.getConfiguration('ravia');
    const defaultPort = config.get<number>('diagnostics.defaultPort') ?? 5921;
    const authToken = this.resolveAuthToken();
    this.targets = await this.tunnelManager.discoverTargets(defaultPort, authToken);
    if (!this.selectedTargetId && this.targets.length > 0) {
      this.selectedTargetId = this.targets[0].id;
    }
    this.broadcastState();
  }

  async connect(targetId?: string, customUrl?: string): Promise<void> {
    const gen = ++this.connectGen;
    await this.disconnectInternal(false);
    if (this.disposed || this.connectGen !== gen) return;
    const config = vscode.workspace.getConfiguration('ravia');
    const defaultPort = config.get<number>('diagnostics.defaultPort') ?? 5921;
    const authToken = this.resolveAuthToken();

    let target: InspectorTarget | undefined;
    if (customUrl && customUrl.trim().length > 0) {
      const normalized = customUrl.trim();
      let parsed: URL;
      try {
        parsed = new URL(normalized);
      } catch {
        this.lastError = 'Invalid WebSocket URL (expected ws:// or wss://).';
        this.broadcastState();
        return;
      }
      if ((parsed.protocol !== 'ws:' && parsed.protocol !== 'wss:') || !parsed.hostname) {
        this.lastError = 'Invalid WebSocket URL (expected ws:// or wss://).';
        this.broadcastState();
        return;
      }
      target = { id: `custom:${normalized}`, kind: 'local', label: normalized, endpointUri: normalized };
    } else {
      if (this.targets.length === 0) {
        await this.refreshTargets();
      }
      if (this.disposed || this.connectGen !== gen) return;
      target = this.targets.find((t) => t.id === (targetId ?? this.selectedTargetId)) ?? this.targets[0];
    }

    if (!target) {
      target = {
        id: `local:${defaultPort}`,
        kind: 'local',
        label: `Local (127.0.0.1:${defaultPort})`,
        endpointUri: `ws://127.0.0.1:${defaultPort}/`,
      };
    }

    this.selectedTargetId = target.id;
    this.statusText = `Connecting to ${target.label}…`;
    this.lastError = null;
    this.broadcastState();

    let tunnel: ActiveTunnel | undefined;
    let client: DiagnosticsClient | undefined;
    try {
      tunnel = await this.tunnelManager.prepareTunnel(target, defaultPort);
      if (this.disposed || this.connectGen !== gen) {
        await tunnel.dispose().catch(() => undefined);
        return;
      }

      const effectiveToken = isSafeForAutoAuthToken(tunnel.endpoint) ? authToken : undefined;
      client = await DiagnosticsClient.connect(tunnel.endpoint, effectiveToken, 4000);
      if (this.disposed || this.connectGen !== gen) {
        client.dispose();
        await tunnel.dispose().catch(() => undefined);
        return;
      }

      const serverInfo = await client.getServerInfo();
      await client.subscribe({ frameThrottleMs: 100, includeHoverPick: false });
      const overrides = await client.listActiveOverrides();
      const tree = await client.getTree();
      if (this.disposed || this.connectGen !== gen) {
        client.dispose();
        await tunnel.dispose().catch(() => undefined);
        return;
      }

      this.activeTunnel = tunnel;
      this.activeClient = client;

      client.onFrameUpdated((evt) => this.handleFrameUpdated(evt));
      client.onNodePicked((evt) => {
        void this.handleNodePicked(evt);
      });
      client.onStyleOverrideChanged((evt) => {
        void this.handleStyleOverrideChanged(evt);
      });
      client.onDisconnected((reason) => {
        void this.handleRemoteDisconnect(reason);
      });

      this.serverInfo = serverInfo;
      this.activeOverrideKeys = new Set(overrides.map((o) => overrideKey(o.componentId, o.stableKey)));
      this.tree = tree;
      this.lastTreeVersion = -1;
      this.statusText = `Connected: ${this.serverInfo.applicationTitle}`;
      this.hudText = `${Math.round(this.serverInfo.logicalWidth)}×${Math.round(this.serverInfo.logicalHeight)} @${this.serverInfo.dpiScale}x`;
      await this.syncOverlayToApp();
      if (this.activeTab !== 'inspector') {
        await this.refreshActiveTabData(true);
      }
      this.broadcastState();
    } catch (err) {
      if (client && client !== this.activeClient) {
        client.dispose();
      }
      if (tunnel && tunnel !== this.activeTunnel) {
        await tunnel.dispose().catch(() => undefined);
      }
      if (this.connectGen === gen) {
        await this.disconnectInternal(false);
        this.lastError = `Attach failed: ${(err as Error).message}`;
        this.statusText = 'Disconnected';
        this.broadcastState();
      }
    }
  }

  async disconnect(): Promise<void> {
    await this.disconnectInternal(true);
  }

  private async disconnectInternal(bumpGeneration: boolean): Promise<void> {
    if (bumpGeneration) {
      this.connectGen++;
    }
    if (this.animatedRefreshTimer) {
      clearTimeout(this.animatedRefreshTimer);
      this.animatedRefreshTimer = undefined;
    }
    if (this.tabRefreshTimer) {
      clearTimeout(this.tabRefreshTimer);
      this.tabRefreshTimer = undefined;
    }
    const client = this.activeClient;
    const tunnel = this.activeTunnel;
    this.activeClient = undefined;
    this.activeTunnel = undefined;
    this.serverInfo = null;
    this.tree = null;
    this.selectedIdentity = null;
    this.inspection = null;
    this.profilerFrames = null;
    this.memoMisses = null;
    this.vram = null;
    this.network = null;
    this.activeOverrideKeys.clear();
    this.overlay = { ...this.overlay, pickMode: false };
    this.statusText = 'Disconnected';
    this.hudText = 'Idle';

    if (client) {
      client.dispose();
    }
    if (tunnel) {
      await tunnel.dispose().catch(() => undefined);
    }
    if (!this.disposed) {
      this.broadcastState();
    }
  }

  async togglePickMode(): Promise<void> {
    if (!this.activeClient?.isOpen) return;
    this.overlay = { ...this.overlay, pickMode: !this.overlay.pickMode };
    await this.syncOverlayToApp();
    this.broadcastState();
  }

  async clearAllOverrides(): Promise<void> {
    if (!this.activeClient?.isOpen) return;
    await this.activeClient.clearAllStyleOverrides();
    this.activeOverrideKeys.clear();
    if (this.selectedIdentity) {
      await this.selectAndInspectNode(this.selectedIdentity, false);
    } else {
      this.broadcastState();
    }
  }

  async disposeAsync(): Promise<void> {
    if (this.disposed) return;
    this.disposed = true;
    await this.disconnectInternal(true);
    this.panel.dispose();
    this.sidebarProvider.dispose();
  }

  dispose(): void {
    void this.disposeAsync();
  }

  private resolveAuthToken(): string | undefined {
    const cfg = vscode.workspace.getConfiguration('ravia').get<string>('diagnostics.authToken')?.trim();
    return cfg || process.env.RAVIA_DIAGNOSTICS_TOKEN?.trim() || undefined;
  }

  private async handleWebviewMessage(msg: WebviewToHostMessage): Promise<void> {
    try {
      switch (msg.type) {
        case 'ready':
          this.broadcastState();
          break;
        case 'refreshTargets':
          await this.refreshTargets();
          break;
        case 'connect':
          await this.connect(msg.targetId, msg.customUrl);
          break;
        case 'disconnect':
          await this.disconnect();
          break;
        case 'selectNode':
          await this.selectAndInspectNode(msg.identity, true);
          break;
        case 'jumpToSource':
          await this.panel.openSourceLocation(msg.source);
          break;
        case 'jumpToNodeSource':
          await this.inspectAndJumpToNode(msg.identity);
          break;
        case 'setOverlay':
          this.overlay = msg.overlay;
          await this.syncOverlayToApp();
          this.broadcastState();
          break;
        case 'toggleTheme':
          if (this.activeClient?.isOpen) {
            this.themeMode = this.themeMode === 'Dark' ? 'Light' : 'Dark';
            await this.activeClient.setTheme(this.themeMode);
            this.broadcastState();
          }
          break;
        case 'applyPatch':
          await this.applyPatch(msg.identity, msg.patch);
          break;
        case 'clearOverride':
          if (this.activeClient?.isOpen) {
            await this.activeClient.clearStyleOverride(targetForIdentity(msg.identity));
            await this.selectAndInspectNode(msg.identity, false);
          }
          break;
        case 'clearAllOverrides':
          await this.clearAllOverrides();
          break;
        case 'copyTailwind':
          if (msg.text) {
            await vscode.env.clipboard.writeText(msg.text);
            vscode.window.showInformationMessage('Copied Tailwind classes to clipboard.');
          }
          break;
        case 'setActiveTab':
          this.activeTab = msg.tab;
          await this.refreshActiveTabData(true);
          this.broadcastState();
          break;
        case 'refreshActiveTab':
          await this.refreshActiveTabData(true);
          break;
        case 'resetProfiler':
          if (this.activeClient?.isOpen) {
            await this.activeClient.resetProfiler();
            await this.refreshActiveTabData(true);
          }
          break;
        case 'clearNetwork':
          if (this.activeClient?.isOpen) {
            await this.activeClient.clearNetworkRequests();
            await this.refreshActiveTabData(true);
          }
          break;
      }
    } catch (err) {
      this.lastError = (err as Error).message;
      this.panel.postMessage({ type: 'error', message: this.lastError });
    }
  }

  private async selectAndInspectNode(identity: NodeIdentity, syncOverlay: boolean): Promise<void> {
    this.selectedIdentity = identity;
    if (!this.activeClient?.isOpen) return;
    if (syncOverlay) {
      await this.syncOverlayToApp();
    }
    this.inspection = await this.activeClient.inspectElement(targetForIdentity(identity));
    this.lastError = null;
    this.broadcastState();
  }

  private async inspectAndJumpToNode(identity: NodeIdentity): Promise<void> {
    if (!this.activeClient?.isOpen) return;
    const info = await this.activeClient.inspectElement(targetForIdentity(identity));
    const src = info?.source ?? info?.callSiteSource;
    if (src) {
      await this.panel.openSourceLocation(src);
    }
  }

  private async applyPatch(identity: NodeIdentity, patch: StyleOverridePatch): Promise<void> {
    if (!this.activeClient?.isOpen) return;
    try {
      await this.activeClient.setStyleOverride(targetForIdentity(identity), patch);
      this.lastError = null;
      await this.selectAndInspectNode(identity, false);
    } catch (err) {
      this.lastError = (err as Error).message;
      this.panel.postMessage({ type: 'error', message: this.lastError });
    }
  }

  private async syncOverlayToApp(): Promise<void> {
    if (!this.activeClient?.isOpen) return;
    await this.activeClient.setOverlay({
      ...this.overlay,
      inspectedTarget: this.selectedIdentity ? targetForIdentity(this.selectedIdentity) : null,
    });
  }

  private handleFrameUpdated(evt: DiagnosticsFrameUpdatedEvent): void {
    this.hudText = `F:${evt.totalPresentedFrames} · ${evt.lastFrameCpuMs.toFixed(1)}ms · N:${evt.nodeCount} · GC:${evt.lastFrameAllocatedBytes}B`;
    this.panel.postMessage({ type: 'hud', hudText: this.hudText });

    if (this.activeTab !== 'inspector') {
      this.scheduleActiveTabRefresh();
    }

    if (evt.treeVersion !== this.lastTreeVersion) {
      this.lastTreeVersion = evt.treeVersion;
      if (evt.hasActiveAnimations) {
        if (this.animatedRefreshTimer) clearTimeout(this.animatedRefreshTimer);
        this.animatedRefreshTimer = setTimeout(() => {
          this.animatedRefreshTimer = undefined;
          void this.refreshTreeFromServer();
        }, 300);
      } else {
        if (this.animatedRefreshTimer) {
          clearTimeout(this.animatedRefreshTimer);
          this.animatedRefreshTimer = undefined;
        }
        void this.refreshTreeFromServer();
      }
    }
  }

  private async refreshTreeFromServer(): Promise<void> {
    if (!this.activeClient?.isOpen) return;
    try {
      this.tree = await this.activeClient.getTree();
      if (this.selectedIdentity) {
        this.inspection = await this.activeClient.inspectElement(targetForIdentity(this.selectedIdentity));
      }
      this.broadcastState();
    } catch {
      // Ignore disconnect races.
    }
  }

  private async handleNodePicked(evt: DiagnosticsNodePickedEvent): Promise<void> {
    if (!evt.locked) return;
    this.overlay = { ...this.overlay, pickMode: false };
    const id: NodeIdentity = {
      componentId: evt.componentId,
      stableKey: evt.stableKey,
      nodeIndex: evt.nodeIndex,
    };
    this.selectedIdentity = id;
    if (!this.tree || !findNodeByIdentity(this.tree.roots, id)) {
      if (this.activeClient?.isOpen) {
        this.tree = await this.activeClient.getTree();
      }
    }
    await this.selectAndInspectNode(id, false);
  }

  private async handleStyleOverrideChanged(evt: DiagnosticsStyleOverrideChangedEvent): Promise<void> {
    if (evt.clearedAll) {
      this.activeOverrideKeys.clear();
    } else if (evt.hasOverride) {
      this.activeOverrideKeys.add(overrideKey(evt.componentId, evt.stableKey));
    } else {
      this.activeOverrideKeys.delete(overrideKey(evt.componentId, evt.stableKey));
    }

    if (
      this.selectedIdentity &&
      (evt.clearedAll ||
        (this.selectedIdentity.componentId === evt.componentId &&
          this.selectedIdentity.stableKey === evt.stableKey))
    ) {
      await this.selectAndInspectNode(this.selectedIdentity, false);
    } else {
      this.broadcastState();
    }
  }

  private async handleRemoteDisconnect(reason: string): Promise<void> {
    if (!this.activeClient) return;
    await this.disconnect();
    this.statusText = `Disconnected: ${reason}`;
    this.broadcastState();
  }

  private scheduleActiveTabRefresh(): void {
    const now = Date.now();
    const elapsed = now - this.lastTabRefreshAt;
    if (elapsed >= 300) {
      this.lastTabRefreshAt = now;
      void this.refreshActiveTabData(false);
      return;
    }
    if (this.tabRefreshTimer) return;
    this.tabRefreshTimer = setTimeout(() => {
      this.tabRefreshTimer = undefined;
      this.lastTabRefreshAt = Date.now();
      void this.refreshActiveTabData(false);
    }, Math.max(300 - elapsed, 50));
  }

  private async refreshActiveTabData(force: boolean): Promise<void> {
    const client = this.activeClient;
    if (!client?.isOpen) return;
    if (this.activeTab === 'inspector') {
      if (force) {
        await this.refreshTreeFromServer();
      }
      return;
    }

    try {
      if (this.activeTab === 'profiler') {
        const [frames, misses] = await Promise.all([
          client.getProfilerFrames(120, 0),
          client.getMemoMisses(100, 0),
        ]);
        if (this.activeClient !== client) return;
        this.profilerFrames = frames;
        this.memoMisses = misses;
        this.vram = frames.vram;
      } else if (this.activeTab === 'vram') {
        const vram = await client.getVramBreakdown();
        if (this.activeClient !== client) return;
        this.vram = vram;
      } else if (this.activeTab === 'network') {
        const network = await client.getNetworkRequests(100, 0);
        if (this.activeClient !== client) return;
        this.network = network;
      }

      if (this.activeClient !== client) return;
      this.panel.postMessage({
        type: 'profilerData',
        profilerFrames: this.profilerFrames,
        memoMisses: this.memoMisses,
        vram: this.vram,
        network: this.network,
      });
    } catch {
      // Ignore disconnect races during tab polling.
    }
  }

  private broadcastState(): void {
    const connected = Boolean(this.activeClient?.isOpen);
    this.sidebarProvider.update({
      connected,
      statusText: this.statusText,
      hudText: this.hudText,
      targets: this.targets,
      serverInfo: this.serverInfo,
      tree: this.tree,
      activeOverrideKeys: this.activeOverrideKeys,
    });

    this.panel.postMessage({
      type: 'state',
      connected,
      statusText: this.statusText,
      targets: this.targets,
      selectedTargetId: this.selectedTargetId,
      serverInfo: this.serverInfo,
      tree: this.tree,
      selectedIdentity: this.selectedIdentity,
      inspection: this.inspection,
      activeOverrideKeys: Array.from(this.activeOverrideKeys),
      overlay: this.overlay,
      themeMode: this.themeMode,
      hudText: this.hudText,
      error: this.lastError,
      activeTab: this.activeTab,
      profilerFrames: this.profilerFrames,
      memoMisses: this.memoMisses,
      vram: this.vram,
      network: this.network,
    });
  }
}

function isSafeForAutoAuthToken(endpoint: string): boolean {
  try {
    const parsed = new URL(endpoint);
    if (parsed.protocol === 'wss:') return true;
    const host = parsed.hostname.toLowerCase();
    return host === '127.0.0.1' || host === 'localhost' || host === '::1' || host === '[::1]';
  } catch {
    return false;
  }
}
