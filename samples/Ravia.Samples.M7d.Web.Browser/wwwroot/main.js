import { dotnet } from './_framework/dotnet.js';

const statusEl = document.getElementById('wasm-status');
const toggleBtn = document.getElementById('theme-toggle');
const htmlRootEl = document.getElementById('ravia-html-root');
const canvasEl = document.getElementById('ravia-webgpu-canvas');

function syncCanvasHeightToContent() {
    if (!htmlRootEl || !canvasEl) return;
    const targetH = Math.max(580, Math.ceil(htmlRootEl.scrollHeight));
    const next = `${targetH}px`;
    if (canvasEl.style.height !== next) {
        canvasEl.style.height = next;
    }
}

if (typeof ResizeObserver !== 'undefined' && htmlRootEl && canvasEl) {
    new ResizeObserver(syncCanvasHeightToContent).observe(htmlRootEl);
}

try {
    const { getAssemblyExports, getConfig, runMain } = await dotnet
        .withDiagnosticTracing(false)
        .create();

    const config = getConfig();
    const exports = await getAssemblyExports(config.mainAssemblyName);
    const entry = exports.Ravia.Samples.M7d.Web.Browser.BrowserEntry;

    await runMain();
    syncCanvasHeightToContent();

    const gpuOk = entry.IsWebGpuReady() ? 'WebGPU Active' : 'WebGPU Adapter Unavailable (HTML Active)';
    statusEl.textContent = `.NET 11 WASM Live · ${gpuOk}`;
    toggleBtn.disabled = false;

    toggleBtn.addEventListener('click', () => {
        const isDark = entry.ToggleTheme();
        document.documentElement.dataset.raviaTheme = isDark ? 'dark' : 'light';
    });

    canvasEl.addEventListener('click', (ev) => {
        const rect = canvasEl.getBoundingClientRect();
        entry.HandleCanvasClick(ev.clientX - rect.left, ev.clientY - rect.top);
    });

    canvasEl.addEventListener('pointermove', (ev) => {
        const rect = canvasEl.getBoundingClientRect();
        entry.HandleCanvasMove(ev.clientX - rect.left, ev.clientY - rect.top);
    });
} catch (err) {
    console.error('[Ravia WASM boot failed]', err);
    statusEl.textContent = `WASM Boot Error: ${err?.message || err}`;
}
