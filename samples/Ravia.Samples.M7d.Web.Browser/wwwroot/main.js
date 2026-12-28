import { dotnet } from './_framework/dotnet.js';

const statusEl = document.getElementById('wasm-status');
const toggleBtn = document.getElementById('theme-toggle');
const htmlRootEl = document.getElementById('ravia-html-root');
const canvasEl = document.getElementById('ravia-webgpu-canvas');

const params = new URLSearchParams(window.location.search);
const parityScenario = params.get('parity')?.trim() || '';
const isParityMode = parityScenario.length > 0;
const parityWidth = Number(params.get('width')) || 600;
const parityHeight = Number(params.get('height')) || 680;
const parityThemeParam = (params.get('theme') || 'dark').toLowerCase();
const initialIsDark = parityThemeParam !== 'light';

document.documentElement.dataset.raviaTheme = initialIsDark ? 'dark' : 'light';

function applyParityPaneSize(w, h) {
    if (!htmlRootEl || !canvasEl) return;
    htmlRootEl.style.width = `${w}px`;
    htmlRootEl.style.height = `${h}px`;
    canvasEl.style.width = `${w}px`;
    canvasEl.style.height = `${h}px`;
    if (2 * w + 96 > window.innerWidth) {
        document.documentElement.dataset.raviaParityStacked = '1';
    } else {
        delete document.documentElement.dataset.raviaParityStacked;
    }
}

async function loadMapLibreCdnForShowcase() {
    const link = document.createElement('link');
    link.rel = 'stylesheet';
    link.href = 'https://unpkg.com/maplibre-gl@5.2.0/dist/maplibre-gl.css';
    link.crossOrigin = 'anonymous';
    document.head.appendChild(link);

    await new Promise((resolve) => {
        const script = document.createElement('script');
        script.src = 'https://unpkg.com/maplibre-gl@5.2.0/dist/maplibre-gl.js';
        script.crossOrigin = 'anonymous';
        script.onload = resolve;
        script.onerror = resolve;
        document.head.appendChild(script);
    });
}

function syncCanvasHeightToContent() {
    if (isParityMode || !htmlRootEl || !canvasEl) return;
    const targetH = Math.max(580, Math.ceil(htmlRootEl.scrollHeight));
    const next = `${targetH}px`;
    if (canvasEl.style.height !== next) {
        canvasEl.style.height = next;
    }
}

if (isParityMode) {
    document.documentElement.dataset.raviaParity = '1';
    applyParityPaneSize(parityWidth, parityHeight);
} else if (typeof ResizeObserver !== 'undefined' && htmlRootEl && canvasEl) {
    new ResizeObserver(syncCanvasHeightToContent).observe(htmlRootEl);
}

try {
    if (!isParityMode) {
        await loadMapLibreCdnForShowcase();
    }

    const { getAssemblyExports, getConfig } = await dotnet
        .withDiagnosticTracing(false)
        .create();

    const config = getConfig();
    const exports = await getAssemblyExports(config.mainAssemblyName);
    const entry = exports.Ravia.Samples.M7d.Web.Browser.BrowserEntry;

    await entry.StartAsync(
        isParityMode ? parityScenario : null,
        isParityMode ? parityWidth : 640,
        isParityMode ? parityHeight : 520,
        initialIsDark);

    syncCanvasHeightToContent();

    const gpuOk = entry.IsWebGpuReady() ? 'WebGPU Active' : 'WebGPU Adapter Unavailable (HTML Active)';
    statusEl.textContent = isParityMode
        ? `Parity Mode [${parityScenario}] · ${gpuOk}`
        : `.NET 11 WASM Live · ${gpuOk}`;
    toggleBtn.disabled = false;

    toggleBtn.addEventListener('click', () => {
        const isDark = entry.ToggleTheme();
        document.documentElement.dataset.raviaTheme = isDark ? 'dark' : 'light';
    });

    window.__raviaParity = {
        ready: true,
        scenario: parityScenario,
        isWebGpuReady: () => entry.IsWebGpuReady(),
        getWebGpuSnapshot: () => JSON.parse(entry.GetWebGpuParitySnapshotJson()),
        getHostState: () => JSON.parse(entry.GetHostStateJson()),
        measureSteadyStateGc: () => JSON.parse(entry.MeasureSteadyStateGcBytes()),
        setThemeDark: (dark) => {
            const actual = entry.SetThemeDark(Boolean(dark));
            document.documentElement.dataset.raviaTheme = actual ? 'dark' : 'light';
            return actual;
        },
        setDesignSystem: (name) => entry.SetParityDesignSystem(name),
        setAccessibility: (reducedTransparency, highContrast) =>
            entry.SetParityAccessibility(Boolean(reducedTransparency), Boolean(highContrast)),
        setViewport: (w, h) => {
            applyParityPaneSize(w, h);
            entry.SetParityViewport(w, h);
        },
    };
} catch (err) {
    console.error('[Ravia WASM boot failed]', err);
    statusEl.textContent = `WASM Boot Error: ${err?.message || err}`;
    window.__raviaParity = { ready: false, error: String(err?.message || err) };
}
