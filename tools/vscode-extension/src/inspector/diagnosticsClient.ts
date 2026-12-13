import { EventEmitter } from 'node:events';
import WebSocket from 'ws';
import {
  DiagnosticsActiveOverrideInfo,
  DiagnosticsElementInspection,
  DiagnosticsFrameUpdatedEvent,
  DiagnosticsMemoMissSnapshot,
  DiagnosticsNetworkSnapshot,
  DiagnosticsNodePickedEvent,
  DiagnosticsOverlayOptions,
  DiagnosticsProfilerFramesSnapshot,
  DiagnosticsServerInfo,
  DiagnosticsStyleOverrideChangedEvent,
  DiagnosticsSubscribeOptions,
  DiagnosticsSubscriptionResult,
  DiagnosticsVramBreakdown,
  StyleOverridePatch,
  UiTarget,
  UiTreeSnapshot,
} from './protocol';

export class DiagnosticsRpcError extends Error {
  constructor(
    public readonly code: number,
    message: string,
  ) {
    super(message);
    this.name = 'DiagnosticsRpcError';
  }
}

interface PendingRpc {
  resolve: (value: unknown) => void;
  reject: (err: Error) => void;
}

/**
 * Node.js Extension-Host JSON-RPC 2.0 WebSocket client (`ws`, zero `Origin` header -> passes CSWSH guard).
 */
export class DiagnosticsClient extends EventEmitter {
  private readonly pending = new Map<number, PendingRpc>();
  private nextId = 0;
  private closed = false;

  private constructor(
    public readonly endpoint: string,
    private readonly ws: WebSocket,
  ) {
    super();

    ws.on('message', (data) => {
      const text = typeof data === 'string' ? data : data.toString('utf8');
      this.handleIncoming(text);
    });

    ws.on('close', (code, reasonBuf) => {
      const reason = reasonBuf.toString('utf8') || `Closed (${code})`;
      this.handleDisconnect(reason);
    });

    ws.on('error', (err) => {
      this.handleDisconnect(err.message || 'WebSocket error');
    });
  }

  get isOpen(): boolean {
    return !this.closed && this.ws.readyState === WebSocket.OPEN;
  }

  static connect(endpoint: string, authToken?: string, timeoutMs = 4000): Promise<DiagnosticsClient> {
    return new Promise((resolve, reject) => {
      const headers: Record<string, string> = {};
      if (authToken && authToken.trim().length > 0) {
        headers.Authorization = `Bearer ${authToken.trim()}`;
      }

      const ws = new WebSocket(endpoint, {
        headers,
        handshakeTimeout: timeoutMs,
        maxPayload: 32 * 1024 * 1024,
      });

      let settled = false;
      const timer = setTimeout(() => {
        if (!settled) {
          settled = true;
          try {
            ws.terminate();
          } catch {
            // ignore
          }
          reject(new Error(`Connection to ${endpoint} timed out after ${timeoutMs} ms.`));
        }
      }, timeoutMs);

      ws.once('open', () => {
        if (settled) return;
        settled = true;
        clearTimeout(timer);
        resolve(new DiagnosticsClient(endpoint, ws));
      });

      ws.once('error', (err) => {
        if (settled) return;
        settled = true;
        clearTimeout(timer);
        reject(err);
      });
    });
  }

  static async probeServerInfo(
    endpoint: string,
    authToken?: string,
    timeoutMs = 650,
  ): Promise<DiagnosticsServerInfo | null> {
    let client: DiagnosticsClient | undefined;
    let timer: NodeJS.Timeout | undefined;
    try {
      client = await DiagnosticsClient.connect(endpoint, authToken, timeoutMs);
      const info = await Promise.race([
        client.getServerInfo(),
        new Promise<never>((_, rej) => {
          timer = setTimeout(() => rej(new Error('timeout')), timeoutMs);
        }),
      ]);
      return info;
    } catch {
      return null;
    } finally {
      if (timer) clearTimeout(timer);
      client?.dispose();
    }
  }

  getServerInfo(): Promise<DiagnosticsServerInfo> {
    return this.call<DiagnosticsServerInfo>('diagnostics.getServerInfo');
  }

  getTree(): Promise<UiTreeSnapshot> {
    return this.call<UiTreeSnapshot>('driver.getTree');
  }

  inspectElement(target: UiTarget): Promise<DiagnosticsElementInspection | null> {
    return this.call<DiagnosticsElementInspection | null>('diagnostics.inspectElement', { target });
  }

  setOverlay(options: DiagnosticsOverlayOptions): Promise<void> {
    return this.call<unknown>('diagnostics.setOverlay', options).then(() => undefined);
  }

  setStyleOverride(target: UiTarget, patch: StyleOverridePatch): Promise<void> {
    return this.call<unknown>('diagnostics.setStyleOverride', { target, patch }).then(() => undefined);
  }

  clearStyleOverride(target: UiTarget): Promise<void> {
    return this.call<unknown>('diagnostics.clearStyleOverride', { target }).then(() => undefined);
  }

  clearAllStyleOverrides(): Promise<number> {
    return this.call<{ clearedCount: number }>('diagnostics.clearAllStyleOverrides').then((r) => r.clearedCount);
  }

  listActiveOverrides(): Promise<DiagnosticsActiveOverrideInfo[]> {
    return this.call<{ overrides: DiagnosticsActiveOverrideInfo[] }>('diagnostics.listActiveOverrides').then(
      (r) => r.overrides ?? [],
    );
  }

  setTheme(mode: 'Dark' | 'Light'): Promise<void> {
    return this.call<unknown>('driver.setTheme', { mode }).then(() => undefined);
  }

  subscribe(options: DiagnosticsSubscribeOptions = {}): Promise<DiagnosticsSubscriptionResult> {
    return this.call<DiagnosticsSubscriptionResult>('diagnostics.subscribe', {
      events: options.events,
      frameThrottleMs: options.frameThrottleMs ?? 100,
      includeHoverPick: options.includeHoverPick ?? false,
    });
  }

  unsubscribe(events?: string[]): Promise<DiagnosticsSubscriptionResult> {
    return this.call<DiagnosticsSubscriptionResult>('diagnostics.unsubscribe', { events });
  }

  getProfilerFrames(limit = 120, sinceSequence = 0): Promise<DiagnosticsProfilerFramesSnapshot> {
    return this.call<DiagnosticsProfilerFramesSnapshot>('profiler.getFrames', { limit, sinceSequence });
  }

  getMemoMisses(limit = 100, sinceSequence = 0): Promise<DiagnosticsMemoMissSnapshot> {
    return this.call<DiagnosticsMemoMissSnapshot>('profiler.getMemoMisses', { limit, sinceSequence });
  }

  getVramBreakdown(): Promise<DiagnosticsVramBreakdown> {
    return this.call<DiagnosticsVramBreakdown>('profiler.getVram');
  }

  resetProfiler(): Promise<void> {
    return this.call<unknown>('profiler.reset').then(() => undefined);
  }

  getNetworkRequests(limit = 100, sinceSequence = 0): Promise<DiagnosticsNetworkSnapshot> {
    return this.call<DiagnosticsNetworkSnapshot>('network.getRequests', { limit, sinceSequence });
  }

  clearNetworkRequests(): Promise<void> {
    return this.call<unknown>('network.clear').then(() => undefined);
  }

  call<T>(method: string, params?: unknown): Promise<T> {
    if (!this.isOpen) {
      return Promise.reject(new Error('Diagnostics WebSocket is not open.'));
    }

    const id = ++this.nextId;
    const envelope: Record<string, unknown> = {
      jsonrpc: '2.0',
      id,
      method,
    };
    if (params !== undefined) {
      envelope.params = params;
    }

    return new Promise<T>((resolve, reject) => {
      this.pending.set(id, {
        resolve: (v) => resolve(v as T),
        reject,
      });
      this.ws.send(JSON.stringify(envelope), (err) => {
        if (err) {
          this.pending.delete(id);
          reject(err);
        }
      });
    });
  }

  onFrameUpdated(listener: (evt: DiagnosticsFrameUpdatedEvent) => void): this {
    return this.on('frameUpdated', listener);
  }

  onNodePicked(listener: (evt: DiagnosticsNodePickedEvent) => void): this {
    return this.on('nodePicked', listener);
  }

  onStyleOverrideChanged(listener: (evt: DiagnosticsStyleOverrideChangedEvent) => void): this {
    return this.on('styleOverrideChanged', listener);
  }

  onDisconnected(listener: (reason: string) => void): this {
    return this.on('disconnected', listener);
  }

  dispose(): void {
    if (this.closed) return;
    this.closed = true;
    const err = new Error('Diagnostics client disposed.');
    for (const entry of this.pending.values()) {
      entry.reject(err);
    }
    this.pending.clear();
    try {
      this.ws.close(1000, 'Inspector closing');
    } catch {
      try {
        this.ws.terminate();
      } catch {
        // ignore
      }
    }
    this.removeAllListeners();
  }

  private handleIncoming(raw: string): void {
    let msg: Record<string, unknown>;
    try {
      msg = JSON.parse(raw) as Record<string, unknown>;
    } catch {
      return;
    }
    if (!msg || typeof msg !== 'object') return;

    const id = msg.id;
    if (typeof id === 'number') {
      const pending = this.pending.get(id);
      if (!pending) return;
      this.pending.delete(id);
      const errObj = msg.error as { code?: number; message?: string } | undefined;
      if (errObj) {
        pending.reject(new DiagnosticsRpcError(errObj.code ?? -32603, errObj.message ?? 'RPC error'));
      } else {
        pending.resolve(msg.result);
      }
      return;
    }

    const method = msg.method;
    const params = msg.params;
    if (typeof method === 'string' && params !== undefined) {
      if (method === 'diagnostics.frameUpdated') {
        this.emit('frameUpdated', params as DiagnosticsFrameUpdatedEvent);
      } else if (method === 'diagnostics.nodePicked') {
        this.emit('nodePicked', params as DiagnosticsNodePickedEvent);
      } else if (method === 'diagnostics.styleOverrideChanged') {
        this.emit('styleOverrideChanged', params as DiagnosticsStyleOverrideChangedEvent);
      }
    }
  }

  private handleDisconnect(reason: string): void {
    if (this.closed) return;
    this.closed = true;
    const err = new Error(reason);
    for (const entry of this.pending.values()) {
      entry.reject(err);
    }
    this.pending.clear();
    this.emit('disconnected', reason);
  }
}
