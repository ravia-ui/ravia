import { dotnet } from './_framework/dotnet.js';

function consumeDiagnosticsPortFromHash() {
    const hash = window.location.hash;
    if (!hash || hash.length <= 1) {
        return 0;
    }

    const raw = hash.substring(1);
    const params = new URLSearchParams(raw);
    const portText = params.get('ravia-diag-port');
    if (!portText) {
        return 0;
    }

    params.delete('ravia-diag-port');
    const remaining = params.toString();
    const cleanUrl = `${window.location.pathname}${window.location.search}${remaining ? `#${remaining}` : ''}`;
    try {
        window.history.replaceState(window.history.state, '', cleanUrl);
    } catch {
        // Ignore history restriction on opaque origins.
    }

    const parsed = Number.parseInt(portText, 10);
    return Number.isInteger(parsed) && parsed >= 1 && parsed <= 65535 ? parsed : 0;
}

const diagPort = consumeDiagnosticsPortFromHash();

try {
    const { getAssemblyExports, getConfig, runMain } = await dotnet
        .withDiagnosticTracing(false)
        .create();

    const config = getConfig();
    const exports = await getAssemblyExports(config.mainAssemblyName);
    const entry = exports?.Ravia?.Web?.Generated?.RaviaWebExports ?? null;

    await runMain();

    const activeRenderer = entry && typeof entry.GetActiveRenderer === 'function'
        ? entry.GetActiveRenderer()
        : 'ready';
    const webGpuReady = Boolean(entry && typeof entry.IsWebGpuReady === 'function' && entry.IsWebGpuReady());

    const canvasEl = document.getElementById('ravia-webgpu-canvas');
    const htmlRootEl = document.getElementById('app');
    if (canvasEl && entry && typeof entry.IsWebGpuReady === 'function' && !webGpuReady) {
        canvasEl.style.display = 'none';
        if (htmlRootEl) {
            htmlRootEl.hidden = false;
        }
    }

    document.documentElement.dataset.raviaRenderer = activeRenderer;
    document.documentElement.dataset.raviaWebgpuReady = webGpuReady ? '1' : '0';

    if (diagPort > 0 && entry && typeof entry.ConnectDiagnostics === 'function') {
        entry.ConnectDiagnostics(diagPort);
    }
} catch (err) {
    console.error('[Ravia WASM boot failed]', err);
}
