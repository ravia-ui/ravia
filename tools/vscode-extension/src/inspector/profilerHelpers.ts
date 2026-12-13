import { DiagnosticsFrameTimingRecord, DiagnosticsVramBreakdown } from './protocol';

export interface FramePhaseBreakdown {
  buildPct: number;
  layoutPct: number;
  gpuPct: number;
  otherPct: number;
  budgetClass: 'budget-120' | 'budget-60' | 'budget-over';
}

export interface VramBucketRow {
  id: string;
  label: string;
  usedBytes: number;
  budgetBytes: number;
  utilizationPct: number;
  detail: string;
}

/**
 * Computes stacked phase percentages and 120 Hz (<= 8.33 ms) / 60 Hz (<= 16.67 ms) budget tier
 * for a single frame timing sample. Pure Node/browser-safe helper with zero DOM dependencies.
 */
export function computeFramePhaseBreakdown(frame: DiagnosticsFrameTimingRecord): FramePhaseBreakdown {
  const build = Math.max(0, frame.buildMs);
  const layout = Math.max(0, frame.layoutMs);
  const gpu = Math.max(0, frame.gpuMs);
  const sum = build + layout + gpu;
  const denom = Math.max(frame.totalMs, sum, 0.001);

  const buildPct = clampPct((build / denom) * 100);
  const layoutPct = clampPct((layout / denom) * 100);
  const gpuPct = clampPct((gpu / denom) * 100);
  const otherPct = Math.max(0, 100 - buildPct - layoutPct - gpuPct);

  let budgetClass: 'budget-120' | 'budget-60' | 'budget-over';
  if (frame.totalMs <= 8.33) {
    budgetClass = 'budget-120';
  } else if (frame.totalMs <= 16.67) {
    budgetClass = 'budget-60';
  } else {
    budgetClass = 'budget-over';
  }

  return { buildPct, layoutPct, gpuPct, otherPct, budgetClass };
}

/**
 * Formats a byte count into compact human-readable B / KiB / MiB / GiB text.
 */
export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) {
    return '0 B';
  }
  if (bytes < 1024) {
    return `${Math.round(bytes)} B`;
  }
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KiB`;
  }
  if (bytes < 1024 * 1024 * 1024) {
    return `${(bytes / (1024 * 1024)).toFixed(2)} MiB`;
  }
  return `${(bytes / (1024 * 1024 * 1024)).toFixed(2)} GiB`;
}

/**
 * Computes normalized VRAM meter rows for the IDE VRAM tab.
 */
export function buildVramBucketRows(vram: DiagnosticsVramBreakdown): VramBucketRow[] {
  const totalGpu = Math.max(vram.totalGpuEstimatedBytes, 1);
  return [
    {
      id: 'glyphs',
      label: 'Glyph Atlas',
      usedBytes: vram.glyphAtlasUsedBytes,
      budgetBytes: 0,
      utilizationPct: clampPct((vram.glyphAtlasUsedBytes / totalGpu) * 100),
      detail: formatBytes(vram.glyphAtlasUsedBytes),
    },
    {
      id: 'images',
      label: 'Image Cache',
      usedBytes: vram.imageCacheResidentBytes,
      budgetBytes: vram.imageCacheBudgetBytes,
      utilizationPct: computeBudgetPct(vram.imageCacheResidentBytes, vram.imageCacheBudgetBytes, totalGpu),
      detail: `${vram.imageAtlasCount} atlas · ${vram.imageStandaloneCount} standalone`,
    },
    {
      id: 'viewports',
      label: 'Offscreen <GpuViewport>',
      usedBytes: vram.viewportResidentBytes,
      budgetBytes: vram.viewportBudgetBytes,
      utilizationPct: computeBudgetPct(vram.viewportResidentBytes, vram.viewportBudgetBytes, totalGpu),
      detail: `${vram.activeViewportCount} active`,
    },
    {
      id: 'video',
      label: '<Video> Textures',
      usedBytes: vram.videoResidentBytes,
      budgetBytes: vram.videoBudgetBytes,
      utilizationPct: computeBudgetPct(vram.videoResidentBytes, vram.videoBudgetBytes, totalGpu),
      detail: `${vram.activeVideoCount} active`,
    },
    {
      id: 'canvas',
      label: 'Vector <Canvas> Staging',
      usedBytes: vram.canvasStagingBytes,
      budgetBytes: 0,
      utilizationPct: clampPct((vram.canvasStagingBytes / totalGpu) * 100),
      detail: `${vram.canvasCommandCount} cmds · ${vram.canvasPointCount} pts`,
    },
    {
      id: 'swapchain',
      label: 'Swapchain (est.)',
      usedBytes: vram.swapchainEstimatedBytes,
      budgetBytes: 0,
      utilizationPct: clampPct((vram.swapchainEstimatedBytes / totalGpu) * 100),
      detail: 'Double-buffered RGBA8',
    },
  ];
}

/**
 * Classifies an HTTP status code into a CSS badge class.
 */
export function classifyHttpStatus(statusCode: number, error?: string | null): 'status-ok' | 'status-warn' | 'status-err' {
  if (error || statusCode === 0 || statusCode >= 400) {
    return 'status-err';
  }
  if (statusCode >= 300) {
    return 'status-warn';
  }
  return 'status-ok';
}

/**
 * Truncates long sanitized URLs cleanly for compact table display.
 */
export function truncateUrl(url: string, maxLength = 64): string {
  if (url.length <= maxLength) {
    return url;
  }
  return `${url.slice(0, Math.max(8, maxLength - 1))}…`;
}

function computeBudgetPct(used: number, budget: number, fallbackTotal: number): number {
  const denom = budget > 0 ? budget : Math.max(fallbackTotal, 1);
  return clampPct((used / denom) * 100);
}

function clampPct(value: number): number {
  if (!Number.isFinite(value) || value <= 0) return 0;
  return Math.min(100, Math.round(value * 10) / 10);
}
